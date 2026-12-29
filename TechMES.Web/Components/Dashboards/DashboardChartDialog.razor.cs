using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Radzen;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Param;
using TechMES.Web.Clients;

namespace TechMES.Web.Components.Dashboards;

public partial class DashboardChartDialog : IDisposable
{
    [Inject] private DialogService Dialogs { get; set; } = default!;
    [Inject] private ParamApiClient ParamApi { get; set; } = default!;
    [Parameter, EditorRequired] public DashboardTile Tile { get; set; } = default!;

    private static readonly string[] PenColors = ["#4076ed", "#00a65a", "#e69500", "#e91e63", "#9263d9", "#00a8b5", "#795548", "#607d8b"];

    private static readonly string[] PenTypes = ["Line", "Area"];
    private static readonly DashboardPenLineStyle[] PenLineStyles = Enum.GetValues<DashboardPenLineStyle>();
    private static readonly DashboardAreaFill[] AreaFills = Enum.GetValues<DashboardAreaFill>();
    private static readonly DashboardAggregation[] ArchiveAggregations =
        [DashboardAggregation.Last, DashboardAggregation.Minimum, DashboardAggregation.Maximum, DashboardAggregation.Average];
    private static readonly DashboardAggregation[] BarAggregations = [DashboardAggregation.Runtime, .. ArchiveAggregations];
    private static readonly DashboardBarFill[] BarFills = Enum.GetValues<DashboardBarFill>();
    private static readonly DashboardBarLabelPosition[] BarLabelPositions = Enum.GetValues<DashboardBarLabelPosition>();

    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<PenInput> _pens = [];
    private readonly List<PlotRowInput> _rows = [];
    private DashboardChartKind _kind;
    private DashboardAggregation _aggregation;
    private int _plotPeriod = 5;
    private double? _plotMinimum, _plotMaximum;
    private bool _showLegend = true;
    private bool _autoTimeScale = true;
    private DashboardAreaFill? _areaFill;
    private bool _showDataLabels;
    private DashboardBandSettings _band = new();
    private double? _maxBandSize;
    private double? _bandGapPixels;
    private DashboardAreaFill SelectedAreaFill => _areaFill ?? DashboardPlot.DefaultAreaFill(_kind);
    private DashboardChartFamily SelectedFamily => DashboardChartCatalog.GetFamily(_kind);
    private DashboardPlotType PlotType => DashboardPlotTypes.Get(_kind);
    private bool IsArea => DashboardPlotTypes.IsArea(_kind);
    private bool IsTimeSeries => DashboardPlotTypes.IsTimeSeries(_kind);
    private bool IsStep => DashboardPlotTypes.IsStep(_kind);
    /// <summary>Использует общий макет настроек обоих направлений Waterfall.</summary>
    private bool IsWaterfall => DashboardSpecialOptions.IsWaterfall(_kind);
    /// <summary>Использует отдельный макет параметров Part-to-Whole.</summary>
    private bool IsPartToWhole => DashboardSpecialOptions.IsPartToWhole(_kind);
    /// <summary>Определяет стили с радиусами и углами вместо инверсии.</summary>
    private bool IsCircularPartToWhole => _kind is DashboardChartKind.Pie or DashboardChartKind.Donut;
    private bool IsBand => DashboardPlotTypes.IsBand(_kind);
    private bool IsColumn => DashboardPlotTypes.IsColumn(_kind);
    /// <summary>Подписывает числовую ось в соответствии с физической ориентацией графика.</summary>
    private string PlotScaleLabel => $"{(_autoTimeScale ? "Auto" : "Manual")} {(DashboardPlotTypes.IsBar(_kind) || _kind == DashboardChartKind.HorizontalWaterfall ? "X" : "Y")} axis";
    private string MaxBandSizeLabel => IsColumn ? "Max Width" : "Max Height";
    private bool IsSpecial => DashboardSpecialOptions.IsSpecial(_kind);
    private bool HasAutoScale => IsTimeSeries || IsBand || IsSpecial && PlotType.HasScale && !PlotType.IsGauge;
    private bool UsesHistory => DashboardSpecialOptions.UsesHistory(_kind);
    private bool SupportsRuntime => DashboardSpecialOptions.SupportsRuntime(_kind);
    private readonly Dictionary<string, string> _specialValues = new();

