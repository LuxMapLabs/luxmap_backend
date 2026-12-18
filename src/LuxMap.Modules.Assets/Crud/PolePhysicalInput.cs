using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>Presence-aware pole properties, validated before the tracked entity is changed.</summary>
public static class PolePhysicalInput
{
    public static void Apply(Pole pole, JsonElement owned, JsonElement material, JsonElement height,
        JsonElement size, JsonElement shape)
    {
        var nextOwned = owned.ValueKind switch {
            JsonValueKind.Undefined => pole.IsOwned,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw OptionalJson.Invalid("is_owned"),
        };
        var nextMaterial = Text(material, pole.Material, "material");
        var nextHeight = Positive(height, pole.HeightM, "height_m");
        var nextSize = Positive(size, pole.CrossSectionSizeMm, "cross_section_size_mm");
        var nextShape = Text(shape, pole.CrossSectionShape, "cross_section_shape");
        pole.IsOwned = nextOwned;
        pole.Material = nextMaterial;
        pole.HeightM = nextHeight;
        pole.CrossSectionSizeMm = nextSize;
        pole.CrossSectionShape = nextShape;
    }

    private static string? Text(JsonElement value, string? current, string field)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        var text = OptionalJson.Text(value, field)?.Trim();
        if (text?.Length > 128) throw OptionalJson.Invalid(field);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static double? Positive(JsonElement value, double? current, string field)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n) && n > 0) return n;
        throw OptionalJson.Invalid(field);
    }
}
