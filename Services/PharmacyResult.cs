namespace MediTrack.Web.Services;

public enum PharmacyOutcome
{
    Success,
    NotFound,
    AccessDenied,
    /// <summary>The pharmacist has no active pharmacy yet; an admin must assign one.</summary>
    NotAssigned,
    Duplicate,
    Invalid,
    Expired,
    InsufficientStock,
    /// <summary>F18: the doctor has not acknowledged every safety alert yet.</summary>
    NeedsAcknowledgement,
    /// <summary>The operation needs MongoDB transactions, but the server is not a replica set.</summary>
    DatabaseUnavailable,
    /// <summary>Someone else changed the stock first; reload and try again.</summary>
    Changed
}

/// <summary>Result of a Module 3 (F15–F20) operation: a value on success, otherwise the reason and a message for the user.</summary>
public sealed record PharmacyResult<T>(PharmacyOutcome Outcome, T? Value = default, string? Message = null)
{
    public bool Succeeded => Outcome == PharmacyOutcome.Success;

    public static PharmacyResult<T> Ok(T value) => new(PharmacyOutcome.Success, value);
    public static PharmacyResult<T> Fail(PharmacyOutcome outcome, string message) => new(outcome, default, message);
}
