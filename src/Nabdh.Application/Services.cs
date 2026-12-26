using Microsoft.EntityFrameworkCore;
using Nabdh.Domain;

namespace Nabdh.Application;

// ---------------------------------------------------------------------------
// Use-case services. Controllers stay thin: they map HTTP <-> these services.
// Every business rule from the blueprint is enforced (and commented) here.
// ---------------------------------------------------------------------------

public sealed class AuditService(IAppDbContext db)
{
    public void Log(Actor actor, string action, string entityType, int? entityId, string? details = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = actor.UserId,
            UserEmail = actor.Email,
            Role = actor.Role,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
        });
}

public sealed class AuthService(IAppDbContext db, IPasswordHasher hasher, ITokenService tokens)
{
    public async Task<LoginResponse> LoginAsync(LoginRequest req, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == req.Email && u.IsActive, ct);
        // Same error for unknown email and wrong password (no account enumeration).
        if (user is null || !hasher.Verify(req.Password, user.PasswordHash))
            throw new BusinessException("Invalid email or password.", 401);

        var (token, expiresAt) = tokens.Issue(user);
        return new LoginResponse(token, expiresAt, user.FullName, user.Email, user.Role);
    }
}

public sealed class CatalogService(IAppDbContext db)
{
    public Task<List<Department>> DepartmentsAsync(CancellationToken ct = default) =>
        db.Departments.OrderBy(d => d.Id).ToListAsync(ct);

    public async Task<Department> CreateDepartmentAsync(CreateDepartmentRequest req, CancellationToken ct = default)
    {
        var dept = new Department { NameAr = req.NameAr, NameEn = req.NameEn, Code = req.Code };
        db.Departments.Add(dept);
        await db.SaveChangesAsync(ct);
        return dept;
    }

    public Task<List<Doctor>> DoctorsAsync(CancellationToken ct = default) =>
        db.Doctors.Include(d => d.Department).OrderBy(d => d.Id).ToListAsync(ct);

    public async Task<Doctor> CreateDoctorAsync(CreateDoctorRequest req, CancellationToken ct = default)
    {
        _ = await db.Departments.FindAsync([req.DepartmentId], ct)
            ?? throw new BusinessException("Department not found.", 404);
        var doctor = new Doctor { FullName = req.FullName, Specialty = req.Specialty, DepartmentId = req.DepartmentId };
        db.Doctors.Add(doctor);
        await db.SaveChangesAsync(ct);
        return doctor;
    }

    public Task<List<InsurancePlan>> InsurancePlansAsync(CancellationToken ct = default) =>
        db.InsurancePlans.OrderBy(p => p.Id).ToListAsync(ct);

    public async Task<InsurancePlan> CreateInsurancePlanAsync(CreateInsurancePlanRequest req, CancellationToken ct = default)
    {
        var plan = new InsurancePlan
        {
            Name = req.Name,
            Provider = req.Provider,
            CoveragePercent = req.CoveragePercent,
            AnnualCap = req.AnnualCap,
            DeductiblePerInvoice = req.DeductiblePerInvoice,
        };
        db.InsurancePlans.Add(plan);
        await db.SaveChangesAsync(ct);
        return plan;
    }
}

public sealed class PatientService(IAppDbContext db, AuditService audit)
{
    public async Task<List<Patient>> ListAsync(string? search, CancellationToken ct = default)
    {
        var q = db.Patients.Include(p => p.InsurancePlan).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(p => p.FullName.Contains(search) || p.MedicalRecordNumber.Contains(search));
        return await q.OrderBy(p => p.Id).Take(200).ToListAsync(ct);
    }

