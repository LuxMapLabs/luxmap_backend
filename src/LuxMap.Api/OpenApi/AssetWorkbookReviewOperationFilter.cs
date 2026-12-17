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
                + "cross_section_shape=other with a size requires note describing how it was measured, even when GPS exists. "
                + "material_other and cross_section_shape_other are optional trimmed custom labels (max 128), only for other. Standard choices clear old labels; labels do not replace the measurement note.";
        if (context.MethodInfo.Name == nameof(AssetImportController.CommitWorkbookAsync))
            operation.Description = "Rechecks the measurement note required by cross_section_shape=other with a size before saving. "
                + "Earlier preview versions must be recreated (409 IMPORT_PREVIEW_STALE). "
                + "An invalid required note returns 400 VALIDATION_FAILED with details.field=note.";
    }
}
