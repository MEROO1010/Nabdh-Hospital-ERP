using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Nabdh.Application;
using Nabdh.Domain;
using Nabdh.Infrastructure;
using Xunit;

namespace Nabdh.Tests;

// Tests for the blueprint's business rules, run against a real (in-memory
// SQLite) database so EF Core behaviour and unique indexes are exercised too.
public sealed class BusinessRuleTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly Actor _actor = new(1, "admin@nabdh.demo", Roles.Admin);

    private readonly Department _dept;
    private readonly Doctor _doctor;
    private readonly Patient _patientA;
    private readonly Patient _patientB;
    private readonly Bed _bed1;
    private readonly Bed _bed2;

    public BusinessRuleTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection).Options;
        _db = new AppDbContext(options);
        _db.Database.EnsureCreated();
        _audit = new AuditService(_db);

        _dept = new Department { NameAr = "الباطنية", NameEn = "Internal Medicine", Code = "IM" };
        _db.Departments.Add(_dept);
        _db.SaveChanges();
        _doctor = new Doctor { FullName = "Dr. Test", Specialty = "Internal", DepartmentId = _dept.Id };
        _patientA = new Patient { FullName = "Patient A", MedicalRecordNumber = "NBD-1", DateOfBirth = new DateOnly(1990, 1, 1), Gender = "Female", Phone = "0500000000" };
        _patientB = new Patient { FullName = "Patient B", MedicalRecordNumber = "NBD-2", DateOfBirth = new DateOnly(1985, 1, 1), Gender = "Male", Phone = "0500000001" };
        _bed1 = new Bed { Code = "IM-101", DepartmentId = _dept.Id, Ward = "Ward A" };
        _bed2 = new Bed { Code = "IM-102", DepartmentId = _dept.Id, Ward = "Ward A" };
        _db.AddRange(_doctor, _patientA, _patientB, _bed1, _bed2);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // --- Rule 1: appointments -------------------------------------------------

    [Fact]
    public async Task Appointment_OverlappingDoctorTime_IsRejected409()
    {
        var svc = new AppointmentService(_db, _audit);
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(10);
        await svc.CreateAsync(new CreateAppointmentRequest(
            _patientA.Id, _doctor.Id, start, start.AddMinutes(30), null), _actor);

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            svc.CreateAsync(new CreateAppointmentRequest(
                _patientB.Id, _doctor.Id, start.AddMinutes(15), start.AddMinutes(45), null), _actor));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task Appointment_BackToBack_IsAllowed()
    {
        var svc = new AppointmentService(_db, _audit);
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(10);
        await svc.CreateAsync(new CreateAppointmentRequest(
            _patientA.Id, _doctor.Id, start, start.AddMinutes(30), null), _actor);
        var second = await svc.CreateAsync(new CreateAppointmentRequest(
            _patientB.Id, _doctor.Id, start.AddMinutes(30), start.AddMinutes(60), null), _actor);
        Assert.Equal(AppointmentStatus.Scheduled, second.Status);
    }

    [Fact]
    public async Task Appointment_CancelledSlot_CanBeRebooked()
    {
        var svc = new AppointmentService(_db, _audit);
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(10);
        var first = await svc.CreateAsync(new CreateAppointmentRequest(
            _patientA.Id, _doctor.Id, start, start.AddMinutes(30), null), _actor);
        await svc.CancelAsync(first.Id, "patient request", _actor);
        var rebooked = await svc.CreateAsync(new CreateAppointmentRequest(
            _patientB.Id, _doctor.Id, start, start.AddMinutes(30), null), _actor);
        Assert.Equal(AppointmentStatus.Scheduled, rebooked.Status);
    }

    // --- Rule 2 & 3: admissions ----------------------------------------------

    [Fact]
    public async Task Admission_SecondPatientOnSameBed_IsRejected409()
    {
        var svc = new AdmissionService(_db, _audit);
        await svc.AdmitAsync(new AdmitRequest(_patientA.Id, _bed1.Id, _doctor.Id, "obs"), _actor);
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            svc.AdmitAsync(new AdmitRequest(_patientB.Id, _bed1.Id, _doctor.Id, "obs"), _actor));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task Admission_SamePatientTwice_IsRejected409()
    {
        var svc = new AdmissionService(_db, _audit);
        await svc.AdmitAsync(new AdmitRequest(_patientA.Id, _bed1.Id, _doctor.Id, "obs"), _actor);
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            svc.AdmitAsync(new AdmitRequest(_patientA.Id, _bed2.Id, _doctor.Id, "obs"), _actor));
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task Discharge_FreesBedForNextPatient()
    {
        var svc = new AdmissionService(_db, _audit);
        var admission = await svc.AdmitAsync(
            new AdmitRequest(_patientA.Id, _bed1.Id, _doctor.Id, "obs"), _actor);
        var discharged = await svc.DischargeAsync(admission.Id, _actor);
        Assert.Equal(AdmissionStatus.Discharged, discharged.Status);
        Assert.NotNull(discharged.DischargedAt);

        var bed = await _db.Beds.FindAsync(_bed1.Id);
        Assert.Equal(BedStatus.Available, bed!.Status);

        var next = await svc.AdmitAsync(
            new AdmitRequest(_patientB.Id, _bed1.Id, _doctor.Id, "obs"), _actor);
        Assert.Equal(AdmissionStatus.Active, next.Status);
    }

    [Fact]
    public async Task Transfer_MovesPatientAndFreesOldBed()
    {
        var svc = new AdmissionService(_db, _audit);
        var admission = await svc.AdmitAsync(
            new AdmitRequest(_patientA.Id, _bed1.Id, _doctor.Id, "obs"), _actor);
        await svc.TransferAsync(admission.Id, new TransferRequest(_bed2.Id, "closer to nursing"), _actor);

        Assert.Equal(BedStatus.Available, (await _db.Beds.FindAsync(_bed1.Id))!.Status);
        Assert.Equal(BedStatus.Occupied, (await _db.Beds.FindAsync(_bed2.Id))!.Status);
        Assert.Equal(1, await _db.AdmissionTransfers.CountAsync());
    }

    // --- Rule 4: pharmacy FEFO -------------------------------------------------

    private async Task<(Medication Med, MedicationBatch Soon, MedicationBatch Later)> SeedMedicationAsync()
    {
        var med = new Medication { Name = "Paracetamol", Form = "Tablet", Strength = "500mg", ReorderLevel = 10, UnitPrice = 1 };
        _db.Medications.Add(med);
        await _db.SaveChangesAsync();
        var soon = new MedicationBatch
        {
            MedicationId = med.Id,
            BatchNumber = "SOON",
            QuantityOnHand = 30,
            ExpiryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
        };
        var later = new MedicationBatch
        {
            MedicationId = med.Id,
            BatchNumber = "LATER",
            QuantityOnHand = 100,
            ExpiryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(300)),
        };
        _db.MedicationBatches.AddRange(later, soon);   // inserted out of order on purpose
        await _db.SaveChangesAsync();
        return (med, soon, later);
    }

    [Fact]
    public async Task Dispense_UsesEarliestExpiryBatchFirst_FEFO()
    {
        var (med, soon, later) = await SeedMedicationAsync();
        var svc = new PharmacyService(_db, _audit);
        var rx = await svc.CreatePrescriptionAsync(new CreatePrescriptionRequest(
            _patientA.Id, _doctor.Id, null,
            [new PrescriptionItemRequest(med.Id, 40, "demo")]), _actor);

        var dispensed = await svc.DispenseAsync(rx.Id, _actor);

        Assert.Equal(PrescriptionStatus.Dispensed, dispensed.Status);
        Assert.Equal(0, (await _db.MedicationBatches.FindAsync(soon.Id))!.QuantityOnHand);   // 30 taken
        Assert.Equal(90, (await _db.MedicationBatches.FindAsync(later.Id))!.QuantityOnHand); // then 10
    }

    [Fact]
    public async Task Dispense_InsufficientStock_IsRejectedAndNothingDeducted()
    {
        var (med, soon, later) = await SeedMedicationAsync();
        var svc = new PharmacyService(_db, _audit);
        var rx = await svc.CreatePrescriptionAsync(new CreatePrescriptionRequest(
            _patientA.Id, _doctor.Id, null,
            [new PrescriptionItemRequest(med.Id, 500, "demo")]), _actor);

        var ex = await Assert.ThrowsAsync<BusinessException>(() => svc.DispenseAsync(rx.Id, _actor));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(30, (await _db.MedicationBatches.FindAsync(soon.Id))!.QuantityOnHand);
        Assert.Equal(100, (await _db.MedicationBatches.FindAsync(later.Id))!.QuantityOnHand);
    }

    // --- Rule 5: insurance split ------------------------------------------------

    [Theory]
    // total, coverage%, deductible, remainingCap -> insurance, patient
    [InlineData(1000, 80, 100, 100000, 720, 280)]     // deductible first, then 80%
    [InlineData(1000, 80, 100, 300, 300, 700)]        // annual cap limits insurer
    [InlineData(80, 80, 100, 100000, 0, 80)]          // total below deductible
    [InlineData(1000, 100, 0, 100000, 1000, 0)]       // full coverage, no deductible
    [InlineData(1000, 80, 100, 0, 0, 1000)]           // cap exhausted
    public void InsuranceSplit_Cases(decimal total, decimal coverage, decimal deductible,
        decimal cap, decimal expectedInsurance, decimal expectedPatient)
    {
        var split = InsuranceCalculator.Calculate(total, coverage, deductible, cap);
        Assert.Equal(expectedInsurance, split.InsuranceAmount);
        Assert.Equal(expectedPatient, split.PatientAmount);
        Assert.Equal(total, split.InsuranceAmount + split.PatientAmount);
    }

    [Fact]
    public async Task Invoice_AppliesPatientInsurancePlanSplit()
    {
        var plan = new InsurancePlan
        {
            Name = "Silver",
            Provider = "Fictional",
            CoveragePercent = 80,
            AnnualCap = 100_000,
            DeductiblePerInvoice = 100,
        };
        _db.InsurancePlans.Add(plan);
        await _db.SaveChangesAsync();
        _patientA.InsurancePlanId = plan.Id;
        await _db.SaveChangesAsync();

        var svc = new BillingService(_db, _audit);
        var invoice = await svc.CreateInvoiceAsync(new CreateInvoiceRequest(
            _patientA.Id, null,
            [new InvoiceItemRequest("Consultation", _dept.Id, 1, 1000)]), _actor);

        Assert.Equal(1000, invoice.TotalAmount);
        Assert.Equal(720, invoice.InsuranceAmount);
        Assert.Equal(280, invoice.PatientAmount);
    }

    // --- Claim lifecycle ---------------------------------------------------------

    [Fact]
    public async Task Claim_InvalidTransition_IsRejected409()
    {
        var invoice = new Invoice
        {
            Number = "INV-TEST-1",
            PatientId = _patientA.Id,
            TotalAmount = 1000,
            InsuranceAmount = 720,
            PatientAmount = 280,
        };
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();

        var svc = new BillingService(_db, _audit);
        var claim = await svc.CreateClaimAsync(new CreateClaimRequest(invoice.Id), _actor);

        // Draft -> Approved directly is illegal; must go through Submitted.
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            svc.TransitionClaimAsync(claim.Id,
                new ClaimTransitionRequest(ClaimStatus.Approved, null, null), _actor));
        Assert.Equal(409, ex.StatusCode);

        await svc.TransitionClaimAsync(claim.Id,
            new ClaimTransitionRequest(ClaimStatus.Submitted, null, null), _actor);
        var approved = await svc.TransitionClaimAsync(claim.Id,
            new ClaimTransitionRequest(ClaimStatus.Approved, null, null), _actor);
        Assert.Equal(ClaimStatus.Approved, approved.Status);
        Assert.Equal(720, approved.ApprovedAmount);
    }

    // --- Rule 6: critical lab result ----------------------------------------------

    [Fact]
    public async Task CriticalLabResult_NotifiesOrderingDoctor()
    {
        var doctorUser = new User
        {
            FullName = "Dr. Test",
            Email = "doctor@nabdh.demo",
            Role = Roles.Doctor,
            DoctorId = _doctor.Id,
            PasswordHash = "x",
        };
        var test = new LabTest
        {
            Code = "K",
            Name = "Potassium",
            Unit = "mmol/L",
            ReferenceLow = 3.5m,
            ReferenceHigh = 5.1m,
            CriticalLow = 2.8m,
            CriticalHigh = 6.0m,
            Price = 55,
        };
        _db.AddRange(doctorUser, test);
        await _db.SaveChangesAsync();

        var svc = new LabService(_db, _audit);
        var order = await svc.CreateOrderAsync(
            new CreateLabOrderRequest(_patientA.Id, _doctor.Id, test.Id), _actor);
        var result = await svc.EnterResultAsync(order.Id, new EnterLabResultRequest(6.8m), _actor);

        Assert.True(result.IsCritical);
        var notification = await _db.Notifications.SingleAsync();
        Assert.Equal(Roles.Doctor, notification.RecipientRole);
        Assert.Equal(doctorUser.Id, notification.RecipientUserId);
    }

    [Fact]
    public async Task NormalLabResult_DoesNotNotify()
    {
        var test = new LabTest
        {
            Code = "K",
            Name = "Potassium",
            Unit = "mmol/L",
            ReferenceLow = 3.5m,
            ReferenceHigh = 5.1m,
            CriticalLow = 2.8m,
            CriticalHigh = 6.0m,
            Price = 55,
        };
        _db.LabTests.Add(test);
        await _db.SaveChangesAsync();

        var svc = new LabService(_db, _audit);
        var order = await svc.CreateOrderAsync(
            new CreateLabOrderRequest(_patientA.Id, _doctor.Id, test.Id), _actor);
        var result = await svc.EnterResultAsync(order.Id, new EnterLabResultRequest(4.2m), _actor);

        Assert.False(result.IsCritical);
        Assert.False(result.IsOutsideReferenceRange);
        Assert.Equal(0, await _db.Notifications.CountAsync());
    }

    // --- Rule 7: permission matrix ---------------------------------------------------

    [Theory]
    [InlineData(Roles.Pharmacist, Permissions.ClinicalWrite, false)]  // pharmacist cannot diagnose/prescribe
    [InlineData(Roles.Reception, Permissions.ViewClinical, false)]    // reception cannot see lab detail
    [InlineData(Roles.Doctor, Permissions.Pharmacy, false)]           // doctor cannot dispense
    [InlineData(Roles.Doctor, Permissions.ClinicalWrite, true)]
    [InlineData(Roles.Pharmacist, Permissions.Pharmacy, true)]
    [InlineData(Roles.Lab, Permissions.Laboratory, true)]
    [InlineData(Roles.Nurse, Permissions.Audit, false)]               // audit is admin-only
    [InlineData(Roles.Admin, Permissions.Audit, true)]
    public void PermissionMatrix_RoleBoundaries(string role, string action, bool expected) =>
        Assert.Equal(expected, Permissions.Can(role, action));

    // --- Security primitives ------------------------------------------------------------

    [Fact]
    public void PasswordHasher_RoundTripsAndRejectsWrongPassword()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var hash = hasher.Hash("Admin@123");
        Assert.True(hasher.Verify("Admin@123", hash));
        Assert.False(hasher.Verify("wrong", hash));
        Assert.DoesNotContain("Admin@123", hash);
    }

    [Fact]
    public async Task PatientView_WritesAuditLog()
    {
        var svc = new PatientService(_db, _audit);
        await svc.GetAsync(_patientA.Id, _actor);
        var entry = await _db.AuditLogs.SingleAsync(a => a.Action == "Patient.Viewed");
        Assert.Equal(_patientA.Id, entry.EntityId);
        Assert.Equal(Roles.Admin, entry.Role);
    }
}
