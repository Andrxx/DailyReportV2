using DailyReport.Services.Samson.Refresh;
using Microsoft.AspNetCore.Components;

namespace DailyReport.Components.Shared;

/// <summary>
/// Время фиксации данных витрины по одному нашему отделению. Подписывается на
/// singleton, поэтому обновляется без перезагрузки страницы — как только
/// обновление витрины завершилось.
/// </summary>
public partial class MartDepartmentTime : IDisposable
{
    [Inject] private IMartRefreshCoordinator Coordinator { get; set; } = default!;

    [Parameter]
    public int DepartmentId { get; set; }

    private MartRefreshStatus _status = new();
    private bool _subscribed;
    private bool _disposed;

    public string Text =>
        MartRefreshText.DataAsOfText(_status, DepartmentId) ?? "нет данных";

    protected override void OnInitialized()
    {
        _status = Coordinator.GetStatus();
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        Coordinator.Changed += HandleChanged;
        _subscribed = true;
    }

    private void HandleChanged()
    {
        if (_disposed)
        {
            return;
        }

        _ = InvokeAsync(() =>
        {
            if (_disposed)
            {
                return;
            }

            _status = Coordinator.GetStatus();
            StateHasChanged();
        });
    }

    public void Dispose()
    {
        _disposed = true;

        if (_subscribed)
        {
            Coordinator.Changed -= HandleChanged;
            _subscribed = false;
        }
    }
}