    public async Task<Patient> GetAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var patient = await db.Patients.Include(p => p.InsurancePlan)
                          .FirstOrDefaultAsync(p => p.Id == id, ct)
                      ?? throw new BusinessException("Patient not found.", 404);
        // Rule: every access to a patient record is written to the audit log.
        audit.Log(actor, "Patient.Viewed", nameof(Patient), patient.Id);
        await db.SaveChangesAsync(ct);
        return patient;
    }

    public async Task<Patient> CreateAsync(CreatePatientRequest req, Actor actor, CancellationToken ct = default)
    {
        var next = (await db.Patients.CountAsync(ct)) + 1001;
        var patient = new Patient
        {
            FullName = req.FullName,
            DateOfBirth = req.DateOfBirth,
            Gender = req.Gender,
            Phone = req.Phone,
            BloodType = req.BloodType,
            InsurancePlanId = req.InsurancePlanId,
            MedicalRecordNumber = $"NBD-{next}",
        };
        db.Patients.Add(patient);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Patient.Created", nameof(Patient), patient.Id, patient.MedicalRecordNumber);
        await db.SaveChangesAsync(ct);
        return patient;
    }
}

public sealed class AppointmentService(IAppDbContext db, AuditService audit)
{
    public Task<List<Appointment>> ListAsync(int? doctorId, int? patientId, CancellationToken ct = default)
    {
        var q = db.Appointments.Include(a => a.Patient).Include(a => a.Doctor).AsQueryable();
        if (doctorId is not null) q = q.Where(a => a.DoctorId == doctorId);
        if (patientId is not null) q = q.Where(a => a.PatientId == patientId);
        return q.OrderBy(a => a.StartsAt).Take(200).ToListAsync(ct);
    }

    public async Task<Appointment> CreateAsync(CreateAppointmentRequest req, Actor actor, CancellationToken ct = default)
    {
        if (req.EndsAt <= req.StartsAt)
            throw new BusinessException("Appointment end must be after its start.", 422);
        _ = await db.Patients.FindAsync([req.PatientId], ct)
            ?? throw new BusinessException("Patient not found.", 404);
        _ = await db.Doctors.FindAsync([req.DoctorId], ct)
            ?? throw new BusinessException("Doctor not found.", 404);

        // Rule 1: a doctor cannot have two overlapping scheduled appointments.
        var overlaps = await db.Appointments.AnyAsync(a =>
            a.DoctorId == req.DoctorId &&
            a.Status == AppointmentStatus.Scheduled &&
            a.StartsAt < req.EndsAt && req.StartsAt < a.EndsAt, ct);
        if (overlaps)
            throw new BusinessException("Doctor already has an appointment overlapping this time.", 409);

        var appt = new Appointment
        {
            PatientId = req.PatientId,
            DoctorId = req.DoctorId,
            StartsAt = req.StartsAt,
            EndsAt = req.EndsAt,
            Reason = req.Reason,
        };
        db.Appointments.Add(appt);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Appointment.Created", nameof(Appointment), appt.Id);
        await db.SaveChangesAsync(ct);
        return appt;
    }

    public async Task<Appointment> CancelAsync(int id, string? reason, Actor actor, CancellationToken ct = default)
    {
        var appt = await db.Appointments.FindAsync([id], ct)
                   ?? throw new BusinessException("Appointment not found.", 404);
        if (appt.Status != AppointmentStatus.Scheduled)
            throw new BusinessException($"Only a scheduled appointment can be cancelled (current: {appt.Status}).", 409);
        // Rule 8: no hard deletes — cancellation keeps the record with a reason.
        appt.Status = AppointmentStatus.Cancelled;
        appt.CancellationReason = reason;
        audit.Log(actor, "Appointment.Cancelled", nameof(Appointment), appt.Id, reason);
        await db.SaveChangesAsync(ct);
        return appt;
    }
}

public sealed class VisitService(IAppDbContext db, AuditService audit)
{
    public Task<List<Visit>> ListAsync(int? patientId, CancellationToken ct = default)
    {
        var q = db.Visits.Include(v => v.Patient).Include(v => v.Doctor).AsQueryable();
        if (patientId is not null) q = q.Where(v => v.PatientId == patientId);
        return q.OrderByDescending(v => v.VisitedAt).Take(200).ToListAsync(ct);
    }

