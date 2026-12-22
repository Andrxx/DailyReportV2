using DailyReport.Services.Samson;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Сырая строка витрины <c>mart_patient_slice</c>: ровно то, что лежит в колонках,
    /// без единого преобразования.
    ///
    /// Зачем отдельный тип: физическую схему знает только <see cref="SamsonSummaryMartReader"/>,
    /// а правила «как из колонки получается наша строка» живут в
    /// <see cref="SamsonSummaryMartMapper"/>. Благодаря этому маппинг проверяется
    /// без PostgreSQL (запись собирается руками), а при изменении витрины правится
    /// либо чтение, либо маппинг — не оба сразу.
    ///
    /// Числовые идентификаторы витрины объявлены как <see cref="long"/>: в DDL это
    /// <c>bigint</c>. Приведение к нашему <c>int</c> делает маппер и честно отказывает,
    /// если значение не помещается (потерять идентичность пациента хуже, чем отказ).
    /// </summary>
    public sealed record SamsonSummaryMartRecord
    {
        public DateTimeOffset? SnapshotAt { get; init; }
        public int SchemaVersion { get; init; } = 1;

        public long DepartmentId { get; init; }
        public string? DepartmentName { get; init; }

        public long PatientId { get; init; }
        public string? PatientFio { get; init; }
        public DateOnly? BirthDate { get; init; }
        public string? Sex { get; init; }
        public DateOnly? AdmissionDate { get; init; }
        public string? WardNumber { get; init; }
        public long? WardId { get; init; }
        public string? MkbCode { get; init; }
        public string? MkbText { get; init; }

        public string? PatientStatus { get; init; }
        public DateTimeOffset? StatusAt { get; init; }
        public DateTimeOffset? ReceivedAt { get; init; }
        public string? ArrivalType { get; init; }
        public string? DepartureType { get; init; }

        public bool? NeedsCare { get; init; }
        public bool? CareDisordered { get; init; }
        public string? OxygenType { get; init; }
        public string? Transportability { get; init; }

        public bool? IsPregnant { get; init; }
        public bool? IsRestZone { get; init; }
        public bool? IsOutRegion { get; init; }
        public bool? IsForeignCitizen { get; init; }
        public bool? IsLnrDnr { get; init; }
        public bool? IsOtherUkraine { get; init; }

        public bool? HasRash { get; init; }
        public bool? HasCareRisk { get; init; }
        public bool? IsUntouchable { get; init; }
    }

    /// <summary>
    /// Маппинг строки согласованной витрины <c>mart_patient_slice</c> в
    /// <see cref="SamsonMartRow"/>.
    ///
    /// Правила (совпадают с <c>docs/samson/mart-patient-slice.md</c>):
    /// - отделение приводится к «самсоновскому» id из
    ///   <see cref="SamsonDepartmentMap"/>: импорт группирует строки по этой таблице,
    ///   а витрина присылает свой <c>OrgStructure.id</c> или только имя;
    /// - <c>NULL</c>/пустая строка → <c>null</c> (данных нет, наше поле не меняется),
    ///   <c>false</c> в boolean → признака нет (пишется и затирает ручное);
    /// - код МКБ пишется с сохранением точки (<c>J18.9</c> → <c>J18.9</c>), пол — «М»/«Ж»;
    /// - витрина полная: кислород, соцстатусы, транспортабельность и закрытые
    ///   движения в ней есть, поэтому <see cref="SamsonMartRow.ClinicalDetailsMissing"/>
    ///   и <see cref="SamsonMartSlice.ClosedMovementsMissing"/> здесь НЕ выставляются.
    /// </summary>
    public static class SamsonSummaryMartMapper
    {
        public static SamsonMartRow Map(SamsonSummaryMartRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);

            if (record.SnapshotAt is null || record.SnapshotAt == default)
            {
                throw new InvalidOperationException(
                    "В витрине МИАС пустое время фиксации данных (snapshot_at). Импорт не выполнен.");
            }

            return new SamsonMartRow
            {
                SnapshotAt = record.SnapshotAt.Value,
                SchemaVersion = record.SchemaVersion,
                ClinicalDetailsMissing = false,
                StatusRecognized = true,

                DepartmentId = CanonicalDepartmentId(record.DepartmentId, record.DepartmentName),
                DepartmentName = record.DepartmentName ?? string.Empty,

                PatientId = ToInt32(record.PatientId, "patient_id"),
                PatientFio = (record.PatientFio ?? string.Empty).Trim(),
                BirthDate = record.BirthDate,
                Sex = NormalizeSex(record.Sex),
                AdmissionDate = record.AdmissionDate,
                WardNumber = TrimmedOrNull(record.WardNumber),
                WardId = ToInt32OrNull(record.WardId),
                MkbCode = NormalizeMkb(record.MkbCode),
                MkbText = TrimmedOrNull(record.MkbText),

                PatientStatus = (record.PatientStatus ?? string.Empty).Trim(),
                StatusAt = record.StatusAt,
                ReceivedAt = record.ReceivedAt,
                ArrivalType = TrimmedOrNull(record.ArrivalType),
                DepartureType = TrimmedOrNull(record.DepartureType),

                NeedsCare = record.NeedsCare,
                CareDisordered = record.CareDisordered,
                OxygenType = TrimmedOrNull(record.OxygenType),
                Transportability = TrimmedOrNull(record.Transportability),

                IsPregnant = record.IsPregnant,
                IsRestZone = record.IsRestZone,
                IsOutRegion = record.IsOutRegion,
                IsForeignCitizen = record.IsForeignCitizen,
                IsLnrDnr = record.IsLnrDnr,
                IsOtherUkraine = record.IsOtherUkraine,

                HasRash = record.HasRash,
                HasCareRisk = record.HasCareRisk,
                IsUntouchable = record.IsUntouchable
            };
        }

        /// <summary>
        /// Идентификатор отделения в терминах <see cref="SamsonDepartmentMap"/>. Витрина
        /// может прислать свой id или только имя; строка, которую мы не узнаём
        /// (например «Приемно-диагностическое отделение»), сохраняет исходный id —
        /// импорт пропустит её с предупреждением и НЕ создаст отделение.
        /// </summary>
        private static int CanonicalDepartmentId(long rawDepartmentId, string? departmentName)
        {
            var raw = ToInt32(rawDepartmentId, "department_id");

            return SamsonDepartmentMap.TryResolve(raw, departmentName, out var ourDepartmentId)
                   && SamsonDepartmentMap.TryGetSamsonId(ourDepartmentId, out var samsonId)
                ? samsonId
                : raw;
        }

        private static int ToInt32(long value, string column)
        {
            if (value is < int.MinValue or > int.MaxValue)
            {
                throw new InvalidOperationException(
                    $"В витрине МИАС значение колонки {column} ({value}) не помещается " +
                    "в наш тип идентификатора. Импорт не выполнен.");
            }

            return (int)value;
        }

        private static int? ToInt32OrNull(long? value)
        {
            if (value is null)
            {
                return null;
            }

            return value.Value is < int.MinValue or > int.MaxValue ? null : (int)value.Value;
        }

        private static string? TrimmedOrNull(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        /// <summary>Пол: в витрине <c>М</c>/<c>Ж</c>; числовые/латинские варианты приводим к ним.</summary>
        private static string? NormalizeSex(string? value)
        {
            var trimmed = TrimmedOrNull(value);
            if (trimmed is null)
            {
                return null;
            }

            return trimmed.ToUpperInvariant() switch
            {
                "М" or "M" or "1" or "МУЖ" or "МУЖСКОЙ" => "М",
                "Ж" or "F" or "2" or "ЖЕН" or "ЖЕНСКИЙ" => "Ж",
                _ => trimmed
            };
        }

        /// <summary>Код МКБ с сохранением точки: <c>j18.9</c> → <c>J18.9</c> (для <c>Patients.MkbCode</c>).</summary>
        private static string? NormalizeMkb(string? value)
        {
            var trimmed = TrimmedOrNull(value);
            return trimmed is null ? null : SamsonMkbClassifier.NormalizeForStorage(trimmed);
        }
    }
}
