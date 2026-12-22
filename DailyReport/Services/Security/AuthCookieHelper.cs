using System.Security.Claims;
using DailyReport.Models.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DailyReport.Services.Security
{
    /// <summary>Формирование claims и cookie-сессии приложения.</summary>
    public static class AuthCookieHelper
    {
        public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

        /// <summary>Практически бессрочная сессия: выход только явным действием.</summary>
        public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(3650);

        public const string LoginClaim = "dailyreport:login";
        public const string DepartmentClaim = "dailyreport:department_id";
        public const string AllDepartmentsClaim = "dailyreport:all_departments";

        public static ClaimsPrincipal CreatePrincipal(UserAccount user)
        {
            var displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Login : user.DisplayName;
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, displayName),
                new(ClaimTypes.Role, user.Role.ToString()),
                new(LoginClaim, user.Login),
                new(DepartmentClaim, user.DepartmentId?.ToString() ?? string.Empty),
                new(AllDepartmentsClaim, user.AllDepartments ? "true" : "false")
            };

            return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
        }

        public static Task SignInAsync(HttpContext context, UserAccount user)
        {
            var properties = new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = DateTimeOffset.UtcNow.Add(SessionLifetime),
                AllowRefresh = false
            };

            return context.SignInAsync(Scheme, CreatePrincipal(user), properties);
        }
    }
}