    public async Task<Visit> CreateAsync(CreateVisitRequest req, Actor actor, CancellationToken ct = default)
    {
        _ = await db.Patients.FindAsync([req.PatientId], ct)
            ?? throw new BusinessException("Patient not found.", 404);
        var visit = new Visit
        {
            PatientId = req.PatientId,
            DoctorId = req.DoctorId,
            AppointmentId = req.AppointmentId,
            ChiefComplaint = req.ChiefComplaint,
            Diagnosis = req.Diagnosis,
            Notes = req.Notes,
            TemperatureC = req.TemperatureC,
            HeartRateBpm = req.HeartRateBpm,
            SystolicBp = req.SystolicBp,
            DiastolicBp = req.DiastolicBp,
        };
        db.Visits.Add(visit);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Visit.Created", nameof(Visit), visit.Id);
        await db.SaveChangesAsync(ct);
        return visit;
    }
}

public sealed class AdmissionService(IAppDbContext db, AuditService audit)
{
    public Task<List<Bed>> BedsAsync(CancellationToken ct = default) =>
        db.Beds.Include(b => b.Department).OrderBy(b => b.Code).ToListAsync(ct);

    public async Task<List<BedBoardItem>> BedBoardAsync(bool includePatientNames, CancellationToken ct = default)
    {
        var beds = await db.Beds.Include(b => b.Department).OrderBy(b => b.Code).ToListAsync(ct);
        var active = await db.Admissions.Include(a => a.Patient)
            .Where(a => a.Status == AdmissionStatus.Active).ToListAsync(ct);
        return beds.Select(b =>
        {
            var admission = active.FirstOrDefault(a => a.BedId == b.Id);
            return new BedBoardItem(b.Id, b.Code, b.Ward, b.Department?.NameEn ?? "",
                b.Status.ToString(), includePatientNames ? admission?.Patient?.FullName : null);
        }).ToList();
    }

    public Task<List<Admission>> ListAsync(bool activeOnly, CancellationToken ct = default)
    {
        var q = db.Admissions.Include(a => a.Patient).Include(a => a.Bed).AsQueryable();
        if (activeOnly) q = q.Where(a => a.Status == AdmissionStatus.Active);
        return q.OrderByDescending(a => a.AdmittedAt).Take(200).ToListAsync(ct);
    }

    public async Task<Admission> AdmitAsync(AdmitRequest req, Actor actor, CancellationToken ct = default)
    {
        var patient = await db.Patients.FindAsync([req.PatientId], ct)
                      ?? throw new BusinessException("Patient not found.", 404);
        var bed = await db.Beds.FindAsync([req.BedId], ct)
                  ?? throw new BusinessException("Bed not found.", 404);

        // Rule 2: one active admission per bed AND per patient.
        // (Also backed by partial unique indexes in the database — see AppDbContext.)
        if (bed.Status != BedStatus.Available ||
            await db.Admissions.AnyAsync(a => a.BedId == bed.Id && a.Status == AdmissionStatus.Active, ct))
            throw new BusinessException($"Bed {bed.Code} is not available.", 409);
        if (await db.Admissions.AnyAsync(a => a.PatientId == patient.Id && a.Status == AdmissionStatus.Active, ct))
            throw new BusinessException("Patient already has an active admission.", 409);

        var admission = new Admission
        {
            PatientId = patient.Id,
            BedId = bed.Id,
            AdmittingDoctorId = req.AdmittingDoctorId,
            Reason = req.Reason,
        };
        bed.Status = BedStatus.Occupied;
        db.Admissions.Add(admission);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Admission.Created", nameof(Admission), admission.Id, $"Bed {bed.Code}");
        await db.SaveChangesAsync(ct);
        admission.Patient = patient;
        admission.Bed = bed;
        return admission;
    }

    public async Task<Admission> TransferAsync(int admissionId, TransferRequest req, Actor actor, CancellationToken ct = default)
    {
        var admission = await GetActiveAsync(admissionId, ct);
        var fromBed = await db.Beds.FindAsync([admission.BedId], ct);
        var toBed = await db.Beds.FindAsync([req.ToBedId], ct)
                    ?? throw new BusinessException("Target bed not found.", 404);
        if (toBed.Status != BedStatus.Available ||
            await db.Admissions.AnyAsync(a => a.BedId == toBed.Id && a.Status == AdmissionStatus.Active, ct))
            throw new BusinessException($"Bed {toBed.Code} is not available.", 409);

        db.AdmissionTransfers.Add(new AdmissionTransfer
        {
            AdmissionId = admission.Id,
            FromBedId = admission.BedId,
            ToBedId = toBed.Id,
            Reason = req.Reason,
        });
        if (fromBed is not null) fromBed.Status = BedStatus.Available;
        toBed.Status = BedStatus.Occupied;
        admission.BedId = toBed.Id;
        audit.Log(actor, "Admission.Transferred", nameof(Admission), admission.Id,
            $"{fromBed?.Code} -> {toBed.Code}");
        await db.SaveChangesAsync(ct);
        return admission;
    }

