namespace TechMES.Web.Components.Dashboards;

/// <summary>Формирует серии Bar/Column, не допуская повторения одной категории внутри серии.</summary>
internal static class DashboardBandGroups
{
    /// <summary>Сохраняет имя легенды и порядок перьев; каждое повторение категории занимает отдельную серию.</summary>
    public static IEnumerable<(string Legend, DashboardPlotPoint[] Points)> Build(
        IEnumerable<DashboardPlotPoint> points, string defaultLegend)
    {
        var groups = points.GroupBy(point => string.IsNullOrWhiteSpace(point.Group) ? defaultLegend.Trim() : point.Group,
            StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            var lanes = new List<List<DashboardPlotPoint>>();
            foreach (var point in group)
            {
                // Одинаковая категория в другой легенде уже имеет свой слот.
                // Если совпадает и легенда, назначаем этому перу следующий слот той же легенды.
                var lane = occurrences.GetValueOrDefault(point.Label);
                occurrences[point.Label] = lane + 1;
                if (lanes.Count <= lane)
                    lanes.Add([]);

                lanes[lane].Add(point);
            }

            var legend = string.IsNullOrWhiteSpace(group.Key) ? "Values" : group.Key;
            foreach (var lane in lanes)
                yield return (legend, lane.ToArray());
        }
    }
}
