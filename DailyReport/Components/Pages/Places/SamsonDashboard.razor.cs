using DailyReport.Services.Places;
using DailyReport.Services.Reporting;
using DailyReport.Services.Security;
using DailyReport.Services.Wards;
using Microsoft.AspNetCore.Components;

namespace DailyReport.Components.Pages.Places;

public partial class SamsonDashboard
{
    [Inject] private WardService WardService { get; set; } = default!;

    [Inject] private ReportingCalendar Calendar { get; set; } = default!;

    [Inject] private CurrentUserService CurrentUser { get; set; } = default!;

    public WardBoardData Board { get; set; } = new();

    public DateOnly ReportDate { get; set; }

    public bool AccessDenied { get; private set; }

    public bool LoginRequired { get; private set; }

    public string AccessDeniedMessage { get; private set; } = "У вас нет доступа к этой странице.";

    protected override async Task OnInitializedAsync()
    {
        var access = await CurrentUser.CheckIndexPageAsync(
            requiresAuthWhenFlagOn: true,
            requireAllDepartmentsWhenAuthenticated: true);
        if (access != PageAccessResult.Allowed)
        {
            AccessDenied = true;
            LoginRequired = access == PageAccessResult.LoginRequired;
            AccessDeniedMessage = LoginRequired
                ? "Для доступа к общебольничной доске пациентов войдите в систему."
                : "Доступ к общебольничной доске пациентов есть только у администраторов и пользователей с доступом ко всем отделениям.";
            Board = new WardBoardData();
            return;
        }

        ReportDate = Calendar.Today;
        Board = WardService.GetWardBoard();
    }

    /// <summary>
    /// Перечитать доску после успешного обновления витрины. Страница читает нашу
    /// SQLite, а не витрину: чтение и импорт делает <c>IMartRefreshService</c>.
    /// </summary>
    public Task ReloadBoard()
    {
        Board = WardService.GetWardBoard();
        return InvokeAsync(StateHasChanged);
    }
}
