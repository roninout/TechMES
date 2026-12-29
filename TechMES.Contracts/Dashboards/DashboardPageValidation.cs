namespace TechMES.Contracts.Dashboards;

public static class DashboardPageValidation
{
    /// <summary>Проверяет заголовок, ревизию и расположение плиток на сетке.</summary>
    public static string? Validate(DashboardPage? page)
    {
        if (page is null || page.Id == Guid.Empty || page.Revision < 0)
            return "Invalid page identity or revision.";

        if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 120)
            return "Enter a page name (up to 120 characters).";

        if (page.Tiles is null || page.Tiles.Length > DashboardPage.MaxTiles)
            return $"A page supports up to {DashboardPage.MaxTiles} charts.";

        if (page.Grid is not { } grid || !grid.IsValid())
            return "Invalid dashboard grid size.";

        var ids = new HashSet<Guid>();
        var occupied = new bool[grid.Columns, grid.Rows];

        foreach (var tile in page.Tiles)
        {
            if (tile is null || tile.Id == Guid.Empty || !ids.Add(tile.Id) || !FitsGrid(tile, grid))
                return "Invalid chart position, size, or identity.";

            if (ValidateChart(tile) is { } error)
                return $"{tile.Title}: {error}";

            for (var y = tile.Y; y < tile.Y + tile.Height; y++)
            {
                for (var x = tile.X; x < tile.X + tile.Width; x++)
                {
                    if (occupied[x, y])
                        return "Chart tiles cannot overlap.";

                    occupied[x, y] = true;
                }
            }
        }