    public async Task<Admission> DischargeAsync(int admissionId, Actor actor, CancellationToken ct = default)
    {
        var admission = await GetActiveAsync(admissionId, ct);
        // Rule 3: discharge frees the bed immediately and closes the stay for billing.
        admission.Status = AdmissionStatus.Discharged;
        admission.DischargedAt = DateTime.UtcNow;
        var bed = await db.Beds.FindAsync([admission.BedId], ct);
        if (bed is not null) bed.Status = BedStatus.Available;
        audit.Log(actor, "Admission.Discharged", nameof(Admission), admission.Id, $"Bed {bed?.Code} freed");
        await db.SaveChangesAsync(ct);
        return admission;
    }

    private async Task<Admission> GetActiveAsync(int id, CancellationToken ct)
    {
        var admission = await db.Admissions.Include(a => a.Patient).Include(a => a.Bed)
                            .FirstOrDefaultAsync(a => a.Id == id, ct)
                        ?? throw new BusinessException("Admission not found.", 404);
        if (admission.Status != AdmissionStatus.Active)
            throw new BusinessException("Admission is not active.", 409);
        return admission;
    }

    public static AdmissionResponse ToResponse(Admission a) => new(
        a.Id, a.PatientId, a.Patient?.FullName ?? "", a.BedId, a.Bed?.Code ?? "",
        a.Status.ToString(), a.AdmittedAt, a.DischargedAt,
        a.DischargedAt is null ? null
            : Math.Max(1, (int)Math.Ceiling((a.DischargedAt.Value - a.AdmittedAt).TotalDays)));
}

public sealed class PharmacyService(IAppDbContext db, AuditService audit)
{
    public async Task<List<MedicationStockItem>> StockAsync(CancellationToken ct = default)
    {
        var meds = await db.Medications.OrderBy(m => m.Name).ToListAsync(ct);
        var batches = await db.MedicationBatches.ToListAsync(ct);
        return meds.Select(m =>
        {
            var total = batches.Where(b => b.MedicationId == m.Id).Sum(b => b.QuantityOnHand);
            return new MedicationStockItem(m.Id, m.Name, m.Form, m.Strength, total, m.ReorderLevel,
                total <= m.ReorderLevel);
        }).ToList();
    }

    public async Task<Medication> CreateMedicationAsync(CreateMedicationRequest req, CancellationToken ct = default)
    {
        var med = new Medication
        {
            Name = req.Name,
            Form = req.Form,
            Strength = req.Strength,
            ReorderLevel = req.ReorderLevel,
            UnitPrice = req.UnitPrice,
        };
        db.Medications.Add(med);
        await db.SaveChangesAsync(ct);
        return med;
    }

    public async Task<MedicationBatch> CreateBatchAsync(CreateBatchRequest req, CancellationToken ct = default)
    {
        _ = await db.Medications.FindAsync([req.MedicationId], ct)
            ?? throw new BusinessException("Medication not found.", 404);
        var batch = new MedicationBatch
        {
            MedicationId = req.MedicationId,
            BatchNumber = req.BatchNumber,
            QuantityOnHand = req.QuantityOnHand,
            ExpiryDate = req.ExpiryDate,
        };
        db.MedicationBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return batch;
    }

