namespace DailyReport.Models.Security
{
    /// <summary>Роли приложения. Фиксированный набор, хранится в БД числом.</summary>
    public enum UserRole
    {
        Admin = 0,
        Employee = 1,
        Operator = 2,
        Guard = 3
    }

    /// <summary>Учётная запись приложения. Сотрудники создаются только через админку.</summary>
    public class UserAccount
    {
        public int Id { get; set; }

        /// <summary>Уникальный латинский логин (хранится в нижнем регистре).</summary>
        public string Login { get; set; } = string.Empty;

        /// <summary>Отображаемое имя в шапке и в списке пользователей.</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>Хеш пароля (ASP.NET Core PasswordHasher). Пустая строка — пароль ещё не задан.</summary>
        public string PasswordHash { get; set; } = string.Empty;

        public UserRole Role { get; set; } = UserRole.Employee;

        /// <summary>Отделение доступа для ролей Employee/Operator (если не включено AllDepartments).</summary>
        public int? DepartmentId { get; set; }

        /// <summary>Доступ ко всем отделениям без админских прав.</summary>
        public bool AllDepartments { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>Настройки авторизации (одна строка Id = 1).</summary>
    public class SecuritySettings
    {
        public int Id { get; set; } = 1;

        /// <summary>Требовать вход на страницах «Пациенты» и «Администрирование (палаты)».</summary>
        public bool RequireLoginForProtectedPages { get; set; }

        /// <summary>Первичная настройка пароля администратора завершена.</summary>
        public bool AdminSetupCompleted { get; set; }
    }

    public static class UserRoleExtensions
    {
        public static string ToDisplayName(this UserRole role) => role switch
        {
            UserRole.Admin => "Администратор",
            UserRole.Employee => "Сотрудник",
            UserRole.Operator => "Оператор",
            UserRole.Guard => "Охрана",
            _ => role.ToString()
        };
    }
}
