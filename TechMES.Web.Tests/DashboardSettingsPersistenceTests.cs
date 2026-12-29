using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using TechMES.Contracts.Dashboards;
using TechMES.Web.Clients;
using TechMES.Web.Components.Dashboards;

namespace TechMES.Web.Tests;

/// <summary>Проверяет полный HTTP/JSON цикл конфигурации Pages без подключения к рабочей MainDB.</summary>
public sealed class DashboardSettingsPersistenceTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Все проверенные семейства, включая новые ступенчатые стили.
    [Theory]
    [InlineData(DashboardChartKind.Trend)]
    [InlineData(DashboardChartKind.Area)]
    [InlineData(DashboardChartKind.RangeArea)]
    [InlineData(DashboardChartKind.StackedArea)]
    [InlineData(DashboardChartKind.FullStackedArea)]
    [InlineData(DashboardChartKind.StepArea)]
    [InlineData(DashboardChartKind.Line)]
    [InlineData(DashboardChartKind.StackedLine)]
    [InlineData(DashboardChartKind.FullStackedLine)]
    [InlineData(DashboardChartKind.StepLine)]
    [InlineData(DashboardChartKind.Bar)]
    [InlineData(DashboardChartKind.RangeBar)]
    [InlineData(DashboardChartKind.StackedBar)]
    [InlineData(DashboardChartKind.FullStackedBar)]
    [InlineData(DashboardChartKind.NegativeStackedBar)]
    [InlineData(DashboardChartKind.Column)]
    [InlineData(DashboardChartKind.RangeColumn)]
    [InlineData(DashboardChartKind.StackedColumn)]
    [InlineData(DashboardChartKind.FullStackedColumn)]
    public async Task SettingsSurviveSaveAndReopen(DashboardChartKind kind)
    {
        var page = CreatePage(kind);
        // Имитируем повторное открытие и Save диалога без Check: проверяем не только DTO, но и преобразование полей редактора.
        using (var dialog = new TestDialog(page.Tiles[0]))
            page = page with { Tiles = [dialog.GetDraft()] };
        Assert.Null(DashboardPageValidation.Validate(page));
        string? storedJson = null;
        var api = CreateClient(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/api/dashboards/v3", request.RequestUri!.AbsolutePath);
                var save = (await request.Content!.ReadFromJsonAsync<DashboardSaveRequest>(cancellationToken: ct))!;
                Assert.Equal("tester", save.Actor);
                Assert.Null(DashboardPageValidation.Validate(save.Page));
                // Та же сериализация, что в PostgreSqlDashboardPageStore для JSONB.
                storedJson = JsonSerializer.Serialize(save.Page with { Revision = save.Page.Revision + 1 }, Json);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(storedJson!, System.Text.Encoding.UTF8, "application/json")
            };
        });

        var saved = await api.SaveAsync(page, TestContext.Current.CancellationToken);
        var reloaded = await api.GetAsync(page.Id, TestContext.Current.CancellationToken);
        Assert.Equal(JsonSerializer.Serialize(saved, Json), JsonSerializer.Serialize(reloaded, Json));
        if (kind == DashboardChartKind.Trend)
        {
            Assert.Equal("kg/m³", reloaded.Tiles[0].Trend.Pens[0].Unit);
            return;
        }

        Assert.Equal("kg/m³", reloaded.Tiles[0].Plot!.Rows[0].Unit);
        Assert.True(reloaded.Tiles[0].Plot!.ShowDataLabels);
        if (DashboardPlotTypes.IsBand(kind))
        {
            var band = reloaded.Tiles[0].Plot!.GetBandSettings(kind)!;
            Assert.Equal(18d, band.CategoryGapPixels);
            Assert.Equal(DashboardBarFill.None, band.Fill);
            Assert.Equal(DashboardBarLabelPosition.Inside, band.LabelPosition);
        }
        if (DashboardPlotTypes.IsArea(kind))
            Assert.Equal(DashboardAreaFill.None, reloaded.Tiles[0].Plot!.AreaFill);

        var disabled = reloaded with
        {
            Tiles = [reloaded.Tiles[0] with { Plot = reloaded.Tiles[0].Plot! with { ShowDataLabels = false } }]
        };
        await api.SaveAsync(disabled, TestContext.Current.CancellationToken);
        reloaded = await api.GetAsync(page.Id, TestContext.Current.CancellationToken);
        Assert.False(reloaded.Tiles[0].Plot!.ShowDataLabels);
        Assert.Equal("kg/m³", reloaded.Tiles[0].Plot!.Rows[0].Unit);
        if (DashboardPlotTypes.IsBand(kind))
            Assert.Equal(DashboardBarFill.None, reloaded.Tiles[0].Plot!.GetBandSettings(kind)!.Fill);
        if (DashboardPlotTypes.IsArea(kind))
            Assert.Equal(DashboardAreaFill.None, reloaded.Tiles[0].Plot!.AreaFill);
    }

    // Все новые типы сохраняют параметры, Unit, подписи и выбранный источник в JSONB.
    public static IEnumerable<object[]> SpecialKinds => Enum.GetValues<DashboardChartKind>()
        .Where(DashboardSpecialOptions.IsSpecial).Select(kind => new object[] { kind });

    [Theory]
    [MemberData(nameof(SpecialKinds))]
    public async Task SpecialSettingsSurviveSaveAndReopen(DashboardChartKind kind)
    {
        var page = CreatePage(kind);
        var tile = page.Tiles[0];
        var definitions = DashboardSpecialOptions.For(kind);
        var settings = definitions.ToDictionary(option => option.Key, option => option.Default);
        // Сохраняем не только значения по умолчанию, но и изменённый пользователем параметр.
        var changed = definitions.First(option => option.IsToggle);
        settings[changed.Key] = (!bool.Parse(changed.Default)).ToString();
        if (DashboardSpecialOptions.IsWaterfall(kind))
            settings["LegendText"] = "Материальный баланс";
        var plot = tile.Plot! with
        {
            Minimum = DashboardPlotTypes.Get(kind).IsGauge ? 0 : null,
            Maximum = DashboardPlotTypes.Get(kind).IsGauge ? 100 : null,
            Aggregation = DashboardSpecialOptions.SupportsRuntime(kind) ? DashboardAggregation.Runtime : DashboardAggregation.Last,
            Special = new(settings),
            ShowDataLabels = DashboardSpecialOptions.SupportsLabels(kind)
        };
        page = page with { Tiles = [tile with { Plot = plot }] };
        Assert.Null(DashboardPageValidation.Validate(page));
        string? storedJson = null;
        var api = CreateClient(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Post)
            {
                var save = (await request.Content!.ReadFromJsonAsync<DashboardSaveRequest>(cancellationToken: ct))!;
                Assert.Null(DashboardPageValidation.Validate(save.Page));
                var saved = save.Page with { Revision = save.Page.Revision + 1 };
                // PostgreSQL JSONB не гарантирует исходный порядок ключей объекта.
                var reordered = saved.Tiles[0].Plot!.Special!.Values.Reverse().ToDictionary();
                saved = saved with { Tiles = [saved.Tiles[0] with { Plot = saved.Tiles[0].Plot! with { Special = new(reordered) } }] };
                storedJson = JsonSerializer.Serialize(saved, Json);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(storedJson!, System.Text.Encoding.UTF8, "application/json")
            };
        });

        await api.SaveAsync(page, TestContext.Current.CancellationToken);
        var reopened = await api.GetAsync(page.Id, TestContext.Current.CancellationToken);
        var actual = reopened.Tiles[0].Plot!;
        Assert.Equal(plot.Aggregation, actual.Aggregation);
        Assert.Equal(plot.ShowDataLabels, actual.ShowDataLabels);
        Assert.Equal("kg/m³", actual.Rows[0].Unit);
        foreach (var (key, value) in settings)
            Assert.Equal(value, actual.Special!.Values[key]);
        Assert.NotNull(DashboardSpecialOptions.Validate(kind, new(new() { ["Unknown"] = "1" })));
    }

    /// <summary>Проверяет позиции подписей Radzen и совместимость ранее сохранённых настроек Part-to-Whole.</summary>
    [Theory]
    [InlineData(DashboardChartKind.Pie, "Auto,Inside,Center", "Top", "Inside")]
    [InlineData(DashboardChartKind.Donut, "Auto,Inside,Center", "Bottom", "Center")]
    [InlineData(DashboardChartKind.Funnel, "Auto,Top,Bottom,Center", "Inside", "Top")]
    [InlineData(DashboardChartKind.Pyramid, "Auto,Top,Bottom,Center", "Inside", "Bottom")]
    public void PartToWholeLabelPositionsAndSettingsRoundTrip(DashboardChartKind kind,
        string positions, string legacyPosition, string selectedPosition)
    {
        var definition = DashboardSpecialOptions.For(kind).Single(option => option.Key == "LabelPosition");
        Assert.Equal(positions.Split(','), definition.Choices!);
        Assert.True(DashboardSpecialOptions.SupportsLabels(kind));

        var page = CreatePage(kind);
        var tile = page.Tiles[0];
        var settings = new Dictionary<string, string>
        {
            ["LabelPosition"] = legacyPosition,
            ["Fill"] = "Gradient",
            ["Legend"] = "Top"
        };
        if (kind is DashboardChartKind.Pie or DashboardChartKind.Donut)
        {
            settings["SegmentGap"] = "5";
            settings["StartAngle"] = "90";
            settings["TotalAngle"] = "360";
            settings["Radius"] = "0";
            settings["CornerRadius"] = "0";
            settings["LegendTooltip"] = "True";
            if (kind == DashboardChartKind.Donut)
            {
                settings["InnerRadius"] = "0";
                settings["CenterTotal"] = "True";
            }
        }
        else
            settings["Inverted"] = "True";

        tile = tile with { Plot = tile.Plot! with { Special = new(settings) } };
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [tile] }));
        Assert.Equal("Auto", DashboardSpecialOptions.Read(kind, tile.Plot!.Special, "LabelPosition"));
        using (var legacyDialog = new TestDialog(tile))
            Assert.Equal("Auto", legacyDialog.GetDraft().Plot!.Special!.Values["LabelPosition"]);

        // Сохраняем выбранную допустимую позицию, остальные настройки и исходные имена перьев.
        settings["LabelPosition"] = selectedPosition;
        using var dialog = new TestDialog(tile);
        var draft = dialog.GetDraft();
        var saved = JsonSerializer.Deserialize<DashboardTile>(JsonSerializer.Serialize(draft, Json), Json)!;
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [saved] }));
        foreach (var (key, value) in settings)
            Assert.Equal(value, saved.Plot!.Special!.Values[key]);
        Assert.Equal(selectedPosition, DashboardSpecialOptions.Read(kind, saved.Plot!.Special, "LabelPosition"));
        Assert.True(saved.Plot.ShowLegend);
        Assert.True(saved.Plot.ShowDataLabels);
        Assert.Equal(tile.Plot.Rows[0].Label, saved.Plot.Rows[0].Label);
        Assert.Equal("kg/m³", saved.Plot.Rows[0].Unit);
        Assert.NotNull(DashboardSpecialOptions.Validate(kind, new(new() { ["LabelPosition"] = "Unknown" })));
    }

    /// <summary>Открывает старые настройки Waterfall и сохраняет сетку включённой без потери остальных полей.</summary>
    [Theory]
    [InlineData(DashboardChartKind.Waterfall)]
    [InlineData(DashboardChartKind.HorizontalWaterfall)]
    public void WaterfallGridAlwaysEnabled(DashboardChartKind kind)
    {
        var page = CreatePage(kind);
        var tile = page.Tiles[0];
        var special = new DashboardSpecialSettings(new()
        {
            ["Grid"] = "False",
            ["Fill"] = "Gradient",
            ["StrokeWidth"] = "0",
            ["Width"] = "25",
            ["CategoryGap"] = "0.2",
            ["PositiveColor"] = "#16a34a",
            ["NegativeColor"] = "#dc3545",
            ["SummaryColor"] = "#4076ed",
            ["Legend"] = "Bottom",
            ["LabelPosition"] = "Inside"
        });
        var plot = tile.Plot! with
        {
            Special = special,
            Rows = [tile.Plot!.Rows[0] with { Summary = true }],
            ShowDataLabels = true
        };
        tile = tile with { Plot = plot };
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [tile] }));
        Assert.Equal("True", DashboardSpecialOptions.Read(kind, special, "Grid"));
        using var dialog = new TestDialog(tile);
        var draft = dialog.GetDraft();
        var saved = JsonSerializer.Deserialize<DashboardTile>(JsonSerializer.Serialize(draft, Json), Json)!;
        Assert.Equal("True", saved.Plot!.Special!.Values["Grid"]);
        foreach (var (key, value) in special.Values.Where(pair => pair.Key != "Grid"))
            Assert.Equal(value, saved.Plot!.Special!.Values[key]);
        Assert.True(saved.Plot.ShowLegend);
        Assert.True(saved.Plot.ShowDataLabels);
        Assert.True(saved.Plot.Rows[0].Summary);
        Assert.Equal("kg/m³", saved.Plot.Rows[0].Unit);
        Assert.Equal("False", DashboardSpecialOptions.Read(DashboardChartKind.Scatter, special, "Grid"));
    }

    /// <summary>Проверяет пользовательскую легенду Waterfall, включая сохранение при скрытой легенде.</summary>
    [Theory]
    [InlineData(DashboardChartKind.Waterfall)]
    [InlineData(DashboardChartKind.HorizontalWaterfall)]
    public void WaterfallLegendSurvivesHiddenLegendAndReopen(DashboardChartKind kind)
    {
        var page = CreatePage(kind);
        var tile = page.Tiles[0];
        var special = new DashboardSpecialSettings(new() { ["LegendText"] = "Материальный баланс", ["Legend"] = "Top" });
        tile = tile with { Plot = tile.Plot! with { Special = special, ShowLegend = false } };
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [tile] }));

        using var dialog = new TestDialog(tile);
        var draft = dialog.GetDraft();
        var saved = JsonSerializer.Deserialize<DashboardTile>(JsonSerializer.Serialize(draft, Json), Json)!;
        Assert.False(saved.Plot!.ShowLegend);
        Assert.Equal("Материальный баланс", saved.Plot.Special!.Values["LegendText"]);
        Assert.Equal("Top", saved.Plot.Special.Values["Legend"]);

        // Повторное включение легенды использует сохранённое имя, а не Values.
        using var reopened = new TestDialog(saved with { Plot = saved.Plot with { ShowLegend = true } });
        var visible = reopened.GetDraft().Plot!;
        Assert.True(visible.ShowLegend);
        Assert.Equal("Материальный баланс", new DashboardSpecialReader(kind, visible.Special).WaterfallLegend());
        Assert.Equal("Values", new DashboardSpecialReader(kind, null).WaterfallLegend());
        Assert.Equal("Values", new DashboardSpecialReader(kind, new(new() { ["Legend"] = "Bottom" })).WaterfallLegend());
        Assert.Equal("Values", new DashboardSpecialReader(kind, new(new() { ["LegendText"] = "   " })).WaterfallLegend());
        Assert.NotNull(DashboardSpecialOptions.Validate(kind, new(new() { ["LegendText"] = new string('x', 121) })));
        Assert.NotNull(DashboardSpecialOptions.Validate(DashboardChartKind.Pie, special));
    }

    /// <summary>Итоговые строки не меняют накопление и не используют значение собственного тега.</summary>
    [Fact]
    public void WaterfallTotalsUseOnlyPrecedingChanges()
    {
        var row = new DashboardPlotRow("Category", "", "#4076ed", ["TAG"], false) { Unit = "kg" };
        var input = new DashboardPlotPoint[]
        {
            new(row with { Summary = true }, [900d]),
            new(row, [30d]),
            new(row, [-10d]),
            new(row, [15d]),
            new(row with { Summary = true }, [999d]),
            new(row, [-50d]),
            new(row with { Summary = true }, [123d]),
            new(row, [5d]),
            new(row with { Summary = true }, [456d])
        };

        var display = DashboardPlotPoint.WithWaterfallTotals(input);
        Assert.Equal(new[] { 0d, 30d, -10d, 15d, 35d, -50d, -15d, 5d, -10d },
            display.Select(point => point.Value).ToArray());
        Assert.Equal(999d, input[4].Value);
        Assert.Equal("kg", display[4].Row.Unit);
        Assert.Same(input[3], display[3]);
    }

    // Проверяем ограничение значений и запрет снимка RunTime для исторического Sparkline.
    [Fact]
    public void SpecialSettingsRejectInvalidRanges()
    {
        Assert.NotNull(DashboardSpecialOptions.Validate(DashboardChartKind.Bubble, new(new() { ["MinSize"] = "40", ["MaxSize"] = "10" })));
        Assert.NotNull(DashboardSpecialOptions.Validate(DashboardChartKind.Scatter, new(new() { ["ManualX"] = "True", ["XMin"] = "100", ["XMax"] = "0" })));
        Assert.NotNull(DashboardSpecialOptions.Validate(DashboardChartKind.LinearGauge, new(new() { ["TickStep"] = "NaN" })));
        Assert.False(DashboardSpecialOptions.SupportsRuntime(DashboardChartKind.Sparkline));
        Assert.True(DashboardSpecialOptions.UsesHistory(DashboardChartKind.Sparkline));
    }

    // Несовместимый Runtime не должен выдавать успешное сохранение.
    [Fact]
    public async Task RejectsOutdatedRuntime()
    {
        var api = CreateClient((request, _) =>
        {
            Assert.Equal("/api/dashboards/v3", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            api.SaveAsync(CreatePage(DashboardChartKind.StepArea), TestContext.Current.CancellationToken));
        Assert.Contains("older Pages contract", error.Message);
    }

    // Потерю любого поля в ответе MainDB нельзя считать успешным сохранением.
    [Theory]
    [InlineData("Unit")]
    [InlineData("ShowDataLabels")]
    [InlineData("Fill")]
    [InlineData("CategoryGapPixels")]
    public async Task RejectsMissingSettingsInSavedResponse(string field)
    {
        var page = CreatePage(DashboardChartKind.Bar);
        var tile = page.Tiles[0];
        var plot = tile.Plot!;
        var changed = field switch
        {
            "Unit" => plot with { Rows = [plot.Rows[0] with { Unit = "" }] },
            "ShowDataLabels" => plot with { ShowDataLabels = false },
            "Fill" => plot with { Bar = plot.Bar! with { Fill = DashboardBarFill.Solid } },
            "CategoryGapPixels" => plot with { Bar = plot.Bar! with { CategoryGapPixels = null } },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        var api = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(page with { Revision = 1, Tiles = [tile with { Plot = changed }] })
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => api.SaveAsync(page, TestContext.Current.CancellationToken));
    }

    /// <summary>Старый Runtime не должен возвращать графики с полями, отброшенными старым DTO.</summary>
    [Fact]
    public async Task RejectsOutdatedRuntimeOnRead()
    {
        var api = CreateClient((request, _) =>
        {
            Assert.Equal("/api/dashboards/v3", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            api.ListAsync(TestContext.Current.CancellationToken));
        Assert.Contains("older Pages contract", error.Message);
    }

    /// <summary>GridStack не имеет права изменять настройки перьев, даже если вернул другую геометрию.</summary>
    [Fact]
    public void LayoutMergeKeepsLatestPenSettings()
    {
        var original = CreatePage(DashboardChartKind.Bar).Tiles[0];
        var plot = original.Plot!;
        var draft = original with
        {
            Plot = plot with
            {
                Bar = plot.Bar! with { Fill = DashboardBarFill.Gradient },
                Rows = [plot.Rows[0] with { Unit = "%" }]
            }
        };
        var merged = Assert.Single(DashboardGrid.MergeLayout([draft], [new(original.Id, 2, 3, 7, 6)]));
        Assert.Equal((2, 3, 7, 6), (merged.X, merged.Y, merged.Width, merged.Height));
        Assert.Same(draft.Plot, merged.Plot);
        Assert.Equal("%", merged.Plot!.Rows[0].Unit);
        Assert.Equal(DashboardBarFill.Gradient, merged.Plot.Bar!.Fill);
    }

    /// <summary>Старый зазор Bar в долях и новый пиксельный зазор имеют независимую JSON-совместимость.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BarScaleAndGapRoundTrip(bool autoScale)
    {
        var page = CreatePage(DashboardChartKind.Bar);
        var tile = page.Tiles[0];
        var plot = tile.Plot! with
        {
            Minimum = autoScale ? null : -20d,
            Maximum = autoScale ? null : 120d,
            Bar = new() { MaxHeight = 24, CategoryGap = .2, Fill = DashboardBarFill.Gradient }
        };
        var legacy = JsonSerializer.Deserialize<DashboardPlot>(JsonSerializer.Serialize(plot, Json), Json)!;
        Assert.Equal(.2, legacy.Bar!.CategoryGap);
        Assert.Null(legacy.Bar.CategoryGapPixels);
        var changed = plot with { Bar = plot.Bar! with { CategoryGap = null, CategoryGapPixels = 18 } };
        var saved = JsonSerializer.Deserialize<DashboardPlot>(JsonSerializer.Serialize(changed, Json), Json)!;
        Assert.Equal(plot.Minimum, saved.Minimum);
        Assert.Equal(plot.Maximum, saved.Maximum);
        Assert.Equal(18d, saved.Bar!.CategoryGapPixels);
        Assert.Equal(DashboardBarFill.Gradient, saved.Bar.Fill);
        Assert.Null(saved.Bar.CategoryGap);
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [tile with { Plot = saved }] }));
        Assert.NotNull(DashboardPageValidation.Validate(page with
        {
            Tiles = [tile with { Plot = saved with { Bar = saved.Bar! with { CategoryGapPixels = -1 } } }]
        }));
    }

    /// <summary>Старые настройки остаются действительными, а новая шкала и пиксели переживают JSON MainDB.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ColumnScaleAndGapRoundTrip(bool autoScale)
    {
        var page = CreatePage(DashboardChartKind.Column);
        var tile = page.Tiles[0];
        var plot = tile.Plot! with
        {
            Minimum = autoScale ? null : -20d,
            Maximum = autoScale ? null : 120d,
            Column = new() { MaxWidth = 24, CategoryGap = .2 }
        };
        var legacy = JsonSerializer.Deserialize<DashboardPlot>(JsonSerializer.Serialize(plot, Json), Json)!;
        Assert.Equal(.2, legacy.Column!.CategoryGap);
        Assert.Null(legacy.Column.CategoryGapPixels);
        var changed = plot with { Column = plot.Column! with { CategoryGap = null, CategoryGapPixels = 18 } };
        var saved = JsonSerializer.Deserialize<DashboardPlot>(JsonSerializer.Serialize(changed, Json), Json)!;
        Assert.Equal(plot.Minimum, saved.Minimum);
        Assert.Equal(plot.Maximum, saved.Maximum);
        Assert.Equal(18d, saved.Column!.CategoryGapPixels);
        Assert.Null(saved.Column.CategoryGap);
        Assert.Null(DashboardPageValidation.Validate(page with { Tiles = [tile with { Plot = saved }] }));
    }

    /// <summary>Запрещает отрицательный зазор, не ограничивая пиксельный параметр диапазоном 0..1.</summary>
    [Fact]
    public void ColumnRejectsNegativePixelGap()
    {
        var page = CreatePage(DashboardChartKind.Column);
        var tile = page.Tiles[0];
        var plot = tile.Plot!;
        Assert.Null(DashboardPageValidation.Validate(page));
        var invalid = plot with { Column = plot.Column! with { CategoryGapPixels = -1 } };
        Assert.NotNull(DashboardPageValidation.Validate(page with { Tiles = [tile with { Plot = invalid }] }));
    }

    /// <summary>Формирует допустимую плитку с единицами, стилем и включёнными подписями.</summary>
    private static DashboardPage CreatePage(DashboardChartKind kind)
    {
        var trend = new DashboardTrend(5, true, null, null, [new("TAG_1", "Pen", "#4076ed", false) { Unit = "kg/m³" }]);
        var tile = new DashboardTile(Guid.NewGuid(), "Chart", 0, 0, 6, 4, trend) { Kind = kind };
        if (kind != DashboardChartKind.Trend)
        {
            var tags = DashboardPlotTypes.Get(kind).Fields.Select((_, index) => $"TAG_{index + 1}").ToArray();
            tile = tile with
            {
                Plot = new DashboardPlot(5, DashboardAggregation.Average, null, null, true,
                    [new("Pen", "Series", "#4076ed", tags, false) { Unit = "kg/m³", LineStyle = DashboardPenLineStyle.Dashed }])
                {
                    ShowDataLabels = true,
                    AreaFill = DashboardPlotTypes.IsArea(kind) ? DashboardAreaFill.None : null,
                    Bar = DashboardPlotTypes.IsBar(kind) ? new() { MaxHeight = 24, CategoryGapPixels = 18, Fill = DashboardBarFill.None, LabelPosition = DashboardBarLabelPosition.Inside } : null,
                    Column = DashboardPlotTypes.IsColumn(kind) ? new() { MaxWidth = 24, CategoryGapPixels = 18, Fill = DashboardBarFill.None, LabelPosition = DashboardBarLabelPosition.Inside } : null
                }
            };
        }
        return new DashboardPage(Guid.NewGuid(), 0, "Test", [tile]);
    }

    /// <summary>Создаёт клиент с имитированным Runtime и авторизованным тестовым пользователем.</summary>
    private static DashboardApiClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    {
        var factory = new TestFactory(send);
        return new DashboardApiClient(factory, new ParamApiClient(factory, new TestAuthentication(), new HttpContextAccessor()), NullLogger<DashboardApiClient>.Instance);
    }

    /// <summary>Запускает преобразование полей редактора без Blazor-renderer и проверки тегов Runtime.</summary>
    private sealed class TestDialog : DashboardChartDialog
    {
        /// <summary>Открывает диалог с сохранённой плиткой так же, как Pages.</summary>
        public TestDialog(DashboardTile tile)
        {
            Tile = tile;
            OnInitialized();
        }
    }

    private sealed class TestFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new TestHandler(send)) { BaseAddress = new Uri("http://runtime/") };
    }

    private sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class TestAuthentication : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "tester")], "test"))));
    }
}
