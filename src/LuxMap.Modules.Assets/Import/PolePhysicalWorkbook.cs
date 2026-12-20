using System.Text;

namespace LuxMap.Modules.Assets.Import;

/// <summary>Ownership is a flag; material and section descriptions retain the user's free text.</summary>
internal static class PolePhysicalWorkbook
{
    /// <summary>
    /// The Vietnamese choices the workbook offers, per column. One definition: the import reads them back to the
    /// wire value and the export writes them. The wire values stay accepted, so older files still import.
    /// </summary>
    private static readonly Dictionary<string, (string Wire, string Label)[]> Choices = new(StringComparer.Ordinal)
    {
        ["road_class"] = [("inter_commune", "Đường liên xã"), ("inter_village", "Đường liên thôn")],
        ["cabinet_source"] = [("verified", "Đã kiểm tra"), ("inferred", "Chưa kiểm tra")],
        ["feeder_source"] = [("verified", "Đã kiểm tra"), ("inferred", "Chưa kiểm tra")],
        ["near_sensitive_poi"] = [("true", "Có"), ("false", "Không")],
        ["is_owned"] = [("true", "Có"), ("false", "Không")],
        ["power_source"] = [("grid", "Điện lưới")],
    };

    public static string Normalize(string column, string value)
    {
        var text = value.Trim();
        if (!Choices.TryGetValue(column, out var choices)) return text;
        var typed = text.Normalize(NormalizationForm.FormC);
        foreach (var (wire, label) in choices)
            if (typed.Equals(label, StringComparison.OrdinalIgnoreCase)) return wire;
        return text;
    }

    public static string? Label(string column, string? wire)
        => Choices.TryGetValue(column, out var choices)
            ? choices.FirstOrDefault(choice => choice.Wire == wire).Label ?? wire
            : wire;
}
