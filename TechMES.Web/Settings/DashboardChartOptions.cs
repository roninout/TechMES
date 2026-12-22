using System.Globalization;

namespace TechMES.Web.Settings;

public sealed class DashboardChartOptions
{
    public const string SectionName = "Pages";

    public int ChartDecimalPlaces { get; set; } = 2;

    public string NumberPattern => ChartDecimalPlaces == 0 ? "0" : "0." + new string('#', ChartDecimalPlaces);
    public string CompositeFormat => "{0:" + NumberPattern + "}";

    /// <summary>Форматирует подписи и подсказки, сохраняя исходную точность данных.</summary>
    public string FormatValue(double value) => value.ToString(NumberPattern, CultureInfo.InvariantCulture);
}
