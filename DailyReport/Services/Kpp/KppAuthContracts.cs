namespace DailyReport.Services.Kpp
{
    /// <summary>Политика доступа к API модуля КПП: администратор или охрана.</summary>
    public static class KppAuthPolicy
    {
        public const string Name = "KppAccess";
    }

    /// <summary>Запрос входа в модуль КПП (логин и пароль проверяются на основном сервере).</summary>
    public sealed record KppLoginRequest(string? Login, string? Password);
}
