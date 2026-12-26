using Microsoft.EntityFrameworkCore;
using Nabdh.Application;
using Nabdh.Domain;

namespace Nabdh.Infrastructure;

// EF Core implementation of IAppDbContext. SQLite by default (zero setup in
// Codespaces); swap the provider in Program.cs for PostgreSQL / SQL Server —
// see README "Switching the database provider".
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IAppDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<Bed> Beds => Set<Bed>();
    public DbSet<Admission> Admissions => Set<Admission>();
    public DbSet<AdmissionTransfer> AdmissionTransfers => Set<AdmissionTransfer>();
    public DbSet<Medication> Medications => Set<Medication>();
    public DbSet<MedicationBatch> MedicationBatches => Set<MedicationBatch>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<PrescriptionItem> PrescriptionItems => Set<PrescriptionItem>();
    public DbSet<LabTest> LabTests => Set<LabTest>();
    public DbSet<LabOrder> LabOrders => Set<LabOrder>();
    public DbSet<LabResult> LabResults => Set<LabResult>();
    public DbSet<InsurancePlan> InsurancePlans => Set<InsurancePlan>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);

        model.Entity<User>().HasIndex(u => u.Email).IsUnique();
        model.Entity<Patient>().HasIndex(p => p.MedicalRecordNumber).IsUnique();
        model.Entity<Bed>().HasIndex(b => b.Code).IsUnique();
        model.Entity<Invoice>().HasIndex(i => i.Number).IsUnique();

        // Database-level backstop for Rule 2 (one ACTIVE admission per bed / per
        // patient): partial unique indexes that only apply while Status = Active (0).
        // The service checks first for a friendly 409; these indexes make the rule
        // hold even under concurrent requests.
        model.Entity<Admission>()
            .HasIndex(a => a.BedId).IsUnique().HasFilter("\"Status\" = 0");
        model.Entity<Admission>()
            .HasIndex(a => a.PatientId).IsUnique().HasFilter("\"Status\" = 0");

        // Money columns: fixed precision instead of provider defaults.
        foreach (var entity in model.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties()
                         .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
                property.SetPrecision(18);

        model.Entity<Prescription>()
            .HasMany(p => p.Items).WithOne().HasForeignKey(i => i.PrescriptionId)
            .OnDelete(DeleteBehavior.Cascade);
        model.Entity<Invoice>()
            .HasMany(i => i.Items).WithOne().HasForeignKey(i => i.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
