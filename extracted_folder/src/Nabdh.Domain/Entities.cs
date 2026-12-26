namespace Nabdh.Domain;

// ---------------------------------------------------------------------------
// Nabdh Hospital ERP — Domain layer
// Plain entities + enums. No EF Core, no ASP.NET: this layer has zero
// dependencies so the business rules stay easy to read and unit-test.
// All data in this portfolio project is fictional.
// ---------------------------------------------------------------------------

public static class Roles
{
    public const string Admin = "Admin";
    public const string Reception = "Reception";
    public const string Doctor = "Doctor";
    public const string Nurse = "Nurse";
    public const string Pharmacist = "Pharmacist";
    public const string Lab = "Lab";

    public static readonly string[] All = [Admin, Reception, Doctor, Nurse, Pharmacist, Lab];
}

public enum AppointmentStatus { Scheduled = 0, Completed = 1, Cancelled = 2, NoShow = 3 }
public enum BedStatus { Available = 0, Occupied = 1, Maintenance = 2 }
public enum AdmissionStatus { Active = 0, Discharged = 1 }
public enum PrescriptionStatus { Pending = 0, Dispensed = 1, Cancelled = 2 }
public enum LabOrderStatus { Pending = 0, Completed = 1, Cancelled = 2 }
public enum InvoiceStatus { Issued = 0, Paid = 1, Cancelled = 2 }
public enum ClaimStatus { Draft = 0, Submitted = 1, Approved = 2, PartiallyApproved = 3, Rejected = 4 }

/// <summary>Business-rule violation carrying the HTTP status the API should return.</summary>
public sealed class BusinessException(string message, int statusCode = 409) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public abstract class Entity
{
    public int Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class User : Entity
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.Reception;
    public int? DoctorId { get; set; }          // set when the user is a doctor
    public bool IsActive { get; set; } = true;
}

public sealed class Department : Entity
{
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Code { get; set; } = "";
}

public sealed class Doctor : Entity
{
    public string FullName { get; set; } = "";
    public string Specialty { get; set; } = "";
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
}