    /// <summary>Получает значение настройки текущего стиля с учётом сохранённого черновика.</summary>
    private string SpecialValue(DashboardSpecialOption option)
    {
        if (IsWaterfall && option.Key == "Grid")
            return bool.TrueString;
        var value = _specialValues.GetValueOrDefault(option.Key, option.Default);
        return option.Key == "LabelPosition" ? DashboardSpecialOptions.NormalizeLabelPosition(_kind, value) : value;
    }

    /// <summary>Запоминает изменённый параметр в черновике до сохранения страницы.</summary>
    private void SetSpecial(DashboardSpecialOption option, string value) => _specialValues[option.Key] = value;

    /// <summary>Собирает только настройки, применимые к текущему стилю.</summary>
    private DashboardSpecialSettings GetSpecial() => new(DashboardSpecialOptions.For(_kind).ToDictionary(option => option.Key, SpecialValue));

    private bool IsRuntime => SupportsRuntime && _aggregation == DashboardAggregation.Runtime;
    private bool ShowPlotLegend => !IsSpecial && PlotType.HasScale && !PlotType.IsGauge ||
        IsSpecial && DashboardSpecialOptions.For(_kind).Any(option => option.Key == "Legend") ||
        _kind is DashboardChartKind.Pie or DashboardChartKind.Donut or DashboardChartKind.Funnel or DashboardChartKind.Pyramid or
        DashboardChartKind.Radar or DashboardChartKind.RadarColumn;
    private bool SupportsRowColor => _kind is not (
        DashboardChartKind.Heatmap or DashboardChartKind.Contour or DashboardChartKind.Waterfall or
        DashboardChartKind.HorizontalWaterfall or DashboardChartKind.Sankey or DashboardChartKind.Radar or DashboardChartKind.RadarColumn or
        DashboardChartKind.Candlestick or DashboardChartKind.Ohlc);

    private readonly List<string> _checkResults = [];
    private string _title = "";
    private string? _error;
    private int _periodMinutes;
    private bool _autoScale, _hideHistoryControls, _hideTrendlines, _checking;
    private double? _minimum, _maximum;

    /// <summary>Переносит настройки сохранённой плитки в черновик диалога.</summary>
    protected override void OnInitialized()
    {
        _title = Tile.Title;
        _periodMinutes = Tile.Trend.PeriodMinutes;
        _autoScale = Tile.Trend.AutoScale;
        _hideHistoryControls = Tile.Trend.HideHistoryControls;
        _hideTrendlines = Tile.Trend.HideTrendlines;
        _minimum = Tile.Trend.Minimum;
        _maximum = Tile.Trend.Maximum;
        _pens.AddRange(Tile.Trend.Pens.Select(pen => new PenInput(pen)));
        _kind = Tile.Kind;

        if (Tile.Plot is { } plot)
        {
            if (plot.Special?.Values is { } values)
                foreach (var (key, value) in values) _specialValues[key] = value;
            _plotPeriod = plot.PeriodMinutes;
            _aggregation = plot.Aggregation;
            _plotMinimum = plot.Minimum;
            _plotMaximum = plot.Maximum;
            _autoTimeScale = plot.Minimum is null && plot.Maximum is null;
            _showLegend = plot.ShowLegend;
            _areaFill = plot.AreaFill;
            _showDataLabels = plot.ShowDataLabels;
            _band = plot.GetBandSettings(_kind) ?? new();
            _maxBandSize = IsColumn ? plot.Column?.MaxWidth : plot.Bar?.MaxHeight;
            _bandGapPixels = _band.CategoryGapPixels;
            foreach (var row in plot.Rows)
            {
                var input = new PlotRowInput(row.Color)
                {
                    Label = row.Label,
                    Group = row.Group,
                    Summary = row.Summary,
                    Unit = row.Unit ?? "",
                    LineStyle = row.LineStyle,
                    Smooth = row.Smooth
                };
                foreach (var (field, tag) in PlotType.Fields.Zip(row.Tags))
                    input.Tags[field] = tag;

                _rows.Add(input);
            }
        }

        ChangeKind();
    }

    /// <summary>Заполняет начальные границы ручного масштаба, если пользователь ещё их не вводил.</summary>
    private void SetTimeScale()
    {
        if (_autoTimeScale)
            return;

        _plotMinimum ??= _kind == DashboardChartKind.NegativeStackedBar ? -100 : 0;
        _plotMaximum ??= 100;
    }

    /// <summary>Запоминает пиксельный отступ Bar/Column и отменяет прежнюю настройку в долях.</summary>
    private void SetBandGap(double? pixels)
    {
        _bandGapPixels = pixels;
        _band = _band with { CategoryGap = null };
    }