    public async Task<PharmacyAlerts> AlertsAsync(CancellationToken ct = default)
    {
        var stock = await StockAsync(ct);
        var soon = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(60));
        var expiring = await db.MedicationBatches.Include(b => b.Medication)
            .Where(b => b.QuantityOnHand > 0 && b.ExpiryDate <= soon)
            .OrderBy(b => b.ExpiryDate).ToListAsync(ct);
        return new PharmacyAlerts(
            stock.Where(s => s.IsLowStock).ToList(),
            expiring.Select(b => new ExpiringBatchItem(b.MedicationId, b.Medication?.Name ?? "",
                b.BatchNumber, b.QuantityOnHand, b.ExpiryDate)).ToList());
    }

    public Task<List<Prescription>> PrescriptionsAsync(CancellationToken ct = default) =>
        db.Prescriptions.Include(p => p.Patient)
            .Include(p => p.Items).ThenInclude(i => i.Medication)
            .OrderByDescending(p => p.CreatedAt).Take(200).ToListAsync(ct);

    public async Task<Prescription> CreatePrescriptionAsync(CreatePrescriptionRequest req, Actor actor, CancellationToken ct = default)
    {
        if (req.Items.Count == 0)
            throw new BusinessException("Prescription must contain at least one item.", 422);
        _ = await db.Patients.FindAsync([req.PatientId], ct)
            ?? throw new BusinessException("Patient not found.", 404);
        var prescription = new Prescription
        {
            PatientId = req.PatientId,
            DoctorId = req.DoctorId,
            VisitId = req.VisitId,
            Items = req.Items.Select(i => new PrescriptionItem
            {
                MedicationId = i.MedicationId,
                Quantity = i.Quantity,
                DosageInstructions = i.DosageInstructions,
            }).ToList(),
        };
        db.Prescriptions.Add(prescription);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Prescription.Created", nameof(Prescription), prescription.Id);
        await db.SaveChangesAsync(ct);
        return prescription;
    }

    public async Task<Prescription> DispenseAsync(int prescriptionId, Actor actor, CancellationToken ct = default)
    {
        var prescription = await db.Prescriptions.Include(p => p.Items)
                               .FirstOrDefaultAsync(p => p.Id == prescriptionId, ct)
                           ?? throw new BusinessException("Prescription not found.", 404);
        if (prescription.Status != PrescriptionStatus.Pending)
            throw new BusinessException($"Prescription is not pending (current: {prescription.Status}).", 409);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // Rule 4a: validate the WHOLE prescription first — never half-dispense.
        foreach (var item in prescription.Items)
        {
            var available = await db.MedicationBatches
                .Where(b => b.MedicationId == item.MedicationId && b.ExpiryDate >= today)
                .SumAsync(b => b.QuantityOnHand, ct);
            if (available < item.Quantity)
                throw new BusinessException(
                    $"Insufficient stock for medication {item.MedicationId}: need {item.Quantity}, have {available}.", 409);
        }

        // Rule 4b: FEFO — deduct from the batch expiring first.
        foreach (var item in prescription.Items)
        {
            var remaining = item.Quantity;
            var batches = await db.MedicationBatches
                .Where(b => b.MedicationId == item.MedicationId && b.ExpiryDate >= today && b.QuantityOnHand > 0)
                .OrderBy(b => b.ExpiryDate).ToListAsync(ct);
            foreach (var batch in batches)
            {
                if (remaining == 0) break;
                var take = Math.Min(remaining, batch.QuantityOnHand);
                batch.QuantityOnHand -= take;
                remaining -= take;
            }
        }

        prescription.Status = PrescriptionStatus.Dispensed;
        prescription.DispensedAt = DateTime.UtcNow;
        audit.Log(actor, "Prescription.Dispensed", nameof(Prescription), prescription.Id);
        await db.SaveChangesAsync(ct);
        return prescription;
    }
}

public sealed class LabService(IAppDbContext db, AuditService audit)
{
    public Task<List<LabTest>> TestsAsync(CancellationToken ct = default) =>
        db.LabTests.OrderBy(t => t.Code).ToListAsync(ct);

