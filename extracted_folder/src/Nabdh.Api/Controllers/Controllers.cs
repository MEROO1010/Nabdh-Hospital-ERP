using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Nabdh.Api.Hubs;
using Nabdh.Application;
using Nabdh.Domain;

namespace Nabdh.Api.Controllers;

// Thin HTTP layer: routing, authorization policies, status codes.
// All business logic lives in Nabdh.Application services.

public abstract class ApiControllerBase : ControllerBase
{
    protected Actor CurrentActor => new(
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                     User.FindFirstValue("sub"), out var id) ? id : null,
        User.FindFirstValue(ClaimTypes.Email) ?? User.FindFirstValue("email") ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "");
}

[ApiController]
[Route("api/auth")]
[Tags("Auth")]
public sealed class AuthController(AuthService auth) : ApiControllerBase
{
    /// <summary>Log in with a demo account (see README) and receive a JWT.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public Task<LoginResponse> Login(LoginRequest req, CancellationToken ct) =>
        auth.LoginAsync(req, ct);

    /// <summary>Who am I? Returns the identity carried by the JWT.</summary>
    [HttpGet("me")]
    [Authorize]
    public MeResponse Me() => new(
        CurrentActor.UserId ?? 0,
        User.FindFirstValue(ClaimTypes.Name) ?? "",
        CurrentActor.Email,
        CurrentActor.Role,
        int.TryParse(User.FindFirstValue("doctorId"), out var d) ? d : null);
}

[ApiController]
[Route("api/departments")]
[Tags("Catalog")]
[Authorize]
public sealed class DepartmentsController(CatalogService catalog) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Department>> List(CancellationToken ct) => catalog.DepartmentsAsync(ct);

    [HttpPost]
    [Authorize(Policy = Permissions.ManageCatalog)]
    public async Task<IActionResult> Create(CreateDepartmentRequest req, CancellationToken ct) =>
        Created("", await catalog.CreateDepartmentAsync(req, ct));
}

[ApiController]
[Route("api/doctors")]
[Tags("Catalog")]
[Authorize]
public sealed class DoctorsController(CatalogService catalog) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Doctor>> List(CancellationToken ct) => catalog.DoctorsAsync(ct);

    [HttpPost]
    [Authorize(Policy = Permissions.ManageCatalog)]
    public async Task<IActionResult> Create(CreateDoctorRequest req, CancellationToken ct) =>
        Created("", await catalog.CreateDoctorAsync(req, ct));
}

[ApiController]
[Route("api/patients")]
[Tags("Patients")]
[Authorize]
public sealed class PatientsController(PatientService patients) : ApiControllerBase
{
    [HttpGet]
    [Authorize(Policy = Permissions.ViewPatient)]
    public Task<List<Patient>> List([FromQuery] string? search, CancellationToken ct) =>
        patients.ListAsync(search, ct);

    /// <summary>View one patient record. Every view is written to the audit log.</summary>
    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.ViewPatient)]
    public Task<Patient> Get(int id, CancellationToken ct) =>
        patients.GetAsync(id, CurrentActor, ct);

    [HttpPost]
    [Authorize(Policy = Permissions.RegisterPatient)]
    public async Task<IActionResult> Create(CreatePatientRequest req, CancellationToken ct) =>
        Created("", await patients.CreateAsync(req, CurrentActor, ct));
}

[ApiController]
[Route("api/appointments")]
[Tags("Appointments")]
[Authorize]
public sealed class AppointmentsController(AppointmentService appointments) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Appointment>> List([FromQuery] int? doctorId, [FromQuery] int? patientId, CancellationToken ct) =>
        appointments.ListAsync(doctorId, patientId, ct);

    /// <summary>Book an appointment. Overlapping doctor appointments return 409.</summary>
    [HttpPost]
    [Authorize(Policy = Permissions.ManageAppointments)]
    public async Task<IActionResult> Create(CreateAppointmentRequest req, CancellationToken ct) =>
        Created("", await appointments.CreateAsync(req, CurrentActor, ct));

    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = Permissions.ManageAppointments)]
    public Task<Appointment> Cancel(int id, CancelAppointmentRequest req, CancellationToken ct) =>
        appointments.CancelAsync(id, req.Reason, CurrentActor, ct);
}

[ApiController]
[Route("api/visits")]
[Tags("Clinical")]
[Authorize]
public sealed class VisitsController(VisitService visits) : ApiControllerBase
{
    [HttpGet]
    [Authorize(Policy = Permissions.ViewClinical)]
    public Task<List<Visit>> List([FromQuery] int? patientId, CancellationToken ct) =>
        visits.ListAsync(patientId, ct);

    /// <summary>Record a clinical visit (complaint, diagnosis, vitals). Doctors only.</summary>
    [HttpPost]
    [Authorize(Policy = Permissions.ClinicalWrite)]
    public async Task<IActionResult> Create(CreateVisitRequest req, CancellationToken ct) =>
        Created("", await visits.CreateAsync(req, CurrentActor, ct));
}

