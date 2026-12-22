using DailyReport.Models;
using DailyReport.Services.Security;
using DailyReport.Services.Wards;
using Microsoft.AspNetCore.Components;

namespace DailyReport.Components.Pages.Places;

/// <summary>
/// Индекс «Пациенты (Самсон)»: список отделений, участвующих в размещении
/// (<c>ShowOnWards</c>). Ссылка «Вся больница» на дашборд убрана (22.12.2026),
/// сама страница /samson/dashboard остаётся.
/// </summary>
public partial class SamsonPlacesAdministration
{
    [Inject] private WardService WardService { get; set; } = default!;

    [Inject] private CurrentUserService CurrentUser { get; set; } = default!;

    public List<Department> Departments { get; set; } = new();

    public bool AccessDenied { get; private set; }

    public bool LoginRequired { get; private set; }

    public string AccessDeniedMessage { get; private set; } = "У вас нет доступа к этой странице.";

    protected override async Task OnInitializedAsync()
    {
        var access = await CurrentUser.CheckIndexPageAsync(requiresAuthWhenFlagOn: true);
        if (access != PageAccessResult.Allowed)
        {
            AccessDenied = true;
            LoginRequired = access == PageAccessResult.LoginRequired;
            AccessDeniedMessage = LoginRequired
                ? "Для доступа к разделу «Пациенты» войдите в систему."
                : "У вас нет доступа к разделу «Пациенты».";
            return;
        }

        Departments = await CurrentUser.FilterDepartmentsAsync(WardService.GetWardDepartments());
    }
}