    public async Task<LabTest> CreateTestAsync(CreateLabTestRequest req, CancellationToken ct = default)
    {
        var test = new LabTest
        {
            Code = req.Code,
            Name = req.Name,
            Unit = req.Unit,
            ReferenceLow = req.ReferenceLow,
            ReferenceHigh = req.ReferenceHigh,
            CriticalLow = req.CriticalLow,
            CriticalHigh = req.CriticalHigh,
            Price = req.Price,
        };
        db.LabTests.Add(test);
        await db.SaveChangesAsync(ct);
        return test;
    }

    public Task<List<LabOrder>> OrdersAsync(CancellationToken ct = default) =>
        db.LabOrders.Include(o => o.Patient).Include(o => o.LabTest)
            .OrderByDescending(o => o.OrderedAt).Take(200).ToListAsync(ct);

    public async Task<LabOrder> CreateOrderAsync(CreateLabOrderRequest req, Actor actor, CancellationToken ct = default)
    {
        _ = await db.Patients.FindAsync([req.PatientId], ct)
            ?? throw new BusinessException("Patient not found.", 404);
        _ = await db.LabTests.FindAsync([req.LabTestId], ct)
            ?? throw new BusinessException("Lab test not found.", 404);
        var order = new LabOrder { PatientId = req.PatientId, DoctorId = req.DoctorId, LabTestId = req.LabTestId };
        db.LabOrders.Add(order);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "LabOrder.Created", nameof(LabOrder), order.Id);
        await db.SaveChangesAsync(ct);
        return order;
    }

    public async Task<LabResult> EnterResultAsync(int orderId, EnterLabResultRequest req, Actor actor, CancellationToken ct = default)
    {
        var order = await db.LabOrders.Include(o => o.LabTest).Include(o => o.Patient)
                        .FirstOrDefaultAsync(o => o.Id == orderId, ct)
                    ?? throw new BusinessException("Lab order not found.", 404);
        if (order.Status != LabOrderStatus.Pending)
            throw new BusinessException($"Lab order is not pending (current: {order.Status}).", 409);

        var test = order.LabTest!;
        // Demo alerting thresholds only — this is not clinical decision logic.
        var isCritical = (test.CriticalLow is not null && req.Value < test.CriticalLow) ||
                         (test.CriticalHigh is not null && req.Value > test.CriticalHigh);
        var result = new LabResult
        {
            LabOrderId = order.Id,
            Value = req.Value,
            IsCritical = isCritical,
            IsOutsideReferenceRange = req.Value < test.ReferenceLow || req.Value > test.ReferenceHigh,
        };
        order.Status = LabOrderStatus.Completed;
        db.LabResults.Add(result);

        // Rule 6: a critical result immediately notifies the ordering doctor.
        if (isCritical)
        {
            var doctorUser = await db.Users.FirstOrDefaultAsync(u => u.DoctorId == order.DoctorId, ct);
            db.Notifications.Add(new Notification
            {
                RecipientRole = Roles.Doctor,
                RecipientUserId = doctorUser?.Id,
                Title = "Critical lab result",
                Message = $"{test.Name} = {req.Value} {test.Unit} for patient " +
                          $"{order.Patient?.FullName} ({order.Patient?.MedicalRecordNumber}).",
            });
        }

        audit.Log(actor, "LabResult.Entered", nameof(LabResult), null,
            $"Order {order.Id}, critical={isCritical}");
        await db.SaveChangesAsync(ct);
        return result;
    }
}

public sealed class BillingService(IAppDbContext db, AuditService audit)
{
    public Task<List<Invoice>> InvoicesAsync(CancellationToken ct = default) =>
        db.Invoices.Include(i => i.Patient).Include(i => i.Items)
            .OrderByDescending(i => i.CreatedAt).Take(200).ToListAsync(ct);

