using System.Reflection;
using System.Text.Json;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>
/// Marks a property nullable in the spec when the C# property is nullable AND its schema is a bare <c>$ref</c>.
/// </summary>
/// <remarks>
/// Swashbuckle writes <c>"ai_hint": { "$ref": … }</c> for a <c>CitizenPhotoAiHint?</c>: the reference carries no sibling keywords,
/// so a generator (FE <c>npm run gen</c>, FM-04) types it as always present and the client has to guess where <c>null</c> can
/// come. Wrapping the reference in <c>allOf</c> next to a null type is the OpenAPI 3.0 way to say "this object, or null"
/// (the same shape <c>gen_consolidated_spec.py</c> already writes by hand for <c>segment_id</c>). Plain nullable scalars are not
/// touched — Swashbuckle already marks those. <c>required</c> is left alone: a <c>required … ?</c> property is present and may be null.
/// <para>
/// Scoped to the Citizen module on purpose (CCA-8): the same rule would mark ~100 more properties across every module, and each
/// one changes the type FE / mobile generate from this file. Widening it is a decision for WP5 / WP6, not a side effect.
/// </para>
/// </remarks>
public sealed class NullableReferenceSchemaFilter : ISchemaFilter
{
    private const string ScopedNamespace = "LuxMap.Modules.Citizen";

    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);
        if (schema is not OpenApiSchema { Properties: { Count: > 0 } properties }) return;
        if (context.Type.Namespace is not { } ns || !ns.StartsWith(ScopedNamespace, StringComparison.Ordinal)) return;

        // Swagger documents can be generated concurrently. A context caches reflection metadata in mutable dictionaries.
        var nullability = new NullabilityInfoContext();
        foreach (var member in context.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (member.GetIndexParameters().Length > 0) continue;
            var name = JsonNamingPolicy.SnakeCaseLower.ConvertName(member.Name);
            if (!properties.TryGetValue(name, out var property) || property is not OpenApiSchemaReference reference) continue;
            if (!IsNullable(member, nullability)) continue;
            // OpenAPI 3.0 lint (nullable-type-sibling) wants a type next to nullable: contract enums are strings on the wire.
            var wire = (Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType).IsEnum ? JsonSchemaType.String : JsonSchemaType.Object;
            properties[name] = new OpenApiSchema { Type = wire | JsonSchemaType.Null, AllOf = [reference] };
        }
    }

    private static bool IsNullable(PropertyInfo member, NullabilityInfoContext nullability)
        => Nullable.GetUnderlyingType(member.PropertyType) is not null
            || (!member.PropertyType.IsValueType && nullability.Create(member).ReadState == NullabilityState.Nullable);
}
