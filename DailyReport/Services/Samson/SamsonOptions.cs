namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Настройки взаимодействия с МИС «Самсон»: секция <c>Samson</c> в
    /// <c>appsettings.json</c>, на сервере переопределяется переменными окружения
    /// (<c>Samson__Transport</c>, <c>Samson__ConnectionString</c> и т.д.).
    ///
    /// Транспорт выбирается флагом <see cref="Transport"/>:
    /// - <c>Mock</c> (по умолчанию) — срез в процессе, боевой витрины на машине
    ///   разработчика нет;
    /// - <c>Postgres</c> — чтение витрины PostgreSQL через ADO.NET (Npgsql).
    ///
    /// Строка подключения к витрине в коде НЕ прописывается и в <c>appsettings.json</c>
    /// реальный пароль не хранится: на сервере её задаёт
    /// <c>Samson__ConnectionString</c>. Запись в витрину запрещена — только <c>SELECT</c>.
    ///
    /// <see cref="BaseUrl"/>, <see cref="TimeoutSeconds"/> и <see cref="ApiKey"/> —
    /// legacy АПИ-шов (HTTP-коннектор отложен 14.11.2026). Не удалять: при изменении
    /// политики МИС к ним можно вернуться.
    /// </summary>
    public sealed class SamsonOptions
    {
        /// <summary>Имя реализации транспорта: <c>Mock</c> или <c>Postgres</c>.</summary>
        public string Transport { get; set; } = "Mock";

        /// <summary>
        /// Строка подключения к витрине PostgreSQL (роль только на чтение).
        /// Пустая — транспорт <c>Postgres</c> недоступен и импорт сообщает об этом.
        /// </summary>
        public string? ConnectionString { get; set; }

        /// <summary>Таймаут команды чтения витрины в секундах. 0 или меньше — значение по умолчанию.</summary>
        public int CommandTimeoutSeconds { get; set; } = 15;

        /// <summary>Базовый адрес Python-коннектора, например <c>http://10.0.0.5:8000</c> (legacy).</summary>
        public string? BaseUrl { get; set; }

        /// <summary>Таймаут запроса в секундах. 0 или меньше — значение по умолчанию (legacy).</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>Токен доступа, если коннектор его потребует. Пустой — заголовок не отправляется (legacy).</summary>
        public string? ApiKey { get; set; }
    }
}
