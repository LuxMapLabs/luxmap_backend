using LuxMap.Modules.Citizen;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>Documents the multipart fields read directly from the form so empty parts retain their photo position.</summary>
public sealed class CitizenPhotoMetadataOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(PublicController) || context.MethodInfo.Name != nameof(PublicController.SubmitAsync))
            return;
        if (operation.RequestBody is not OpenApiRequestBody { Content: { } content }
            || !content.TryGetValue("multipart/form-data", out var multipart)
            || multipart.Schema is not OpenApiSchema { Properties: { } properties }) return;

        multipart.Encoding ??= new Dictionary<string, OpenApiEncoding>();
        AddField(PublicReportInput.PhotoLatField, "WGS 84 latitude (−90 to 90) with a decimal point. Supply together with photo_lng.");
        AddField(PublicReportInput.PhotoLngField, "WGS 84 longitude (−180 to 180) with a decimal point. Supply together with photo_lat.");
        AddField(PublicReportInput.PhotoTakenAtField, "Client-supplied capture time. ISO 8601 with Z or an explicit offset.");

        void AddField(string name, string description)
        {
            properties[name] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Description = $"{description} If supplied, repeat the key once per photo in upload order, with empty parts for missing values.",
                Items = new OpenApiSchema { Type = JsonSchemaType.String },
            };
            multipart.Encoding[name] = new OpenApiEncoding { Style = ParameterStyle.Form, Explode = true };
        }
    }
}
