using LuxMap.Modules.Assets.Import;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LuxMap.Api.OpenApi;

/// <summary>Publishes the workbook validation rules clients must surface before confirmation.</summary>
public sealed class AssetWorkbookReviewOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(AssetImportController)) return;
        if (context.MethodInfo.Name == nameof(AssetImportController.PreviewWorkbookAsync))
            operation.Description = "Pole height_m and cross_section_size_mm require Excel Number cells, not text such as 8.50. "
                + "Numeric 8.50 equals stored 8.5. Errors identify sheet, row and field. "
                + "Fixture manufacturer (Nhà sản xuất) is optional, trimmed, at most 128 characters. Missing/blank preserves an existing value. "
                + "The effective pole state combines nonblank workbook values with stored values. "
                + "material and cross_section_shape are optional free text, trimmed, max 128 characters. Missing/blank preserves existing values. "
                + "Dimensions may be blank; note is a location/field note, required for a new pole without GPS.";
        if (context.MethodInfo.Name == nameof(AssetImportController.CommitWorkbookAsync))
            operation.Description = "Commits reviewed free-text pole properties; no separate other fields or measurement description is required. "
                + "Earlier preview versions must be recreated (409 IMPORT_PREVIEW_STALE).";
    }
}
