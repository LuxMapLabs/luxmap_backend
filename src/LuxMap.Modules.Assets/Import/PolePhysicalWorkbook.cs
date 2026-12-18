namespace LuxMap.Modules.Assets.Import;

/// <summary>Ownership is a flag; material and section descriptions retain the user's free text.</summary>
internal static class PolePhysicalWorkbook
{
    public static string Normalize(string column, string value)
    {
        if (column != "is_owned") return value.Trim();
        return value.Trim().ToLowerInvariant() switch {
            "có" => "true", "không" => "false", var text => text,
        };
    }
}
