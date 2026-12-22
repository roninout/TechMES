using Radzen;
using TechMES.Contracts.Dashboards;
using TechMES.Web.Clients;

namespace TechMES.Web.Components.Dashboards;

public partial class DashboardPlotView
{
    private const int AreaRefreshSeconds = 5;
    private Dictionary<string, Dictionary<DateTime, double>> _areaValues = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _areaEndUtc;
    private bool _areaZoomed;
    private double _areaViewStart, _areaViewEnd = 1;

    private bool IsArea => DashboardPlotTypes.IsArea(Kind);
    private DateTime AreaStartUtc => _areaEndUtc.AddMinutes(-Settings.PeriodMinutes);

    /// <summary>Читает весь диапазон при первом показе, затем дочитывает хвост и пересчитывает общие интервалы.</summary>
    private async Task LoadAreaAsync(CancellationToken ct)
    {
        var bucketTicks = TimeSpan.TicksPerSecond * AreaRefreshSeconds * ((Settings.PeriodMinutes + 9) / 10);
        var end = RoundTime(DateTime.UtcNow, TimeSpan.TicksPerSecond * AreaRefreshSeconds);
        if (_areaEndUtc == end)
            return;

        var start = end.AddMinutes(-Settings.PeriodMinutes);
        // Повторно читаем последний незаконченный интервал и предыдущий, куда могли прийти запоздавшие отсчёты.
        var from = _areaEndUtc <= start ? start : RoundTime(_areaEndUtc.AddTicks(-bucketTicks), bucketTicks);
        if (from < start)
            from = start;

        var route = new TagTrendRoute();
        var next = new Dictionary<string, Dictionary<DateTime, double>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in Settings.Rows.SelectMany(row => row.Tags).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var response = await ParamApi.GetTagTrendAsync(tag, from, end, route, ct, shareRead: true);
            var values = _areaValues.TryGetValue(tag, out var previous)
                ? previous.Where(sample => sample.Key >= start && sample.Key < from).ToDictionary()
                : new Dictionary<DateTime, double>();

            foreach (var bucket in response.Points.Where(point => double.IsFinite(point.Value) && point.Time >= from && point.Time <= end)
                         .GroupBy(point => RoundTime(point.Time, bucketTicks)))
            {
                if (bucket.Key >= start)
                    values[bucket.Key] = Aggregate(bucket);
            }

            next.Add(tag, values);
        }

        ct.ThrowIfCancellationRequested();
        if (_areaZoomed)
            return;

        var points = new List<DashboardPlotPoint>();
        var availableSeries = 0;
        var singlePointSeries = 0;
        foreach (var row in Settings.Rows)
        {
            var columns = row.Tags.Select(tag => next[tag]).ToArray();
            var countBefore = points.Count;
            foreach (var time in columns[0].Keys.Order())
            {
                if (columns.Any(values => !values.ContainsKey(time)))
                    continue;

                var point = new DashboardPlotPoint(row, columns.Select(values => values[time]).ToArray()) { Time = time };
                if (point.Values.All(double.IsFinite) && point.Fits(Kind))
                    points.Add(point);
            }

            if (points.Count > countBefore)
                availableSeries++;
            if (points.Count == countBefore + 1)
                singlePointSeries++;
        }

        _areaValues = next;
        _areaEndUtc = end;
        _points = points.ToArray();
        _status = availableSeries == 0 ? "No complete archive samples for this time window."
            : singlePointSeries == availableSeries ? "Only one archive interval per series. Extend the archive period to draw an area."
            : availableSeries < Settings.Rows.Length ? $"Displayed {availableSeries} of {Settings.Rows.Length} series. Some series have no complete archive samples."
            : null;
    }

    /// <summary>Выравнивает отметки по UTC, чтобы соседние серии использовали одну шкалу времени.</summary>
    internal static DateTime RoundTime(DateTime time, long ticks) => new(time.Ticks - time.Ticks % ticks, DateTimeKind.Utc);

    /// <summary>Показывает локальное время на оси X, включая секунды для короткого окна.</summary>
    private string FormatAreaTime(object value) => value is DateTime time
        ? DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime().ToString(Settings.PeriodMinutes <= 5 ? "HH:mm:ss" : "HH:mm")
        : "";

    /// <summary>Приостанавливает обновление, пока оператор рассматривает приближённый участок.</summary>
    private void OnAreaViewChanged(ChartViewChangeEventArgs args)
    {
        if (!IsArea || Math.Abs(args.ViewStart - _areaViewStart) < 0.0001 && Math.Abs(args.ViewEnd - _areaViewEnd) < 0.0001)
            return;

        _areaViewStart = args.ViewStart;
        _areaViewEnd = args.ViewEnd;
        _areaZoomed = true;
    }

    /// <summary>Возвращает исходный масштаб и обновляет окно до текущего времени.</summary>
    private async Task ResumeAreaAsync()
    {
        _areaViewStart = 0;
        _areaViewEnd = 1;
        _areaZoomed = false;
        await LoadAsync(_lifetime.Token);
    }
}
