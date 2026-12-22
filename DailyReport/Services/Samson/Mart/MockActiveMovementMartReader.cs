namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// МОК витрины МИАС по РЕАЛЬНОЙ таблице <c>fact_active_movement</c>
    /// (PostgreSQL, схема <c>public</c>) — наши отделения 5–8 и ОРИТ 90, плюс
    /// несопоставленное «Приемно-диагностическое отделение» (проверка пропуска).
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
    /// Что НЕ переносится: <c>bed_name</c> — это койка, а не номер нашей палаты.
    /// <c>placement_name</c> («Бокс N») переносится: номер бокса считается номером НАШЕЙ
    /// палаты (решение 06.12.2026), всё нечисловое («Рем зал») остаётся без места.
    /// Мок отдаёт настоящие номера палат (1–8 и ОРИТ 90), чтобы проверить весь путь
    /// импорта до доски палат. Персонал в витрине не запрашивается.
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
        public const int DepartmentOrit = 500090;
        public const int DepartmentIntake = 500105;

        private const string Department5Name = "5 отделение";
        private const string Department6Name = "6 отделение";
        private const string Department7Name = "7 отделение";
        private const string Department8Name = "8 отделение";
        private const string DepartmentOritName = "ОРИТ №1";
        private const string DepartmentIntakeName = "Приемно-диагностическое отделение";

        /// <summary>Загрузчик МИАС обновляет срез раз в 15 минут.</summary>
        private static readonly TimeSpan LoaderInterval = TimeSpan.FromMinutes(15);

        private static readonly MartRecord[] Dataset =
        {
            // ─── «5 отделение» → наше отделение 5 ─────────────────────────────
            new(950001, Department5, Department5Name, "Гусев Максим Владимирович",
                new DateOnly(1978, 4, 19), 1, 18, DiagFinal: "J18.9",
                Transportability: "амбулаторный", WardNumber: "1"),
            new(950002, Department5, Department5Name, "Романова Екатерина Андреевна",
                new DateOnly(1995, 11, 2), 2, 6, DiagFinal: "J06.9", Pregnant: true,
                Transportability: "транспортабельный", WardNumber: "2"),
            new(950003, Department5, Department5Name, "Дьяконов Пётр Степанович",
                new DateOnly(1953, 7, 27), 1, 21, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true, WardNumber: "3"),
            new(950004, Department5, Department5Name, "Семёнова Вера Николаевна",
                new DateOnly(1947, 2, 8), 2, 11, DiagFinal: "N12",
                Transportability: "амбулаторный", WardNumber: "4"),
            new(950005, Department5, Department5Name, "Лапин Кирилл Андреевич",
                new DateOnly(1993, 5, 23), 1, 0,
                MovementDayOffset: 0, MovementHour: 10, MovementMinute: 10,
                DiagFinal: "J20.9", Transportability: "амбулаторный", WardNumber: "5"),
            new(950006, Department5, Department5Name, "Титова Полина Максимовна",
                new DateOnly(2022, 9, 18), 2, 8, DiagFinal: "A09",
                CaregiverFullName: "Титова Анна Сергеевна", Patronage: true,
                Transportability: "транспортабельный", WardNumber: "6"),

            // Пациенты без места: в витрине нет placement_name — на доске они
            // попадают в карточку «не распределено».
            new(950007, Department5, Department5Name, "Зотов Артём Викторович",
                new DateOnly(1985, 2, 11), 1, 2, DiagFinal: "J18.9",
                Transportability: "транспортабельный", WardNumber: null),
            new(950008, Department5, Department5Name, "Лебедева Анна Павловна",
                new DateOnly(1991, 6, 30), 2, 13, DiagFinal: "J06.9",
                Transportability: "амбулаторный", WardNumber: null),

            // Место «сестринская» есть в витрине, но такой палаты в справочнике
            // отделения нет: на доске под неё создаётся карточка на лету.
            new(950009, Department5, Department5Name, "Никонов Сергей Владимирович",
                new DateOnly(1962, 10, 5), 1, 16, DiagFinal: "I10",
                Transportability: "транспортабельный", WardNumber: "сестринская"),
            new(950010, Department5, Department5Name, "Орехова Светлана Игоревна",
                new DateOnly(1977, 3, 12), 2, 19, DiagFinal: "K25.9",
                Transportability: "амбулаторный", WardNumber: "сестринская"),

            // Пациент БЕЗ идентификатора (client_id = 0): сопоставить его с нашей
            // записью нечем, по ФИО импорт не подставляет. Строка пропускается,
            // а на доске отделения появляется красная ошибка — именно для проверки
            // этого пути строка и добавлена.
            new(0, Department5, Department5Name, "Безруков Иван Петрович",
                new DateOnly(1988, 9, 14), 1, 4, DiagFinal: "J18.9",
                Transportability: "транспортабельный", WardNumber: "1"),

            // ─── «6 отделение» → наше отделение 6 ─────────────────────────────
            new(960001, Department6, Department6Name, "Абрамов Виктор Семёнович",
                new DateOnly(1960, 6, 6), 1, 23, DiagFinal: "J18.9",
                Transportability: "не транспортабельный", Patronage: true, WardNumber: "1"),
            new(960002, Department6, Department6Name, "Костина Людмила Ивановна",
                new DateOnly(1957, 10, 21), 2, 14, DiagFinal: "I10",
                Transportability: "амбулаторный", WardNumber: "2"),
            new(960003, Department6, Department6Name, "Мельников Андрей Юрьевич",
                new DateOnly(1976, 1, 13), 1, 5, DiagFinal: "K35.9",
                Transportability: "амбулаторный", WardNumber: "3"),
            new(960004, Department6, Department6Name, "Полякова Наталья Олеговна",
                new DateOnly(1989, 7, 7), 2, 0,
                MovementDayOffset: 0, MovementHour: 11, MovementMinute: 15,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "4"),
            new(960005, Department6, Department6Name, "Хабаров Артём Игоревич",
                new DateOnly(1987, 3, 14), 1, 0,
                MovementDayOffset: 0, MovementHour: 13, MovementMinute: 30,
                PrevDepartment: "Третье отделение", DiagFinal: "I10",
                Transportability: "транспортабельный", WardNumber: "5"),
            new(960006, Department6, Department6Name, "Зайцева Татьяна Ивановна",
                new DateOnly(1979, 12, 14), 2, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 40,
                PrevDepartment: "Первое отделение", DiagFinal: "E11.9",
                Transportability: "амбулаторный", WardNumber: "6"),

            // ─── ПОЛНОЕ ЗАПОЛНЕНИЕ отделения 6 ─────────────────────────────────
            // Все 23 палаты заняты до проектной вместимости (63 места), включая
            // закрытую палату «1»: на доске не должно остаться свободных мест.
            // Идентификаторы 960007…960063 продолжают прежние 960001…960006 и
            // уникальны, поэтому импорт по SamsonId создаёт строки, а не склеивает
            // их с чужими пациентами.
            new(960007, Department6, Department6Name, "Потапов Марк Маркович",
                new DateOnly(2024, 8, 19), 1, 0,
                MovementDayOffset: 0, MovementHour: 18, MovementMinute: 4,
                DiagFinal: "A09", CaregiverFullName: "Филиппова Нина Сергеевна", Patronage: true,
                Transportability: "амбулаторный", WardNumber: "1"),
            new(960008, Department6, Department6Name, "Лазарева Маргарита Вадимовна",
                new DateOnly(2022, 7, 11), 2, 4,
                DiagFinal: "A09", CaregiverFullName: "Логинова Регина Васильевна", Patronage: true,
                Transportability: "амбулаторный", WardNumber: "2"),
            new(960009, Department6, Department6Name, "Харитонов Василий Васильевич",
                new DateOnly(1968, 8, 14), 1, 3,
                DiagFinal: "J20.9", Transportability: "амбулаторный", WardNumber: "3"),
            new(960010, Department6, Department6Name, "Морозова Римма Станиславовна",
                new DateOnly(1972, 4, 3), 2, 16,
                DiagFinal: "M54.5", Transportability: "амбулаторный", WardNumber: "3"),
            new(960011, Department6, Department6Name, "Егоров Артём Артёмович",
                new DateOnly(1979, 4, 7), 1, 11,
                DiagFinal: "A09", Transportability: "транспортабельный", WardNumber: "4"),
            new(960012, Department6, Department6Name, "Короткова Тамара Филипповна",
                new DateOnly(1960, 4, 4), 2, 23,
                DiagFinal: "G40.9", Transportability: "транспортабельный", WardNumber: "4"),
            new(960013, Department6, Department6Name, "Королёва Елизавета Ярославовна",
                new DateOnly(1956, 6, 11), 2, 0,
                MovementDayOffset: 0, MovementHour: 18, MovementMinute: 50,
                DiagFinal: "N10", Transportability: "амбулаторный", WardNumber: "5"),
            new(960014, Department6, Department6Name, "Голубева Софья Руслановна",
                new DateOnly(1961, 7, 13), 2, 26,
                DiagFinal: "I64", Transportability: "амбулаторный", WardNumber: "6"),
            new(960015, Department6, Department6Name, "Румянцев Павел Павлович",
                new DateOnly(1957, 3, 7), 1, 23,
                DiagFinal: "I10", Transportability: "транспортабельный", WardNumber: "7"),
            new(960016, Department6, Department6Name, "Кузнецов Даниил Данилович",
                new DateOnly(2004, 2, 21), 1, 10,
                DiagFinal: "E11.9", Transportability: "амбулаторный", WardNumber: "7"),
            new(960017, Department6, Department6Name, "Жуков Александр Александрович",
                new DateOnly(2025, 9, 20), 1, 23,
                DiagFinal: "J06.9", CaregiverFullName: "Соловьёва Клавдия Станиславовна",
                Patronage: true, Transportability: "амбулаторный", WardNumber: "7"),
            new(960018, Department6, Department6Name, "Цветков Тимур Тимурович",
                new DateOnly(1966, 8, 3), 1, 0,
                MovementDayOffset: 0, MovementHour: 13, MovementMinute: 58,
                DiagFinal: "E11.9", Transportability: "амбулаторный", WardNumber: "8"),
            new(960019, Department6, Department6Name, "Князева Варвара Анатольевна",
                new DateOnly(1955, 8, 26), 2, 30,
                DiagFinal: "J18.9", Transportability: "транспортабельный", WardNumber: "8"),
            new(960020, Department6, Department6Name, "Цветков Виталий Витальевич",
                new DateOnly(1993, 1, 21), 1, 16,
                DiagFinal: "S52.5", Transportability: "амбулаторный", WardNumber: "8"),
            new(960021, Department6, Department6Name, "Румянцева Валентина Марковна",
                new DateOnly(1969, 3, 10), 2, 24,
                DiagFinal: "D64.9", Transportability: "не транспортабельный", WardNumber: "9"),
            new(960022, Department6, Department6Name, "Гуляев Анатолий Анатольевич",
                new DateOnly(2025, 1, 25), 1, 21,
                DiagFinal: "J06.9", CaregiverFullName: "Карпова Василиса Егоровна", Patronage: true,
                Transportability: "амбулаторный", WardNumber: "9"),
            new(960023, Department6, Department6Name, "Шилов Руслан Русланович",
                new DateOnly(1964, 11, 9), 1, 29,
                DiagFinal: "D64.9", Transportability: "транспортабельный", WardNumber: "9"),
            new(960024, Department6, Department6Name, "Попова Милана Михайловна",
                new DateOnly(1973, 11, 17), 2, 0,
                MovementDayOffset: 0, MovementHour: 15, MovementMinute: 58,
                DiagFinal: "D64.9", Transportability: "транспортабельный", WardNumber: "10"),
            new(960025, Department6, Department6Name, "Попова Василиса Евгеньевна",
                new DateOnly(1955, 9, 11), 2, 18,
                DiagFinal: "G40.9", Transportability: "транспортабельный", WardNumber: "10"),
            new(960026, Department6, Department6Name, "Егорова Марина Евгеньевна",
                new DateOnly(2004, 1, 28), 2, 9,
                DiagFinal: "A09", Transportability: "амбулаторный", WardNumber: "10"),
            new(960027, Department6, Department6Name, "Шестакова Алина Кирилловна",
                new DateOnly(1957, 11, 28), 2, 8,
                DiagFinal: "A09", Transportability: "амбулаторный", WardNumber: "11"),
            new(960028, Department6, Department6Name, "Шилова Дарья Олеговна",
                new DateOnly(1987, 12, 16), 2, 4,
                DiagFinal: "I10", Transportability: "амбулаторный", WardNumber: "11"),
            new(960029, Department6, Department6Name, "Миронов Сергей Сергеевич",
                new DateOnly(1978, 7, 20), 1, 3,
                DiagFinal: "I10", Transportability: "амбулаторный", WardNumber: "11"),
            new(960030, Department6, Department6Name, "Суханов Никита Никитич",
                new DateOnly(2023, 2, 13), 1, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 47,
                DiagFinal: "A09", CaregiverFullName: "Калинина Ульяна Григорьевна", Patronage: true,
                Transportability: "транспортабельный", WardNumber: "12"),
            new(960031, Department6, Department6Name, "Лебедева Эмма Тимуровна",
                new DateOnly(1982, 6, 1), 2, 3,
                DiagFinal: "N10", Transportability: "транспортабельный", WardNumber: "12"),
            new(960032, Department6, Department6Name, "Наумов Евгений Евгеньевич",
                new DateOnly(1968, 5, 17), 1, 10,
                DiagFinal: "M54.5", Transportability: "не транспортабельный", WardNumber: "12"),
            new(960033, Department6, Department6Name, "Чистякова Ульяна Александровна",
                new DateOnly(1970, 11, 2), 2, 20,
                DiagFinal: "J20.9", Transportability: "амбулаторный", WardNumber: "16"),
            new(960034, Department6, Department6Name, "Черных Вера Юрьевна",
                new DateOnly(1983, 6, 17), 2, 8,
                DiagFinal: "S52.5", Transportability: "амбулаторный", WardNumber: "16"),
            new(960035, Department6, Department6Name, "Шаповалова Жанна Викторовна",
                new DateOnly(1959, 4, 13), 2, 17,
                DiagFinal: "A09", Transportability: "не транспортабельный", WardNumber: "16"),
            new(960036, Department6, Department6Name, "Капустина Евгения Олеговна",
                new DateOnly(1988, 4, 25), 2, 0,
                MovementDayOffset: 0, MovementHour: 12, MovementMinute: 24,
                DiagFinal: "K25.9", Transportability: "амбулаторный", WardNumber: "17"),
            new(960037, Department6, Department6Name, "Панкратова Виктория Борисовна",
                new DateOnly(1995, 7, 15), 2, 23,
                DiagFinal: "N10", Transportability: "амбулаторный", WardNumber: "17"),
            new(960038, Department6, Department6Name, "Шилова Ирина Львовна",
                new DateOnly(2022, 7, 2), 2, 8,
                DiagFinal: "J18.9", CaregiverFullName: "Зимина Ксения Глебовна", Patronage: true,
                Transportability: "не транспортабельный", WardNumber: "17"),
            new(960039, Department6, Department6Name, "Панов Руслан Русланович",
                new DateOnly(1950, 3, 11), 1, 0,
                MovementDayOffset: 0, MovementHour: 9, MovementMinute: 21,
                DiagFinal: "G40.9", Transportability: "амбулаторный", WardNumber: "18"),
            new(960040, Department6, Department6Name, "Титова Валентина Николаевна",
                new DateOnly(1958, 12, 25), 2, 10,
                DiagFinal: "J20.9", Transportability: "транспортабельный", WardNumber: "18"),
            new(960041, Department6, Department6Name, "Аксёнова Жанна Валентиновна",
                new DateOnly(1968, 1, 22), 2, 6,
                DiagFinal: "I10", Transportability: "транспортабельный", WardNumber: "18"),
            new(960042, Department6, Department6Name, "Муравьёв Борис Борисович",
                new DateOnly(1955, 2, 21), 1, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 18,
                DiagFinal: "I25.9", Transportability: "амбулаторный", WardNumber: "19"),
            new(960043, Department6, Department6Name, "Строева Дарья Аркадьевна",
                new DateOnly(1999, 12, 19), 2, 4,
                DiagFinal: "I10", Transportability: "транспортабельный", WardNumber: "19"),
            new(960044, Department6, Department6Name, "Муравьёв Лев Львович",
                new DateOnly(1942, 12, 17), 1, 0,
                MovementDayOffset: 0, MovementHour: 17, MovementMinute: 35,
                DiagFinal: "M54.5", Transportability: "транспортабельный", WardNumber: "20"),
            new(960045, Department6, Department6Name, "Наумова Дарья Вячеславовна",
                new DateOnly(1967, 12, 21), 2, 27,
                DiagFinal: "J18.9", Transportability: "амбулаторный", WardNumber: "20"),
            new(960046, Department6, Department6Name, "Петрова Серафима Артёмовна",
                new DateOnly(2020, 11, 21), 2, 12,
                DiagFinal: "J21.9", CaregiverFullName: "Савельева Анастасия Станиславовна",
                Patronage: true, Transportability: "амбулаторный", WardNumber: "21"),
            new(960047, Department6, Department6Name, "Ершов Ярослав Ярославович",
                new DateOnly(1959, 9, 4), 1, 24,
                DiagFinal: "K35.9", Transportability: "амбулаторный", WardNumber: "21"),
            new(960048, Department6, Department6Name, "Панкратов Борис Борисович",
                new DateOnly(1974, 6, 27), 1, 24,
                DiagFinal: "E11.9", Transportability: "транспортабельный", WardNumber: "21"),
            new(960049, Department6, Department6Name, "Гусев Никита Никитич",
                new DateOnly(1975, 5, 21), 1, 23,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "22"),
            new(960050, Department6, Department6Name, "Силина Анастасия Алексеевна",
                new DateOnly(1974, 4, 2), 2, 18,
                DiagFinal: "N12", Transportability: "транспортабельный", WardNumber: "22"),
            new(960051, Department6, Department6Name, "Медведева Ирина Аркадьевна",
                new DateOnly(1945, 6, 18), 2, 0,
                MovementDayOffset: 0, MovementHour: 10, MovementMinute: 23,
                DiagFinal: "I10", Transportability: "транспортабельный", WardNumber: "22"),
            new(960052, Department6, Department6Name, "Аксёнов Матвей Матвеевич",
                new DateOnly(1977, 9, 1), 1, 7,
                DiagFinal: "S52.5", Transportability: "транспортабельный", WardNumber: "23"),
            new(960053, Department6, Department6Name, "Юдин Руслан Русланович",
                new DateOnly(1977, 5, 11), 1, 27,
                DiagFinal: "J18.9", Transportability: "амбулаторный", WardNumber: "23"),
            new(960054, Department6, Department6Name, "Симонов Пётр Петрович",
                new DateOnly(1969, 6, 17), 1, 19,
                DiagFinal: "N12", Transportability: "амбулаторный", WardNumber: "23"),
            new(960055, Department6, Department6Name, "Верещагина Зоя Владиславовна",
                new DateOnly(1957, 12, 14), 2, 0,
                MovementDayOffset: 0, MovementHour: 15, MovementMinute: 53,
                DiagFinal: "J18.9", Transportability: "амбулаторный", WardNumber: "24"),
            new(960056, Department6, Department6Name, "Герасимов Юрий Юрьевич",
                new DateOnly(1996, 8, 20), 1, 23,
                DiagFinal: "I10", Transportability: "транспортабельный", WardNumber: "24"),
            new(960057, Department6, Department6Name, "Громов Олег Олегович",
                new DateOnly(1957, 3, 26), 1, 12,
                DiagFinal: "K35.9", Transportability: "транспортабельный", WardNumber: "24"),
            new(960058, Department6, Department6Name, "Аксёнова Таисия Петровна",
                new DateOnly(1990, 4, 6), 2, 29,
                DiagFinal: "K35.9", Transportability: "амбулаторный", WardNumber: "25"),
            new(960059, Department6, Department6Name, "Аксёнов Филипп Филиппович",
                new DateOnly(1984, 1, 7), 1, 29,
                DiagFinal: "S52.5", Transportability: "не транспортабельный", WardNumber: "25"),
            new(960060, Department6, Department6Name, "Наумов Сергей Сергеевич",
                new DateOnly(1944, 12, 24), 1, 5,
                DiagFinal: "J20.9", Transportability: "транспортабельный", WardNumber: "25"),
            new(960061, Department6, Department6Name, "Чернов Максим Максимович",
                new DateOnly(1978, 11, 7), 1, 27,
                DiagFinal: "J20.9", Transportability: "не транспортабельный", WardNumber: "26"),
            new(960062, Department6, Department6Name, "Румянцев Константин Константинович",
                new DateOnly(1976, 11, 28), 1, 0,
                MovementDayOffset: 0, MovementHour: 17, MovementMinute: 48,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "26"),
            new(960063, Department6, Department6Name, "Чистяков Пётр Петрович",
                new DateOnly(1942, 12, 6), 1, 18,
                DiagFinal: "A09", Transportability: "транспортабельный", WardNumber: "26"),

            // ─── «7 отделение» → наше отделение 7 ─────────────────────────────
            new(970001, Department7, Department7Name, "Орлов Денис Владимирович",
                new DateOnly(1982, 8, 3), 1, 17, DiagFinal: "J18.9",
                Transportability: "амбулаторный", WardNumber: "1"),
            new(970002, Department7, Department7Name, "Крылова Мария Андреевна",
                new DateOnly(1990, 1, 26), 2, 4, DiagFinal: "N10",
                Transportability: "транспортабельный", WardNumber: "2"),
            new(970003, Department7, Department7Name, "Степанов Илья Романович",
                new DateOnly(1968, 11, 9), 1, 25, DiagFinal: "I25.9",
                Transportability: "не транспортабельный", Patronage: true, WardNumber: "3"),
            new(970004, Department7, Department7Name, "Виноградова Ольга Петровна",
                new DateOnly(1974, 6, 15), 2, 9, DiagFinal: "K25.9",
                CaregiverFullName: "Виноградов Павел Львович",
                Transportability: "амбулаторный", WardNumber: "4"),
            new(970005, Department7, Department7Name, "Фомин Аркадий Степанович",
                new DateOnly(1951, 3, 21), 1, 12, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true, WardNumber: "5"),
            new(970006, Department7, Department7Name, "Юдина Алина Максимовна",
                new DateOnly(2021, 10, 4), 2, 0,
                MovementDayOffset: 0, MovementHour: 9, MovementMinute: 45,
                DiagFinal: "J21.9", CaregiverFullName: "Юдина Светлана Игоревна",
                Patronage: true, Transportability: "транспортабельный", WardNumber: "6"),

            // ─── ПОЛНОЕ ЗАПОЛНЕНИЕ отделения 7 ─────────────────────────────────
            // Все 24 палаты заняты до проектной вместимости (54 места), включая
            // закрытую палату «2». Идентификаторы 970007…970054 уникальны.
            new(970007, Department7, Department7Name, "Афанасьева Людмила Станиславовна",
                new DateOnly(1960, 3, 22), 2, 9,
                DiagFinal: "G40.9", Transportability: "амбулаторный", WardNumber: "1"),
            new(970008, Department7, Department7Name, "Жукова Маргарита Антоновна",
                new DateOnly(2019, 2, 8), 2, 0,
                MovementDayOffset: 0, MovementHour: 8, MovementMinute: 27,
                DiagFinal: "J21.9", CaregiverFullName: "Тарасова Регина Александровна",
                Patronage: true, Transportability: "транспортабельный", WardNumber: "1"),
            new(970009, Department7, Department7Name, "Одинцов Анатолий Анатольевич",
                new DateOnly(1976, 10, 21), 1, 18,
                DiagFinal: "I25.9", Transportability: "амбулаторный", WardNumber: "2"),
            new(970010, Department7, Department7Name, "Румянцева Полина Марковна",
                new DateOnly(1949, 1, 17), 2, 16,
                DiagFinal: "K35.9", Transportability: "амбулаторный", WardNumber: "3"),
            new(970011, Department7, Department7Name, "Лебедев Арсений Арсеньевич",
                new DateOnly(1964, 2, 13), 1, 19,
                DiagFinal: "M54.5", Transportability: "транспортабельный", WardNumber: "4"),
            new(970012, Department7, Department7Name, "Григорьева Ирина Александровна",
                new DateOnly(1955, 7, 28), 2, 16,
                DiagFinal: "N12", Transportability: "амбулаторный", WardNumber: "5"),
            new(970013, Department7, Department7Name, "Волков Дмитрий Дмитриевич",
                new DateOnly(1963, 12, 15), 1, 27,
                DiagFinal: "I10", Transportability: "амбулаторный", WardNumber: "6"),
            new(970014, Department7, Department7Name, "Виноградов Никита Никитич",
                new DateOnly(1948, 8, 17), 1, 15,
                DiagFinal: "J06.9", Transportability: "транспортабельный", WardNumber: "6"),
            new(970015, Department7, Department7Name, "Александрова Оксана Филипповна",
                new DateOnly(1991, 10, 5), 2, 19,
                DiagFinal: "I64", Transportability: "амбулаторный", WardNumber: "7"),
            new(970016, Department7, Department7Name, "Сидоров Иван Иванович",
                new DateOnly(1955, 12, 13), 1, 19,
                DiagFinal: "M54.5", Transportability: "амбулаторный", WardNumber: "7"),
            new(970017, Department7, Department7Name, "Зимин Всеволод Всеволодович",
                new DateOnly(1973, 6, 20), 1, 23,
                DiagFinal: "I64", Transportability: "транспортабельный", WardNumber: "7"),
            new(970018, Department7, Department7Name, "Борисов Денис Денисович",
                new DateOnly(2025, 3, 7), 1, 24,
                DiagFinal: "J06.9", CaregiverFullName: "Голубева Людмила Максимовна",
                Patronage: true, Transportability: "транспортабельный", WardNumber: "8"),
            new(970019, Department7, Department7Name, "Королёва Римма Михайловна",
                new DateOnly(1971, 3, 1), 2, 9,
                DiagFinal: "N10", Transportability: "транспортабельный", WardNumber: "8"),
            new(970020, Department7, Department7Name, "Карпова Надежда Григорьевна",
                new DateOnly(1956, 11, 16), 2, 7,
                DiagFinal: "N10", Transportability: "амбулаторный", WardNumber: "9"),
            new(970021, Department7, Department7Name, "Полякова Елена Марковна",
                new DateOnly(1962, 3, 23), 2, 29,
                DiagFinal: "J18.9", Transportability: "транспортабельный", WardNumber: "9"),
            new(970022, Department7, Department7Name, "Ярцев Борис Борисович",
                new DateOnly(2001, 3, 2), 1, 4,
                DiagFinal: "I64", Transportability: "транспортабельный", WardNumber: "10"),
            new(970023, Department7, Department7Name, "Полякова Нина Андреевна",
                new DateOnly(1960, 3, 15), 2, 15,
                DiagFinal: "K25.9", Transportability: "не транспортабельный", WardNumber: "10"),
            new(970024, Department7, Department7Name, "Сазонова Карина Евгеньевна",
                new DateOnly(2022, 3, 25), 2, 10,
                DiagFinal: "J06.9", CaregiverFullName: "Фролова Раиса Тимуровна", Patronage: true,
                Transportability: "не транспортабельный", WardNumber: "11"),
            new(970025, Department7, Department7Name, "Владимиров Анатолий Анатольевич",
                new DateOnly(1977, 3, 27), 1, 19,
                DiagFinal: "K25.9", Transportability: "не транспортабельный", WardNumber: "11"),
            new(970026, Department7, Department7Name, "Некрасова Галина Андреевна",
                new DateOnly(1974, 8, 2), 2, 20,
                DiagFinal: "J20.9", Transportability: "амбулаторный", WardNumber: "12"),
            new(970027, Department7, Department7Name, "Максимова Маргарита Антоновна",
                new DateOnly(1971, 3, 19), 2, 22,
                DiagFinal: "I64", Transportability: "транспортабельный", WardNumber: "12"),
            new(970028, Department7, Department7Name, "Рыбаков Ефим Ефимович",
                new DateOnly(1990, 2, 24), 1, 3,
                DiagFinal: "G40.9", Transportability: "транспортабельный", WardNumber: "13"),
            new(970029, Department7, Department7Name, "Сергеев Руслан Русланович",
                new DateOnly(1995, 2, 21), 1, 0,
                MovementDayOffset: 0, MovementHour: 17, MovementMinute: 58,
                DiagFinal: "A09", Transportability: "амбулаторный", WardNumber: "13"),
            new(970030, Department7, Department7Name, "Фролова Эльвира Васильевна",
                new DateOnly(1964, 8, 18), 2, 24,
                DiagFinal: "S52.5", Transportability: "амбулаторный", WardNumber: "14"),
            new(970031, Department7, Department7Name, "Рыбаков Антон Антонович",
                new DateOnly(1975, 8, 4), 1, 27,
                DiagFinal: "N10", Transportability: "транспортабельный", WardNumber: "14"),
            new(970032, Department7, Department7Name, "Румянцев Марат Маратович",
                new DateOnly(1990, 12, 13), 1, 26,
                DiagFinal: "N10", Transportability: "амбулаторный", WardNumber: "15"),
            new(970033, Department7, Department7Name, "Трофимов Арсений Арсеньевич",
                new DateOnly(1988, 9, 27), 1, 28,
                DiagFinal: "I10", Transportability: "не транспортабельный", WardNumber: "15"),
            new(970034, Department7, Department7Name, "Фомина Инна Денисовна",
                new DateOnly(1983, 5, 10), 2, 0,
                MovementDayOffset: 0, MovementHour: 8, MovementMinute: 31,
                DiagFinal: "N12", Transportability: "амбулаторный", WardNumber: "16"),
            new(970035, Department7, Department7Name, "Игнатов Фёдор Фёдорович",
                new DateOnly(1996, 10, 13), 1, 7,
                DiagFinal: "G40.9", Transportability: "амбулаторный", WardNumber: "16"),
            new(970036, Department7, Department7Name, "Комаров Павел Павлович",
                new DateOnly(1954, 2, 24), 1, 0,
                MovementDayOffset: 0, MovementHour: 10, MovementMinute: 29,
                DiagFinal: "M54.5", Transportability: "амбулаторный", WardNumber: "17"),
            new(970037, Department7, Department7Name, "Уваров Сергей Сергеевич",
                new DateOnly(1999, 9, 26), 1, 23,
                DiagFinal: "G40.9", Transportability: "транспортабельный", WardNumber: "17"),
            new(970038, Department7, Department7Name, "Лебедев Георгий Георгиевич",
                new DateOnly(1959, 4, 3), 1, 8,
                DiagFinal: "S52.5", Transportability: "амбулаторный", WardNumber: "20"),
            new(970039, Department7, Department7Name, "Савин Анатолий Анатольевич",
                new DateOnly(1974, 12, 19), 1, 15,
                DiagFinal: "A09", Transportability: "транспортабельный", WardNumber: "20"),
            new(970040, Department7, Department7Name, "Фадеев Иван Иванович",
                new DateOnly(1986, 3, 3), 1, 0,
                MovementDayOffset: 0, MovementHour: 9, MovementMinute: 42,
                DiagFinal: "J18.9", Transportability: "амбулаторный", WardNumber: "21"),
            new(970041, Department7, Department7Name, "Быков Игорь Игоревич",
                new DateOnly(1939, 10, 13), 1, 14,
                DiagFinal: "K35.9", Transportability: "амбулаторный", WardNumber: "21"),
            new(970042, Department7, Department7Name, "Андреев Платон Платонович",
                new DateOnly(1952, 10, 10), 1, 0,
                MovementDayOffset: 0, MovementHour: 16, MovementMinute: 2,
                DiagFinal: "K25.9", Transportability: "амбулаторный", WardNumber: "22"),
            new(970043, Department7, Department7Name, "Владимиров Тимур Тимурович",
                new DateOnly(1994, 12, 27), 1, 21,
                DiagFinal: "M54.5", Transportability: "амбулаторный", WardNumber: "22"),
            new(970044, Department7, Department7Name, "Туманова Людмила Юрьевна",
                new DateOnly(1958, 1, 25), 2, 9,
                DiagFinal: "D64.9", Transportability: "амбулаторный", WardNumber: "22"),
            new(970045, Department7, Department7Name, "Максимов Владислав Владиславович",
                new DateOnly(1980, 5, 16), 1, 22,
                DiagFinal: "K35.9", Transportability: "транспортабельный", WardNumber: "23"),
            new(970046, Department7, Department7Name, "Егорова Клавдия Валерьевна",
                new DateOnly(1996, 2, 19), 2, 21,
                DiagFinal: "K25.9", Transportability: "не транспортабельный", WardNumber: "23"),
            new(970047, Department7, Department7Name, "Борисов Никита Никитич",
                new DateOnly(2004, 5, 5), 1, 23,
                DiagFinal: "J06.9", Transportability: "транспортабельный", WardNumber: "23"),
            new(970048, Department7, Department7Name, "Козлова Римма Марковна",
                new DateOnly(1963, 1, 23), 2, 25,
                DiagFinal: "I25.9", Transportability: "амбулаторный", WardNumber: "24"),
            new(970049, Department7, Department7Name, "Гаврилова Екатерина Эдуардовна",
                new DateOnly(1957, 3, 22), 2, 26,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "24"),
            new(970050, Department7, Department7Name, "Сергеева Евгения Аркадьевна",
                new DateOnly(1985, 9, 8), 2, 26,
                DiagFinal: "G40.9", Transportability: "не транспортабельный", WardNumber: "25"),
            new(970051, Department7, Department7Name, "Петрова Василиса Степановна",
                new DateOnly(1945, 8, 7), 2, 13,
                DiagFinal: "D64.9", Transportability: "амбулаторный", WardNumber: "25"),
            new(970052, Department7, Department7Name, "Осипов Валентин Валентинович",
                new DateOnly(1962, 10, 5), 1, 26,
                DiagFinal: "I10", Transportability: "не транспортабельный", WardNumber: "26"),
            new(970053, Department7, Department7Name, "Цветкова Юлия Арсеньевна",
                new DateOnly(1975, 4, 2), 2, 23,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "26"),
            new(970054, Department7, Department7Name, "Куликов Владислав Владиславович",
                new DateOnly(1982, 9, 3), 1, 24,
                DiagFinal: "J06.9", Transportability: "амбулаторный", WardNumber: "26"),

            // ─── «8 отделение» → наше отделение 8 ─────────────────────────────
            // Номера палат соответствуют реальному справочнику отделения 8
            // (5, 6, 7, 8, коридор), а не вымышленным «1..N».
            new(980001, Department8, Department8Name, "Беляев Тимур Олегович",
                new DateOnly(1986, 5, 12), 1, 6, DiagFinal: "J06.9",
                Transportability: "амбулаторный", WardNumber: "5"),
            new(980002, Department8, Department8Name, "Никитина Дарья Сергеевна",
                new DateOnly(1997, 2, 28), 2, 3, DiagFinal: "J20.9",
                Transportability: "амбулаторный", WardNumber: "6"),
            new(980003, Department8, Department8Name, "Родионов Пётр Андреевич",
                new DateOnly(1959, 9, 17), 1, 20, DiagFinal: "I10",
                Transportability: "транспортабельный", WardNumber: "7"),
            new(980004, Department8, Department8Name, "Ефимова Вера Львовна",
                new DateOnly(1944, 12, 2), 2, 15, DiagFinal: "I64",
                Transportability: "не транспортабельный", Patronage: true, WardNumber: "8"),
            new(980005, Department8, Department8Name, "Комаров Егор Ильич",
                new DateOnly(2001, 7, 30), 1, 0,
                MovementDayOffset: 0, MovementHour: 14, MovementMinute: 20,
                DiagFinal: "S52.5", Transportability: "амбулаторный", WardNumber: "коридор"),

            // Место в витрине есть, но это бокс МИС, которому нет палаты в нашем
            // справочнике: на доске под него создаётся карточка на лету.
            new(980006, Department8, Department8Name, "Трофимов Денис Олегович",
                new DateOnly(1972, 4, 7), 1, 9, DiagFinal: "I10",
                Transportability: "амбулаторный", WardNumber: "777"),

            // ─── «Приемно-диагностическое отделение» → НЕ сопоставляется ───────
            // В реальной витрине такое подразделение есть, но у нас оно пациентов
            // не ведёт и в базовой сводке не участвует. В таблице соответствия его
            // нет: импорт пропускает строки с предупреждением и НЕ создаёт отделение.
            new(910001, DepartmentIntake, DepartmentIntakeName, "Проверочный Пётр Петрович",
                new DateOnly(1980, 1, 1), 1, 1, DiagFinal: "J06.9",
                Transportability: "амбулаторный", WardNumber: "105"),

            // ─── «ОРИТ №1» → наше отделение 90 ────────────────────────────────
            // Реальные палаты ОРИТ — 1..6 (по одному месту).
            new(990001, DepartmentOrit, DepartmentOritName, "Ковалёв Игорь Анатольевич",
                new DateOnly(1957, 3, 9), 1, 1, DiagFinal: "I63.9",
                Transportability: "не транспортабельный", WardNumber: "1"),
            new(990002, DepartmentOrit, DepartmentOritName, "Морозова Ирина Сергеевна",
                new DateOnly(1968, 8, 22), 2, 2, DiagFinal: "I21.9",
                Transportability: "не транспортабельный", WardNumber: "2"),
            new(990003, DepartmentOrit, DepartmentOritName, "Гаврилов Олег Петрович",
                new DateOnly(1975, 12, 3), 1, 1, DiagFinal: "J96.0",
                Transportability: "транспортабельный", WardNumber: "3")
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
        {
            var beds = new Dictionary<(int, string), int>();
            var rows = new List<SamsonMartRow>(Dataset.Length);

            foreach (var record in Dataset)
            {
                var wardKey = (record.DepartmentId, record.WardNumber ?? string.Empty);
                beds.TryGetValue(wardKey, out var bed);
                bed++;
                beds[wardKey] = bed;

                rows.Add(Map(record, reportDate, rowSnapshot, bed));
            }

            return rows;
        }

        /// <summary>Отделения, которые отдаёт эта витрина (в склейке — без закрытых движений).</summary>
        public static IReadOnlyList<int> DepartmentIds
            => Dataset.Select(record => record.DepartmentId).Distinct().ToList();

        private static SamsonMartRow Map(MartRecord record, DateOnly reportDate, DateTimeOffset snapshotAt, int bedNumber)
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

                // Номер палаты для доски — УЖЕ ИНТЕРПРЕТИРОВАННЫЙ, как его отдаёт боевой
                // коннектор: «Бокс N» → «N». Значение вне справочника палат («777») и
                // именованная палата («коридор») показываются отдельными карточками.
                WardNumber = record.WardNumber?.Trim(),
                BedNumber = string.IsNullOrWhiteSpace(record.WardNumber)
                    ? null
                    : bedNumber.ToString(),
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
        /// (<c>j18.9</c> → <c>J18.9</c>, точка сохраняется). Пусто — кода нет.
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
                var code = SamsonMkbClassifier.NormalizeForStorage(candidate);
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
            string? Transportability = null,
            string? WardNumber = null);
    }
}