[ApiController]
[Route("api/beds")]
[Tags("Admissions & Beds")]
[Authorize]
public sealed class BedsController(AdmissionService admissions) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Bed>> List(CancellationToken ct) => admissions.BedsAsync(ct);

    /// <summary>Bed board with the admitted patient's name (staff only).</summary>
    [HttpGet("board")]
    public Task<List<BedBoardItem>> Board(CancellationToken ct) =>
        admissions.BedBoardAsync(includePatientNames: true, ct);
}

[ApiController]
[Route("api/admissions")]
[Tags("Admissions & Beds")]
[Authorize]
public sealed class AdmissionsController(
    AdmissionService admissions, IHubContext<BedBoardHub> hub) : ApiControllerBase
{
    [HttpGet]
    public async Task<List<AdmissionResponse>> List([FromQuery] bool activeOnly = false, CancellationToken ct = default) =>
        (await admissions.ListAsync(activeOnly, ct)).Select(AdmissionService.ToResponse).ToList();

    /// <summary>Admit a patient to a bed. Occupied bed or already-admitted patient returns 409.</summary>
    [HttpPost]
    [Authorize(Policy = Permissions.ManageAdmissions)]
    public async Task<IActionResult> Admit(AdmitRequest req, CancellationToken ct)
    {
        var admission = await admissions.AdmitAsync(req, CurrentActor, ct);
        await hub.Clients.All.SendAsync("BedBoardChanged", ct);
        return Created("", AdmissionService.ToResponse(admission));
    }

    [HttpPost("{id:int}/transfer")]
    [Authorize(Policy = Permissions.ManageAdmissions)]
    public async Task<AdmissionResponse> Transfer(int id, TransferRequest req, CancellationToken ct)
    {
        var admission = await admissions.TransferAsync(id, req, CurrentActor, ct);
        await hub.Clients.All.SendAsync("BedBoardChanged", ct);
        return AdmissionService.ToResponse(admission);
    }

    /// <summary>Discharge a patient; the bed is freed immediately.</summary>
    [HttpPost("{id:int}/discharge")]
    [Authorize(Policy = Permissions.ManageAdmissions)]
    public async Task<AdmissionResponse> Discharge(int id, CancellationToken ct)
    {
        var admission = await admissions.DischargeAsync(id, CurrentActor, ct);
        await hub.Clients.All.SendAsync("BedBoardChanged", ct);
        return AdmissionService.ToResponse(admission);
    }
}

[ApiController]
[Route("api/pharmacy")]
[Tags("Pharmacy")]
[Authorize]
public sealed class PharmacyController(PharmacyService pharmacy) : ApiControllerBase
{
    /// <summary>Medication stock levels with low-stock flags.</summary>
    [HttpGet("medications")]
    public Task<List<MedicationStockItem>> Medications(CancellationToken ct) =>
        pharmacy.StockAsync(ct);

    [HttpPost("medications")]
    [Authorize(Policy = Permissions.Pharmacy)]
    public async Task<IActionResult> CreateMedication(CreateMedicationRequest req, CancellationToken ct) =>
        Created("", await pharmacy.CreateMedicationAsync(req, ct));

    [HttpPost("batches")]
    [Authorize(Policy = Permissions.Pharmacy)]
    public async Task<IActionResult> CreateBatch(CreateBatchRequest req, CancellationToken ct) =>
        Created("", await pharmacy.CreateBatchAsync(req, ct));

    /// <summary>Low-stock and expiring-soon (60 days) alerts.</summary>
    [HttpGet("alerts")]
    [Authorize(Policy = Permissions.Pharmacy)]
    public Task<PharmacyAlerts> Alerts(CancellationToken ct) => pharmacy.AlertsAsync(ct);
}

[ApiController]
[Route("api/prescriptions")]
[Tags("Pharmacy")]
[Authorize]
public sealed class PrescriptionsController(PharmacyService pharmacy) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Prescription>> List(CancellationToken ct) => pharmacy.PrescriptionsAsync(ct);

    [HttpPost]
    [Authorize(Policy = Permissions.ClinicalWrite)]
    public async Task<IActionResult> Create(CreatePrescriptionRequest req, CancellationToken ct) =>
        Created("", await pharmacy.CreatePrescriptionAsync(req, CurrentActor, ct));

    /// <summary>Dispense using FEFO batch deduction. Insufficient stock returns 409.</summary>
    [HttpPost("{id:int}/dispense")]
    [Authorize(Policy = Permissions.Pharmacy)]
    public Task<Prescription> Dispense(int id, CancellationToken ct) =>
        pharmacy.DispenseAsync(id, CurrentActor, ct);
}

[ApiController]
[Route("api/lab")]
[Tags("Laboratory")]
[Authorize]
public sealed class LabController(LabService lab) : ApiControllerBase
{
    [HttpGet("tests")]
    public Task<List<LabTest>> Tests(CancellationToken ct) => lab.TestsAsync(ct);

    [HttpPost("tests")]
    [Authorize(Policy = Permissions.Laboratory)]
    public async Task<IActionResult> CreateTest(CreateLabTestRequest req, CancellationToken ct) =>
        Created("", await lab.CreateTestAsync(req, ct));

