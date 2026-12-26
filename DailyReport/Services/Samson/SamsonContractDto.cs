using System.Text.Json.Serialization;

namespace DailyReport.Services.Samson
{
    /// <summary>
    /// Контрактный объект <c>DepartmentReport</c> — ответ коннектора МИС «Самсон»
    /// на запрос сводки одного отделения за отчётные сутки.
    ///
    /// Описание контракта: <c>docs/samson/api-contract-svodka.md</c> (§ 5),
    /// расшифровка «поле → строка сводки»: <c>docs/samson/dto-svodka-annotated.md</c>.
    ///
    /// ПОЧЕМУ ВСЕ ЧИСЛА <c>int?</c>:
    /// контракт различает «данных нет» и «явный ноль». <c>null</c> (поля нет или оно null)
    /// означает, что МИС данных не прислала, и соответствующее поле в нашей БД
    /// НЕ МЕНЯЕТСЯ. Явный <c>0</c> — это посчитанное значение, его пишем как есть.
    /// Приведение к int здесь недопустимо: null молча стал бы нулём и затёр ручной ввод.
    ///
    /// Дату <see cref="Date"/> намеренно держим строкой, а не <c>DateOnly</c>:
    /// битое значение должно давать понятное сообщение проверки, а не падать
    /// с исключением десериализации.
    /// </summary>
    public sealed class SamsonDepartmentReport
    {
        /// <summary>Версия контракта, ожидается <c>1.x</c>.</summary>
        [JsonPropertyName("schemaVersion")]
        public string? SchemaVersion { get; set; }

        /// <summary>
        /// ВРЕМЯ ФИКСАЦИИ ДАННЫХ — обязательное поле (ISO 8601 со смещением, ожидается +03:00).
        /// Момент, НА КОТОРЫЙ верны цифры: в режиме снимка — время его снятия
        /// (<c>health.sourceDb.snapshotAt</c>), при прямом чтении — момент расчёта по живой МИС.
        ///
        /// Почему не <see cref="GeneratedAt"/>: сводка на случай ЧС, и в режиме снимка
        /// ответ формируется сейчас, а данные могут быть суточной давности. Подставлять
        /// время импорта/сохранения вместо этого поля ЗАПРЕЩЕНО. Отсутствие <c>asOf</c> —
        /// отказ импорта (см. <c>docs/samson/api-contract-svodka.md</c> § 1.5, § 5.1 п. 10).
        /// </summary>
        [JsonPropertyName("asOf")]
        public DateTimeOffset? AsOf { get; set; }

        /// <summary>
        /// Техническое время формирования ответа адаптером (не отчётные сутки).
        /// Для показа времени фиксации НЕ используется — см. <see cref="AsOf"/>.
        /// </summary>
        [JsonPropertyName("generatedAt")]
        public DateTimeOffset? GeneratedAt { get; set; }

        /// <summary>Отчётные сутки МИС строго <c>YYYY-MM-DD</c>; должны совпасть с запросом.</summary>
        [JsonPropertyName("date")]
        public string? Date { get; set; }

        /// <summary>
        /// Имя отделения — единственный маркер сопоставления с нашим справочником.
        /// Обязательное поле: без него импорт отклоняется.
        /// </summary>
        [JsonPropertyName("departmentName")]
        public string? DepartmentName { get; set; }

        /// <summary>Наш id отделения в контракте не участвует; ожидается <c>null</c>.</summary>
        [JsonPropertyName("departmentId")]
        public int? DepartmentId { get; set; }

        /// <summary>Откуда взяты цифры: узел <c>OrgStructure</c>, по которому считали.</summary>
        [JsonPropertyName("source")]
        public SamsonSource? Source { get; set; }

        /// <summary>Движение пациентов. Обязательный блок, даже если все значения нули.</summary>
        [JsonPropertyName("movement")]
        public SamsonMovement? Movement { get; set; }

        /// <summary>
        /// Диагнозы: одна запись — один пациент и его ОСНОВНОЙ диагноз, коды МКБ без
        /// свёртки в наши строки. <c>null</c> — блока нет, нозологии не меняем.
        /// </summary>
        [JsonPropertyName("diagnoses")]
        public List<SamsonDiagnosisRow>? Diagnoses { get; set; }

        /// <summary>Социальные статусы (необязательный блок).</summary>
        [JsonPropertyName("social")]
        public List<SamsonSocialRow>? Social { get; set; }

        /// <summary>Кислородная поддержка (необязательный блок, 5 категорий).</summary>
        [JsonPropertyName("oxygen")]
        public SamsonOxygen? Oxygen { get; set; }

        /// <summary>Лица по уходу (необязательный блок, только числа).</summary>
        [JsonPropertyName("care")]
        public SamsonCare? Care { get; set; }