    public async Task<Invoice> GetInvoiceAsync(int id, CancellationToken ct = default) =>
        await db.Invoices.Include(i => i.Patient).Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.Id == id, ct)
        ?? throw new BusinessException("Invoice not found.", 404);

    public async Task<Invoice> CreateInvoiceAsync(CreateInvoiceRequest req, Actor actor, CancellationToken ct = default)
    {
        if (req.Items.Count == 0)
            throw new BusinessException("Invoice must contain at least one item.", 422);
        var patient = await db.Patients.FindAsync([req.PatientId], ct)
                      ?? throw new BusinessException("Patient not found.", 404);

        var items = req.Items.Select(i => new InvoiceItem
        {
            Description = i.Description,
            DepartmentId = i.DepartmentId,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
        }).ToList();
        var total = items.Sum(i => i.LineTotal);

        decimal insuranceAmount = 0, patientAmount = total;
        var planId = req.InsurancePlanId ?? patient.InsurancePlanId;
        if (planId is not null)
        {
            var plan = await db.InsurancePlans.FindAsync([planId.Value], ct)
                       ?? throw new BusinessException("Insurance plan not found.", 404);
            // Remaining cap = annual cap minus what the insurer already covered
            // for this patient under this plan.
            var alreadyCovered = await db.Invoices
                .Where(i => i.PatientId == patient.Id && i.InsurancePlanId == plan.Id &&
                            i.Status != InvoiceStatus.Cancelled)
                .SumAsync(i => i.InsuranceAmount, ct);
            var split = InsuranceCalculator.Calculate(
                total, plan.CoveragePercent, plan.DeductiblePerInvoice,
                plan.AnnualCap - alreadyCovered);
            insuranceAmount = split.InsuranceAmount;
            patientAmount = split.PatientAmount;
        }

        var seq = (await db.Invoices.CountAsync(ct)) + 1;
        var invoice = new Invoice
        {
            Number = $"INV-{DateTime.UtcNow.Year}-{seq:0000}",
            PatientId = patient.Id,
            InsurancePlanId = planId,
            TotalAmount = total,
            InsuranceAmount = insuranceAmount,
            PatientAmount = patientAmount,
            Items = items,
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Invoice.Created", nameof(Invoice), invoice.Id,
            $"{invoice.Number} total={total} insurance={insuranceAmount} patient={patientAmount}");
        await db.SaveChangesAsync(ct);
        return invoice;
    }

    public Task<List<Claim>> ClaimsAsync(CancellationToken ct = default) =>
        db.Claims.Include(c => c.Invoice).OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct);

    public async Task<Claim> CreateClaimAsync(CreateClaimRequest req, Actor actor, CancellationToken ct = default)
    {
        var invoice = await GetInvoiceAsync(req.InvoiceId, ct);
        if (invoice.InsuranceAmount <= 0)
            throw new BusinessException("Invoice has no insurance amount to claim.", 422);
        if (await db.Claims.AnyAsync(c => c.InvoiceId == invoice.Id &&
                                          c.Status != ClaimStatus.Rejected, ct))
            throw new BusinessException("An open claim already exists for this invoice.", 409);

        var claim = new Claim { InvoiceId = invoice.Id, ClaimedAmount = invoice.InsuranceAmount };
        db.Claims.Add(claim);
        await db.SaveChangesAsync(ct);
        audit.Log(actor, "Claim.Created", nameof(Claim), claim.Id);
        await db.SaveChangesAsync(ct);
        return claim;
    }

    public async Task<Claim> TransitionClaimAsync(int claimId, ClaimTransitionRequest req, Actor actor, CancellationToken ct = default)
    {
        var claim = await db.Claims.FindAsync([claimId], ct)
                    ?? throw new BusinessException("Claim not found.", 404);
        // Rule: only the transitions in ClaimTransitions are legal.
        if (!ClaimTransitions.CanTransition(claim.Status, req.ToStatus))
            throw new BusinessException(
                $"Invalid claim transition: {claim.Status} -> {req.ToStatus}.", 409);
        claim.Status = req.ToStatus;
        if (req.ApprovedAmount is not null) claim.ApprovedAmount = req.ApprovedAmount;
        if (req.ToStatus == ClaimStatus.Approved) claim.ApprovedAmount ??= claim.ClaimedAmount;
        if (req.Notes is not null) claim.Notes = req.Notes;
        audit.Log(actor, "Claim.Transitioned", nameof(Claim), claim.Id, req.ToStatus.ToString());
        await db.SaveChangesAsync(ct);
        return claim;
    }
}

