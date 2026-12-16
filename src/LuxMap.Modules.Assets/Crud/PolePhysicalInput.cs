using System.Text.Json;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Http;

namespace LuxMap.Modules.Assets.Crud;

/// <summary>Presence-aware pole properties, validated before the tracked entity is changed.</summary>
public static class PolePhysicalInput
{
    public static readonly IReadOnlyList<string> Materials = ["reinforced_concrete", "wood", "steel", "other"];
    public static readonly IReadOnlyList<string> Shapes = ["round", "square", "polygon", "other"];

    public static void Apply(Pole pole, JsonElement owned, JsonElement material, JsonElement height,
        JsonElement size, JsonElement shape)
    {
        var nextOwned = owned.ValueKind switch {
            JsonValueKind.Undefined => pole.IsOwned,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw OptionalJson.Invalid("is_owned"),
        };
        var nextMaterial = Choice(material, pole.Material, "material", Materials);
        var nextHeight = Positive(height, pole.HeightM, "height_m");
        var nextSize = Positive(size, pole.CrossSectionSizeMm, "cross_section_size_mm");
        var nextShape = Choice(shape, pole.CrossSectionShape, "cross_section_shape", Shapes);
        pole.IsOwned = nextOwned;
        pole.Material = nextMaterial;
        pole.HeightM = nextHeight;
        pole.CrossSectionSizeMm = nextSize;
        pole.CrossSectionShape = nextShape;
    }

    private static string? Choice(JsonElement value, string? current, string field, IReadOnlyList<string> choices)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String && choices.Contains(value.GetString())) return value.GetString();
        throw OptionalJson.Invalid(field);
    }

    private static double? Positive(JsonElement value, double? current, string field)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return current;
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n) && n > 0) return n;
        throw OptionalJson.Invalid(field);
    }
}
