using Microsoft.EntityFrameworkCore;
using Nabdh.Application;
using Nabdh.Domain;

namespace Nabdh.Infrastructure;

// Fictional demo data for a fictional Jeddah hospital. Every person, provider
// and record below is invented for portfolio demonstration only.
public static class Seed
{
    public static async Task EnsureSeededAsync(AppDbContext db, IPasswordHasher hasher)
    {
        await db.Database.EnsureCreatedAsync();
        if (await db.Users.AnyAsync()) return;

        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        var departments = new[]
        {
            new Department { NameAr = "الباطنية", NameEn = "Internal Medicine", Code = "IM" },
            new Department { NameAr = "الجراحة", NameEn = "Surgery", Code = "SU" },
            new Department { NameAr = "الأطفال", NameEn = "Pediatrics", Code = "PE" },
            new Department { NameAr = "الطوارئ", NameEn = "Emergency", Code = "ER" },
        };
        db.Departments.AddRange(departments);
        await db.SaveChangesAsync();

        var doctors = new[]
        {
            new Doctor { FullName = "Dr. Sara Alharbi", Specialty = "Internal Medicine", DepartmentId = departments[0].Id },
            new Doctor { FullName = "Dr. Khalid Mansour", Specialty = "Cardiology", DepartmentId = departments[0].Id },
            new Doctor { FullName = "Dr. Omar Farouk", Specialty = "General Surgery", DepartmentId = departments[1].Id },
            new Doctor { FullName = "Dr. Lina Haddad", Specialty = "Orthopedics", DepartmentId = departments[1].Id },
            new Doctor { FullName = "Dr. Rana Qassim", Specialty = "Pediatrics", DepartmentId = departments[2].Id },
            new Doctor { FullName = "Dr. Tarek Nasser", Specialty = "Neonatology", DepartmentId = departments[2].Id },
            new Doctor { FullName = "Dr. Huda Salem", Specialty = "Emergency Medicine", DepartmentId = departments[3].Id },
            new Doctor { FullName = "Dr. Fadi Azam", Specialty = "Emergency Medicine", DepartmentId = departments[3].Id },
        };
        db.Doctors.AddRange(doctors);
        await db.SaveChangesAsync();

        // Demo users — one per role. Passwords are documented in the README.
        db.Users.AddRange(
            new User { FullName = "Nabdh Admin", Email = "admin@nabdh.demo", Role = Roles.Admin, PasswordHash = hasher.Hash("Admin@123") },
            new User { FullName = "Reception Desk", Email = "reception@nabdh.demo", Role = Roles.Reception, PasswordHash = hasher.Hash("Reception@123") },
            new User { FullName = "Dr. Sara Alharbi", Email = "doctor@nabdh.demo", Role = Roles.Doctor, DoctorId = doctors[0].Id, PasswordHash = hasher.Hash("Doctor@123") },
            new User { FullName = "Nurse Amina", Email = "nurse@nabdh.demo", Role = Roles.Nurse, PasswordHash = hasher.Hash("Nurse@123") },
            new User { FullName = "Pharmacist Yasir", Email = "pharmacist@nabdh.demo", Role = Roles.Pharmacist, PasswordHash = hasher.Hash("Pharma@123") },
            new User { FullName = "Lab Tech Mona", Email = "lab@nabdh.demo", Role = Roles.Lab, PasswordHash = hasher.Hash("Lab@123") });

        var plans = new[]
        {
            new InsurancePlan { Name = "Gold Plus", Provider = "Safa Insurance (fictional)", CoveragePercent = 90, AnnualCap = 200_000, DeductiblePerInvoice = 50 },
            new InsurancePlan { Name = "Silver Care", Provider = "Safa Insurance (fictional)", CoveragePercent = 80, AnnualCap = 100_000, DeductiblePerInvoice = 100 },
            new InsurancePlan { Name = "Basic Cover", Provider = "Noor Health (fictional)", CoveragePercent = 70, AnnualCap = 50_000, DeductiblePerInvoice = 150 },
        };
        db.InsurancePlans.AddRange(plans);
        await db.SaveChangesAsync();

        // 50 fictional patients generated from name parts.
        string[] first = ["Ahmed", "Fatima", "Mohammed", "Noura", "Yusuf", "Mariam", "Hassan", "Aisha", "Bilal", "Dana"];
        string[] last = ["Alotaibi", "Alshammari", "Alqahtani", "Aldossari", "Almutairi"];
        string[] blood = ["O+", "A+", "B+", "AB+", "O-", "A-"];
        var patients = new List<Patient>();
        for (var i = 0; i < 50; i++)
        {
            patients.Add(new Patient
            {
                FullName = $"{first[i % first.Length]} {last[i / first.Length % last.Length]}",
                MedicalRecordNumber = $"NBD-{1001 + i}",
                DateOfBirth = new DateOnly(1965 + (i * 7) % 55, 1 + i % 12, 1 + i % 28),
                Gender = i % 2 == 0 ? "Male" : "Female",
                Phone = $"+9665{i:00000000}",
                BloodType = blood[i % blood.Length],
                InsurancePlanId = i % 5 == 4 ? null : plans[i % plans.Length].Id,
            });
        }
        db.Patients.AddRange(patients);
        await db.SaveChangesAsync();

        // 30 beds across the four departments; two in maintenance.
        var beds = new List<Bed>();
        (Department Dept, int Count, string Ward)[] layout =
        [
            (departments[0], 10, "Ward A"), (departments[1], 8, "Ward B"),
            (departments[2], 7, "Ward C"), (departments[3], 5, "ER Bay"),
        ];
        foreach (var (dept, count, ward) in layout)
            for (var i = 1; i <= count; i++)
                beds.Add(new Bed { Code = $"{dept.Code}-{100 + i}", DepartmentId = dept.Id, Ward = ward });
        beds[3].Status = BedStatus.Maintenance;
        beds[17].Status = BedStatus.Maintenance;
        db.Beds.AddRange(beds);
        await db.SaveChangesAsync();

        // Admit 11 patients so the bed board and occupancy look alive.
        var availableBeds = beds.Where(b => b.Status == BedStatus.Available).Take(11).ToList();
        for (var i = 0; i < availableBeds.Count; i++)
        {
            availableBeds[i].Status = BedStatus.Occupied;
            db.Admissions.Add(new Admission
            {
                PatientId = patients[i].Id,
                BedId = availableBeds[i].Id,
                AdmittingDoctorId = doctors[i % doctors.Length].Id,
                Reason = "Observation (fictional demo admission)",
                AdmittedAt = now.AddDays(-(i % 5) - 1),
            });
        }

        // Today's appointments.
        for (var i = 0; i < 8; i++)
        {
            var start = now.Date.AddHours(9 + i);
            db.Appointments.Add(new Appointment
            {
                PatientId = patients[20 + i].Id,
                DoctorId = doctors[i % doctors.Length].Id,
                StartsAt = start,
                EndsAt = start.AddMinutes(30),
                Reason = "Follow-up visit",
            });
        }

        var medications = new[]
        {
            new Medication { Name = "Paracetamol", Form = "Tablet", Strength = "500mg", ReorderLevel = 200, UnitPrice = 0.50m },
            new Medication { Name = "Amoxicillin", Form = "Capsule", Strength = "500mg", ReorderLevel = 100, UnitPrice = 1.20m },
            new Medication { Name = "Omeprazole", Form = "Capsule", Strength = "20mg", ReorderLevel = 100, UnitPrice = 0.90m },
            new Medication { Name = "Metformin", Form = "Tablet", Strength = "850mg", ReorderLevel = 150, UnitPrice = 0.60m },
            new Medication { Name = "Salbutamol", Form = "Inhaler", Strength = "100mcg", ReorderLevel = 40, UnitPrice = 18.00m },
            new Medication { Name = "Ibuprofen", Form = "Tablet", Strength = "400mg", ReorderLevel = 150, UnitPrice = 0.45m },
            new Medication { Name = "Cetirizine", Form = "Tablet", Strength = "10mg", ReorderLevel = 80, UnitPrice = 0.35m },
            new Medication { Name = "Vitamin D3", Form = "Capsule", Strength = "1000IU", ReorderLevel = 80, UnitPrice = 0.80m },
        };
        db.Medications.AddRange(medications);
        await db.SaveChangesAsync();

        // Batches: varied quantities/expiries — one low-stock, one expiring soon,
        // Paracetamol in two batches so FEFO ordering is visible.
        db.MedicationBatches.AddRange(
            new MedicationBatch { MedicationId = medications[0].Id, BatchNumber = "PCM-2401", QuantityOnHand = 120, ExpiryDate = today.AddDays(45) },
            new MedicationBatch { MedicationId = medications[0].Id, BatchNumber = "PCM-2402", QuantityOnHand = 900, ExpiryDate = today.AddDays(400) },
            new MedicationBatch { MedicationId = medications[1].Id, BatchNumber = "AMX-118", QuantityOnHand = 420, ExpiryDate = today.AddDays(300) },
            new MedicationBatch { MedicationId = medications[2].Id, BatchNumber = "OMP-077", QuantityOnHand = 260, ExpiryDate = today.AddDays(25) },
            new MedicationBatch { MedicationId = medications[3].Id, BatchNumber = "MET-310", QuantityOnHand = 640, ExpiryDate = today.AddDays(500) },
            new MedicationBatch { MedicationId = medications[4].Id, BatchNumber = "SAL-052", QuantityOnHand = 18, ExpiryDate = today.AddDays(200) },
            new MedicationBatch { MedicationId = medications[5].Id, BatchNumber = "IBU-221", QuantityOnHand = 510, ExpiryDate = today.AddDays(350) },
            new MedicationBatch { MedicationId = medications[6].Id, BatchNumber = "CET-090", QuantityOnHand = 300, ExpiryDate = today.AddDays(280) },
            new MedicationBatch { MedicationId = medications[7].Id, BatchNumber = "VTD-140", QuantityOnHand = 240, ExpiryDate = today.AddDays(600) });

        var labTests = new[]
        {
            new LabTest { Code = "GLU", Name = "Fasting Glucose", Unit = "mg/dL", ReferenceLow = 70, ReferenceHigh = 99, CriticalLow = 40, CriticalHigh = 400, Price = 60 },
            new LabTest { Code = "HGB", Name = "Hemoglobin", Unit = "g/dL", ReferenceLow = 12, ReferenceHigh = 16, CriticalLow = 7, CriticalHigh = 20, Price = 45 },
            new LabTest { Code = "K", Name = "Potassium", Unit = "mmol/L", ReferenceLow = 3.5m, ReferenceHigh = 5.1m, CriticalLow = 2.8m, CriticalHigh = 6.0m, Price = 55 },
            new LabTest { Code = "CRP", Name = "C-Reactive Protein", Unit = "mg/L", ReferenceLow = 0, ReferenceHigh = 10, CriticalHigh = 200, Price = 90 },
            new LabTest { Code = "CRE", Name = "Creatinine", Unit = "mg/dL", ReferenceLow = 0.5m, ReferenceHigh = 1.2m, CriticalHigh = 5, Price = 70 },
            new LabTest { Code = "TSH", Name = "Thyroid Stimulating Hormone", Unit = "mIU/L", ReferenceLow = 0.4m, ReferenceHigh = 4.2m, Price = 120 },
            new LabTest { Code = "ALT", Name = "Alanine Aminotransferase", Unit = "U/L", ReferenceLow = 7, ReferenceHigh = 56, CriticalHigh = 1000, Price = 65 },
            new LabTest { Code = "PLT", Name = "Platelet Count", Unit = "10^9/L", ReferenceLow = 150, ReferenceHigh = 400, CriticalLow = 50, CriticalHigh = 1000, Price = 45 },
        };
        db.LabTests.AddRange(labTests);
        await db.SaveChangesAsync();

        // A pending prescription and pending lab orders to act on in the demo.
        db.Prescriptions.Add(new Prescription
        {
            PatientId = patients[0].Id,
            DoctorId = doctors[0].Id,
            Items =
            [
                new PrescriptionItem { MedicationId = medications[0].Id, Quantity = 20, DosageInstructions = "1 tablet every 8 hours (demo)" },
                new PrescriptionItem { MedicationId = medications[2].Id, Quantity = 14, DosageInstructions = "1 capsule daily (demo)" },
            ],
        });
        db.LabOrders.AddRange(
            new LabOrder { PatientId = patients[1].Id, DoctorId = doctors[0].Id, LabTestId = labTests[0].Id },
            new LabOrder { PatientId = patients[2].Id, DoctorId = doctors[1].Id, LabTestId = labTests[2].Id },
            new LabOrder { PatientId = patients[3].Id, DoctorId = doctors[0].Id, LabTestId = labTests[1].Id });

        // A couple of issued invoices so revenue reports are not empty.
        db.Invoices.AddRange(
            new Invoice
            {
                Number = $"INV-{now.Year}-0001",
                PatientId = patients[0].Id,
                InsurancePlanId = plans[1].Id,
                TotalAmount = 850,
                InsuranceAmount = 600,
                PatientAmount = 250,
                Items =
                [
                    new InvoiceItem { Description = "Consultation — Internal Medicine", DepartmentId = departments[0].Id, Quantity = 1, UnitPrice = 300 },
                    new InvoiceItem { Description = "Bed day — Ward A", DepartmentId = departments[0].Id, Quantity = 2, UnitPrice = 275 },
                ],
            },
            new Invoice
            {
                Number = $"INV-{now.Year}-0002",
                PatientId = patients[5].Id,
                InsurancePlanId = plans[0].Id,
                TotalAmount = 2400,
                InsuranceAmount = 2115,
                PatientAmount = 285,
                Items =
                [
                    new InvoiceItem { Description = "Minor procedure — Surgery", DepartmentId = departments[1].Id, Quantity = 1, UnitPrice = 1800 },
                    new InvoiceItem { Description = "Bed day — Ward B", DepartmentId = departments[1].Id, Quantity = 2, UnitPrice = 300 },
                ],
            });

        db.AuditLogs.Add(new AuditLog
        {
            UserEmail = "system@nabdh.demo",
            Role = "System",
            Action = "System.Seeded",
            EntityType = "Database",
            Details = "Fictional demo data seeded on first run.",
        });

        await db.SaveChangesAsync();
    }
}