    /// <summary>Добавляет перо тренда со следующим цветом из палитры.</summary>
    private void AddPen() =>
        _pens.Add(new PenInput(new DashboardPen("", "", PenColors[_pens.Count], false)));

    /// <summary>Выбирает конкретный вариант из Type или Style и обновляет поля диалога.</summary>
    private void SelectKind(DashboardChartKind kind)
    {
        // При выборе двустороннего стиля не переносим положительную ручную шкалу,
        // которая скрыла бы отрицательные значения.
        if (kind == DashboardChartKind.NegativeStackedBar && _plotMinimum >= 0)
        {
            _plotMinimum = _plotMaximum = null;
            _autoTimeScale = true;
        }

        // Сохраняем общие настройки при переключении направления Waterfall или стиля Part-to-Whole.
        if (_kind != kind && !(IsWaterfall && DashboardSpecialOptions.IsWaterfall(kind)) &&
            !(IsPartToWhole && DashboardSpecialOptions.IsPartToWhole(kind)))
            _specialValues.Clear();
        _kind = kind;
        ChangeKind();
    }

    /// <summary>Подготавливает поля выбранного графика и сбрасывает результаты прежней проверки.</summary>
    private void ChangeKind()
    {
        _error = null;
        _checkResults.Clear();
        if (!SupportsRuntime && _aggregation == DashboardAggregation.Runtime)
            _aggregation = DashboardAggregation.Last;

        if (_kind == DashboardChartKind.Trend)
            return;

        if (_rows.Count == 0)
            AddRow();

        if (PlotType.IsGauge)
        {
            _plotMinimum ??= 0;
            _plotMaximum ??= 100;
        }

        foreach (var row in _rows)
        {
            foreach (var field in PlotType.Fields)
                row.Tags.TryAdd(field, "");
        }
    }

    /// <summary>Добавляет строку с полями привязки тегов для выбранного типа графика.</summary>
    private void AddRow()
    {
        var row = new PlotRowInput(PenColors[_rows.Count % PenColors.Length]);
        foreach (var field in PlotType.Fields)
            row.Tags.Add(field, "");

        _rows.Add(row);
    }

    /// <summary>Собирает плитку из полей диалога, включая видимость элементов тренда.</summary>
    internal DashboardTile GetDraft() => Tile with
    {
        Title = _title.Trim(),
        Kind = _kind,
        Plot = _kind == DashboardChartKind.Trend ? null : GetPlot(),
        Trend = new DashboardTrend(_periodMinutes, _autoScale, _minimum, _maximum,
            _pens.Select(pen => new DashboardPen(pen.Tag.Trim(), pen.Label.Trim(), pen.Color, pen.Type == "Area")
            {
                Unit = pen.Unit.Trim(),
                LineStyle = pen.LineStyle,
                Smooth = pen.Smooth
            }).ToArray())
        {
            HideHistoryControls = _hideHistoryControls,
            HideTrendlines = _hideTrendlines
        }
    };

    /// <summary>Сохраняет поля и шкалу, которые поддерживает выбранный тип графика.</summary>
    private DashboardPlot GetPlot() => new(_plotPeriod, _aggregation,
        PlotType.HasScale && (!HasAutoScale || !_autoTimeScale) ? _plotMinimum : null,
        PlotType.HasScale && (!HasAutoScale || !_autoTimeScale) ? _plotMaximum : null,
        _showLegend,
        _rows.Take(PlotType.IsGauge ? 1 : _rows.Count).Select(row => new DashboardPlotRow(
            row.Label.Trim(), row.Group.Trim(), row.Color, PlotType.Fields.Select(field => row.Tags[field].Trim()).ToArray(),
            PlotType.HasSummary && row.Summary)
        {
            Unit = row.Unit.Trim(),
            LineStyle = UsesHistory || _kind == DashboardChartKind.HighLow ? row.LineStyle : DashboardPenLineStyle.Solid,
            Smooth = UsesHistory && !IsStep && row.Smooth
        }).ToArray())
    {
        AreaFill = IsArea ? _areaFill : null,
        ShowDataLabels = (IsTimeSeries || IsBand || DashboardSpecialOptions.SupportsLabels(_kind)) && _showDataLabels,
        Special = IsSpecial ? GetSpecial() : null,
        Bar = DashboardPlotTypes.IsBar(_kind) ? new DashboardBarSettings
        {
            Legend = _band.Legend.Trim(), Fill = _band.Fill, LabelPosition = _band.LabelPosition,
            CategoryGap = _bandGapPixels is null ? _band.CategoryGap : null, CategoryGapPixels = _bandGapPixels, MaxHeight = _maxBandSize
        } : null,
        Column = IsColumn ? new DashboardColumnSettings
        {
            Legend = _band.Legend.Trim(), Fill = _band.Fill, LabelPosition = _band.LabelPosition,
            CategoryGap = _bandGapPixels is null ? _band.CategoryGap : null, CategoryGapPixels = _bandGapPixels, MaxWidth = _maxBandSize
        } : null
    };

