namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// МОК витрины «Самсона» по РЕАЛЬНОЙ таблице <c>fact_active_movement</c>
    /// (PostgreSQL, <c>192.168.101.141</c>, схема <c>public</c>).
    ///
    /// Отличие от <see cref="MockSamsonMartReader"/>: тот мок описывает ПОЛНЫЙ срез
    /// «пациенты отделений» с готовыми статусами и клиническими подробностями.
    /// Здесь — таблица движений: одна строка = одно движение пациента в отделении
    /// за сутки (поступление, перевод, выбытие, смерть). Тех, кто состоял в отделении
    /// ДО начала суток, в ней нет вовсе, поэтому «Состояло» из неё не берётся:
    /// это значение приходит только из нашей сводки за предыдущие сутки.
    ///
    /// Что в таблице ЕСТЬ и как используется:
    /// - <c>client_id</c> → <c>PatientId</c>, <c>patient_full_name</c> → <c>PatientFio</c>;
    /// - <c>patient_birth_date</c> → <c>BirthDate</c>, <c>patient_sex</c> (1 — мужской,
    ///   2 — женский) → <c>Sex</c> «М»/«Ж»;
    /// - <c>admission_datetime</c> → <c>AdmissionDate</c>;
    /// - <c>movement_datetime</c> → <c>ReceivedAt</c> у поступления и <c>StatusAt</c>
    ///   у закрытого движения (время строки — время ЭТОГО движения), <c>prev_department</c>
    ///   → <c>ArrivalType</c>: пусто — «new», заполнено — «transfer_in»;
    /// - <c>status_text</c> → <c>PatientStatus</c> по распознаванию текста
    ///   (<see cref="ClassifyStatus"/>): пусто — «в отделении», «выпис…» — выбытие,
    ///   «перевед…» — перевод, «умер…» — смерть. Незнакомый текст НЕ угадывается:
    ///   строка помечается <c>StatusRecognized = false</c>, и движение по ней
    ///   в сводку не попадает (поля остаются неизвестными, а не нулевыми);
    /// - диагноз: первый непустой из <c>diag_final</c> → <c>diag_main</c> →
    ///   <c>main_diagnosis</c> → <c>diag_preliminary</c>, с нормализацией МКБ
    ///   (<c>B20.8</c> → <c>B208</c>). Текста названия диагноза в таблице нет,
    ///   поэтому <c>MkbText</c> = <c>null</c>;
    /// - наличие ухода — по <c>caregiver_full_name</c>/<c>patronage</c>;
    /// - беременность — по <c>pregnancy_week</c> &gt; 0.
    ///
    /// Что сознательно НЕ переносится:
    /// - <c>placement_name</c>/<c>bed_name</c>/<c>bed_custom</c> — это бокс и койка,
    ///   а НЕ номер нашей палаты. Идентификатора палаты и её вместимости в таблице
    ///   нет, поэтому <c>WardNumber</c>/<c>WardId</c> = <c>null</c>: разрез «Палаты»
    ///   по этой витрине не заполняется (задача отложена);
    /// - <c>closure_reason</c> («Причина закрытия бокса», в примере — «Сыпь») — это
    ///   НЕ статус пациента и НЕ причина выбытия, поэтому на определение движения
    ///   он не влияет и в флаги пациента не идёт;
    /// - <c>condition_text</c>, <c>bed_caregiver</c>, <c>caregiver_*</c> (кроме самого
    ///   факта ухода), <c>note</c>, <c>patient_age</c> (возраст считаем из даты
    ///   рождения), <c>modify_datetime</c>, <c>action_id</c>, <c>event_id</c>;
    /// - поля, которых в витрине НЕТ: кислород, транспортабельность, соцстатусы
    ///   (кроме беременности), персонал, нетранспортабельные. Все они = <c>null</c>,
    ///   чтобы не затирать ручной ввод (<see cref="SamsonMartRow.ClinicalDetailsMissing"/>).
    ///
    /// Данные трёх синтетических подразделений (наши отделения 4, 5, 6):
    /// - «4 отделение» — 8 взрослых + 2 ребёнка в отделении; за сутки 1 взрослый
    ///   поступил, 1 ребёнок поступил, 1 взрослый переведён из отделения,
    ///   1 взрослый выписан, 1 взрослый умер, 1 ребёнок переведён в ОРИТ; уход у 2;
    /// - «5 отделение» — 5 взрослых + 1 ребёнок; за сутки 1 взрослый поступил,
    ///   1 взрослый выписан; 1 беременная;
    /// - «6 отделение» — 6 взрослых; за сутки 1 взрослый поступил,
    ///   2 взрослых переведены из отделений, 1 взрослый переведён в другое отделение.
    ///
    /// Время фиксации: у реальной таблицы есть только <c>loaded_at</c> («Время загрузки
    /// на витрину», по умолчанию <c>CURRENT_TIMESTAMP</c>) — это единственный кандидат
    /// на «время фиксации данных». Мок не изобретает своё время: он берёт снимок
    /// СТАРОГО мока, чтобы склейка (<see cref="CompositeSamsonMartReader"/>) оставалась
    /// одной пачкой и проверка «смешаны два среза» не срабатывала.
    /// </summary>
    public sealed class MockActiveMovementMartReader
    {
        public const int Department4 = 500004;
        public const int Department5 = 500005;
        public const int Department6 = 500006;

        private const string Department4Name = "4 отделение";
        private const string Department5Name = "5 отделение";
        private const string Department6Name = "6 отделение";

        /// <summary>
        /// Строки витрины движений. Значения взяты из примера строки присланной
        /// выгрузки и повторяют её состав (включая хвостовые пробелы в именах витрины,
        /// которые снимаются при маппинге). Открытые строки — пациенты в отделении
        /// (<c>StatusText</c> пуст, как в примере), закрытые — движения за сутки.
        /// </summary>
        private static readonly MartRecord[] Dataset =
        {
            // ─── «4 отделение» → наше отделение 4 ─────────────────────────────
            new(940001, Department4, Department4Name, "Иванов Пётр Сергеевич",
                new DateOnly(1963, 4, 17), 1, 19,
                DiagFinal: "J18.9", Bed: "3", PlacementName: "Бокс 4  "),
            new(940002, Department4, Department4Name, "Соколов Андрей Ильич",
                new DateOnly(1975, 2, 11), 1, 12,
                DiagFinal: "I10", Bed: "1", PlacementName: "Бокс 4  "),
            new(940003, Department4, Department4Name, "Морозов Дмитрий Олегович",
                new DateOnly(1988, 6, 30), 1, 7,
                DiagFinal: "N39.0", Bed: "2", PlacementName: "Бокс 4  "),
            new(940004, Department4, Department4Name, "Кузнецов Игорь Петрович",
                new DateOnly(1954, 9, 9), 1, 26,
                DiagFinal: "B20.8", DiagPreliminary: "B20.7", DiagSecondary: "N39.0",
                Bed: "1", PlacementName: "Бокс 5  ", CaregiverFullName: "Сидорова Анна Петровна"),
            new(940005, Department4, Department4Name, "Васильев Николай Иванович",
                new DateOnly(1969, 12, 1), 1, 4,
                DiagFinal: "J06.9", Bed: "2", PlacementName: "Бокс 5  "),
            new(940006, Department4, Department4Name, "Петрова Ольга Ивановна",
                new DateOnly(1979, 3, 14), 2, 15,
                DiagFinal: "K25.9", Bed: "3", PlacementName: "Бокс 5  ",
                CaregiverFullName: "Орлова Мария Ильинична"),
            new(940007, Department4, Department4Name, "Тихонов Роман Сергеевич",
                new DateOnly(1985, 10, 5), 1, 0,
                MovementDayOffset: 0, MovementHour: 9, MovementMinute: 20,
                DiagFinal: "J20.9", Bed: "1", PlacementName: "Бокс 6  "),
            new(940008, Department4, Department4Name, "Громов Артём Павлович",
                new DateOnly(1974, 3, 30), 1, 0,
                MovementDayOffset: 0, MovementHour: 15, MovementMinute: 5,
                PrevDepartment: "ОРИТ №1  ",
                DiagFinal: "I25.9", Bed: "2", PlacementName: "Бокс 6  "),
            new(940009, Department4, Department4Name, "Ковалёв Мирон Артёмович",
                new DateOnly(2021, 6, 1), 1, 0,
                MovementDayOffset: 0, MovementHour: 12, MovementMinute: 40,
                DiagFinal: "J21.9", Bed: "1", PlacementName: "Бокс 7  "),
            new(940010, Department4, Department4Name, "Лебедева София Ивановна",
                new DateOnly(2023, 2, 15), 2, 9,
                DiagFinal: "J06.9", Bed: "2", PlacementName: "Бокс 7  "),
            new(940011, Department4, Department4Name, "Смирнов Олег Викторович",
                new DateOnly(1958, 8, 12), 1, 21,
                MovementDayOffset: 0, MovementHour: 14, MovementMinute: 10,
                StatusText: "Выписан", DiagFinal: "J18.9", Bed: "3", PlacementName: "Бокс 4  "),
            new(940012, Department4, Department4Name, "Фёдорова Нина Павловна",
                new DateOnly(1949, 1, 30), 2, 9,
                MovementDayOffset: 0, MovementHour: 8, MovementMinute: 40,
                StatusText: "Умерла", DiagFinal: "I64", Bed: "1", PlacementName: "Бокс 5  "),
            new(940013, Department4, Department4Name, "Кириллов Максим Андреевич",
                new DateOnly(2020, 5, 5), 1, 5,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 20,
                StatusText: "Переведен в ОРИТ №1", Bed: "2", PlacementName: "Бокс 7  "),

            // ─── «5 отделение» → наше отделение 5 ─────────────────────────────
            new(950001, Department5, Department5Name, "Гусев Максим Владимирович",
                new DateOnly(1978, 4, 19), 1, 18,
                DiagFinal: "J18.9", Bed: "1", PlacementName: "Палата 1  "),
            new(950002, Department5, Department5Name, "Романова Екатерина Андреевна",
                new DateOnly(1995, 11, 2), 2, 6,
                DiagFinal: "J06.9", Bed: "2", PlacementName: "Палата 1  ", Pregnant: true),
            new(950003, Department5, Department5Name, "Дьяконов Пётр Степанович",
                new DateOnly(1953, 7, 27), 1, 21,
                DiagFinal: "I64", Bed: "1", PlacementName: "Палата 2  "),
            new(950004, Department5, Department5Name, "Семёнова Вера Николаевна",
                new DateOnly(1947, 2, 8), 2, 11,
                DiagFinal: "N12", Bed: "2", PlacementName: "Палата 2  "),
            new(950005, Department5, Department5Name, "Лапин Кирилл Андреевич",
                new DateOnly(1993, 5, 23), 1, 0,
                MovementDayOffset: 0, MovementHour: 10, MovementMinute: 10,
                DiagFinal: "J20.9", Bed: "1", PlacementName: "Палата 3  "),
            new(950006, Department5, Department5Name, "Титова Полина Максимовна",
                new DateOnly(2022, 9, 18), 2, 8,
                DiagFinal: "A09", Bed: "2", PlacementName: "Палата 3  "),
            new(950007, Department5, Department5Name, "Белов Сергей Иванович",
                new DateOnly(1971, 4, 2), 1, 14,
                MovementDayOffset: 0, MovementHour: 13, MovementMinute: 5,
                StatusText: "Выписан", DiagFinal: "K25.9", Bed: "1", PlacementName: "Палата 2  "),

            // ─── «6 отделение» → наше отделение 6 ─────────────────────────────
            new(960001, Department6, Department6Name, "Абрамов Виктор Семёнович",
                new DateOnly(1960, 6, 6), 1, 23,
                DiagFinal: "J18.9", Bed: "1", PlacementName: "Палата 1  "),
            new(960002, Department6, Department6Name, "Костина Людмила Ивановна",
                new DateOnly(1957, 10, 21), 2, 14,
                DiagFinal: "I10", Bed: "2", PlacementName: "Палата 1  "),
            new(960003, Department6, Department6Name, "Мельников Андрей Юрьевич",
                new DateOnly(1976, 1, 13), 1, 5,
                DiagFinal: "K35.9", Bed: "1", PlacementName: "Палата 2  "),
            new(960004, Department6, Department6Name, "Полякова Наталья Олеговна",
                new DateOnly(1989, 7, 7), 2, 0,
                MovementDayOffset: 0, MovementHour: 11, MovementMinute: 15,
                DiagFinal: "J06.9", Bed: "2", PlacementName: "Палата 2  "),
            new(960005, Department6, Department6Name, "Хабаров Артём Игоревич",
                new DateOnly(1987, 3, 14), 1, 0,
                MovementDayOffset: 0, MovementHour: 13, MovementMinute: 30,
                PrevDepartment: "Третье отделение  ",
                DiagFinal: "I10", Bed: "1", PlacementName: "Палата 3  "),
            new(960006, Department6, Department6Name, "Зайцева Татьяна Ивановна",
                new DateOnly(1979, 12, 14), 2, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 40,
                PrevDepartment: "Первое отделение  ",
                DiagFinal: "E11.9", Bed: "2", PlacementName: "Палата 3  "),
            new(960007, Department6, Department6Name, "Козлова Ирина Викторовна",
                new DateOnly(1983, 9, 19), 2, 11,
                MovementDayOffset: 0, MovementHour: 15, MovementMinute: 45,
                StatusText: "Переведена в другое отделение", DiagFinal: "N39.0",
                Bed: "1", PlacementName: "Палата 1  ")
        };

        /// <summary>
        /// Строки для общего среза. <paramref name="snapshotAt"/> — время фиксации,
        /// взятое у того же среза, к которому эти строки добавляются (см.
        /// <see cref="CompositeSamsonMartReader"/>): смешивать два времени нельзя.
        /// </summary>
        public static List<SamsonMartRow> BuildRows(DateOnly reportDate, DateTimeOffset snapshotAt)
        {
            return Dataset.Select(record => Map(record, reportDate, snapshotAt)).ToList();
        }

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

            // Текст статуса — единственный признак того, чем закончилось движение.
            // Незнакомый текст не угадывается: строка помечается нераспознанной,
            // и движение по ней в сводку не попадает.
            var status = ClassifyStatus(record.StatusText);

            // Время строки относится к САМОМУ движению: у открытой строки это
            // поступление, у закрытой — выбытие/перевод/смерть. Поэтому у закрытой
            // строки ReceivedAt пуст: она не «поступление».
            var statusAt = status.Closed ? movementAt : (DateTimeOffset?)null;
            var receivedAt = status.Closed ? (DateTimeOffset?)null : movementAt;

            return new SamsonMartRow
            {
                SnapshotAt = snapshotAt,
                SchemaVersion = 1,
                ClinicalDetailsMissing = true,
                StatusRecognized = status.Recognized,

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

                // status_text распознан выше: пусто — пациент в отделении,
                // «выпис…» — выбытие, «перевед…» — перевод, «умер…» — смерть.
                PatientStatus = status.Status,
                StatusAt = statusAt,
                ReceivedAt = receivedAt,
                ArrivalType = status.Closed ? null : arrival,
                DepartureType = status.DepartureType,

                NeedsCare = string.IsNullOrEmpty(caregiver) ? null : true,
                CareDisordered = null,
                OxygenType = null,
                Transportability = null,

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
        /// Разбор <c>status_text</c> витрины. Значения в реальной таблице пока
        /// не подтверждены (в присланном примере поле пустое), поэтому распознаются
        /// только однозначные начала: пусто — пациент в отделении, «выпис…» —
        /// выбытие, «перевед…» — перевод, «умер…» — смерть. Любой другой текст
        /// считается НЕРАСПОЗНАННЫМ: тогда неизвестно, ушёл человек из отделения
        /// или остался, и движение по строке не считается (поля остаются <c>null</c>,
        /// а не заполняются догадкой).
        ///
        /// Отдельно учитывается направление перевода: «переведён ИЗ …» описывает
        /// поступление в отделение (перевод внутрь), а не уход из него.
        /// </summary>
        private static StatusInfo ClassifyStatus(string? statusText)
        {
            var text = statusText?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return new StatusInfo(true, "in_department", null, false, "new");
            }

            var lower = text.ToLowerInvariant();

            if (lower.Contains("умер") || lower.Contains("смерт"))
            {
                return new StatusInfo(true, "died", "died", true, null);
            }

            if (lower.StartsWith("выпис") || lower.StartsWith("выбыл"))
            {
                return new StatusInfo(true, "discharged", "home", true, null);
            }

            if (lower.StartsWith("перевед") || lower.StartsWith("перевод"))
            {
                // «Переведена ИЗ ОРИТ» — пациент пришёл в отделение переводом.
                if (lower.Contains(" из "))
                {
                    return new StatusInfo(true, "in_department", null, false, "transfer_in");
                }

                return new StatusInfo(true, "transferred_out", "transfer_ward", true, null);
            }

            return new StatusInfo(false, null, null, false, null);
        }

        /// <summary>
        /// Итог разбора <c>status_text</c>: статус пациента, тип ухода (для закрытых
        /// движений) и тип поступления (для переводов внутрь). <c>Recognized = false</c>
        /// — текст незнаком, гадать нельзя.
        /// </summary>
        private sealed record StatusInfo(
            bool Recognized,
            string? Status,
            string? DepartureType,
            bool Closed,
            string? ArrivalType);

        /// <summary>
        /// Основной диагноз: первый непустой код из <c>diag_final</c> → <c>diag_main</c> →
        /// <c>main_diagnosis</c> → <c>diag_preliminary</c>, приведённый к виду МКБ
        /// (<c>B20.8</c> → <c>B208</c>). Пусто — кода нет.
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
            string? PlacementName = null,
            string? Bed = null,
            string? CaregiverFullName = null,
            string? DiagFinal = null,
            string? DiagMain = null,
            string? DiagPreliminary = null,
            string? DiagSecondary = null,
            string? DiagMainDiagnosis = null,
            bool Pregnant = false,
            string? StatusText = null);
    }
}
