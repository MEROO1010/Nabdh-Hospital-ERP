using Microsoft.EntityFrameworkCore;
using Nabdh.Domain;

namespace Nabdh.Application;

// Application layer: use-case services depend on these abstractions only.
// Infrastructure provides the EF Core / JWT / hashing implementations.

public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<Department> Departments { get; }
    DbSet<Doctor> Doctors { get; }
    DbSet<Patient> Patients { get; }
    DbSet<Appointment> Appointments { get; }
    DbSet<Visit> Visits { get; }
    DbSet<Bed> Beds { get; }
    DbSet<Admission> Admissions { get; }
    DbSet<AdmissionTransfer> AdmissionTransfers { get; }
    DbSet<Medication> Medications { get; }
    DbSet<MedicationBatch> MedicationBatches { get; }
    DbSet<Prescription> Prescriptions { get; }
    DbSet<PrescriptionItem> PrescriptionItems { get; }
    DbSet<LabTest> LabTests { get; }
    DbSet<LabOrder> LabOrders { get; }
    DbSet<LabResult> LabResults { get; }
    DbSet<InsurancePlan> InsurancePlans { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<InvoiceItem> InvoiceItems { get; }
    DbSet<Claim> Claims { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAt) Issue(User user);
}

/// <summary>Who is performing an operation — written into every audit entry.</summary>
public sealed record Actor(int? UserId, string Email, string Role)
{
    public static readonly Actor System = new(null, "system@nabdh.demo", "System");
}
