using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Преобразует Category Gap горизонтальных Bar из пикселей в долю высоты категории Radzen.</summary>
public sealed class DashboardBarOptions : RadzenBarOptions
{
    [Parameter] public double? LegacyCategoryGap { get; set; }
    [Parameter] public double? PixelGap { get; set; }

    /// <summary>Следит за настройками редактора, а не за вычисленными значениями, чтобы не запускать цикл рендеров.</summary>
    protected override bool ShouldRefreshChart(ParameterView parameters) =>
        base.ShouldRefreshChart(parameters) ||
        DidParameterChange(parameters, nameof(LegacyCategoryGap), LegacyCategoryGap) ||
        DidParameterChange(parameters, nameof(PixelGap), PixelGap);

    /// <summary>Восстанавливает штатный режим Auto или ранее сохранённый зазор в долях.</summary>
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (PixelGap is null)
        {
            CategoryGap = LegacyCategoryGap;
            Margin = DashboardBarCategoryScale.BarMargin;
        }
    }

    /// <summary>Пересчитывает зазор по фактической вертикальной шкале категорий перед отрисовкой.</summary>
    internal void ApplyPixelGap(ScaleBase scale, double pixels, int slots)
    {
        var step = Math.Abs(scale.Scale(1, true) - scale.Scale(0, true));
        var layout = DashboardColumnOptions.ResolvePixelGap(step, pixels, slots);
        CategoryGap = layout.Gap;
        Margin = layout.Margin;
    }
}