public sealed class Patient : Entity
{
    public string FullName { get; set; } = "";
    public string MedicalRecordNumber { get; set; } = "";   // fictional MRN, e.g. NBD-1001
    public DateOnly DateOfBirth { get; set; }
    public string Gender { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? BloodType { get; set; }
    public int? InsurancePlanId { get; set; }
    public InsurancePlan? InsurancePlan { get; set; }
}

public sealed class Appointment : Entity
{
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int DoctorId { get; set; }
    public Doctor? Doctor { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Scheduled;
    public string? Reason { get; set; }
    public string? CancellationReason { get; set; }
}

public sealed class Visit : Entity
{
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int DoctorId { get; set; }
    public Doctor? Doctor { get; set; }
    public int? AppointmentId { get; set; }
    public string ChiefComplaint { get; set; } = "";
    public string? Diagnosis { get; set; }
    public string? Notes { get; set; }
    // Vitals recorded at triage (demo values only — no clinical decision logic).
    public decimal? TemperatureC { get; set; }
    public int? HeartRateBpm { get; set; }
    public int? SystolicBp { get; set; }
    public int? DiastolicBp { get; set; }
    public DateTime VisitedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Bed : Entity
{
    public string Code { get; set; } = "";        // e.g. IM-101
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string Ward { get; set; } = "";
    public BedStatus Status { get; set; } = BedStatus.Available;
}

public sealed class Admission : Entity
{
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int BedId { get; set; }
    public Bed? Bed { get; set; }
    public int? AdmittingDoctorId { get; set; }
    public string Reason { get; set; } = "";
    public AdmissionStatus Status { get; set; } = AdmissionStatus.Active;
    public DateTime AdmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DischargedAt { get; set; }
}

public sealed class AdmissionTransfer : Entity
{
    public int AdmissionId { get; set; }
    public int FromBedId { get; set; }
    public int ToBedId { get; set; }
    public string? Reason { get; set; }
    public DateTime TransferredAt { get; set; } = DateTime.UtcNow;
}

public sealed class Medication : Entity
{
    public string Name { get; set; } = "";
    public string Form { get; set; } = "";        // Tablet / Capsule / Syrup …
    public string Strength { get; set; } = "";
    public int ReorderLevel { get; set; } = 50;   // low-stock alert threshold
    public decimal UnitPrice { get; set; }
}

public sealed class MedicationBatch : Entity
{
    public int MedicationId { get; set; }
    public Medication? Medication { get; set; }
    public string BatchNumber { get; set; } = "";
    public int QuantityOnHand { get; set; }
    public DateOnly ExpiryDate { get; set; }
}

public sealed class Prescription : Entity
{
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int DoctorId { get; set; }
    public int? VisitId { get; set; }
    public PrescriptionStatus Status { get; set; } = PrescriptionStatus.Pending;
    public DateTime? DispensedAt { get; set; }
    public List<PrescriptionItem> Items { get; set; } = [];
}

public sealed class PrescriptionItem : Entity
{
    public int PrescriptionId { get; set; }
    public int MedicationId { get; set; }
    public Medication? Medication { get; set; }
    public int Quantity { get; set; }
    public string DosageInstructions { get; set; } = "";
}

public sealed class LabTest : Entity
{
    public string Code { get; set; } = "";        // e.g. GLU, CBC
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public decimal ReferenceLow { get; set; }
    public decimal ReferenceHigh { get; set; }
    public decimal? CriticalLow { get; set; }     // demo thresholds for alerting only
    public decimal? CriticalHigh { get; set; }
    public decimal Price { get; set; }
}

public sealed class LabOrder : Entity
{
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int DoctorId { get; set; }
    public int LabTestId { get; set; }
    public LabTest? LabTest { get; set; }
    public LabOrderStatus Status { get; set; } = LabOrderStatus.Pending;
    public DateTime OrderedAt { get; set; } = DateTime.UtcNow;
}

public sealed class LabResult : Entity
{
    public int LabOrderId { get; set; }
    public LabOrder? LabOrder { get; set; }
    public decimal Value { get; set; }
    public bool IsCritical { get; set; }
    public bool IsOutsideReferenceRange { get; set; }
    public DateTime ReportedAt { get; set; } = DateTime.UtcNow;
}

public sealed class InsurancePlan : Entity
{
    public string Name { get; set; } = "";
    public string Provider { get; set; } = "";    // fictional provider names
    public decimal CoveragePercent { get; set; }  // e.g. 80 = insurer pays 80% of eligible amount
    public decimal AnnualCap { get; set; }
    public decimal DeductiblePerInvoice { get; set; }
}

public sealed class Invoice : Entity
{
    public string Number { get; set; } = "";      // e.g. INV-2026-0001
    public int PatientId { get; set; }
    public Patient? Patient { get; set; }
    public int? InsurancePlanId { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;
    public decimal TotalAmount { get; set; }
    public decimal InsuranceAmount { get; set; }
    public decimal PatientAmount { get; set; }
    public List<InvoiceItem> Items { get; set; } = [];
}

public sealed class InvoiceItem : Entity
{
    public int InvoiceId { get; set; }
    public string Description { get; set; } = "";
    public int? DepartmentId { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Quantity * UnitPrice;
}

public sealed class Claim : Entity
{
    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public ClaimStatus Status { get; set; } = ClaimStatus.Draft;
    public decimal ClaimedAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class Notification : Entity
{
    public string RecipientRole { get; set; } = "";
    public int? RecipientUserId { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public bool IsRead { get; set; }
}

public sealed class AuditLog : Entity
{
    public int? UserId { get; set; }
    public string UserEmail { get; set; } = "";
    public string Role { get; set; } = "";
    public string Action { get; set; } = "";      // e.g. Patient.Viewed, Admission.Created
    public string EntityType { get; set; } = "";
    public int? EntityId { get; set; }
    public string? Details { get; set; }
}
