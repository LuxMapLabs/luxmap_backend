using System.Text.Json.Nodes;
using LuxMap.Modules.Assets.Maintenance;
using LuxMap.Modules.Assets.Entities;
using LuxMap.Shared.Http;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>Describe only Run C's new routes/shapes; generated JSON remains owner-exported.</summary>
public sealed class AssetMaintenanceOpenApiFilter : IOperationFilter, ISchemaFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(AssetMaintenanceController)) return;
        var history = context.MethodInfo.Name == nameof(AssetMaintenanceController.HistoryAsync);
        var due = context.MethodInfo.Name == nameof(AssetMaintenanceController.DueAsync);
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            if (parameter.Name == "asset_kind") parameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. Enum.GetValues<MaintenanceAssetKind>().Where(k => !due || k != MaintenanceAssetKind.Pole).Select(k => JsonValue.Create(WireEnum.Name(k))!)],
            };
            if (parameter.Name == "maintenanceId") parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Pattern = "^AMT-[0-9]{6,}$" };
            if (parameter.Name == "status") parameter.Description = "CSV unknown,upcoming,due,overdue; defaults to due,overdue. The due date uses the last visit's local date or, before the first visit, install_date. Status is unknown when the base date or interval is missing.";
            if (parameter.Name == "data_source") parameter.Description = "CSV field,public_imagery,calibration_rig,simulated; filters before count/page. Nodes only use calibration_rig or simulated.";
            if (parameter.Name == "asset_id") parameter.Description = "Requires asset_kind. A typed cabinet/node ID for due queries; history also accepts a pole ID.";
            if (parameter.Name == "sort") parameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. (history ? new[] { "performed_at", "-performed_at", "created_at", "-created_at" }
                    : new[] { "next_maintenance_due", "-next_maintenance_due", "last_maintained_at", "-last_maintained_at" }).Select(s => JsonValue.Create(s)!)],
                Default = JsonValue.Create(history ? "-performed_at" : "next_maintenance_due"),
            };
        }
        if (!history && !due) return;
        operation.Parameters ??= [];
        foreach (var parameter in operation.Parameters.Where(p => p.Name is "page" or "page_size" or "Page" or "PageSize").ToArray()) operation.Parameters.Remove(parameter);
        foreach (var (name, value) in new[] { ("page", 1), ("page_size", 50) }) operation.Parameters.Add(new OpenApiParameter
        {
            Name = name, In = ParameterLocation.Query, Description = "Pagination; out-of-range values are clamped.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32", Minimum = "1", Maximum = name == "page_size" ? "200" : null, Default = JsonValue.Create(value) },
        });
    }

    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema { Properties: { } properties } concrete) return;
        if (context.Type == typeof(AssetMaintenanceItem) && properties["maintenance_id"] is OpenApiSchema id) id.Pattern = "^AMT-[0-9]{6,}$";
        if (context.Type == typeof(CreateAssetMaintenanceRequest))
        {
            concrete.AdditionalPropertiesAllowed = false;
            if (properties["note"] is OpenApiSchema note) { note.MinLength = 1; note.MaxLength = 2000; note.Description = "Trimmed nonblank maintenance note; immutable after recording."; }
        }
        // Bridge node requests keep their published closed shape: the extension-data bag only exists to refuse
        // inventory register keys (D-5) and is not an invitation to send arbitrary fields.
        if (context.Type.DeclaringType == typeof(LuxMap.Modules.IOT.IotDiagnosticsController)
            && context.Type.Name is "RegisterNodeRequest" or "UpdateNodeRequest")
        {
            concrete.AdditionalProperties = null;
            concrete.AdditionalPropertiesAllowed = false;
        }
        // A detached or deleted node has no position or current source; the schema must say so or typed clients fail on it.
        if (typeof(MaintenanceTargetDetails).IsAssignableFrom(context.Type))
            foreach (var name in new[] { "location", "data_source" })
                if (properties.TryGetValue(name, out var declared) && declared is OpenApiSchemaReference reference)
                    properties[name] = new OpenApiSchema { Type = (name == "location" ? JsonSchemaType.Object : JsonSchemaType.String) | JsonSchemaType.Null, AllOf = [reference] };
        if (context.Type == typeof(MaintenanceDueItem) && properties["location"] is OpenApiSchemaReference location)
            properties["location"] = new OpenApiSchema { Type = JsonSchemaType.Object | JsonSchemaType.Null, AllOf = [location] };
        if (context.Type == typeof(MaintenanceDueItem))
            properties["asset_kind"] = new OpenApiSchema { Type = JsonSchemaType.String, Enum = [JsonValue.Create("cabinet")!, JsonValue.Create("iot_node")!] };
        if (context.Type == typeof(LuxMap.Modules.Assets.Crud.PoleListItem) || context.Type == typeof(LuxMap.Modules.Map.Features.PoleMapDetail))
            properties["last_maintenance_source"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String | JsonSchemaType.Null,
                Enum = [JsonValue.Create("repair")!, JsonValue.Create("maintenance")!, null!],
                Description = "Later of the caller-visible completed repair and MAX pole maintenance performed_at. Repair wins equal timestamps; null without either source.",
            };
    }
}