    /// <summary>Проверяет плитку и возвращает настройки в черновик страницы.</summary>
    private void Save()
    {
        var draft = GetDraft();
        _error = DashboardPageValidation.ValidateChart(draft);
        if (_error is null)
            Dialogs.Close(draft);
    }

    /// <summary>Проверяет привязки тегов через Runtime и пробует прочитать архивные точки.</summary>
    private async Task CheckAsync()
    {
        var draft = GetDraft();
        _checkResults.Clear();
        _error = DashboardPageValidation.ValidateChart(draft);
        if (_error is not null)
            return;

        _checking = true;
        var ct = _lifetime.Token;

        try
        {
            // Проверяем числовой тег тем же вызовом, что и Calculations.
            var runtime = draft.Plot?.Aggregation == DashboardAggregation.Runtime;
            var now = DateTime.UtcNow;
            var to = DashboardPlotView.RoundTime(now, UsesHistory ? TimeSpan.TicksPerSecond * 5 : TimeSpan.TicksPerMinute);
            var minutes = UsesHistory ? draft.Plot!.PeriodMinutes : Math.Min(5, draft.Plot?.PeriodMinutes ?? draft.Trend.PeriodMinutes);
            var from = to.AddMinutes(-minutes);
            var tags = draft.Plot is { } plot
                ? plot.Rows.SelectMany(row => row.Tags).Distinct(StringComparer.OrdinalIgnoreCase)
                : draft.Trend.Pens.Select(pen => pen.Tag);
            var route = new TagTrendRoute();

            foreach (var tag in tags)
            {
                var check = await ParamApi.CheckNumericTagAsync(new ParamTagCheckRequest
                {
                    TagName = tag,
                    RequireTrend = !runtime
                }, ct);
                if (!check.Found)
                {
                    _checkResults.Add($"{tag}: {check.Message ?? (runtime ? "Numeric tag check failed." : "Trend tag check failed.")}");
                    continue;
                }

                if (runtime)
                {
                    var value = check.CurrentValue is double number && double.IsFinite(number)
                        ? ChartOptions.Value.FormatValue(number) : "No numeric value";
                    _checkResults.Add($"{tag}: {value}. {check.Message}");
                    continue;
                }

                var history = await ParamApi.GetTagTrendAsync(tag, from, to, route, ct, shareRead: true);
                var period = UsesHistory ? "minutes" : "complete minutes";
                var message = history.Points.Count > 0
                    ? $"{history.Points.Count} archive samples in the last {minutes} {period}."
                    : history.Message ?? "No archive samples in the check period.";
                if (UsesHistory && history.Points.Count == 1)
                    message += IsArea ? " Extend the archive period to draw an area." : " Extend the archive period to draw a line.";
                _checkResults.Add($"{tag}: {message}");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Закрытие диалога отменяет оставшиеся проверки.
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            _error = IsRuntime ? "The numeric tag check could not reach Runtime. Try again."
                : "The trend check could not reach Runtime or the archive. Try again.";
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>Отменяет незавершённый Check при закрытии диалога.</summary>
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private sealed class PlotRowInput(string color)
    {
        public string Label { get; set; } = "";
        public string Group { get; set; } = "";
        public string Color { get; set; } = color;
        public bool Summary { get; set; }
        public string Unit { get; set; } = "";
        public DashboardPenLineStyle LineStyle { get; set; }
        public bool Smooth { get; set; }
        public Dictionary<string, string> Tags { get; } = [];
    }

    private sealed class PenInput(DashboardPen pen)
    {
        public string Tag { get; set; } = pen.Tag;
        public string Label { get; set; } = pen.Label;
        public string Unit { get; set; } = pen.Unit ?? "";
        public string Color { get; set; } = pen.Color;
        public string Type { get; set; } = pen.Area ? "Area" : "Line";
        public DashboardPenLineStyle LineStyle { get; set; } = pen.LineStyle;
        public bool Smooth { get; set; } = pen.Smooth;
    }
}
