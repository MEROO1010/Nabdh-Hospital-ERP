namespace Nabdh.Domain;

// Pure business rules — no database, no framework. Each rule here has a unit test.

public sealed record InsuranceSplit(decimal InsuranceAmount, decimal PatientAmount, decimal DeductibleApplied);

public static class InsuranceCalculator
{
    /// <summary>
    /// Splits an invoice between insurer and patient:
    /// 1) the patient first pays the per-invoice deductible,
    /// 2) the insurer pays CoveragePercent of the remaining eligible amount,
    /// 3) never more than the remaining annual cap. The patient pays the rest.
    /// </summary>
    public static InsuranceSplit Calculate(
        decimal total, decimal coveragePercent, decimal deductiblePerInvoice, decimal remainingAnnualCap)
    {
        if (total < 0) throw new BusinessException("Invoice total cannot be negative.", 422);
        var deductible = Math.Min(total, Math.Max(0, deductiblePerInvoice));
        var eligible = total - deductible;
        var insurance = Math.Min(eligible * Math.Clamp(coveragePercent, 0, 100) / 100m,
                                 Math.Max(0, remainingAnnualCap));
        insurance = Math.Round(insurance, 2);
        return new InsuranceSplit(insurance, Math.Round(total - insurance, 2), deductible);
    }
}

public static class ClaimTransitions
{
    // Allowed claim lifecycle. Anything not listed here is rejected with 409.
    private static readonly Dictionary<ClaimStatus, ClaimStatus[]> Allowed = new()
    {
        [ClaimStatus.Draft] = [ClaimStatus.Submitted],
        [ClaimStatus.Submitted] = [ClaimStatus.Approved, ClaimStatus.PartiallyApproved, ClaimStatus.Rejected],
        [ClaimStatus.PartiallyApproved] = [ClaimStatus.Submitted],   // resubmit for the remainder
        [ClaimStatus.Rejected] = [ClaimStatus.Draft],                // fix and try again
        [ClaimStatus.Approved] = [],                                 // terminal
    };

    public static bool CanTransition(ClaimStatus from, ClaimStatus to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);
}

public static class Permissions
{
    // Single source of truth for role policies. The API builds its authorization
    // policies from this table, and the tests verify the matrix directly.
    public const string ManageCatalog = "ManageCatalog";       // departments / doctors / plans
    public const string RegisterPatient = "RegisterPatient";
    public const string ViewPatient = "ViewPatient";
    public const string ManageAppointments = "ManageAppointments";
    public const string ClinicalWrite = "ClinicalWrite";       // visits, diagnosis, prescriptions, lab orders
    public const string ViewClinical = "ViewClinical";         // visits + lab results detail
    public const string ManageAdmissions = "ManageAdmissions"; // admit / transfer / discharge
    public const string Pharmacy = "Pharmacy";                 // stock + dispensing
    public const string Laboratory = "Laboratory";             // enter lab results
    public const string Billing = "Billing";                   // invoices + claims
    public const string Reports = "Reports";
    public const string Audit = "Audit";

    public static readonly IReadOnlyDictionary<string, string[]> Matrix =
        new Dictionary<string, string[]>
        {
            [ManageCatalog] = [Roles.Admin],
            [RegisterPatient] = [Roles.Admin, Roles.Reception],
            [ViewPatient] = [Roles.Admin, Roles.Reception, Roles.Doctor, Roles.Nurse],
            [ManageAppointments] = [Roles.Admin, Roles.Reception, Roles.Doctor],
            [ClinicalWrite] = [Roles.Admin, Roles.Doctor],
            [ViewClinical] = [Roles.Admin, Roles.Doctor, Roles.Nurse, Roles.Lab],
            [ManageAdmissions] = [Roles.Admin, Roles.Reception, Roles.Nurse],
            [Pharmacy] = [Roles.Admin, Roles.Pharmacist],
            [Laboratory] = [Roles.Admin, Roles.Lab],
            [Billing] = [Roles.Admin, Roles.Reception],
            [Reports] = [Roles.Admin, Roles.Reception],
            [Audit] = [Roles.Admin],
        };

    public static bool Can(string role, string action) =>
        Matrix.TryGetValue(action, out var roles) && roles.Contains(role);
}
