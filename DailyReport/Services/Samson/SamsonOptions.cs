namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Настройки коннектора МИС «Самсон»: секция <c>Samson</c> в <c>appsettings.json</c>,
    /// на сервере переопределяется переменными окружения (<c>Samson__BaseUrl</c> и т.д.).
    ///
    /// Сейчас НЕ читаются: работает мок в процессе (<see cref="MockSamsonConnector"/>),
    /// обращаться по сети некуда. Класс заведён заранее, чтобы адрес коннектора
    /// не оказался зашит в коде, когда появится HTTP-клиент.
    /// </summary>
    public sealed class SamsonOptions
    {
        /// <summary>Базовый адрес Python-коннектора, например <c>http://10.0.0.5:8000</c>.</summary>
        public string? BaseUrl { get; set; }

        /// <summary>Таймаут запроса в секундах. 0 или меньше — значение по умолчанию.</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>Токен доступа, если коннектор его потребует. Пустой — заголовок не отправляется.</summary>
        public string? ApiKey { get; set; }
    }
}
