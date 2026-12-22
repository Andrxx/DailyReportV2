using DailyReport.Models;
using DailyReport.Models.Security;
using DailyReport.Services.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Components.Pages.Admin;

public partial class UsersManagement : ComponentBase
{
    private static readonly UserRole[] RoleValues = Enum.GetValues<UserRole>();

    private readonly Dictionary<int, string> _newPasswords = new();

    [Inject] private UserAccountService Accounts { get; set; } = default!;

    [Inject] private ApplicationContext Context { get; set; } = default!;

    public List<UserAccount> Users { get; set; } = new();

    public List<Department> Departments { get; set; } = new();

    public string NewLogin { get; set; } = string.Empty;

    public string NewDisplayName { get; set; } = string.Empty;

    public UserRole NewRole { get; set; } = UserRole.Employee;

    public int NewDepartmentId { get; set; }

    public bool NewAllDepartments { get; set; }

    public string NewPassword { get; set; } = string.Empty;

    public string? Error { get; set; }

    public string? Success { get; set; }

    protected override void OnInitialized()
    {
        Load();
    }

    private void Load()
    {
        Users = Accounts.GetAll();
        Departments = Context.Departments.AsNoTracking().OrderBy(d => d.ShowOrder).ToList();
    }

    private void AddUser()
    {
        Error = null;
        Success = null;

        if (!Accounts.TryCreateUser(
                NewLogin,
                NewDisplayName,
                NewRole,
                NewDepartmentId > 0 ? NewDepartmentId : null,
                NewAllDepartments,
                NewPassword,
                out var error))
        {
            Error = error;
            return;
        }

        NewLogin = string.Empty;
        NewDisplayName = string.Empty;
        NewRole = UserRole.Employee;
        NewDepartmentId = 0;
        NewAllDepartments = false;
        NewPassword = string.Empty;
        Success = "Пользователь создан.";
        Load();
    }

    private void UpdateUser(UserAccount row)
    {
        Error = null;
        Success = null;

        if (!Accounts.TryUpdateUser(
                row.Id,
                row.Login,
                row.DisplayName,
                row.Role,
                row.DepartmentId,
                row.AllDepartments,
                out var error))
        {
            Error = error;
            return;
        }

        if (_newPasswords.TryGetValue(row.Id, out var password) && !string.IsNullOrEmpty(password))
        {
            if (!Accounts.TryChangePassword(row.Id, password, out error))
            {
                Error = error;
                return;
            }

            _newPasswords.Remove(row.Id);
            Success = "Пользователь и пароль сохранены.";
        }
        else
        {
            Success = "Пользователь сохранён.";
        }

        Load();
    }

    private void OnNewDepartmentChanged(ChangeEventArgs e)
    {
        NewDepartmentId = ParseDepartmentId(e.Value);
    }

    private void OnRowDepartmentChanged(UserAccount row, ChangeEventArgs e)
    {
        var id = ParseDepartmentId(e.Value);
        row.DepartmentId = id > 0 ? id : null;
    }

    private string GetNewPassword(int userId) =>
        _newPasswords.TryGetValue(userId, out var value) ? value : string.Empty;

    private void SetNewPassword(int userId, ChangeEventArgs e)
    {
        _newPasswords[userId] = e.Value?.ToString() ?? string.Empty;
    }

    private static int ParseDepartmentId(object? value) =>
        int.TryParse(value?.ToString(), out var id) ? id : 0;
}
