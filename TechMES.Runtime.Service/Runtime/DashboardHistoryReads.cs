using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Caching.Memory;
using TechMES.Application.Param;
using TechMES.Contracts.Param;

namespace TechMES.Runtime.Service.Runtime;

/// <summary>
/// Объединяет одинаковые порции истории Pages в пределах Active Runtime.
/// Один архивный запрос за раз оставляет другим модулям возможность получить CtApi между порциями.
/// </summary>
public sealed class DashboardHistoryReads(IEquipmentParamProvider provider, RuntimeActivityState activity) : IDisposable
{
    private const int OutstandingLimit = 48;
    private const int CachedPointLimit = 160_000;

    private static readonly Meter Meter = new("TechMES.Runtime.DashboardHistory");
    private static readonly Counter<long> DataReads = Meter.CreateCounter<long>("techmes.pages.history.reads");
    private static readonly Counter<long> SharedReads = Meter.CreateCounter<long>("techmes.pages.history.shared");
    private static readonly Counter<long> CacheHits = Meter.CreateCounter<long>("techmes.pages.history.cache_hits");
    private static readonly Counter<long> BusyReads = Meter.CreateCounter<long>("techmes.pages.history.busy");
    private static readonly Histogram<double> QueueTime = Meter.CreateHistogram<double>("techmes.pages.history.queue_wait", "ms");
    private static readonly Histogram<double> ReadTime = Meter.CreateHistogram<double>("techmes.pages.history.read_duration", "ms");

    private readonly object _gate = new();
    private readonly SemaphoreSlim _reader = new(1);
    private readonly Dictionary<HistoryKey, SharedRead> _pending = [];
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = CachedPointLimit });

    /// <summary>Возвращает порцию архива из кэша или присоединяет клиента к общему чтению.</summary>
    public async Task<ParamTrendResponse> GetAsync(string tag, DateTime from, DateTime to, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var epoch = activity.WriteEpoch ?? throw new RuntimeNotActiveException();
        var key = new HistoryKey(epoch, tag.ToUpperInvariant(), from, to);
        SharedRead work;
        var start = false;

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out ParamTrendResponse? cached) && cached is not null)
            {
                CacheHits.Add(1);
                return cached;
            }

            if (_pending.TryGetValue(key, out var existing))
            {
                work = existing;
                SharedReads.Add(1);
            }
            else
            {
                if (_pending.Count >= OutstandingLimit)
                {
                    BusyReads.Add(1);
                    throw new DashboardHistoryBusyException();
                }

                work = new SharedRead();
                _pending.Add(key, work);
                start = true;
            }

            work.Waiters++;
        }

        if (start)
            _ = ReadAsync(key, tag, work);

        try
        {
            return await work.Completion.Task.WaitAsync(ct);
        }
        finally
        {
            lock (_gate)
            {
                work.Waiters--;
                if (work.Waiters == 0 && RemoveCompleted(key, work))
                    work.Stop.Cancel();
            }
        }
    }

    /// <summary>Дожидается очереди и читает порцию в пределах текущей активации Runtime.</summary>
    private async Task ReadAsync(HistoryKey key, string tag, SharedRead work)
    {
        try
        {
            // Фоновое чтение держит собственный lease, даже если Web-клиенты уже закрыли страницы.
            using var lease = activity.Acquire();
            if (activity.WriteEpoch != key.Epoch)
                throw new RuntimeNotActiveException();

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(work.Stop.Token, lease.CancellationToken);
            var queued = Stopwatch.GetTimestamp();
            if (!await _reader.WaitAsync(TimeSpan.FromSeconds(12), stop.Token))
            {
                BusyReads.Add(1);
                throw new DashboardHistoryBusyException();
            }

            try
            {
                var started = Stopwatch.GetTimestamp();
                QueueTime.Record(Stopwatch.GetElapsedTime(queued, started).TotalMilliseconds);
                DataReads.Add(1);
                var result = await provider.GetTagTrendAsync(tag, key.From, key.To, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                ReadTime.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Complete(key, work, result);
            }
            finally
            {
                _reader.Release();
            }
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                RemoveCompleted(key, work);
                work.Completion.TrySetException(error);
                // Если подписчики ушли раньше завершения, исключение всё равно помечаем обработанным.
                _ = work.Completion.Task.Exception;
            }
        }
        finally
        {
            lock (_gate)
                work.Stop.Dispose();
        }
    }

    /// <summary>Сохраняет успешные данные в кэш и передаёт результат всем ожидающим клиентам.</summary>
    private void Complete(HistoryKey key, SharedRead work, ParamTrendResponse result)
    {
        lock (_gate)
        {
            if (RemoveCompleted(key, work) && result.Supported && result.Points.Count > 0)
            {
                var lifetime = key.To <= DateTime.UtcNow.AddMinutes(-2)
                    ? TimeSpan.FromMinutes(3)
                    : TimeSpan.FromSeconds(10);
                _cache.Set(key, result, new MemoryCacheEntryOptions
                {
                    Size = result.Points.Count,
                    AbsoluteExpirationRelativeToNow = lifetime
                });
            }

            work.Completion.TrySetResult(result);
        }
    }

    /// <summary>Удаляет именно эту операцию; вызов требует блокировки очереди.</summary>
    private bool RemoveCompleted(HistoryKey key, SharedRead work) =>
        _pending.TryGetValue(key, out var pending) && ReferenceEquals(pending, work) && _pending.Remove(key);

    /// <summary>Освобождает кэш порций и семафор чтения.</summary>
    public void Dispose()
    {
        _cache.Dispose();
        _reader.Dispose();
    }

    private sealed record HistoryKey(string Epoch, string Tag, DateTime From, DateTime To);

    private sealed class SharedRead
    {
        public CancellationTokenSource Stop { get; } = new();
        public TaskCompletionSource<ParamTrendResponse> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Waiters { get; set; }
    }
}

public sealed class DashboardHistoryBusyException : Exception;
