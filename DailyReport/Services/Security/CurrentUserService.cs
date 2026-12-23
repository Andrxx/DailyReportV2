using System.Security.Claims;
using DailyReport.Models;
using DailyReport.Models.Security;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Security
{
    public enum PageAccessResult
    {
        Allowed,
        LoginRequired,
        Denied
    }

    /// <summary>
    /// Текущий пользователь и проверки доступа для страниц.
    /// Учётная запись читается из БД, чтобы изменения роли/отделения применялись без пересоздания cookie.
    /// </summary>
    public sealed class CurrentUserService
    {
        private readonly AuthenticationStateProvider _authenticationStateProvider;
        private readonly ApplicationContext _context;

        public CurrentUserService(AuthenticationStateProvider authenticationStateProvider, ApplicationContext context)
        {
            _authenticationStateProvider = authenticationStateProvider;
            _context = context;
        }

        public async Task<UserAccount?> GetCurrentUserAsync()
        {
            var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
            return await GetUserAsync(state.User);
        }

        public async Task<UserAccount?> GetUserAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity?.IsAuthenticated != true) return null;

            var idValue = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(idValue, out var userId)) return null;

            return await _context.UserAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId);
        }

        public async Task<bool> RequireLoginForProtectedPagesAsync()
        {
            var settings = await _context.SecuritySettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
            return settings?.RequireLoginForProtectedPages ?? false;
        }

        /// <summary>
        /// Проверка страницы конкретного отделения.
        /// Анонимный доступ разрешён, если страница не входит в защищаемые флагом;
        /// для вошедшего пользователя отделение всегда проверяется.
        /// </summary>
        public async Task<PageAccessResult> CheckDepartmentPageAsync(int departmentId, bool requiresAuthWhenFlagOn)
        {
            var user = await GetCurrentUserAsync();
            if (user is null)
            {
                return requiresAuthWhenFlagOn && await RequireLoginForProtectedPagesAsync()
                    ? PageAccessResult.LoginRequired
                    : PageAccessResult.Allowed;
            }

            if (user.Role == UserRole.Guard) return PageAccessResult.Denied;
            if (user.Role == UserRole.Admin || user.AllDepartments) return PageAccessResult.Allowed;
            return user.DepartmentId == departmentId ? PageAccessResult.Allowed : PageAccessResult.Denied;
        }

        /// <summary>
        /// Проверка индексной страницы. Для scoped-пользователя список отделений потом фильтруется.
        /// requireAllDepartmentsWhenAuthenticated — для общебольничных страниц (например, дашборда пациентов).
        /// </summary>
        public async Task<PageAccessResult> CheckIndexPageAsync(
            bool requiresAuthWhenFlagOn,
            bool requireAllDepartmentsWhenAuthenticated = false)
        {
            var user = await GetCurrentUserAsync();
            if (user is null)
            {
                return requiresAuthWhenFlagOn && await RequireLoginForProtectedPagesAsync()
                    ? PageAccessResult.LoginRequired
                    : PageAccessResult.Allowed;
            }

            if (user.Role == UserRole.Guard) return PageAccessResult.Denied;
            if (user.Role == UserRole.Admin || user.AllDepartments) return PageAccessResult.Allowed;
            return requireAllDepartmentsWhenAuthenticated ? PageAccessResult.Denied : PageAccessResult.Allowed;
        }

        public async Task<bool> CanEditPastReportsAsync(int departmentId)
        {
            var user = await GetCurrentUserAsync();
            if (user is null) return false;
            if (user.Role == UserRole.Admin) return true;
            if (user.Role != UserRole.Operator) return false;
            return user.AllDepartments || user.DepartmentId == departmentId;
        }

        /// <summary>
        /// Удаление локальной записи пациента из нашей БД: доступно администратору,
        /// сотруднику и оператору в пределах доступных им отделений.
        /// </summary>
        public async Task<bool> CanDeletePatientAsync(int departmentId)
        {
            var user = await GetCurrentUserAsync();
            if (user is null) return false;

            return user.Role switch
            {
                UserRole.Admin => true,
                UserRole.Employee or UserRole.Operator =>
                    user.AllDepartments || user.DepartmentId == departmentId,
                _ => false
            };
        }

        public async Task<List<Department>> FilterDepartmentsAsync(IEnumerable<Department> departments)
        {
            var all = departments.ToList();
            var user = await GetCurrentUserAsync();
            if (user is null || user.Role == UserRole.Admin || user.AllDepartments) return all;
            if (user.DepartmentId is null) return new List<Department>();

            return all.Where(d => d.Id == user.DepartmentId.Value).ToList();
        }
    }
}
