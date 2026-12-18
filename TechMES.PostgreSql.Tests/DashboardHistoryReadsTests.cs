using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TechMES.Application.Param;
using TechMES.Contracts.Equipment;
using TechMES.Contracts.Param;
using TechMES.Runtime.Service.Runtime;
using TechMES.Runtime.Service.Settings;

namespace TechMES.PostgreSql.Tests;

public sealed class DashboardHistoryReadsTests
{
    private static readonly DateTime From = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = From.AddMinutes(15);

    [Fact]
    public async Task TenConcurrentViewersShareOneArchiveReadAndReuseTheResult()
    {
        using var activity = CreateActiveRuntime();
        var provider = new HistoryProvider();
        using var history = new DashboardHistoryReads(provider, activity);
        var ct = TestContext.Current.CancellationToken;

        var requests = Enumerable.Range(0, 10).Select(viewer =>
            history.GetAsync(viewer % 2 == 0 ? "Temp.PV" : "temp.pv", From, To, ct)).ToArray();
        Assert.Equal(1, provider.ReadCount);

        provider.AllowCompletion.TrySetResult();
        var result = await Task.WhenAll(requests).WaitAsync(ct);
        Assert.All(result, response => Assert.Single(response.Points));

        var cached = await history.GetAsync("Temp.PV", From, To, ct);
        Assert.Same(result[0], cached);
        Assert.Equal(1, provider.ReadCount);
    }

    [Fact]
    public async Task CancelingOneViewerKeepsTheArchiveReadForOtherViewers()
    {
        using var activity = CreateActiveRuntime();
        var provider = new HistoryProvider();
        using var history = new DashboardHistoryReads(provider, activity);
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var first = history.GetAsync("PV", From, To, leaving.Token);
        var second = history.GetAsync("PV", From, To, TestContext.Current.CancellationToken);
        await leaving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        provider.AllowCompletion.TrySetResult();

        Assert.Single((await second).Points);
        Assert.Equal(1, provider.ReadCount);
    }

    [Fact]
    public async Task DistinctRangesWaitTheirTurnAndQueueRejectsExcessWork()
    {
        using var activity = CreateActiveRuntime();
        var provider = new HistoryProvider();
        using var history = new DashboardHistoryReads(provider, activity);
        var ct = TestContext.Current.CancellationToken;

        var requests = Enumerable.Range(0, 48)
            .Select(index => history.GetAsync($"PV{index}", From, To, ct)).ToArray();

        try
        {
            Assert.Equal(1, provider.ReadCount);
            await Assert.ThrowsAsync<DashboardHistoryBusyException>(() => history.GetAsync("Overflow", From, To, ct));
        }
        finally
        {
            provider.AllowCompletion.TrySetResult();
            await Task.WhenAll(requests).WaitAsync(ct);
        }

        Assert.Equal(48, provider.ReadCount);
    }

    [Fact]
    public async Task NewRuntimeActivationDoesNotReusePreviousHistoryCache()
    {
        using var activity = CreateActiveRuntime();
        var provider = new HistoryProvider();
        using var history = new DashboardHistoryReads(provider, activity);
        var ct = TestContext.Current.CancellationToken;

        provider.AllowCompletion.TrySetResult();
        await history.GetAsync("PV", From, To, ct);
        activity.BeginDraining("Test handoff");
        await activity.WaitForIdleAsync(ct);
        activity.EnterStandby("Test handoff finished");
        activity.SetStandbyRequested(false);
        Activate(activity);
        await history.GetAsync("PV", From, To, ct);

        Assert.Equal(2, provider.ReadCount);
    }

    private static RuntimeActivityState CreateActiveRuntime()
    {
        var activity = new RuntimeActivityState(Options.Create(new RuntimeOptions()), NullLogger<RuntimeActivityState>.Instance);
        Activate(activity);
        return activity;
    }

    private static void Activate(RuntimeActivityState activity)
    {
        using var lease = activity.BeginActivation();
        Assert.True(activity.CompleteActivation(lease));
    }

    private sealed class HistoryProvider : IEquipmentParamProvider
    {
        private int _readCount;

        public int ReadCount => Volatile.Read(ref _readCount);
        public TaskCompletionSource AllowCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ParamTrendResponse> GetTagTrendAsync(string tagName, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
        {
            Interlocked.Increment(ref _readCount);
            await AllowCompletion.Task.WaitAsync(ct);
            return new ParamTrendResponse { Supported = true, Points = [new ParamTrendPointDto { Time = toUtc, Value = 1 }] };
        }

        public Task<ParamSnapshotResponse> GetSnapshotAsync(EquipmentDto equipment, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamTrendResponse> GetTrendAsync(EquipmentDto equipment, int windowMinutes, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamTagCheckResponse> CheckNumericTagAsync(string tagName, bool requireTrend, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamTuneRuntimeResponse> GetTuneRuntimeAsync(EquipmentDto equipment, ParamTuneSettingsResponse settings, int windowMinutes, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamPlcRefsResponse> GetPlcRefsAsync(EquipmentDto equipment, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamDiDoRefsResponse> GetDiDoRefsAsync(EquipmentDto equipment, IReadOnlyList<EquipmentDto> catalog, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamDryRunResponse> GetDryRunAsync(EquipmentDto equipment, IReadOnlyList<EquipmentDto> catalog, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamAtvRefResponse> GetAtvRefAsync(EquipmentDto equipment, IReadOnlyList<EquipmentDto> catalog, CancellationToken ct) => throw new NotSupportedException();
        public Task<ParamWriteResponse> WriteAsync(EquipmentDto equipment, ParamWriteRequest request, CancellationToken ct) => throw new NotSupportedException();
    }
}
