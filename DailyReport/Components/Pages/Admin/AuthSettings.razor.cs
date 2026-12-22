using DailyReport.Services.Security;
using Microsoft.AspNetCore.Components;

namespace DailyReport.Components.Pages.Admin;

public partial class AuthSettings : ComponentBase
{
    [Inject] private UserAccountService Accounts { get; set; } = default!;

    public bool RequireLoginForProtectedPages { get; set; }

    public string? Message { get; set; }

    protected override void OnInitialized()
    {
        RequireLoginForProtectedPages = Accounts.RequireLoginForProtectedPages;
    }

    private void Save()
    {
        Accounts.SetRequireLoginForProtectedPages(RequireLoginForProtectedPages);
        Message = RequireLoginForProtectedPages
            ? "Флаг включён: «Пациенты» и «Администрирование (палаты)» требуют входа."
            : "Флаг выключен: «Пациенты» и «Администрирование (палаты)» доступны анонимно.";
    }
}
