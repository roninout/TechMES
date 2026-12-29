using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Param;
using TechMES.Web.Clients;

namespace TechMES.Web.Components.Dashboards;

public partial class DashboardPlotView : IAsyncDisposable
{
    [Inject] private ParamApiClient ParamApi { get; set; } = default!;

    [Parameter, EditorRequired] public DashboardChartKind Kind { get; set; }
    [Parameter, EditorRequired] public DashboardPlot Settings { get; set; } = default!;

    private const int RuntimeRefreshSeconds = 5;
    private const string ChartStyle = "width:100%; height:100%; min-height:180px;";
    private readonly CancellationTokenSource _lifetime = new();
    private DashboardPlotPoint[] _points = [];
    private DashboardColumnOptions? _columnOptions;
    private DashboardBarOptions? _barOptions;
    private readonly Dictionary<string, string> _runtimeAliases = new(StringComparer.OrdinalIgnoreCase);
    private string? _status;
    private Task? _polling;
    private bool _loading;
    private bool IsBar => DashboardPlotTypes.IsBar(Kind);
    private bool IsColumn => DashboardPlotTypes.IsColumn(Kind);
    private bool IsBand => DashboardPlotTypes.IsBand(Kind);
    private bool UsesHistory => DashboardSpecialOptions.UsesHistory(Kind);
    private bool IsRuntime => DashboardSpecialOptions.SupportsRuntime(Kind) && Settings.Aggregation == DashboardAggregation.Runtime;
    private double ScaleMinimum => Settings.Minimum ?? 0;
    private double ScaleMaximum => Settings.Maximum ?? 100;

    /// <summary>Загружает данные графика и запускает периодическое обновление.</summary>
    protected override async Task OnInitializedAsync()
    {
        var token = _lifetime.Token;
        await LoadAsync(token);
        if (!token.IsCancellationRequested)
            _polling = PollAsync(token);
    }