public sealed class ReportService(IAppDbContext db)
{
    public async Task<List<OccupancyItem>> OccupancyAsync(CancellationToken ct = default)
    {
        var departments = await db.Departments.OrderBy(d => d.Id).ToListAsync(ct);
        var beds = await db.Beds.ToListAsync(ct);
        return departments.Select(d =>
        {
            var deptBeds = beds.Where(b => b.DepartmentId == d.Id).ToList();
            var occupied = deptBeds.Count(b => b.Status == BedStatus.Occupied);
            return new OccupancyItem(d.NameEn, deptBeds.Count, occupied,
                deptBeds.Count(b => b.Status == BedStatus.Available),
                deptBeds.Count(b => b.Status == BedStatus.Maintenance),
                deptBeds.Count == 0 ? 0 : Math.Round(100.0 * occupied / deptBeds.Count, 1));
        }).ToList();
    }

    public async Task<ReportsSummary> SummaryAsync(CancellationToken ct = default)
    {
        var beds = await db.Beds.ToListAsync(ct);
        var occupied = beds.Count(b => b.Status == BedStatus.Occupied);
        var invoices = await db.Invoices.Include(i => i.Items)
            .Where(i => i.Status != InvoiceStatus.Cancelled).ToListAsync(ct);
        var departments = await db.Departments.ToListAsync(ct);
        var today = DateTime.UtcNow.Date;

        var revenueByDept = invoices.SelectMany(i => i.Items)
            .GroupBy(item => item.DepartmentId)
            .Select(g => new RevenueByDepartment(
                departments.FirstOrDefault(d => d.Id == g.Key)?.NameEn ?? "General",
                g.Sum(item => item.LineTotal), g.Count()))
            .OrderByDescending(r => r.Revenue).ToList();

        return new ReportsSummary(
            Patients: await db.Patients.CountAsync(ct),
            Doctors: await db.Doctors.CountAsync(ct),
            Departments: departments.Count,
            ActiveAdmissions: await db.Admissions.CountAsync(a => a.Status == AdmissionStatus.Active, ct),
            TotalBeds: beds.Count,
            OccupiedBeds: occupied,
            OccupancyPercent: beds.Count == 0 ? 0 : Math.Round(100.0 * occupied / beds.Count, 1),
            AppointmentsToday: await db.Appointments.CountAsync(
                a => a.StartsAt >= today && a.StartsAt < today.AddDays(1), ct),
            CancelledAppointments: await db.Appointments.CountAsync(
                a => a.Status == AppointmentStatus.Cancelled, ct),
            PendingPrescriptions: await db.Prescriptions.CountAsync(
                p => p.Status == PrescriptionStatus.Pending, ct),
            PendingLabOrders: await db.LabOrders.CountAsync(o => o.Status == LabOrderStatus.Pending, ct),
            CriticalResults: await db.LabResults.CountAsync(r => r.IsCritical, ct),
            TotalRevenue: invoices.Sum(i => i.TotalAmount),
            InsuranceRevenue: invoices.Sum(i => i.InsuranceAmount),
            PatientRevenue: invoices.Sum(i => i.PatientAmount),
            RevenueByDepartment: revenueByDept,
            OccupancyByDepartment: await OccupancyAsync(ct));
    }

    /// <summary>Anonymous aggregate figures for the landing page — no patient-identifying data.</summary>
    public async Task<PublicSummary> PublicSummaryAsync(AdmissionService admissions, CancellationToken ct = default)
    {
        var beds = await db.Beds.ToListAsync(ct);
        var occupied = beds.Count(b => b.Status == BedStatus.Occupied);
        return new PublicSummary(
            Hospital: "Nabdh Hospital — Jeddah (fictional demo)",
            Departments: await db.Departments.CountAsync(ct),
            Doctors: await db.Doctors.CountAsync(ct),
            Patients: await db.Patients.CountAsync(ct),
            TotalBeds: beds.Count,
            OccupiedBeds: occupied,
            AvailableBeds: beds.Count(b => b.Status == BedStatus.Available),
            OccupancyPercent: beds.Count == 0 ? 0 : Math.Round(100.0 * occupied / beds.Count, 1),
            BedBoard: await admissions.BedBoardAsync(includePatientNames: false, ct));
    }
}
