namespace DailyReport.Models.WardsModels
{
    /// <summary>
    /// Описание одного значения транспортабельности из секции
    /// <c>Transportability</c> в <c>appsettings.json</c>. В БД у пациента
    /// хранится <see cref="Code"/>, подписи можно менять свободно.
    /// </summary>
    public sealed class TransportabilityDefinition
    {
        /// <summary>Стабильный код в нижнем регистре (например, <c>ambulatory</c>).</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Подпись для экрана и списков.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Короткая подпись для печатных форм: «А», «Т», «НТ».</summary>
        public string ShortLabel { get; set; } = string.Empty;

        /// <summary>Порядок: меньше — выше.</summary>
        public int Order { get; set; }

        /// <summary>
        /// <c>false</c> — значение скрыто из выбора, но уже сохранённые значения
        /// пациентов продолжают отображаться.
        /// </summary>
        public bool Active { get; set; } = true;

        /// <summary>
        /// Тексты, которые приходят из витрины МИАС (<c>status_text</c>), например
        /// «амбулаторный». Сравнение без учёта регистра и пробелов по краям.
        /// </summary>
        public List<string> SourceValues { get; set; } = new();
    }

    /// <summary>Секция <c>Transportability</c> целиком.</summary>
    public sealed class TransportabilityOptions
    {
        /// <summary>Текст для незаполненного значения: «не задано».</summary>
        public string EmptyLabel { get; set; } = "не задано";

        public List<TransportabilityDefinition> Options { get; set; } = new();
    }
}