    /// <summary>Обновляет текущие значения или архив по интервалу выбранного типа.</summary>
    private async Task PollAsync(CancellationToken ct)
    {
        var interval = IsRuntime ? TimeSpan.FromSeconds(RuntimeRefreshSeconds)
            : UsesHistory ? TimeSpan.FromSeconds(TimeSeriesRefreshSeconds) : TimeSpan.FromMinutes(1);
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await InvokeAsync(async () =>
                {
                    if (_timeSeriesZoomed)
                        return;

                    await LoadAsync(ct);
                    if (!ct.IsCancellationRequested)
                        StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Закрытая плитка больше не обновляется.
        }
    }

    /// <summary>Обновляет значения выбранного источника и обрабатывает сбои чтения.</summary>
    private async Task LoadAsync(CancellationToken ct)
    {
        if (_loading)
            return;

        _loading = true;
        try
        {
            if (UsesHistory)
                await LoadTimeSeriesAsync(ct);
            else if (IsRuntime)
                await LoadRuntimeAsync(ct);
            else
                await LoadSnapshotAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Результат после удаления плитки не публикуется.
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            var source = IsRuntime ? "RunTime" : "Archive";
            _status = _points.Length > 0 ? $"{source} update failed. Displaying the last successful result."
                : IsRuntime ? "RunTime is unavailable. Retrying shortly."
                : UsesHistory ? "The archive is busy or unavailable. Retrying shortly."
                : "The archive is busy or unavailable. Retrying in one minute.";
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Обновляет все бары одним чтением и разрешает ссылки Equipment.ITEM при необходимости.</summary>
    private async Task LoadRuntimeAsync(CancellationToken ct)
    {
        var tags = Settings.Rows.SelectMany(row => row.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var requests = tags.Select(tag => _runtimeAliases.GetValueOrDefault(tag, tag.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var current = await ParamApi.ReadNumericTagsAsync(requests, ct);
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var tag in tags)
        {
            if (current.TryGetValue(_runtimeAliases.GetValueOrDefault(tag, tag.Trim()), out var value))
            {
                values.Add(tag, value);
                continue;
            }

            if (!tag.Contains('.'))
                continue;

            var check = await ParamApi.CheckNumericTagAsync(new ParamTagCheckRequest { TagName = tag, RequireTrend = false }, ct);
            if (check.Found && check.CurrentValue is double resolvedValue && double.IsFinite(resolvedValue) &&
                !string.IsNullOrWhiteSpace(check.TagName))
            {
                values.Add(tag, resolvedValue);
                _runtimeAliases[tag] = check.TagName.Trim();
            }
        }

        ct.ThrowIfCancellationRequested();
        DisplaySnapshot(values, "No complete numeric values available from RunTime.");
    }

    /// <summary>Читает уникальные теги и сворачивает историю в одно значение для каждой категории.</summary>
    private async Task LoadSnapshotAsync(CancellationToken ct)
    {
        var end = DateTime.UtcNow;
        // Соседние плитки и браузеры используют общие законченные минуты архива.
        end = end.AddTicks(-(end.Ticks % TimeSpan.TicksPerMinute));
        var start = end.AddMinutes(-Settings.PeriodMinutes);
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var tags = Settings.Rows.SelectMany(row => row.Tags).Distinct(StringComparer.OrdinalIgnoreCase);
        var route = new TagTrendRoute();

        foreach (var tag in tags)
        {
            var response = await ParamApi.GetTagTrendAsync(tag, start, end, route, ct, shareRead: true);
            var samples = response.Points.Where(point => double.IsFinite(point.Value)).ToArray();
            if (samples.Length > 0)
                values.Add(tag, Aggregate(samples));
        }

        ct.ThrowIfCancellationRequested();
        DisplaySnapshot(values, "No complete data in the selected archive period.");
    }

    /// <summary>Передаёт графику только строки с полным набором допустимых значений.</summary>
    private void DisplaySnapshot(Dictionary<string, double> values, string emptyMessage)
    {
        var points = Settings.Rows.Where(row => row.Tags.All(values.ContainsKey))
            .Select(row => new DashboardPlotPoint(row, row.Tags.Select(tag => values[tag]).ToArray()))
            .Where(point => point.Values.All(double.IsFinite) && point.Fits(Kind)).ToArray();

        _points = points;
        _status = points.Length == Settings.Rows.Length ? null
            : points.Length == 0 ? emptyMessage
            : $"Displayed {points.Length} of {Settings.Rows.Length} rows. Some rows have missing or invalid values.";
    }

    /// <summary>Сворачивает выборку одного тега по режиму агрегации из настроек.</summary>
    private double Aggregate(IEnumerable<ParamTrendPointDto> samples) => Settings.Aggregation switch
    {
        DashboardAggregation.Minimum => samples.Min(sample => sample.Value),
        DashboardAggregation.Maximum => samples.Max(sample => sample.Value),
        DashboardAggregation.Average => samples.Average(sample => sample.Value),
        _ => samples.MaxBy(sample => sample.Time)!.Value
    };

    /// <summary>Пересчитывает абсолютный зазор по окончательной шкале при каждом рендере, в том числе после изменения размера плитки.</summary>
    private void ApplyColumnGap(ScaleBase scale, RadzenChart? chart)
    {
        if (Settings.Column?.CategoryGapPixels is not double pixels || _columnOptions is null)
            return;

        // В обычных и интервальных колонках отдельный слот занимает каждая видимая серия.
        // Накопительные колонки делят один слот, независимо от числа сегментов.
        var slots = Kind is DashboardChartKind.Column or DashboardChartKind.RangeColumn
            ? chart?.GetSeries().Count(series => series.Visible) ?? 1 : 1;
        _columnOptions.ApplyPixelGap(scale, pixels, slots);
    }

    /// <summary>Пересчитывает зазор горизонтальных баров по вертикальной шкале категорий, а не по числовой оси X.</summary>
    private void ApplyBarGap(ScaleBase scale, RadzenChart? chart)
    {
        if (Settings.Bar?.CategoryGapPixels is not double pixels || _barOptions is null)
            return;

        // В Bar и Range Bar каждая видимая серия занимает собственный слот; накопительные серии делят один.
        var slots = Kind is DashboardChartKind.Bar or DashboardChartKind.RangeBar
            ? chart?.GetSeries().Count(series => series.Visible) ?? 1 : 1;
        _barOptions.ApplyPixelGap(scale, pixels, slots);
    }

    /// <summary>Рисует отдельную серию для каждой группы строк, если график поддерживает группировку.</summary>
    private RenderFragment RenderGroups() => builder =>
    {
        if (IsTimeSeries)
        {
            foreach (var series in _points.GroupBy(point => point.Row))
            {
                var title = string.IsNullOrWhiteSpace(series.Key.Label) ? series.Key.Tags[0] : series.Key.Label;
                var start = TimeSeriesStartUtc;
                var ticks = (_timeSeriesEndUtc - start).Ticks;
                var from = start.AddTicks((long)(ticks * _timeSeriesViewStart));
                var to = start.AddTicks((long)(ticks * _timeSeriesViewEnd));
                var lastVisible = series.Where(point => point.Time >= from && point.Time <= to).MaxBy(point => point.Time);
                builder.AddContent(0, DashboardPlotSeries.Render(Kind, series.ToArray(), title, Settings, ChartOptions.Value, lastVisible));
            }

            return;
        }

        if (IsBand)
        {
            // Повторное сочетание категории и легенды требует отдельного слота серии.
            foreach (var (legend, points) in DashboardBandGroups.Build(_points, Settings.GetBandSettings(Kind)?.Legend ?? ""))
            {
                builder.AddContent(1, DashboardPlotSeries.Render(Kind, points, legend, Settings, ChartOptions.Value,
                    configureBandGap: IsColumn ? ApplyColumnGap : ApplyBarGap));
            }

            return;
        }

        var groupBy = DashboardPlotTypes.Get(Kind).GroupLabel is not null;
        var groups = _points.GroupBy(point => groupBy && !string.IsNullOrWhiteSpace(point.Group) ? point.Group : "",
            StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            builder.AddContent(1, DashboardPlotSeries.Render(Kind, group.ToArray(),
                string.IsNullOrWhiteSpace(group.Key) ? "Values" : group.Key, Settings, ChartOptions.Value));
        }
    };

    /// <summary>Отменяет чтение и дожидается завершения цикла обновления.</summary>
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync();
        if (_polling is not null)
            await _polling;

        _lifetime.Dispose();
    }
}
