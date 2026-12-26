using DailyReport.Services.Reporting;
using Microsoft.Extensions.Configuration;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// МОК витрины МИАС: захардкоженный срез на три линейных отделения.
    ///
    /// Зачем: боевой витрины PostgreSQL на машине разработчика нет, а всю цепочку
    /// «кнопка → чтение витрины → агрегатор → маппер → наша SQLite» нужно проверять.
    /// Источник данных для сводки, пожарной сводки и пациентов палат — ОДИН срез,
    /// поэтому отделение в трёх разрезах не разъезжается.
    ///
    /// Состав среза:
    /// - «Первое отделение» — 12 взрослых + 3 детей в отделении, за сутки: 1 поступил,
    ///   1 поступил из другой МО, 1 переведён в отделение, 1 переведён из отделения,
    ///   2 выбыли, 1 умер;
    /// - «Второе отделение» — 6 взрослых + 1 ребёнок, за сутки: 1 поступил, 1 выбыл,
    ///   1 переведён из отделения;
    /// - «Третье отделение» — 5 взрослых, за сутки: 1 поступил.
    ///
    /// Тождество движения в шаблоне сходится: агрегатор считает «Состояло» либо
    /// из нашей сводки за предыдущие сутки, либо из самого тождества.
    ///
    /// По остальным отделениям строк в срезе НЕТ — на проде это значит «в витрине
    /// по отделению данных нет», и импорт сообщает об этом, ничего не записывая.
    /// Полный отказ витрины (на проде — недоступность БД) демонстрируется флагом
    /// <c>Samson:MockFailure = true</c> (переопределение: <c>Samson__MockFailure</c>).
    ///
    /// Времена событий привязаны к ЗАПРОШЕННЫМ отчётным суткам (внутри 08:00–21:00,
    /// то есть заведомо после границ суток: 06:00 у пожарной сводки и 07:00 у сводки
    /// отделений), а <c>SnapshotAt</c> — время фиксации среза: именно оно, а не время
    /// импорта, становится «Временем сводки».
    ///
    /// Время фиксации живёт СЕАНСОМ (см. <see cref="SessionDataAsOf"/>): витрина
    /// пересобирается загрузчиком не чаще раза в 15 минут, поэтому повторное
    /// открытие страницы не должно показывать новое время.
    /// </summary>
    public sealed class MockSamsonMartReader : ISamsonMartReader
    {
        /// <summary>
        /// Интервал сеанса загрузки витрины сводки. По умолчанию 15 минут —
        /// столько же, сколько у загрузчика МИАС. Переопределяется
        /// <c>Samson:MockSessionSeconds</c>; ключ нужен только для проверки мока
        /// (иначе «сдвиг через 15 минут» пришлось бы ждать вручную).
        /// </summary>
        private const int DefaultSessionSeconds = 15 * 60;

        /// <summary>
        /// Состояние сеанса общее на процесс: читатель scoped (новый экземпляр на
        /// каждый запрос и контур), а «время последней загрузки» — свойство самой
        /// витрины, а не запроса. Иначе время сбрасывалось бы на каждой странице
        /// и снова ползло при каждом нажатии.
        /// </summary>
        private static readonly object SessionLock = new();
        private static DateTimeOffset _sessionDataAsOf;

        private readonly ReportingCalendar _calendar;
        private readonly IConfiguration _configuration;

        public MockSamsonMartReader(ReportingCalendar calendar, IConfiguration configuration)
        {
            _calendar = calendar;
            _configuration = configuration;
        }

        public Task<SamsonMartReadResult> ReadAsync(DateOnly reportDate, CancellationToken cancellationToken = default)
        {
            if (_configuration.GetValue<bool>("Samson:MockFailure"))
            {
                return Task.FromResult(SamsonMartReadResult.Failed(
                    "Витрина «Самсона» недоступна (демонстрация сбоя: Samson:MockFailure = true). " +
                    "Данные в нашей базе не менялись."));
            }

            var snapshot = SessionDataAsOf();

            var rows = BuildRows(reportDate, snapshot);

            var slice = new SamsonMartSlice
            {
                SnapshotAt = snapshot,
                SchemaVersion = 1,
                Rows = rows,
                // Полный срез отдаёт все отделения одной пачкой: у всех одно время фиксации.
                DepartmentDataAsOf = rows
                    .Select(r => r.DepartmentId)
                    .Distinct()
                    .ToDictionary(id => id, _ => snapshot)
            };

            return Task.FromResult(SamsonMartReadResult.Ok(slice));
        }

        /// <summary>
        /// Время фиксации данных — момент последнего СЕАНСА загрузчика витрины.
        ///
        /// У реальной витрины это <c>snapshot_at</c> последней удачной загрузки:
        /// между сеансами оно не меняется, сколько бы раз мы ни читали витрину.
        /// Мок повторяет это поведение, а не берёт «сейчас» на каждое чтение:
        /// иначе «Время сводки» сдвигалось бы на каждое нажатие кнопки, как будто
        /// загрузчик пересобирает витрину по нашему запросу.
        ///
        /// Сеанс открывается первым обращением и длится 15 минут; по истечении
        /// интервала открывается следующий, и время сдвигается. Отдельного таймера
        /// нет: интервал проверяется здесь, и это единственное место, где он
        /// наблюдаем (фоновый таймер ничего бы не изменил для читателя витрины).
        /// </summary>
        private DateTimeOffset SessionDataAsOf()
        {
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _calendar.TimeZone);

            var configured = _configuration.GetValue<int?>("Samson:MockSessionSeconds");
            var seconds = configured is > 0 ? configured.Value : DefaultSessionSeconds;
            var interval = TimeSpan.FromSeconds(seconds);

            lock (SessionLock)
            {
                // Первое обращение: загрузчик уже отработал к этому моменту.
                if (_sessionDataAsOf == default)
                {
                    _sessionDataAsOf = now;
                }
                else if (now - _sessionDataAsOf >= interval)
                {
                    // Интервал прошёл — это уже следующий сеанс загрузчика.
                    _sessionDataAsOf = now;
                }

                return _sessionDataAsOf;
            }
        }

        private static List<SamsonMartRow> BuildRows(DateOnly reportDate, DateTimeOffset snapshot)
        {
            var rows = new List<SamsonMartRow>();

            // ─── ПЕРВОЕ ОТДЕЛЕНИЕ (Самсон 500001, у нас 1) ──────────────────
            const int dep1 = 500001;
            const string dep1Name = "Первое отделение";

            // Взрослые, находящиеся в отделении.
            rows.Add(Row(dep1, dep1Name, snapshot, 900001, "Иванов Иван Иванович", "М",
                new DateOnly(1958, 3, 12), "1", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 2), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900002, "Смирнов Алексей Петрович", "М",
                new DateOnly(1971, 7, 8), "2", "I10", "Гипертония II ст.",
                new DateOnly(2026, 11, 5), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900003, "Кузнецова Нина Сергеевна", "Ж",
                new DateOnly(1949, 11, 30), "3", "N10", "Острый пиелонефрит",
                new DateOnly(2026, 11, 6), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900004, "Соколов Дмитрий Андреевич", "М",
                new DateOnly(1988, 1, 22), "4", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 10), Earlier(reportDate, snapshot),
                oxygen: "face_mask", transportability: "transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900005, "Морозова Ольга Викторовна", "Ж",
                new DateOnly(1962, 5, 17), "5", "A09.0", "ОКИ",
                new DateOnly(2026, 11, 11), Earlier(reportDate, snapshot),
                transportability: "transportable", outRegion: true));
            rows.Add(Row(dep1, dep1Name, snapshot, 900006, "Волков Сергей Николаевич", "М",
                new DateOnly(1955, 9, 3), "6", "I64", "ОНМК",
                new DateOnly(2026, 11, 7), Earlier(reportDate, snapshot),
                needsCare: true, oxygen: "nivl", transportability: "non_transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900007, "Зайцева Татьяна Ивановна", "Ж",
                new DateOnly(1979, 12, 14), "7", "E11.9", "СД 2 типа",
                new DateOnly(2026, 11, 9), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900008, "Павлов Артём Олегович", "М",
                new DateOnly(1990, 4, 25), "8", "K35.9", "Острый аппендицит",
                new DateOnly(2026, 11, 12), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900009, "Егорова Мария Дмитриевна", "Ж",
                new DateOnly(1966, 8, 19), "9", "B16.9", "Гепатит B",
                new DateOnly(2026, 11, 8), Earlier(reportDate, snapshot),
                transportability: "transportable", lnr: true));
            rows.Add(Row(dep1, dep1Name, snapshot, 900010, "Никитин Павел Юрьевич", "М",
                new DateOnly(1983, 2, 11), "10", "J449", "ХОБЛ обострение",
                new DateOnly(2026, 11, 4), Earlier(reportDate, snapshot),
                needsCare: true, oxygen: "ivl", transportability: "non_transportable"));

            // Дети в отделении.
            rows.Add(Row(dep1, dep1Name, snapshot, 900011, "Ковалёв Мирон Артёмович", "М",
                new DateOnly(2021, 6, 1), "11", "J21.9", "Острый бронхиолит",
                new DateOnly(2026, 11, 9), Earlier(reportDate, snapshot),
                oxygen: "face_mask", transportability: "transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900012, "Лебедева София Ивановна", "Ж",
                new DateOnly(2023, 2, 15), "12", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 12), Earlier(reportDate, snapshot),
                needsCare: true, careDisordered: true, transportability: "transportable"));

            // За сутки: поступления и переводы.
            rows.Add(Row(dep1, dep1Name, snapshot, 900013, "Тихонов Роман Сергеевич", "М",
                new DateOnly(1985, 10, 5), "13", "J20.9", "Острый бронхит",
                reportDate, At(reportDate, 9, 20),
                arrival: "new", transportability: "transportable"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900014, "Малышев Егор Викторович", "М",
                new DateOnly(2020, 7, 21), "14", "J06", "ОРВИ",
                reportDate, At(reportDate, 12, 40),
                arrival: "from_other_mo", transportability: "ambulatory"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900015, "Громова Ирина Павловна", "Ж",
                new DateOnly(1974, 3, 30), "15", "I25.9", "ИБС",
                new DateOnly(2026, 11, 7), At(reportDate, 15, 5),
                arrival: "transfer_in", transportability: "transportable"));

            // За сутки: перевод, выбытия, смерть.
            rows.Add(Row(dep1, dep1Name, snapshot, 900016, "Белов Артур Игоревич", "М",
                new DateOnly(1969, 6, 16), "16", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 1), Earlier(reportDate, snapshot),
                status: "transferred_out", statusAt: At(reportDate, 14, 10),
                arrival: "new", departure: "transfer_ward"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900017, "Орлова Анна Сергеевна", "Ж",
                new DateOnly(1992, 9, 9), "17", "K25.9", "Язвенная болезнь желудка",
                new DateOnly(2026, 11, 3), Earlier(reportDate, snapshot),
                status: "discharged", statusAt: At(reportDate, 11, 30),
                arrival: "new", departure: "home"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900018, "Фёдоров Илья Максимович", "М",
                new DateOnly(1960, 1, 27), "18", "J18.9", "Пневмония",
                new DateOnly(2026, 10, 30), Earlier(reportDate, snapshot),
                status: "discharged", statusAt: At(reportDate, 16, 45),
                arrival: "new", departure: "to_other_mo"));
            rows.Add(Row(dep1, dep1Name, snapshot, 900019, "Архипова Валентина Львовна", "Ж",
                new DateOnly(1942, 4, 4), "19", "I219", "ИБС",
                new DateOnly(2026, 11, 2), Earlier(reportDate, snapshot),
                status: "died", statusAt: At(reportDate, 20, 15),
                arrival: "new", departure: "died"));

            // ─── ВТОРОЕ ОТДЕЛЕНИЕ (Самсон 500002, у нас 2) ──────────────────
            const int dep2 = 500002;
            const string dep2Name = "Второе отделение";

            rows.Add(Row(dep2, dep2Name, snapshot, 910001, "Гусев Максим Владимирович", "М",
                new DateOnly(1978, 4, 19), "1", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 5), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910002, "Романова Екатерина Андреевна", "Ж",
                new DateOnly(1995, 11, 2), "2", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 10), Earlier(reportDate, snapshot),
                oxygen: "face_mask", transportability: "transportable"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910003, "Дьяконов Пётр Степанович", "М",
                new DateOnly(1953, 7, 27), "3", "I64", "ОНМК",
                new DateOnly(2026, 11, 6), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910004, "Семёнова Вера Николаевна", "Ж",
                new DateOnly(1947, 2, 8), "4", "N12", "Пиелонефрит",
                new DateOnly(2026, 11, 8), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910005, "Калинин Олег Борисович", "М",
                new DateOnly(1981, 12, 1), "5", "K25.9", "Язвенная болезнь",
                new DateOnly(2026, 11, 11), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910006, "Титова Полина Максимовна", "Ж",
                new DateOnly(2022, 9, 18), "6", "A09.0", "ОКИ",
                new DateOnly(2026, 11, 13), Earlier(reportDate, snapshot),
                needsCare: true, careDisordered: true));

            rows.Add(Row(dep2, dep2Name, snapshot, 910007, "Лапин Кирилл Андреевич", "М",
                new DateOnly(1993, 5, 23), "7", "J20.9", "Острый бронхит",
                reportDate, At(reportDate, 10, 10),
                arrival: "new", transportability: "transportable"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910008, "Яковлева Нина Петровна", "Ж",
                new DateOnly(1950, 8, 12), "8", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 1), Earlier(reportDate, snapshot),
                status: "discharged", statusAt: At(reportDate, 13, 25),
                arrival: "new", departure: "home"));
            rows.Add(Row(dep2, dep2Name, snapshot, 910009, "Хабаров Артём Игоревич", "М",
                new DateOnly(1987, 3, 14), "9", "I10", "Гипертония II ст.",
                new DateOnly(2026, 11, 4), Earlier(reportDate, snapshot),
                status: "transferred_out", statusAt: At(reportDate, 17, 50),
                arrival: "new", departure: "transfer_ward"));

            // ─── ТРЕТЬЕ ОТДЕЛЕНИЕ (Самсон 500003, у нас 3) ──────────────────
            const int dep3 = 500003;
            const string dep3Name = "Третье отделение";

            rows.Add(Row(dep3, dep3Name, snapshot, 920001, "Абрамов Виктор Семёнович", "М",
                new DateOnly(1960, 6, 6), "1", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 7), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep3, dep3Name, snapshot, 920002, "Костина Людмила Ивановна", "Ж",
                new DateOnly(1957, 10, 21), "2", "I10", "Гипертония II ст.",
                new DateOnly(2026, 11, 9), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep3, dep3Name, snapshot, 920003, "Мельников Андрей Юрьевич", "М",
                new DateOnly(1976, 1, 13), "3", "K35.9", "Острый аппендицит",
                new DateOnly(2026, 11, 12), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep3, dep3Name, snapshot, 920004, "Полякова Наталья Олеговна", "Ж",
                new DateOnly(1989, 7, 7), "4", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 13), Earlier(reportDate, snapshot),
                oxygen: "face_mask", transportability: "transportable"));
            rows.Add(Row(dep3, dep3Name, snapshot, 920005, "Зуев Матвей Сергеевич", "М",
                new DateOnly(1998, 2, 27), "5", "J20.9", "Острый бронхит",
                reportDate, At(reportDate, 8, 35),
                arrival: "new", transportability: "ambulatory"));

            // ─── ЧЕТВЁРТОЕ ОТДЕЛЕНИЕ (Самсон 500004, у нас 4) ───────────────
            // Палаты 1–9 (вместимости 3,3,3,3,3,3,5,5,5), все открыты — как в нашей БД.
            const int dep4 = 500004;
            const string dep4Name = "Четвёртое отделение";

            rows.Add(Row(dep4, dep4Name, snapshot, 930001, "Панкратов Олег Иванович", "М",
                new DateOnly(1961, 2, 14), "1", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 3), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930002, "Данилова Ирина Сергеевна", "Ж",
                new DateOnly(1954, 8, 3), "1", "I10", "Гипертония II ст.",
                new DateOnly(2026, 11, 8), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930003, "Шестаков Виктор Павлович", "М",
                new DateOnly(1948, 12, 19), "1", "I64", "ОНМК",
                new DateOnly(2026, 11, 5), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930004, "Афанасьев Дмитрий Юрьевич", "М",
                new DateOnly(1979, 5, 27), "2", "K35.9", "Острый аппендицит",
                new DateOnly(2026, 11, 11), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930005, "Миронова Татьяна Львовна", "Ж",
                new DateOnly(1968, 9, 11), "2", "N10", "Острый пиелонефрит",
                new DateOnly(2026, 11, 9), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930006, "Крылов Максим Олегович", "М",
                new DateOnly(1991, 3, 7), "3", "J20.9", "Острый бронхит",
                new DateOnly(2026, 11, 12), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930007, "Гущина Анна Викторовна", "Ж",
                new DateOnly(1985, 6, 22), "3", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 13), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930008, "Богданов Аркадий Львович", "М",
                new DateOnly(1957, 1, 9), "4", "I25.9", "ИБС",
                new DateOnly(2026, 11, 2), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930009, "Тимофеева Ольга Ивановна", "Ж",
                new DateOnly(1972, 11, 30), "4", "E11.9", "СД 2 типа",
                new DateOnly(2026, 11, 7), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930010, "Савельев Пётр Андреевич", "М",
                new DateOnly(1965, 4, 16), "4", "J449", "ХОБЛ обострение",
                new DateOnly(2026, 11, 4), Earlier(reportDate, snapshot),
                needsCare: true, oxygen: "ivl", transportability: "non_transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930011, "Лукьянова Вера Дмитриевна", "Ж",
                new DateOnly(1950, 7, 5), "5", "B16.9", "Гепатит B",
                new DateOnly(2026, 11, 6), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930012, "Ершов Николай Степанович", "М",
                new DateOnly(1943, 10, 28), "5", "A09.0", "ОКИ",
                new DateOnly(2026, 11, 1), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930013, "Киселёва Марина Павловна", "Ж",
                new DateOnly(1988, 2, 18), "6", "K25.9", "Язвенная болезнь",
                new DateOnly(2026, 11, 10), Earlier(reportDate, snapshot),
                transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930014, "Прохоров Сергей Ильич", "М",
                new DateOnly(1976, 8, 24), "6", "I64", "ОНМК",
                new DateOnly(2026, 11, 5), Earlier(reportDate, snapshot),
                oxygen: "face_mask", transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930015, "Захаров Мирон Ильич", "М",
                new DateOnly(2022, 5, 10), "6", "J21.9", "Острый бронхиолит",
                new DateOnly(2026, 11, 11), Earlier(reportDate, snapshot),
                needsCare: true, careDisordered: true, transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930016, "Наумова Елена Аркадьевна", "Ж",
                new DateOnly(1963, 3, 2), "7", "N12", "Пиелонефрит",
                new DateOnly(2026, 11, 9), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930017, "Гаврилов Олег Петрович", "М",
                new DateOnly(1959, 9, 14), "7", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 3), Earlier(reportDate, snapshot),
                transportability: "transportable", outRegion: true));
            rows.Add(Row(dep4, dep4Name, snapshot, 930018, "Дорофеева Нина Ивановна", "Ж",
                new DateOnly(1947, 5, 21), "7", "I219", "ИБС",
                new DateOnly(2026, 11, 2), Earlier(reportDate, snapshot),
                needsCare: true, transportability: "non_transportable"));

            // За сутки: один поступил, один выбыл.
            rows.Add(Row(dep4, dep4Name, snapshot, 930019, "Клименко Роман Андреевич", "М",
                new DateOnly(1989, 7, 19), "3", "J20.9", "Острый бронхит",
                reportDate, At(reportDate, 10, 35),
                arrival: "new", transportability: "transportable"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930020, "Сорокин Илья Максимович", "М",
                new DateOnly(1971, 1, 25), "2", "J18.9", "Пневмония",
                new DateOnly(2026, 11, 1), Earlier(reportDate, snapshot),
                status: "discharged", statusAt: At(reportDate, 15, 20),
                arrival: "new", departure: "home"));

            // Пациенты без места: витрина не отдала палату. На доске они
            // попадают в карточку «не распределено», оформленную по тем же
            // правилам, что и обычная палата.
            rows.Add(Row(dep4, dep4Name, snapshot, 930021, "Калинина Ольга Сергеевна", "Ж",
                new DateOnly(1983, 4, 14), "", "J06.9", "ОРВИ",
                new DateOnly(2026, 11, 12), Earlier(reportDate, snapshot),
                transportability: "ambulatory"));
            rows.Add(Row(dep4, dep4Name, snapshot, 930022, "Матвеев Игорь Петрович", "М",
                new DateOnly(1969, 12, 8), "", "I10", "Гипертония II ст.",
                new DateOnly(2026, 11, 13), Earlier(reportDate, snapshot),
                transportability: "transportable"));

            return rows;
        }

        /// <summary>Время события внутри запрошенных отчётных суток (после границы 07:00).</summary>
        private static DateTimeOffset At(DateOnly date, int hour, int minute)
        {
            var local = date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
            return new DateTimeOffset(local, TimeSpan.FromHours(3));
        }

        /// <summary>Поступление раньше запрошенных суток: в движение текущих суток не попадает.</summary>
        private static DateTimeOffset Earlier(DateOnly reportDate, DateTimeOffset snapshot)
        {
            var local = reportDate.AddDays(-2).ToDateTime(new TimeOnly(10, 0), DateTimeKind.Unspecified);
            return new DateTimeOffset(local, snapshot.Offset);
        }

        private static SamsonMartRow Row(
            int samsonDepartmentId,
            string samsonDepartmentName,
            DateTimeOffset snapshot,
            int patientId,
            string fio,
            string sex,
            DateOnly birth,
            string ward,
            string mkbCode,
            string mkbText,
            DateOnly admission,
            DateTimeOffset receivedAt,
            string status = "in_department",
            DateTimeOffset? statusAt = null,
            string? arrival = null,
            string? departure = null,
            bool needsCare = false,
            bool careDisordered = false,
            string? oxygen = null,
            string? transportability = null,
            bool pregnant = false,
            bool restZone = false,
            bool outRegion = false,
            bool foreign = false,
            bool lnr = false,
            bool otherUkraine = false)
            => new()
            {
                SnapshotAt = snapshot,
                SchemaVersion = 1,
                DepartmentId = samsonDepartmentId,
                DepartmentName = samsonDepartmentName,
                PatientId = patientId,
                PatientFio = fio,
                BirthDate = birth,
                Sex = sex,
                AdmissionDate = admission,
                WardNumber = ward,
                WardId = null,
                MkbCode = mkbCode,
                MkbText = mkbText,
                PatientStatus = status,
                StatusAt = statusAt,
                ReceivedAt = receivedAt,
                ArrivalType = arrival,
                DepartureType = departure,
                NeedsCare = needsCare,
                CareDisordered = careDisordered,
                OxygenType = oxygen,
                Transportability = transportability,
                IsPregnant = pregnant,
                IsRestZone = restZone,
                IsOutRegion = outRegion,
                IsForeignCitizen = foreign,
                IsLnrDnr = lnr,
                IsOtherUkraine = otherUkraine,

                // Резервные колонки витрины: в «Самсоне» этих признаков нет,
                // поэтому сознательно null — флаги пациента у нас не затираются.
                HasRash = null,
                HasCareRisk = null,
                IsUntouchable = null
            };
    }
}
