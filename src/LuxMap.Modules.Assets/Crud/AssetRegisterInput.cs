using System.Text.Json;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>The new nullable register fields keep their value on omission, and clear on explicit null (D-3).</summary>
public static class AssetRegisterInput
{
    public static DateOnly? Date(JsonElement value, DateOnly? current = null, string field = "install_date")
        => OptionalJson.Present(value) ? OptionalJson.Date(value, field) : current;

    public static string? Unit(JsonElement value, string? current = null)
    {
        if (!OptionalJson.Present(value)) return current;
        var text = OptionalJson.Text(value, "managing_unit")?.Trim();
        if (text?.Length > 256) throw OptionalJson.Invalid("managing_unit");
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static double? Capacity(JsonElement value, double? current = null)
    {
        if (!OptionalJson.Present(value)) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) && number > 0) return number;
        throw OptionalJson.Invalid("rated_capacity_kva");
    }

    public static int? Interval(JsonElement value, int? current = null)
    {
        if (!OptionalJson.Present(value)) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var months) && months is >= 1 and <= 120) return months;
        throw OptionalJson.Invalid("maintenance_interval_months");
    }
}
