using Nabdh.Domain;

namespace Nabdh.Application;

// Request DTOs (what the API accepts). Responses reuse entities where safe,
// or small records where a computed view is clearer.

public sealed record LoginRequest(string Email, string Password);
public sealed record LoginResponse(string Token, DateTime ExpiresAt, string FullName, string Email, string Role);
public sealed record MeResponse(int Id, string FullName, string Email, string Role, int? DoctorId);

public sealed record CreateDepartmentRequest(string NameAr, string NameEn, string Code);
public sealed record CreateDoctorRequest(string FullName, string Specialty, int DepartmentId);
public sealed record CreatePatientRequest(
    string FullName, DateOnly DateOfBirth, string Gender, string Phone, string? BloodType, int? InsurancePlanId);

public sealed record CreateAppointmentRequest(int PatientId, int DoctorId, DateTime StartsAt, DateTime EndsAt, string? Reason);
public sealed record CancelAppointmentRequest(string? Reason);

public sealed record CreateVisitRequest(
    int PatientId, int DoctorId, int? AppointmentId, string ChiefComplaint,
    string? Diagnosis, string? Notes,
    decimal? TemperatureC, int? HeartRateBpm, int? SystolicBp, int? DiastolicBp);

public sealed record AdmitRequest(int PatientId, int BedId, int? AdmittingDoctorId, string Reason);
public sealed record TransferRequest(int ToBedId, string? Reason);
public sealed record AdmissionResponse(
    int Id, int PatientId, string PatientName, int BedId, string BedCode,
    string Status, DateTime AdmittedAt, DateTime? DischargedAt, int? LengthOfStayDays);

public sealed record BedBoardItem(int BedId, string Code, string Ward, string Department, string Status, string? PatientName);
public sealed record OccupancyItem(string Department, int TotalBeds, int Occupied, int Available, int Maintenance, double OccupancyPercent);

public sealed record CreateMedicationRequest(string Name, string Form, string Strength, int ReorderLevel, decimal UnitPrice);
public sealed record CreateBatchRequest(int MedicationId, string BatchNumber, int QuantityOnHand, DateOnly ExpiryDate);
public sealed record MedicationStockItem(
    int MedicationId, string Name, string Form, string Strength, int TotalOnHand, int ReorderLevel, bool IsLowStock);
public sealed record PharmacyAlerts(List<MedicationStockItem> LowStock, List<ExpiringBatchItem> ExpiringSoon);
public sealed record ExpiringBatchItem(int MedicationId, string MedicationName, string BatchNumber, int QuantityOnHand, DateOnly ExpiryDate);

public sealed record PrescriptionItemRequest(int MedicationId, int Quantity, string DosageInstructions);
public sealed record CreatePrescriptionRequest(int PatientId, int DoctorId, int? VisitId, List<PrescriptionItemRequest> Items);

public sealed record CreateLabTestRequest(
    string Code, string Name, string Unit, decimal ReferenceLow, decimal ReferenceHigh,
    decimal? CriticalLow, decimal? CriticalHigh, decimal Price);
public sealed record CreateLabOrderRequest(int PatientId, int DoctorId, int LabTestId);
public sealed record EnterLabResultRequest(decimal Value);

public sealed record CreateInsurancePlanRequest(
    string Name, string Provider, decimal CoveragePercent, decimal AnnualCap, decimal DeductiblePerInvoice);

public sealed record InvoiceItemRequest(string Description, int? DepartmentId, int Quantity, decimal UnitPrice);
public sealed record CreateInvoiceRequest(int PatientId, int? InsurancePlanId, List<InvoiceItemRequest> Items);
public sealed record CreateClaimRequest(int InvoiceId);
public sealed record ClaimTransitionRequest(ClaimStatus ToStatus, decimal? ApprovedAmount, string? Notes);

public sealed record RevenueByDepartment(string Department, decimal Revenue, int InvoiceCount);
public sealed record ReportsSummary(
    int Patients, int Doctors, int Departments, int ActiveAdmissions,
    int TotalBeds, int OccupiedBeds, double OccupancyPercent,
    int AppointmentsToday, int CancelledAppointments,
    int PendingPrescriptions, int PendingLabOrders, int CriticalResults,
    decimal TotalRevenue, decimal InsuranceRevenue, decimal PatientRevenue,
    List<RevenueByDepartment> RevenueByDepartment,
    List<OccupancyItem> OccupancyByDepartment);

public sealed record PublicSummary(
    string Hospital, int Departments, int Doctors, int Patients,
    int TotalBeds, int OccupiedBeds, int AvailableBeds, double OccupancyPercent,
    List<BedBoardItem> BedBoard);
