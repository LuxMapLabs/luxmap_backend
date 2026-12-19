using System.Net;
using LuxMap.Shared.Contracts.Errors;

namespace LuxMap.Shared.Http;

/// <summary>The bounds every <c>from</c>/<c>to</c>/<c>as_of</c> report parameter is checked against (drift ST-5).</summary>
public static class NightRange
{
    /// <summary>
    /// Not a business rule: <c>DateOnly</c> arithmetic on the edges of its range throws, and an ISO date such as 9999-12-31
    /// binds fine — without this it is a 500, not a 400.
    /// </summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1), Latest = new(2099, 12, 31);

    public static void Require(params (string Field, DateOnly? Value)[] values)
    {
        foreach (var (field, value) in values)
            if (value is { } given && (given < Earliest || given > Latest))
                throw Invalid(field, $"{field} must be between {Earliest:yyyy-MM-dd} and {Latest:yyyy-MM-dd}.");
    }

    public static void RequireOrdered(DateOnly? from, DateOnly? to)
    {
        Require(("from", from), ("to", to));
        if (from > to) throw Invalid("from", "from must not be after to.");
    }

    private static LuxMapException Invalid(string field, string message)
        => new(ErrorCodes.ValidationFailed, HttpStatusCode.BadRequest, message,
            new Dictionary<string, object?> { ["field"] = field });
}
