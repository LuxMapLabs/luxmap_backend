using System.Text.Json.Nodes;
using LuxMap.Modules.Statistics;
using LuxMap.Shared.Http;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

public sealed class ReportEmailOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(StatisticsController)
            || context.MethodInfo.Name != nameof(StatisticsController.SendReportEmailAsync)
            || operation.RequestBody is not OpenApiRequestBody { Content: { } content } body
            || !content.TryGetValue("multipart/form-data", out var multipart)
            || multipart.Schema is not OpenApiSchema { Properties: { } properties } schema) return;

        body.Required = true;
        schema.Required ??= new HashSet<string>();
        schema.Required.UnionWith(["file", "target"]);
        properties["target"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum = Enum.GetValues<ReportEmailTarget>().Select(value => (JsonNode)JsonValue.Create(WireEnum.Name(value))!).ToList(),
        };
        if (properties["note"] is OpenApiSchema note) note.MaxLength = 1000;
        if (properties["segment_id"] is OpenApiSchema segment) segment.MaxLength = 32;
        foreach (var bound in new[] { "from", "to" })
            if (properties[bound] is OpenApiSchema night) night.Format = "date";

        multipart.Encoding ??= new Dictionary<string, OpenApiEncoding>();
        multipart.Encoding["file"] = new OpenApiEncoding { ContentType = "application/pdf" };
        if (operation.Responses?["429"] is OpenApiResponse limited)
        {
            limited.Headers ??= new Dictionary<string, IOpenApiHeader>();
            limited.Headers["Retry-After"] = new OpenApiHeader
            {
                Description = "Seconds until the account can submit another report email request.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
            };
        }
    }
}
