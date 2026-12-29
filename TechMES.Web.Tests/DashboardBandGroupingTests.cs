using TechMES.Contracts.Dashboards;
using TechMES.Web.Components.Dashboards;

namespace TechMES.Web.Tests;

/// <summary>Проверяет распределение категорий и расчёт геометрии Column/Bar.</summary>
public sealed class DashboardBandGroupingTests
{
    /// <summary>Воспроизводит шесть перьев со скриншота: два последних имеют одинаковую категорию и легенду.</summary>
    [Fact]
    public void DuplicateCategoryAndLegendUseDistinctSeries()
    {
        DashboardPlotPoint[] points =
        [
            Point("F01", "F01.VGA01", "#4076ed"),
            Point("F01", "F02.VGA01", "#00a65a"),
            Point("F02", "F03.VGA01", "#e69500"),
            Point("F02", "F04.VGA01", "#e91e63"),
            Point("F03", "F04.VGA01", "#9263d9"),
            Point("F03", "F04.VGA01", "#00a8b5")
        ];
        var groups = DashboardBandGroups.Build(points, "").ToArray();

        Assert.Equal(5, groups.Length);
        Assert.All(groups, group => Assert.Equal(group.Points.Length, group.Points.Select(point => point.Label).Distinct().Count()));
        var f03 = groups.Where(group => group.Points.Any(point => point.Label == "F03")).ToArray();
        Assert.Equal(2, f03.Length);
        Assert.All(f03, group => Assert.Equal("F04.VGA01", group.Legend));
        Assert.Same(points[4], f03[0].Points.Single(point => point.Label == "F03"));
        Assert.Same(points[5], f03[1].Points.Single(point => point.Label == "F03"));
        Assert.Equal(points.Length, groups.Sum(group => group.Points.Length));
    }

    /// <summary>Повторения без имени легенды тоже разделяются, а остальные категории используют общий ряд.</summary>
    [Theory]
    [InlineData("", "Values")]
    [InlineData("Default", "Default")]
    public void DefaultLegendUsesAsManySeriesAsRequired(string defaultLegend, string expected)
    {
        var first = Point("F01", "", "#4076ed");
        var second = Point("F01", "", "#e69500");
        var third = Point("F02", "", "#9263d9");
        var groups = DashboardBandGroups.Build([first, second, third], defaultLegend).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.All(groups, group => Assert.Equal(expected, group.Legend));
        Assert.Equal(new[] { first, third }, groups[0].Points);
        Assert.Equal(new[] { second }, groups[1].Points);
    }

    /// <summary>Зазор сохраняет размер в пикселях при изменении ширины; слишком узкие полосы не дают отрицательную ширину.</summary>
    [Theory]
    [InlineData(100, 20, 2, .2, 10)]
    [InlineData(200, 20, 2, .1, 10)]
    [InlineData(100, 0, 1, 0, 10)]
    [InlineData(15, 30, 6, .6, 0)]
    [InlineData(3, 10, 6, 0, 0)]
    public void PixelGapIsConvertedToAvailableBand(double step, double pixels, int slots,
        double expectedGap, double expectedMargin)
    {
        var (gap, margin) = DashboardColumnOptions.ResolvePixelGap(step, pixels, slots);
        Assert.Equal(expectedGap, gap, 8);
        Assert.Equal(expectedMargin, margin, 8);
        var width = (step * (1 - gap) - margin * (slots - 1)) / slots;
        Assert.True(width > 0);
    }

    /// <summary>Создаёт тестовую точку с заданными категорией, легендой и цветом.</summary>
    private static DashboardPlotPoint Point(string category, string legend, string color) =>
        new(new DashboardPlotRow(category, legend, color, ["TAG"], false), [42d]);
}
