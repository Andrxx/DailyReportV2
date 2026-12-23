using System.Text.RegularExpressions;
using DailyReport.Models;
using DailyReport.Models.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Security
{
    /// <summary>
    /// Учётные записи, пароли и настройки авторизации.
    /// Пароли хранятся только в виде хешей ASP.NET Core PasswordHasher.
    /// </summary>
    public sealed class UserAccountService
    {
        public const string InitialAdminLogin = "admin";

        private static readonly Regex LoginRegex = new(
            @"^[a-z0-9][a-z0-9._-]{1,63}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly ApplicationContext _context;
        private readonly IPasswordHasher<UserAccount> _hasher;

        public UserAccountService(ApplicationContext context, IPasswordHasher<UserAccount> hasher)
        {
            _context = context;
            _hasher = hasher;
        }

        public List<UserAccount> GetAll()
        {
            return _context.UserAccounts
                .AsNoTracking()
                .OrderBy(u => u.Role)
                .ThenBy(u => u.Login)
                .ToList();
        }

        public UserAccount? GetById(int id)
        {
            return _context.UserAccounts.FirstOrDefault(u => u.Id == id);
        }

        public UserAccount? GetByLogin(string? login)
        {
            var normalized = NormalizeLogin(login);
            if (normalized.Length == 0) return null;

            return _context.UserAccounts.FirstOrDefault(u => u.Login == normalized);
        }

        public UserAccount? GetInitialAdmin()
        {
            return _context.UserAccounts.FirstOrDefault(u => u.Login == InitialAdminLogin && u.Role == UserRole.Admin);
        }

        public SecuritySettings GetSettings()
        {
            var settings = _context.SecuritySettings.FirstOrDefault(s => s.Id == 1);
            if (settings is null)
            {
                settings = new SecuritySettings { Id = 1 };
                _context.SecuritySettings.Add(settings);
                _context.SaveChanges();
            }

            return settings;
        }

        public bool RequireLoginForProtectedPages => GetSettings().RequireLoginForProtectedPages;

        public void SetRequireLoginForProtectedPages(bool value)
        {
            var settings = GetSettings();
            settings.RequireLoginForProtectedPages = value;
            _context.SaveChanges();
        }

        /// <summary>
        /// Первичная настройка завершена, если установлен признак или у admin уже есть хеш.
        /// </summary>
        public bool IsAdminSetupCompleted()
        {
            var settings = GetSettings();
            if (settings.AdminSetupCompleted) return true;

            var admin = GetInitialAdmin();
            if (!string.IsNullOrEmpty(admin?.PasswordHash))
            {
                settings.AdminSetupCompleted = true;
                _context.SaveChanges();
                return true;
            }

            return false;
        }

        /// <summary>Первичная установка пароля администратора admin.</summary>
        public bool TrySetInitialAdminPassword(string? password, string? confirmPassword, out string? error)
        {
            error = null;

            if (IsAdminSetupCompleted())
            {
                error = "Первичная настройка уже завершена.";
                return false;
            }

            if (string.IsNullOrEmpty(password))
            {
                error = "Введите пароль.";
                return false;
            }

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            {
                error = "Пароли не совпадают.";
                return false;
            }

            var admin = GetInitialAdmin();
            if (admin is null)
            {
                error = "Учётная запись admin не найдена. Примените миграцию базы данных.";
                return false;
            }

            admin.PasswordHash = _hasher.HashPassword(admin, password);
            admin.AllDepartments = true;
            admin.DepartmentId = null;
            admin.UpdatedAt = DateTime.UtcNow;

            var settings = GetSettings();
            settings.AdminSetupCompleted = true;
            _context.SaveChanges();
            return true;
        }

        /// <summary>Проверка логина и пароля. Возвращает учётную запись при успехе.</summary>
        public UserAccount? Authenticate(string? login, string? password)
        {
            if (string.IsNullOrEmpty(password)) return null;

            var account = GetByLogin(login);
            if (account is null || string.IsNullOrEmpty(account.PasswordHash)) return null;

            var result = _hasher.VerifyHashedPassword(account, account.PasswordHash, password);
            if (result == PasswordVerificationResult.Failed) return null;

            if (result == PasswordVerificationResult.SuccessRehashNeeded)
            {
                account.PasswordHash = _hasher.HashPassword(account, password);
                account.UpdatedAt = DateTime.UtcNow;
                _context.SaveChanges();
            }

            return account;
        }

        public bool TryCreateUser(
            string? login,
            string? displayName,
            UserRole role,
            int? departmentId,
            bool allDepartments,
            string? password,
            out string? error)
        {
            error = null;
            var normalizedLogin = NormalizeLogin(login);
            var normalizedName = (displayName ?? string.Empty).Trim();

            if (!TryValidateProfile(normalizedLogin, normalizedName, role, departmentId, allDepartments, null, out error))
            {
                return false;
            }

            if (string.IsNullOrEmpty(password))
            {
                error = "Введите пароль.";
                return false;
            }

            if (_context.UserAccounts.Any(u => u.Login == normalizedLogin))
            {
                error = "Пользователь с таким логином уже существует.";
                return false;
            }

            var user = new UserAccount
            {
                Login = normalizedLogin,
                DisplayName = normalizedName,
                Role = role,
                DepartmentId = role is UserRole.Admin or UserRole.Guard || allDepartments ? null : departmentId,
                AllDepartments = role == UserRole.Admin || (role != UserRole.Guard && allDepartments),
                CreatedAt = DateTime.UtcNow
            };
            user.PasswordHash = _hasher.HashPassword(user, password);

            _context.UserAccounts.Add(user);
            _context.SaveChanges();
            return true;
        }

        public bool TryUpdateUser(
            int id,
            string? login,
            string? displayName,
            UserRole role,
            int? departmentId,
            bool allDepartments,
            out string? error)
        {
            error = null;
            var user = _context.UserAccounts.FirstOrDefault(u => u.Id == id);
            if (user is null)
            {
                error = "Пользователь не найден.";
                return false;
            }

            var normalizedLogin = NormalizeLogin(login);
            var normalizedName = (displayName ?? string.Empty).Trim();

            if (!TryValidateProfile(normalizedLogin, normalizedName, role, departmentId, allDepartments, id, out error))
            {
                return false;
            }

            if (user.Role == UserRole.Admin && role != UserRole.Admin
                && _context.UserAccounts.Count(u => u.Role == UserRole.Admin) <= 1)
            {
                error = "Нельзя лишить прав последнего администратора.";
                return false;
            }

            user.Login = normalizedLogin;
            user.DisplayName = normalizedName;
            user.Role = role;
            user.DepartmentId = role is UserRole.Admin or UserRole.Guard || allDepartments ? null : departmentId;
            user.AllDepartments = role == UserRole.Admin || (role != UserRole.Guard && allDepartments);
            user.UpdatedAt = DateTime.UtcNow;
            _context.SaveChanges();
            return true;
        }

        public bool TryChangePassword(int id, string? newPassword, out string? error)
        {
            error = null;
            var user = _context.UserAccounts.FirstOrDefault(u => u.Id == id);
            if (user is null)
            {
                error = "Пользователь не найден.";
                return false;
            }

            if (string.IsNullOrEmpty(newPassword))
            {
                error = "Введите новый пароль.";
                return false;
            }

            user.PasswordHash = _hasher.HashPassword(user, newPassword);
            user.UpdatedAt = DateTime.UtcNow;
            _context.SaveChanges();
            return true;
        }

        private bool TryValidateProfile(
            string login,
            string displayName,
            UserRole role,
            int? departmentId,
            bool allDepartments,
            int? currentUserId,
            out string? error)
        {
            error = null;

            if (!LoginRegex.IsMatch(login))
            {
                error = "Логин: 2–64 символа, только латиница, цифры, точка, дефис или подчёркивание.";
                return false;
            }

            if (displayName.Length == 0)
            {
                error = "Введите отображаемое имя.";
                return false;
            }

            if (!Enum.IsDefined(role))
            {
                error = "Неизвестная роль.";
                return false;
            }

            if (_context.UserAccounts.Any(u => u.Login == login && u.Id != currentUserId))
            {
                error = "Пользователь с таким логином уже существует.";
                return false;
            }

            var requiresDepartment = role is UserRole.Employee or UserRole.Operator;
            if (requiresDepartment && !allDepartments)
            {
                if (departmentId is null || !_context.Departments.Any(d => d.Id == departmentId.Value))
                {
                    error = "Выберите отделение или включите доступ ко всем отделениям.";
                    return false;
                }
            }

            return true;
        }

        public static string NormalizeLogin(string? login)
        {
            return (login ?? string.Empty).Trim().ToLowerInvariant();
        }
    }
}
