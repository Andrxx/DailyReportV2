using Microsoft.Extensions.Options;

namespace DailyReport.Services.Samson.Refresh
{
    /// <summary>
    /// Реализация глобального gate. Весь доступ к состоянию — под одним lock:
    /// попыток одновременно не больше одной, cooldown стартует в НАЧАЛЕ обращения
    /// к витрине (а не после завершения), неудачная попытка тоже расходует cooldown.
    /// </summary>
    public sealed class MartRefreshCoordinator : IMartRefreshCoordinator
    {
        private readonly object _lock = new();
        private readonly MartRefreshOptions _options;

        private long _attemptId;
        private DateTimeOffset _nextAllowedAtUtc;
        private DateTimeOffset? _lastAttemptUtc;
        private DateTimeOffset? _lastSuccessUtc;
        private DateTimeOffset? _dataAsOf;
        private IReadOnlyDictionary<int, DateTimeOffset> _departmentDataAsOf
            = new Dictionary<int, DateTimeOffset>();
        private long _successVersion;
        private string? _message;
        private string? _error;
        private MartRefreshPhase _phase = MartRefreshPhase.Idle;
        private TaskCompletionSource<MartRefreshStatus>? _completion;
        private bool _busy;

        public MartRefreshCoordinator(IOptions<MartRefreshOptions> options)
        {
            _options = options.Value;
        }

        public event Action? Changed;

        public MartRefreshStatus GetStatus()
        {
            lock (_lock)
            {
                return BuildStatus(DateTimeOffset.UtcNow);
            }
        }

        public MartRefreshLease TryAcquire(DateTimeOffset now)
        {
            MartRefreshLease lease;
            var changed = false;

            lock (_lock)
            {
                // 1. Уже идёт чужая попытка: новый вызов к витрине НЕ делается,
                //    дожидаемся общего результата.
                if (_busy && _completion is not null)
                {
                    return new MartRefreshLease
                    {
                        Id = _attemptId,
                        IsJoiner = true,
                        Completion = _completion.Task
                    };
                }

                // 2. Cooldown активен: информируем, а не ставим в очередь.
                if (now < _nextAllowedAtUtc)
                {
                    return new MartRefreshLease
                    {
                        Id = _attemptId,
                        IsThrottled = true
                    };
                }

                // 3. Gate свободен — становимся владельцем попытки.
                _attemptId++;
                _nextAllowedAtUtc = now.AddSeconds(_options.EffectiveCooldownSeconds);
                _lastAttemptUtc = now;
                _phase = MartRefreshPhase.Triggering;
                _busy = true;
                _error = null;
                _message = null;
                _completion = new TaskCompletionSource<MartRefreshStatus>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

                lease = new MartRefreshLease
                {
                    Id = _attemptId,
                    IsOwner = true,
                    Completion = _completion.Task
                };
                changed = true;
            }

            if (changed)
            {
                RaiseChanged();
            }

            return lease;
        }

        public void ReportProgress(MartRefreshLease lease, MartRefreshPhase phase, string? message = null)
        {
            lock (_lock)
            {
                if (lease.Id != _attemptId)
                {
                    return;
                }

                _phase = phase;

                if (message is not null)
                {
                    _message = message;
                }
            }

            RaiseChanged();
        }

        public void ReportSuccess(
            MartRefreshLease lease,
            DateTimeOffset? dataAsOf,
            IReadOnlyDictionary<int, DateTimeOffset>? departmentDataAsOf,
            string? message = null)
        {
            lock (_lock)
            {
                if (lease.Id != _attemptId)
                {
                    return;
                }

                _phase = MartRefreshPhase.Success;
                _lastSuccessUtc = DateTimeOffset.UtcNow;
                _successVersion++;

                if (dataAsOf is not null)
                {
                    _dataAsOf = dataAsOf;
                }

                if (departmentDataAsOf is not null && departmentDataAsOf.Count > 0)
                {
                    _departmentDataAsOf = new Dictionary<int, DateTimeOffset>(departmentDataAsOf);
                }

                _message = message;
                _error = null;
            }

            RaiseChanged();
        }

        public void ReportFailure(MartRefreshLease lease, string error)
        {
            lock (_lock)
            {
                if (lease.Id != _attemptId)
                {
                    return;
                }

                _phase = MartRefreshPhase.Failed;
                _error = error;
            }

            RaiseChanged();
        }

        public void Complete(MartRefreshLease lease)
        {
            MartRefreshStatus? status = null;
            TaskCompletionSource<MartRefreshStatus>? completion = null;

            lock (_lock)
            {
                // Защита от stale-завершения: старый lease не портит новое состояние.
                if (lease.Id != _attemptId)
                {
                    return;
                }

                _busy = false;

                if (_phase is not (MartRefreshPhase.Success or MartRefreshPhase.Failed))
                {
                    // Сюда попадаем только при неожиданном выходе без отчёта.
                    _phase = MartRefreshPhase.Failed;
                    _error ??= "Обновление прервано без результата.";
                }

                completion = _completion;
                _completion = null;
                status = BuildStatus(DateTimeOffset.UtcNow);
            }

            completion?.TrySetResult(status!);
            RaiseChanged();
        }

        private MartRefreshStatus BuildStatus(DateTimeOffset now)
        {
            var remaining = 0;

            if (_nextAllowedAtUtc > now)
            {
                remaining = (int)Math.Ceiling((_nextAllowedAtUtc - now).TotalSeconds);
            }

            return new MartRefreshStatus
            {
                Phase = _phase,
                Source = _options.Source,
                NextAllowedAtUtc = _nextAllowedAtUtc,
                RemainingSeconds = remaining,
                LastAttemptUtc = _lastAttemptUtc,
                LastSuccessUtc = _lastSuccessUtc,
                DataAsOf = _dataAsOf,
                DepartmentDataAsOf = _departmentDataAsOf,
                SuccessVersion = _successVersion,
                Message = _message,
                Error = _error
            };
        }

        private void RaiseChanged()
        {
            // Подписчики — Blazor-компоненты; они сами уходят в InvokeAsync.
            Changed?.Invoke();
        }
    }
}
