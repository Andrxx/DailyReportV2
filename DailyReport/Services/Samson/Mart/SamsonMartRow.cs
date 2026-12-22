namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Одна строка витрины <c>mart_patient_slice</c>: пациент в отделении.
    ///
    /// Схема витрины и подписи полей: <c>docs/samson/mart-patient-slice.md</c>.
    /// Поля повторяют колонки один-в-один, агрегатов здесь нет: все числа сводки
    /// считает <see cref="SamsonMartAggregator"/> на нашей стороне.
    ///
    /// Времена — <c>DateTimeOffset</c>, потому что витрина PostgreSQL отдаёт
    /// <c>timestamptz</c>, и переводить их в «настенное» <c>DateTime</c> без пояса нельзя.
    /// <c>birth_date</c>/<c>admission_date</c> — <c>DateOnly?</c>.
    ///
    /// <c>null</c> в необязательном поле означает «данных нет»: соответствующее поле
    /// нашей сводки/пациента не меняется (ручной ввод цел). Это та же семантика,
    /// что у контрактного DTO МИС.
    /// </summary>
    public sealed class SamsonMartRow
    {
        // --- служебные ---

        /// <summary>Время фиксации данных (снятия среза). Одинаково у всех строк одного среза.</summary>
        public DateTimeOffset SnapshotAt { get; init; }

        /// <summary>Версия схемы витрины (1 — эта редакция).</summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Источник НЕ отдаёт клинические подробности: кислорода, транспортабельности,
        /// социальных статусов (кроме беременности) и данных палат в нём нет.
        /// Это <c>null</c>-семантика: такие разделы сводки остаются ручными и нулями
        /// не затираются. Движение этим признаком НЕ управляет — см.
        /// <see cref="StatusRecognized"/>.
        /// </summary>
        public bool ClinicalDetailsMissing { get; init; }

        /// <summary>
        /// Удалось ли однозначно понять статус строки. <c>false</c> — источник отдал
        /// статус в незнакомом виде (например, неизвестный текст <c>status_text</c>),
        /// и тогда НЕЛЬЗЯ сказать, кто находится в отделении, а кто выбыл/переведён/умер:
        /// соответствующие поля сводки остаются неопределёнными (<c>null</c>),
        /// а не заполняются догадкой.
        /// </summary>
        public bool StatusRecognized { get; init; } = true;

        // --- отделение ---

        /// <summary>Идентификатор отделения в «Самсоне» (<c>OrgStructure.id</c>).</summary>
        public int DepartmentId { get; init; }

        /// <summary>Название отделения в «Самсоне».</summary>
        public string DepartmentName { get; init; } = string.Empty;

        // --- пациент ---

        public int PatientId { get; init; }

        public string PatientFio { get; init; } = string.Empty;

        public DateOnly? BirthDate { get; init; }

        /// <summary>«М» или «Ж».</summary>
        public string? Sex { get; init; }

        /// <summary>Дата госпитализации (не дата поступления в текущее отделение).</summary>
        public DateOnly? AdmissionDate { get; init; }

        /// <summary>
        /// Номер палаты. В боевой витрине это номер из <c>placement_name</c> («Бокс 12» →
        /// «12»): номер бокса считается номером нашей палаты. Место, которое не сводится
        /// к числу или которому нет палаты в справочнике отделения, остаётся без номера —
        /// пациент показывается в блоке «не распределённые».
        /// </summary>
        public string? WardNumber { get; init; }

        /// <summary>Номер койки в боксе (<c>bed_custom</c>): «1», «2», «6 Д», «кроватка», «кювез».</summary>
        public string? BedNumber { get; init; }

        /// <summary>Числового id палаты витрина не отдаёт — всегда <c>null</c>.</summary>
        public int? WardId { get; init; }

        /// <summary>Код МКБ-10 основного диагноза в виде <c>J18.9</c> (точка сохраняется, новые записи).</summary>
        public string? MkbCode { get; init; }

        /// <summary>Текст основного диагноза.</summary>
        public string? MkbText { get; init; }

        // --- статус и движение ---

        /// <summary><c>in_department</c> · <c>discharged</c> · <c>transferred_out</c> · <c>died</c>.</summary>
        public string PatientStatus { get; init; } = string.Empty;

        /// <summary>Время изменения статуса (обязательно при статусе, отличном от <c>in_department</c>).</summary>
        public DateTimeOffset? StatusAt { get; init; }

        /// <summary>Время поступления в это отделение.</summary>
        public DateTimeOffset? ReceivedAt { get; init; }

        /// <summary><c>new</c> · <c>from_other_mo</c> · <c>transfer_in</c>.</summary>
        public string? ArrivalType { get; init; }

        /// <summary><c>home</c> · <c>to_other_mo</c> · <c>transfer_ward</c> · <c>died</c>.</summary>
        public string? DepartureType { get; init; }

        // --- клинические признаки ---

        public bool? NeedsCare { get; init; }

        public bool? CareDisordered { get; init; }

        /// <summary>Идентификатор ухаживающего в витрине (<c>caregiver_client_id</c>).</summary>
        public int? CaregiverClientId { get; init; }

        /// <summary>ФИО ухаживающего (<c>caregiver_full_name</c>).</summary>
        public string? CaregiverName { get; init; }

        /// <summary><c>ivl</c> · <c>nivl</c> · <c>nivl_vpo</c> · <c>nivl_mask</c> · <c>face_mask</c> · <c>null</c>.</summary>
        public string? OxygenType { get; init; }

        /// <summary><c>ambulatory</c> · <c>transportable</c> · <c>non_transportable</c> · <c>null</c>.</summary>
        public string? Transportability { get; init; }

        // --- социальный статус ---

        public bool? IsPregnant { get; init; }

        public bool? IsRestZone { get; init; }

        public bool? IsOutRegion { get; init; }

        public bool? IsForeignCitizen { get; init; }

        public bool? IsLnrDnr { get; init; }

        public bool? IsOtherUkraine { get; init; }

        // --- резерв под наши данные (в «Самсоне» нет) ---

        public bool? HasRash { get; init; }

        public bool? HasCareRisk { get; init; }

        public bool? IsUntouchable { get; init; }
    }
}
