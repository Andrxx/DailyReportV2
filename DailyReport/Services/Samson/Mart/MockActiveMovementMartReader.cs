namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// МОК витрины МИАС по РЕАЛЬНОЙ таблице <c>fact_active_movement</c>
    /// (PostgreSQL, схема <c>public</c>) — наши отделения 5–8.
    ///
    /// Это СРЕЗ «кто лежит сейчас», а не журнал: загрузчик каждые 15 минут
    /// перезаписывает таблицу, поэтому выбывших, переведённых и умерших в ней НЕТ,
    /// истории тоже нет. Отсюда два следствия, которые определяют маппинг:
    ///
    /// - <c>status_text</c> — это НЕ статус пациента, а ТРАНСПОРТАБЕЛЬНОСТЬ
    ///   (<c>амбулаторный</c> / <c>транспортабельный</c> / <c>не транспортабельный</c>).
    ///   Все строки среза — находящиеся в отделении; закрытых движений нет,
    ///   поэтому срез помечается <c>ClosedMovementsMissing = true</c>, и агрегатор
    ///   возвращает по «Выбыло/Умерло/Переведено в» <c>null</c>, а не нули.
    /// - клинических подробностей (кислород, соцстатусы кроме беременности) в витрине
    ///   нет — <c>ClinicalDetailsMissing = true</c>; но транспортабельность ЕСТЬ,
    ///   и агрегатор переносит её независимо от этого флага.
    ///
    /// Что ещё переносится:
    /// - <c>client_id</c> → <c>PatientId</c>, <c>patient_full_name</c> → <c>PatientFio</c>,
    ///   <c>patient_birth_date</c> → <c>BirthDate</c>, <c>patient_sex</c> (1/2) → «М»/«Ж»;
    /// - <c>admission_datetime</c> → <c>AdmissionDate</c>, <c>movement_datetime</c> →
    ///   <c>ReceivedAt</c>, <c>prev_department</c> → <c>ArrivalType</c> (пусто — «new»,
    ///   заполнено — «transfer_in»);
    /// - <c>diag_final</c> → <c>diag_preliminary</c> → <c>MkbCode</c> (верхний регистр, без точки);
    /// - <c>caregiver_client_id</c>/<c>caregiver_full_name</c> → <c>NeedsCare</c>
    ///   (это «все лица по уходу», а не узкий подвид);
    /// - <c>patronage = 'Да'</c> → <c>CareDisordered</c> («до 4 лет и инвалиды»);
    /// - <c>pregnancy_week &gt; 0</c> → <c>IsPregnant</c>.
    ///
    /// Что НЕ переносится: <c>placement_name</c>/<c>bed_name</c> — это бокс и койка,
    /// а не номер нашей палаты, поэтому <c>WardNumber</c>/<c>WardId</c> = <c>null</c>
    /// и доска палат по этой витрине не заполняется. Персонал в витрине не запрашивается.
    ///
    /// Время фиксации: у витрины это <c>load_tracking.last_loaded_at</c>, а загрузчик
    /// ходит по таймеру раз в 15 минут. Мок не подставляет момент чтения: он берёт
    /// время снимка сводки минус 15 минут — правдоподобный момент последней загрузки
    /// МИАС, отличный от времени витрины сводки.
    /// </summary>
    public sealed class MockActiveMovementMartReader
    {
        public const int Department5 = 500005;
        public const int Department6 = 500006;
        public const int Department7 = 500007;
        public const int Department8 = 500008;

        private const string Department5Name = "5 отделение";
        private const string Department6Name = "6 отделение";
        private const string Department7Name = "7 отделение";
        private const string Department8Name = "8 отделение";

        /// <summary>Загрузчик МИАС обновляет срез раз в 15 минут.</summary>
        private static readonly TimeSpan LoaderInterval = TimeSpan.FromMinutes(15);

        private static readonly MartRecord[] Dataset =
        {
            // ─── «5 отделение» → наше отделение 5 ─────────────────────────────
            new(950001, Department5, Department5Name, "Гусев Максим Владимирович",
                new DateOnly(1978, 4, 19), 1, 18, DiagFinal: "J18.9",
                Transportability: "амбулаторный"),
            new(950002, Department5, Department5Name, "Романова Екатерина Андреевна",
                new DateOnly(1995, 11, 2), 2, 6, DiagFinal: "J06.9", Pregnant: true,
                Transportability: "транспортабельный"),
            new(950003, Department5, Department5Name, "Дьяконов Пётр Степанович",
                new DateOnly(1953, 7, 27), 1, 21, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true),
            new(950004, Department5, Department5Name, "Семёнова Вера Николаевна",
                new DateOnly(1947, 2, 8), 2, 11, DiagFinal: "N12",
                Transportability: "амбулаторный"),
            new(950005, Department5, Department5Name, "Лапин Кирилл Андреевич",
                new DateOnly(1993, 5, 23), 1, 0,
                MovementDayOffset: 0, MovementHour: 10, MovementMinute: 10,
                DiagFinal: "J20.9", Transportability: "амбулаторный"),
            new(950006, Department5, Department5Name, "Титова Полина Максимовна",
                new DateOnly(2022, 9, 18), 2, 8, DiagFinal: "A09",
                CaregiverFullName: "Титова Анна Сергеевна", Patronage: true,
                Transportability: "транспортабельный"),

            // ─── «6 отделение» → наше отделение 6 ─────────────────────────────
            new(960001, Department6, Department6Name, "Абрамов Виктор Семёнович",
                new DateOnly(1960, 6, 6), 1, 23, DiagFinal: "J18.9",
                Transportability: "не транспортабельный", Patronage: true),
            new(960002, Department6, Department6Name, "Костина Людмила Ивановна",
                new DateOnly(1957, 10, 21), 2, 14, DiagFinal: "I10",
                Transportability: "амбулаторный"),
            new(960003, Department6, Department6Name, "Мельников Андрей Юрьевич",
                new DateOnly(1976, 1, 13), 1, 5, DiagFinal: "K35.9",
                Transportability: "амбулаторный"),
            new(960004, Department6, Department6Name, "Полякова Наталья Олеговна",
                new DateOnly(1989, 7, 7), 2, 0,
                MovementDayOffset: 0, MovementHour: 11, MovementMinute: 15,
                DiagFinal: "J06.9", Transportability: "амбулаторный"),
            new(960005, Department6, Department6Name, "Хабаров Артём Игоревич",
                new DateOnly(1987, 3, 14), 1, 0,
                MovementDayOffset: 0, MovementHour: 13, MovementMinute: 30,
                PrevDepartment: "Третье отделение", DiagFinal: "I10",
                Transportability: "транспортабельный"),
            new(960006, Department6, Department6Name, "Зайцева Татьяна Ивановна",
                new DateOnly(1979, 12, 14), 2, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 40,
                PrevDepartment: "Первое отделение", DiagFinal: "E11.9",
                Transportability: "амбулаторный"),

            // ─── «7 отделение» → наше отделение 7 ─────────────────────────────
            new(970001, Department7, Department7Name, "Орлов Денис Владимирович",
                new DateOnly(1982, 8, 3), 1, 17, DiagFinal: "J18.9",
                Transportability: "амбулаторный"),
            new(970002, Department7, Department7Name, "Крылова Мария Андреевна",
                new DateOnly(1990, 1, 26), 2, 4, DiagFinal: "N10",
                Transportability: "транспортабельный"),
            new(970003, Department7, Department7Name, "Степанов Илья Романович",
                new DateOnly(1968, 11, 9), 1, 25, DiagFinal: "I25.9",
                Transportability: "не транспортабельный", Patronage: true),
            new(970004, Department7, Department7Name, "Виноградова Ольга Петровна",
                new DateOnly(1974, 6, 15), 2, 9, DiagFinal: "K25.9",
                CaregiverFullName: "Виноградов Павел Львович",
                Transportability: "амбулаторный"),
            new(970005, Department7, Department7Name, "Фомин Аркадий Степанович",
                new DateOnly(1951, 3, 21), 1, 12, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true),
            new(970006, Department7, Department7Name, "Юдина Алина Максимовна",
                new DateOnly(2021, 10, 4), 2, 0,
                MovementDayOffset: 0, MovementHour: 9, MovementMinute: 45,
                DiagFinal: "J21.9", CaregiverFullName: "Юдина Светлана Игоревна",
                Patronage: true, Transportability: "транспортабельный"),

            // ─── «8 отделение» → наше отделение 8 ─────────────────────────────
            new(980001, Department8, Department8Name, "Беляев Тимур Олегович",
                new DateOnly(1986, 5, 12), 1, 6, DiagFinal: "J06.9",
                Transportability: "амбулаторный"),
            new(980002, Department8, Department8Name, "Никитина Дарья Сергеевна",
                new DateOnly(1997, 2, 28), 2, 3, DiagFinal: "J20.9",
                Transportability: "амбулаторный"),
            new(980003, Department8, Department8Name, "Родионов Пётр Андреевич",
                new DateOnly(1959, 9, 17), 1, 20, DiagFinal: "I10",
                Transportability: "транспортабельный"),
            new(980004, Department8, Department8Name, "Ефимова Вера Львовна",
                new DateOnly(1944, 12, 2), 2, 15, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true),
            new(980005, Department8, Department8Name, "Комаров Егор Ильич",
                new DateOnly(2001, 7, 30), 1, 0,
                MovementDayOffset: 0, MovementHour: 14, MovementMinute: 20,
                DiagFinal: "S52.5", Transportability: "амбулаторный")
        };

        /// <summary>
        /// Время фиксации данных МИАС: загрузчик обновляет срез раз в 15 минут,
        /// поэтому мок берёт момент снимка сводки минус один интервал загрузки.
        /// В склейке это время уходит в <see cref="SamsonMartSlice.DepartmentDataAsOf"/>
        /// (каждому отделению — своё), а не в <c>SnapshotAt</c> строк: строки одной
        /// пачки обязаны иметь общее время, иначе проверка среза отвергнет импорт.
        /// </summary>
        public static DateTimeOffset DataAsOf(DateTimeOffset summarySnapshot)
            => summarySnapshot - LoaderInterval;

        /// <summary>
        /// Строки МИАС для общего среза. <paramref name="rowSnapshot"/> — время пачки
        /// (общее для всех строк среза), а не время последней загрузки МИАС:
        /// оно хранится отдельно, по отделениям.
        /// </summary>
        public static List<SamsonMartRow> BuildRows(DateOnly reportDate, DateTimeOffset rowSnapshot)
            => Dataset.Select(record => Map(record, reportDate, rowSnapshot)).ToList();

        /// <summary>Отделения, которые отдаёт эта витрина (в склейке — без закрытых движений).</summary>
        public static IReadOnlyList<int> DepartmentIds
            => Dataset.Select(record => record.DepartmentId).Distinct().ToList();

        private static SamsonMartRow Map(MartRecord record, DateOnly reportDate, DateTimeOffset snapshotAt)
        {
            var movementAt = new DateTimeOffset(
                reportDate
                    .AddDays(record.MovementDayOffset)
                    .ToDateTime(new TimeOnly(record.MovementHour, record.MovementMinute), DateTimeKind.Unspecified),
                snapshotAt.Offset);

            // «Отделение, откуда пациента перевели»: пусто — поступил сам, заполнено — перевод.
            var previous = record.PrevDepartment?.Trim();
            var arrival = string.IsNullOrEmpty(previous) ? "new" : "transfer_in";

            var caregiver = record.CaregiverFullName?.Trim();

            return new SamsonMartRow
            {
                SnapshotAt = snapshotAt,
                SchemaVersion = 1,
                ClinicalDetailsMissing = true,

                // В срезе «кто лежит сейчас» все строки — находящиеся в отделении.
                StatusRecognized = true,

                DepartmentId = record.DepartmentId,
                DepartmentName = record.DepartmentName,

                PatientId = record.ClientId,
                PatientFio = record.FullName.Trim(),
                BirthDate = record.BirthDate,
                Sex = record.Sex switch
                {
                    1 => "М",
                    2 => "Ж",
                    _ => null
                },
                AdmissionDate = reportDate.AddDays(-record.AdmissionDaysAgo),

                // Бокс/койка витрины — НЕ номер нашей палаты: идентификатора палаты
                // и её вместимости в таблице нет, поэтому доска палат не заполняется.
                WardNumber = null,
                WardId = null,

                MkbCode = MainDiagnosisCode(record),
                MkbText = null,

                PatientStatus = "in_department",
                StatusAt = null,
                ReceivedAt = movementAt,
                ArrivalType = arrival,
                DepartureType = null,

                NeedsCare = string.IsNullOrEmpty(caregiver) ? false : true,
                CareDisordered = record.Patronage,
                OxygenType = null,

                // status_text — транспортабельность, а не статус пациента.
                Transportability = ClassifyTransportability(record.Transportability),

                IsPregnant = record.Pregnant ? true : null,

                // Остальные соцстатусы в витрине не размечены — не затираем ручной ввод.
                IsRestZone = null,
                IsOutRegion = null,
                IsForeignCitizen = null,
                IsLnrDnr = null,
                IsOtherUkraine = null,

                // Наши признаки (сыпь, риск ВБИ, «от главного») из витрины не приходят.
                HasRash = null,
                HasCareRisk = null,
                IsUntouchable = null
            };
        }

        /// <summary>
        /// <c>status_text</c> реальной витрины — ТРАНСПОРТАБЕЛЬНОСТЬ. Незнакомый
        /// текст не угадывается: значение остаётся <c>null</c> («данных нет»),
        /// ручной ввод не затирается.
        /// </summary>
        private static string? ClassifyTransportability(string? text)
        {
            var value = text?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            if (value.Contains("не трансп"))
            {
                return "non_transportable";
            }

            if (value.Contains("амбулатор"))
            {
                return "ambulatory";
            }

            if (value.Contains("транспорт"))
            {
                return "transportable";
            }

            return null;
        }

        /// <summary>
        /// Основной диагноз: первый непустой код из <c>diag_final</c> → <c>diag_main</c> →
        /// <c>main_diagnosis</c> → <c>diag_preliminary</c>, приведённый к виду МКБ
        /// (<c>J18.9</c> → <c>J189</c>). Пусто — кода нет.
        /// </summary>
        private static string? MainDiagnosisCode(MartRecord record)
        {
            string?[] candidates =
            {
                record.DiagFinal,
                record.DiagMain,
                record.DiagMainDiagnosis,
                record.DiagPreliminary
            };

            foreach (var candidate in candidates)
            {
                var code = SamsonMkbClassifier.Normalize(candidate);
                if (code.Length > 0)
                {
                    return code;
                }
            }

            return null;
        }

        /// <summary>
        /// Одна строка <c>fact_active_movement</c> в том виде, в каком она лежит в витрине.
        /// Имена полей соответствуют колонкам таблицы; в <see cref="SamsonMartRow"/>
        /// переносится только то, что действительно есть и однозначно читается.
        /// </summary>
        private sealed record MartRecord(
            int ClientId,
            int DepartmentId,
            string DepartmentName,
            string FullName,
            DateOnly BirthDate,
            int Sex,
            int AdmissionDaysAgo,
            int MovementDayOffset = -3,
            int MovementHour = 10,
            int MovementMinute = 0,
            string? PrevDepartment = null,
            string? CaregiverFullName = null,
            string? DiagFinal = null,
            string? DiagMain = null,
            string? DiagPreliminary = null,
            string? DiagMainDiagnosis = null,
            bool Pregnant = false,
            bool Patronage = false,
            string? Transportability = null);
    }
}
