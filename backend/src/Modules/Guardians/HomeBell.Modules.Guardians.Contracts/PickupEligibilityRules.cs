namespace HomeBell.Modules.Guardians.Contracts;

/// <summary>
/// Can this guardian request pickup for this child right now? Same checks, in the same order, as
/// packages/mocks/src/rules/eligibility.ts. Shared by /me/children (Guardians) and pickup create (Dismissal).
/// Contracts stay dependency-free, so the contract enum and error-code values are written out here; the
/// values match ContractEnums.g.cs / ErrorCodes.g.cs (covered by the pickup integration tests).
/// </summary>
public static class PickupEligibilityRules
{
    public sealed record Window(DateTimeOffset OpensAt, DateTimeOffset ClosesAt);

    /// <returns>Null when eligible; otherwise the contract ErrorCode the create endpoint returns.</returns>
    public static string? Rejection(string operationalMode, bool queueEntitled, string guardianState, string studentStatus, string studentEligibility, Window? today, DateTimeOffset now)
    {
        if (operationalMode != "full")
        {
            return "TENANT_NOT_OPERATIONAL";
        }

        if (!queueEntitled)
        {
            return "FEATURE_NOT_ENTITLED";
        }

        var guardian = guardianState switch
        {
            "blocked" => "GUARDIAN_BLOCKED",
            "deactivated" => "GUARDIAN_DEACTIVATED",
            "revoked" => "GUARDIAN_REVOKED",
            "expired" => "GUARDIAN_ACCESS_EXPIRED",
            "pending_activation" => "FORBIDDEN",
            _ => null,
        };
        if (guardian is not null)
        {
            return guardian;
        }

        if (studentStatus != "active")
        {
            return "STUDENT_INACTIVE";
        }

        if (studentEligibility != "eligible")
        {
            return "STUDENT_NOT_ELIGIBLE";
        }

        return today is null || now < today.OpensAt || now > today.ClosesAt ? "OUTSIDE_DISMISSAL_WINDOW" : null;
    }
}