    [HttpGet("orders")]
    [Authorize(Policy = Permissions.ViewClinical)]
    public Task<List<LabOrder>> Orders(CancellationToken ct) => lab.OrdersAsync(ct);

    [HttpPost("orders")]
    [Authorize(Policy = Permissions.ClinicalWrite)]
    public async Task<IActionResult> CreateOrder(CreateLabOrderRequest req, CancellationToken ct) =>
        Created("", await lab.CreateOrderAsync(req, CurrentActor, ct));

    /// <summary>Enter a result. Critical values notify the ordering doctor.</summary>
    [HttpPost("orders/{id:int}/result")]
    [Authorize(Policy = Permissions.Laboratory)]
    public async Task<IActionResult> EnterResult(int id, EnterLabResultRequest req, CancellationToken ct) =>
        Created("", await lab.EnterResultAsync(id, req, CurrentActor, ct));
}

[ApiController]
[Route("api/insurance-plans")]
[Tags("Billing & Insurance")]
[Authorize]
public sealed class InsurancePlansController(CatalogService catalog) : ApiControllerBase
{
    [HttpGet]
    public Task<List<InsurancePlan>> List(CancellationToken ct) => catalog.InsurancePlansAsync(ct);

    [HttpPost]
    [Authorize(Policy = Permissions.ManageCatalog)]
    public async Task<IActionResult> Create(CreateInsurancePlanRequest req, CancellationToken ct) =>
        Created("", await catalog.CreateInsurancePlanAsync(req, ct));
}

[ApiController]
[Route("api/invoices")]
[Tags("Billing & Insurance")]
[Authorize(Policy = Permissions.Billing)]
public sealed class InvoicesController(BillingService billing) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Invoice>> List(CancellationToken ct) => billing.InvoicesAsync(ct);

    [HttpGet("{id:int}")]
    public Task<Invoice> Get(int id, CancellationToken ct) => billing.GetInvoiceAsync(id, ct);

    /// <summary>Create an invoice; the insurance/patient split is calculated automatically.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CreateInvoiceRequest req, CancellationToken ct) =>
        Created("", await billing.CreateInvoiceAsync(req, CurrentActor, ct));
}

[ApiController]
[Route("api/claims")]
[Tags("Billing & Insurance")]
[Authorize(Policy = Permissions.Billing)]
public sealed class ClaimsController(BillingService billing) : ApiControllerBase
{
    [HttpGet]
    public Task<List<Domain.Claim>> List(CancellationToken ct) => billing.ClaimsAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Create(CreateClaimRequest req, CancellationToken ct) =>
        Created("", await billing.CreateClaimAsync(req, CurrentActor, ct));

    /// <summary>Move a claim through its lifecycle. Illegal transitions return 409.</summary>
    [HttpPost("{id:int}/transition")]
    public Task<Domain.Claim> Transition(int id, ClaimTransitionRequest req, CancellationToken ct) =>
        billing.TransitionClaimAsync(id, req, CurrentActor, ct);
}

[ApiController]
[Route("api/notifications")]
[Tags("Notifications")]
[Authorize]
public sealed class NotificationsController(IAppDbContext db) : ApiControllerBase
{
    /// <summary>Notifications for my role (and addressed to me personally).</summary>
    [HttpGet]
    public Task<List<Notification>> List(CancellationToken ct) =>
        db.Notifications
            .Where(n => n.RecipientRole == CurrentActor.Role || CurrentActor.Role == Roles.Admin)
            .OrderByDescending(n => n.CreatedAt).Take(100).ToListAsync(ct);
}

[ApiController]
[Route("api/reports")]
[Tags("Reports")]
[Authorize(Policy = Permissions.Reports)]
public sealed class ReportsController(ReportService reports) : ApiControllerBase
{
    [HttpGet("summary")]
    public Task<ReportsSummary> Summary(CancellationToken ct) => reports.SummaryAsync(ct);

    [HttpGet("occupancy")]
    public Task<List<OccupancyItem>> Occupancy(CancellationToken ct) => reports.OccupancyAsync(ct);
}

[ApiController]
[Route("api/audit-logs")]
[Tags("Audit")]
[Authorize(Policy = Permissions.Audit)]
public sealed class AuditLogsController(IAppDbContext db) : ApiControllerBase
{
    /// <summary>Admin-only audit trail: who accessed or changed what, and when.</summary>
    [HttpGet]
    public Task<List<AuditLog>> List(CancellationToken ct) =>
        db.AuditLogs.OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct);
}

[ApiController]
[Route("api/public")]
[Tags("Public")]
public sealed class PublicController(ReportService reports, AdmissionService admissions) : ApiControllerBase
{
    /// <summary>Anonymous aggregate figures powering the landing page (no patient data).</summary>
    [HttpGet("summary")]
    [AllowAnonymous]
    public Task<PublicSummary> Summary(CancellationToken ct) =>
        reports.PublicSummaryAsync(admissions, ct);
}
