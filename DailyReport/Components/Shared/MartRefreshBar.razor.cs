using DailyReport.Services.Reporting;
using DailyReport.Services.Samson.Refresh;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;

namespace DailyReport.Components.Shared;

/// <summary>
/// Полоса обновления витрины: кнопка, остаток глобального cooldown и сообщение.
/// Таймер живёт в singleton <see cref="IMartRefreshCoordinator"/>; компонент только
/// отображает состояние и инициирует обновление по нажатию/первой загрузке.
/// </summary>
public partial class MartRefreshBar : IDisposable
{
    [Inject] private IMartRefreshCoordinator Coordinator { get; set; } = default!;

    [Inject] private IMartRefreshService Refresh { get; set; } = default!;

    [Inject] private ReportingCalendar Calendar { get; set; } = default!;

    [Inject] private IOptions<MartRefreshOptions> Options { get; set; } = default!;

    /// <summary>Отчётные сутки, за которые читается витрина. Не заданы — текущие.</summary>
    [Parameter]
    public DateOnly? ReportDate { get; set; }

    /// <summary>
    /// Вызывается после УСПЕШНОГО обновления: страница перечитывает свои данные
    /// из нашей SQLite (в витрину она не ходит).
    /// </summary>
    [Parameter]
    public EventCallback OnRefreshed { get; set; }

    /// <summary>Компактный вид — для шапки сводки палат.</summary>
    [Parameter]
    public bool Compact { get; set; }

    private MartRefreshStatus _status = new();
    private long _seenVersion = -1;
    private System.Threading.Timer? _timer;
    private bool _subscribed;
    private bool _disposed;

    public MartRefreshStatus Status => _status;

    public bool Busy => _status.IsBusy;

    public string ButtonText
    {
        get
        {
            if (_status.IsBusy)
            {
                return MartRefreshText.PhaseLabel(_status.Phase);
            }

            return _status.RemainingSeconds > 0
                ? $"Обновить ({_status.RemainingSeconds} с)"
                : "Обновить";
        }
    }

    public string StatusText
    {
        get
        {
            if (_status.IsBusy)
            {
                return MartRefreshText.PhaseLabel(_status.Phase);
            }

            if (_status.IsFailed)
            {
                return MartRefreshText.PhaseLabel(MartRefreshPhase.Failed);
            }

            return _status.DataAsOf is DateTimeOffset asOf
                ? $"Данные на {asOf:dd.MM.yyyy HH:mm}"
                : "Данные витрины ещё не загружены";
        }
    }

    public string Hint => _status.IsBusy
        ? "Идёт обновление витрины…"
        : _status.RemainingSeconds > 0
            ? $"Следующее обновление будет доступно через {_status.RemainingSeconds} с. " +
              "Ограничение общее для всех пользователей и страниц."
            : "Запросить свежий срез витрины. Не чаще одного раза в " +
              $"{Options.Value.EffectiveCooldownSeconds} с.";

    protected override void OnInitialized()
    {
        _status = Coordinator.GetStatus();
        _seenVersion = _status.SuccessVersion;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        Coordinator.Changed += HandleChanged;
        _subscribed = true;

        _timer = new System.Threading.Timer(_ => _ = TickAsync(), null, 1000, 1000);

        if (Options.Value.AutoRefreshOnLoad)
        {
            await RefreshAsync();
        }
    }

    private async Task OnClick() => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var result = await Refresh.RefreshAsync(ReportDate ?? Calendar.Today);

        await InvokeAsync(async () =>
        {
            var versionChanged = result.SuccessVersion != _seenVersion;
            _seenVersion = result.SuccessVersion;
            _status = result;
            StateHasChanged();

            if (versionChanged)
            {
                await OnRefreshed.InvokeAsync();
            }
        });
    }

    /// <summary>
    /// Состояние изменилось в singleton (с любой ниши/контура). Перерисовываем и,
    /// если обновление удалось, просим страницу перечитать данные.
    /// </summary>
    private void HandleChanged()
    {
        if (_disposed)
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            if (_disposed)
            {
                return;
            }

            var status = Coordinator.GetStatus();
            var versionChanged = status.SuccessVersion != _seenVersion;
            _seenVersion = status.SuccessVersion;
            _status = status;
            StateHasChanged();

            if (versionChanged)
            {
                await OnRefreshed.InvokeAsync();
            }
        });
    }

    /// <summary>
    /// Секундный тик нужен только для обратного отсчёта: к витрине он не обращается.
    /// </summary>
    private async Task TickAsync()
    {
        if (_disposed)
        {
            return;
        }

        var status = Coordinator.GetStatus();

        if (status.RemainingSeconds == _status.RemainingSeconds &&
            status.Phase == _status.Phase)
        {
            return;
        }

        _status = status;

        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception)
        {
            // Контур уже закрыт (перезагрузка/уход со страницы) — рисовать некуда.
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _timer = null;

        if (_subscribed)
        {
            Coordinator.Changed -= HandleChanged;
            _subscribed = false;
        }
    }
}