        return null;
    }

    /// <summary>Проверяет настройки плитки по правилам выбранного типа графика.</summary>
    public static string? ValidateChart(DashboardTile tile)
    {
        if (string.IsNullOrWhiteSpace(tile.Title) || tile.Title.Length > 120)
            return "Enter a chart title (up to 120 characters).";

        if (!Enum.IsDefined(tile.Kind))
            return "Unknown chart type.";

        if (tile.Kind != DashboardChartKind.Trend)
            return ValidatePlot(tile.Kind, tile.Plot);

        var trend = tile.Trend;
        if (trend is null || trend.PeriodMinutes is < 1 or > DashboardTrend.MaxPeriodMinutes)
            return $"Enter a period from 1 to {DashboardTrend.MaxPeriodMinutes} minutes.";

        if (!trend.AutoScale && !ValidScale(trend.Minimum, trend.Maximum, required: true))
        {
            return "Enter a finite minimum and maximum. The maximum must exceed the minimum.";
        }

        if (trend.Pens is null || trend.Pens.Length is < 1 or > DashboardTrend.MaxPens)
            return $"Add between 1 and {DashboardTrend.MaxPens} trend tags.";

        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pen in trend.Pens)
        {
            if (pen is null || string.IsNullOrWhiteSpace(pen.Tag) || pen.Tag.Length > 256 || !tags.Add(pen.Tag.Trim()))
                return "Enter unique tag names (up to 256 characters each).";

            if (pen.Label is null || pen.Label.Length > 120 ||
                !IsColor(pen.Color))
            {
                return "Enter a valid pen label and color.";
            }

            if (pen.Unit is null || pen.Unit.Length > DashboardPen.MaxUnitLength)
                return $"Enter a pen unit up to {DashboardPen.MaxUnitLength} characters.";

            if (!Enum.IsDefined(pen.LineStyle))
                return "Choose a valid pen line style.";
        }

        return null;
    }

    /// <summary>Проверяет состав рядов, привязки тегов и шкалу графика.</summary>
    private static string? ValidatePlot(DashboardChartKind kind, DashboardPlot? plot)
    {
        var type = DashboardPlotTypes.Get(kind);
        var isTimeSeries = DashboardPlotTypes.IsTimeSeries(kind);
        var isBand = DashboardPlotTypes.IsBand(kind);
        if (plot is null || !Enum.IsDefined(plot.Aggregation))
            return "Choose a value source.";

        if (plot.Aggregation == DashboardAggregation.Runtime)
        {
            if (!DashboardSpecialOptions.SupportsRuntime(kind))
                return "RunTime is not available for this historical chart.";
        }
        else if (plot.PeriodMinutes is < 1 or > 60)
        {
            return "Enter an archive period from 1 to 60 minutes.";
        }

        if (isBand && plot.GetBandSettings(kind) is { } bars)
        {
            if (bars.Legend is null || bars.Legend.Length > 120 ||
                !Enum.IsDefined(bars.Fill) || !Enum.IsDefined(bars.LabelPosition))
            {
                return "Enter a legend up to 120 characters and choose a valid fill and label position.";
            }

            var maxSize = DashboardPlotTypes.IsColumn(kind) ? plot.Column?.MaxWidth : plot.Bar?.MaxHeight;
            if (maxSize is double size && (!double.IsFinite(size) || size < 0) ||
                bars.CategoryGap is double gap && (!double.IsFinite(gap) || gap < 0 || gap > 1))
            {
                return "Enter a nonnegative maximum size and a category gap from 0 to 1.";
            }

            if (DashboardPlotTypes.IsColumn(kind) && plot.Column?.CategoryGapPixels is double pixels &&
                (!double.IsFinite(pixels) || pixels < 0))
            {
                return "Enter a nonnegative category gap in pixels.";
            }
        }

        if (DashboardSpecialOptions.IsSpecial(kind) && DashboardSpecialOptions.Validate(kind, plot.Special) is { } specialError)
            return specialError;

        if (DashboardPlotTypes.IsArea(kind) && plot.AreaFill is { } fill && !Enum.IsDefined(fill))
            return "Choose a valid area fill.";

        if (plot.Rows is null || plot.Rows.Length is < 1 or > DashboardPlot.MaxRows ||
            (type.IsGauge && plot.Rows.Length != 1))
        {
            return type.IsGauge ? "A gauge requires exactly one value." : $"Add 1 to {DashboardPlot.MaxRows} data rows.";
        }

        if (!ValidScale(plot.Minimum, plot.Maximum, type.IsGauge))
            return "Enter a finite minimum and maximum. The maximum must exceed the minimum.";

        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in plot.Rows)
        {
            if (row is null || row.Label is null || row.Label.Length > 120 || !isTimeSeries && string.IsNullOrWhiteSpace(row.Label) ||
                row.Group is null || row.Group.Length > 120 || !IsColor(row.Color) ||
                row.Tags is null || row.Tags.Length != type.Fields.Length)
            {
                return "Enter a label, a valid color, and the fields required by this chart.";
            }

            if ((isTimeSeries || isBand || DashboardSpecialOptions.IsSpecial(kind)) && (row.Unit is null || row.Unit.Length > DashboardPen.MaxUnitLength))
                return $"Enter a pen unit up to {DashboardPen.MaxUnitLength} characters.";

            if ((DashboardSpecialOptions.UsesHistory(kind) || kind == DashboardChartKind.HighLow) && !Enum.IsDefined(row.LineStyle))
                return "Choose a valid pen line style.";

            if (kind == DashboardChartKind.Sankey &&
                (string.IsNullOrWhiteSpace(row.Group) || row.Label.Trim().Equals(row.Group.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return "Every Sankey link requires distinct source and target nodes.";
            }

            foreach (var tag in row.Tags)
            {
                if (string.IsNullOrWhiteSpace(tag) || tag.Length > 256)
                    return "Enter one tag for each data field (up to 256 characters).";

                tags.Add(tag.Trim());
            }
        }

        return tags.Count <= DashboardPlot.MaxTags ? null : $"A chart supports up to {DashboardPlot.MaxTags} distinct tags.";
    }

    /// <summary>Проверяет порядок конечных границ или допускает автоматическую шкалу.</summary>
    private static bool ValidScale(double? minimum, double? maximum, bool required) =>
        !required && minimum is null && maximum is null ||
        minimum is double min && maximum is double max && double.IsFinite(min) && double.IsFinite(max) && min < max;

    /// <summary>Проверяет формат #RRGGBB или #RRGGBBAA.</summary>
    private static bool IsColor(string? color) =>
        color is { Length: 7 or 9 } && color[0] == '#' && color.AsSpan(1).ContainsOnlyHexDigits();

    /// <summary>Проверяет минимальный размер плитки и её границы в сетке.</summary>
    private static bool FitsGrid(DashboardTile tile, DashboardGridSettings grid) =>
        tile.Width >= DashboardTile.MinimumWidth && tile.Width <= grid.Columns &&
        tile.Height >= DashboardTile.MinimumHeight && tile.Height <= grid.Rows &&
        tile.X >= 0 && tile.X <= grid.Columns - tile.Width &&
        tile.Y >= 0 && tile.Y <= grid.Rows - tile.Height;

    /// <summary>Проверяет каждый символ RGB или RGBA без выделения новой строки.</summary>
    private static bool ContainsOnlyHexDigits(this ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (!char.IsAsciiHexDigit(character))
                return false;
        }

        return true;
    }
}