        /// <summary>Аномалии данных от адаптера: не ошибки, импорт продолжается.</summary>
        [JsonPropertyName("warnings")]
        public List<SamsonWarning>? Warnings { get; set; }
    }

    /// <summary>Узел <c>OrgStructure</c>, по которому адаптер посчитал отделение.</summary>
    public sealed class SamsonSource
    {
        [JsonPropertyName("orgStructureId")]
        public int? OrgStructureId { get; set; }

        [JsonPropertyName("code")]
        public string? Code { get; set; }

        /// <summary>Имя в МИС: может отличаться от нашего, в нашу БД не пишется.</summary>
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("path")]
        public string? Path { get; set; }
    }

    /// <summary>Пара «взрослые / дети». null — значение не пришло.</summary>
    public sealed class SamsonPair
    {
        [JsonPropertyName("adults")]
        public int? Adults { get; set; }

        [JsonPropertyName("children")]
        public int? Children { get; set; }
    }

    /// <summary>
    /// Движение: ровно семь показателей нашей сводки. Все пары обязательны
    /// (контракт § 5.1 п. 4), поэтому отсутствие любой из них — отказ импорта.
    /// </summary>
    public sealed class SamsonMovement
    {
        /// <summary>«Состояло».</summary>
        [JsonPropertyName("atStart")]
        public SamsonPair? AtStart { get; set; }

        /// <summary>«Поступило».</summary>
        [JsonPropertyName("admitted")]
        public SamsonPair? Admitted { get; set; }

        /// <summary>«Переведено в отделение».</summary>
        [JsonPropertyName("transferredIn")]
        public SamsonPair? TransferredIn { get; set; }

        /// <summary>«Переведено из отделения».</summary>
        [JsonPropertyName("transferredOut")]
        public SamsonPair? TransferredOut { get; set; }

        /// <summary>«Выбыло» (без смертей).</summary>
        [JsonPropertyName("discharged")]
        public SamsonPair? Discharged { get; set; }

        /// <summary>«Умерло».</summary>
        [JsonPropertyName("died")]
        public SamsonPair? Died { get; set; }

        /// <summary>«Состоит в отделении»: берём из МИС и формулой не пересчитываем.</summary>
        [JsonPropertyName("atEnd")]
        public SamsonPair? AtEnd { get; set; }
    }

    /// <summary>Одна запись нозологий: сырой код МКБ и число пациентов.</summary>
    public sealed class SamsonDiagnosisRow
    {
        /// <summary>Код МКБ-10 с точкой: <c>J18.9</c>, <c>U07.1</c>, <c>N12</c>.</summary>
        [JsonPropertyName("mkb")]
        public string? Mkb { get; set; }

        [JsonPropertyName("adults")]
        public int? Adults { get; set; }

        [JsonPropertyName("children")]
        public int? Children { get; set; }
    }

    /// <summary>Строка социального статуса: согласованный код и число пациентов.</summary>
    public sealed class SamsonSocialRow
    {
        /// <summary>Один из 8 кодов контракта: <c>outRegions</c>, <c>forein</c> и т. д.</summary>
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("adults")]
        public int? Adults { get; set; }

        [JsonPropertyName("children")]
        public int? Children { get; set; }
    }

    /// <summary>Кислородная поддержка: ровно 5 категорий нашей сводки.</summary>
    public sealed class SamsonOxygen
    {
        /// <summary>«ИВЛ».</summary>
        [JsonPropertyName("ivl")]
        public SamsonPair? Ivl { get; set; }

        /// <summary>«НИВЛ».</summary>
        [JsonPropertyName("nivl")]
        public SamsonPair? Nivl { get; set; }

        /// <summary>«НИВЛ+ВПО».</summary>
        [JsonPropertyName("nivlVpo")]
        public SamsonPair? NivlVpo { get; set; }

        /// <summary>«НИВЛ+КМ».</summary>
        [JsonPropertyName("nivlMask")]
        public SamsonPair? NivlMask { get; set; }

        /// <summary>«Лицевая маска».</summary>
        [JsonPropertyName("faceMask")]
        public SamsonPair? FaceMask { get; set; }
    }

    /// <summary>
    /// Уход: в наших полях нет деления на взрослых и детей, поэтому только числа
    /// (контракт § 7.4).
    /// </summary>
    public sealed class SamsonCare
    {
        /// <summary>«Лица по уходу».</summary>
        [JsonPropertyName("total")]
        public int? Total { get; set; }

        /// <summary>«из них дети до 4 лет и дети-инвалиды».</summary>
        [JsonPropertyName("under4OrDisabledChildren")]
        public int? Under4OrDisabledChildren { get; set; }
    }

    /// <summary>Предупреждение адаптера: данные приняты, но есть аномалия.</summary>
    public sealed class SamsonWarning
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }
    }
}
