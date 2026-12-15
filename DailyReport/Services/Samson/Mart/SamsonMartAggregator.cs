using System.Globalization;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Reporting;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Считает сводку из строк витрины. Здесь живёт вся арифметика, которую мы намеренно
    /// НЕ просили у МИС: движение, нозологии, кислород, уход, социальные статусы,
    /// транспортабельность, итоги пожарной сводки.
    ///
    /// Результат для сводки отделения отдаётся в виде КОНТРАКТНОГО DTO
    /// (<see cref="SamsonDepartmentReport"/>), поэтому дальше работает существующий
    /// <see cref="SamsonReportMapper"/> — проверки, <c>null</c>/<c>0</c>-семантика,
    /// классификатор МКБ и upsert не дублируются.
    ///
    /// Отчётные сутки определяются <see cref="ReportingCalendar"/> (граница 07:00):
    /// событие относится к суткам не «по календарной дате», а по тому, какие сутки
    /// форма считает текущими.
    /// </summary>
    public sealed class SamsonMartAggregator
    {
        private readonly ReportingCalendar _calendar;

        public SamsonMartAggregator(ReportingCalendar calendar)
        {
            _calendar = calendar;
        }

        // ------------------------------------------------------------------
        // Сводка отделения
        // ------------------------------------------------------------------

        /// <summary>
        /// Собирает ответ «как от коннектора» из строк одного отделения.
        /// </summary>
        /// <param name="atStartAdults">
        /// «Состояло» взрослых — ТОЛЬКО из нашей сводки за предыдущие отчётные сутки.
        /// Витрина этого значения не отдаёт (состоит из движений текущих суток).
        /// <c>null</c> — прошлой сводки нет: поле остаётся незаполненным
        /// (с предупреждением), тождеством движения не подменяется.
        /// </param>
        public SamsonDepartmentBundle BuildDepartmentReport(
            SamsonMartSlice slice,
            IReadOnlyList<SamsonMartRow> rows,
            int samsonDepartmentId,
            string ourDepartmentName,
            DateOnly reportDate,
            int? atStartAdults,
            int? atStartChildren)
        {
            var notes = new List<string>();

            var child = new Dictionary<SamsonMartRow, bool>();
            var missingBirth = 0;

            foreach (var row in rows)
            {
                if (row.BirthDate is null)
                {
                    missingBirth++;
                }

                child[row] = SamsonMartAge.IsChild(row.BirthDate, reportDate);
            }

            if (missingBirth > 0)
            {
                notes.Add($"У {missingBirth} строк нет даты рождения — они отнесены к взрослым.");
            }

            // Витрина не отдаёт клинических подробностей (кислород, транспортабельность,
            // соцстатусы, палаты): эти разделы остаются ручными, нулями не затираются.
            var detailsMissing = rows.Count > 0 && rows.All(r => r.ClinicalDetailsMissing);
            if (detailsMissing)
            {
                notes.Add(
                    "Источник не отдаёт кислород и социальные статусы (кроме беременности) — " +
                    "эти разделы сводки не заполняются.");
            }

            // Статус строки может быть не распознан: тогда неизвестно не только движение,
            // но и кто именно находится в отделении. Гадать нельзя — поля остаются null.
            var unrecognized = rows.Count(r => !r.StatusRecognized);
            var unknownClosed = unrecognized > 0;

            // Источник может не содержать закрытых движений ВООБЩЕ (срез «кто лежит
            // сейчас», реальная таблица fact_active_movement). Тогда «Выбыло», «Умерло»
            // и «Переведено в» неизвестны, а не нулевые: писать нули нельзя, это
            // затрёт ручной ввод.
            var closedMissing = unknownClosed
                || slice.ClosedMovementsMissing
                || slice.DepartmentsWithoutClosedMovements.Contains(samsonDepartmentId);

            if (unknownClosed)
            {
                notes.Add(
                    $"Статус не распознан у {unrecognized} строк витрины — выбывшие, переведённые, " +
                    "умершие и число состоящих не определены, эти поля сводки не заполняются.");
            }
            else if (slice.ClosedMovementsMissing
                     || slice.DepartmentsWithoutClosedMovements.Contains(samsonDepartmentId))
            {
                notes.Add(
                    "Источник содержит только находящихся в отделении — «Выбыло», «Умерло» и " +
                    "«Переведено в» не заполняются.");
            }

            // Один пациент может встречаться несколько раз (поступление и закрытие —
            // разные движения). Для «находится в отделении сейчас» берём ПОСЛЕДНЕЕ
            // движение пациента, иначе выбывший считался бы дважды.
            var latest = LatestPerPatient(rows);

            var inDepartment = latest
                .Where(r => r.StatusRecognized && IsStatus(r, "in_department"))
                .ToList();

            int? endAdults = unrecognized == 0 ? inDepartment.Count(r => !child[r]) : null;
            int? endChildren = unrecognized == 0 ? inDepartment.Count(r => child[r]) : null;

            int admittedAdults = 0, admittedChildren = 0;
            int transferredInAdults = 0, transferredInChildren = 0;
            int transferredOutAdults = 0, transferredOutChildren = 0;
            int dischargedAdults = 0, dischargedChildren = 0;
            int diedAdults = 0, diedChildren = 0;

            foreach (var row in rows)
            {
                // Закрытое движение — это факт выбытия/перевода/смерти, а не поступление:
                // время в строке относится к закрытию, поэтому в «Поступило» не идёт.
                if (row.StatusRecognized && IsClosed(row))
                {
                    if (InDay(row.StatusAt, reportDate))
                    {
                        switch (Normalize(row.DepartureType))
                        {
                            case "home":
                            case "to_other_mo":
                                if (child[row]) dischargedChildren++;
                                else dischargedAdults++;
                                break;

                            case "transfer_ward":
                                if (child[row]) transferredOutChildren++;
                                else transferredOutAdults++;
                                break;

                            case "died":
                                if (child[row]) diedChildren++;
                                else diedAdults++;
                                break;
                        }
                    }

                    continue;
                }

                if (InDay(row.ReceivedAt, reportDate))
                {
                    var arrival = Normalize(row.ArrivalType);
                    if (arrival is "new" or "from_other_mo")
                    {
                        if (child[row]) admittedChildren++;
                        else admittedAdults++;
                    }
                    else if (arrival == "transfer_in")
                    {
                        if (child[row]) transferredInChildren++;
                        else transferredInAdults++;
                    }
                }
            }

            var startAdults = ResolveAtStart("взрослые", atStartAdults, notes);
            var startChildren = ResolveAtStart("дети", atStartChildren, notes);

            var diagnoses = inDepartment
                .Where(r => !string.IsNullOrWhiteSpace(r.MkbCode))
                .GroupBy(r => r.MkbCode!.Trim().ToUpperInvariant(), StringComparer.Ordinal)
                .Select(group => new SamsonDiagnosisRow
                {
                    Mkb = group.Key,
                    Adults = group.Count(r => !child[r]),
                    Children = group.Count(r => child[r])
                })
                .OrderBy(row => row.Mkb, StringComparer.Ordinal)
                .ToList();

            var social = new List<SamsonSocialRow>
            {
                SocialRow(inDepartment, child, "outRegions", r => r.IsOutRegion),
                SocialRow(inDepartment, child, "forein", r => r.IsForeignCitizen),
                SocialRow(inDepartment, child, "LNR_DNR", r => r.IsLnrDnr),
                SocialRow(inDepartment, child, "otherUkrane", r => r.IsOtherUkraine),
                SocialRow(inDepartment, child, "restZone", r => r.IsRestZone),
                SocialRow(inDepartment, child, "pregnant", r => r.IsPregnant)
            };

            // В таком источнике размечена только беременность. Остальные
            // соцстатусы неизвестны (не ноль): не затираем ручной ввод пустыми строками.
            if (detailsMissing)
            {
                social = social.Where(row => row.Code == "pregnant").ToList();
            }

            // Кислорода в таком источнике нет вовсе — блок не отправляем.
            var oxygen = detailsMissing
                ? null
                : new SamsonOxygen
                {
                    Ivl = OxygenPair(inDepartment, child, "ivl"),
                    Nivl = OxygenPair(inDepartment, child, "nivl"),
                    NivlVpo = OxygenPair(inDepartment, child, "nivl_vpo"),
                    NivlMask = OxygenPair(inDepartment, child, "nivl_mask"),
                    FaceMask = OxygenPair(inDepartment, child, "face_mask")
                };

            // «Дети до 4 лет и инвалиды» переносим, если источник вообще размечает
            // этот признак (в витрине МИАС это patronage). Не размечен — null,
            // ручной ввод остаётся как был.
            var careDisorderedKnown = inDepartment.Any(r => r.CareDisordered is not null);

            var care = new SamsonCare
            {
                Total = inDepartment.Count(r => r.NeedsCare == true),
                Under4OrDisabledChildren = careDisorderedKnown
                    ? inDepartment.Count(r => r.CareDisordered == true)
                    : null
            };

            var report = new SamsonDepartmentReport
            {
                SchemaVersion = "1.0",
                AsOf = DataAsOf(slice, samsonDepartmentId),
                GeneratedAt = DateTimeOffset.Now,
                Date = reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DepartmentName = ourDepartmentName,
                DepartmentId = null,
                Source = new SamsonSource
                {
                    OrgStructureId = samsonDepartmentId,
                    Name = rows.Count > 0 ? rows[0].DepartmentName : ourDepartmentName
                },
                Movement = new SamsonMovement
                {
                    AtStart = Pair(startAdults, startChildren),
                    Admitted = Pair(admittedAdults, admittedChildren),
                    TransferredIn = Pair(transferredInAdults, transferredInChildren),
                    // Закрытые движения неизвестны, если статус хотя бы одной строки
                    // не распознан: не ноль, а «неизвестно».
                    TransferredOut = closedMissing ? Pair(null, null) : Pair(transferredOutAdults, transferredOutChildren),
                    Discharged = closedMissing ? Pair(null, null) : Pair(dischargedAdults, dischargedChildren),
                    Died = closedMissing ? Pair(null, null) : Pair(diedAdults, diedChildren),
                    AtEnd = Pair(endAdults, endChildren)
                },
                Diagnoses = diagnoses,
                Social = social,
                Oxygen = oxygen,
                Care = care,
                Warnings = notes
                    .Select(note => new SamsonWarning { Code = "mart", Message = note })
                    .ToList()
            };

            return new SamsonDepartmentBundle
            {
                Report = report,
                // Часть движения неизвестна, если не распознан статус строки или нет
                // сводки прошлых суток («Состояло»): маппер надо вызывать в нестрогом
                // режиме, иначе импорт будет отклонён.
                MovementIsPartial = closedMissing || startAdults is null || startChildren is null,
                // Раздел «Транспортабельность» есть не во всех срезах: если в витрине
                // по нему нет ни одного значения, ручной ввод не затирается нулями.
                // Флаг ClinicalDetailsMissing здесь НЕ учитывается: витрина МИАС не
                // отдаёт кислород и соцстатусы, но транспортабельность в ней есть.
                TransportabilityPresent = rows.Any(r => !string.IsNullOrWhiteSpace(r.Transportability)),
                AmbulatoryAdults = TransportCount(inDepartment, child, false, "ambulatory"),
                AmbulatoryChildren = TransportCount(inDepartment, child, true, "ambulatory"),
                TransportableAdults = TransportCount(inDepartment, child, false, "transportable"),
                TransportableChildren = TransportCount(inDepartment, child, true, "transportable"),
                NonTransportableAdults = TransportCount(inDepartment, child, false, "non_transportable"),
                NonTransportableChildren = TransportCount(inDepartment, child, true, "non_transportable")
            };
        }

        // ------------------------------------------------------------------
        // Пожарная сводка
        // ------------------------------------------------------------------

        /// <summary>
        /// Численность людей для пожарной сводки: только пациенты, которые находятся
        /// в подразделении СЕЙЧАС (выписанные не считаются). Персонал в витрине
        /// не запрашивается — его вводят вручную.
        /// </summary>
        public SamsonFireBundle BuildFire(
            SamsonMartSlice slice,
            int samsonDepartmentId,
            IReadOnlyList<SamsonMartRow> rows,
            DateOnly day)
        {
            var notes = new List<string>();
            var child = rows.ToDictionary(r => r, r => SamsonMartAge.IsChild(r.BirthDate, day));

            // Один пациент — одна строка на доске: берём его последнее движение,
            // иначе выбывший сегодня считался бы находящимся в отделении.
            var inDepartment = LatestPerPatient(rows)
                .Where(r => r.StatusRecognized && IsStatus(r, "in_department"))
                .ToList();

            return new SamsonFireBundle
            {
                Adults = inDepartment.Count(r => !child[r]),
                Children = inDepartment.Count(r => child[r]),
                Care = inDepartment.Count(r => r.NeedsCare == true),
                NonTransportableAdults = inDepartment.Count(r => !child[r] && Normalize(r.Transportability) == "non_transportable"),
                NonTransportableChildren = inDepartment.Count(r => child[r] && Normalize(r.Transportability) == "non_transportable"),
                // Если транспортабельности в источнике нет — нетранспортабельных
                // не считаем вовсе, чтобы не обнулить ручной ввод.
                NonTransportableKnown = rows.Any(r => !string.IsNullOrWhiteSpace(r.Transportability)),
                AsOf = DataAsOf(slice, samsonDepartmentId),
                Notes = notes
            };
        }

        // ------------------------------------------------------------------
        // Пациенты палат
        // ------------------------------------------------------------------

        /// <summary>
        /// Строки для разреза «Палаты»: только те, кто находится в отделении сейчас.
        /// Выбывшие/переведённые на доску не попадают. Пациент без палаты (витрина
        /// не отдала место либо оно не сопоставлено) тоже возвращается — на доске он
        /// попадает в блок «не распределённые по палатам», а не теряется.
        /// Флаги пациента (сыпь, риск ВБИ, «от главного») в витрине — резервные колонки:
        /// в «Самсоне» их нет, поэтому в пациентов они НЕ переносятся.
        /// </summary>
        public IReadOnlyList<SamsonWardPatient> BuildWardPatients(IReadOnlyList<SamsonMartRow> rows)
        {
            return LatestPerPatient(rows)
                .Where(r => r.StatusRecognized && IsStatus(r, "in_department"))
                .Select(r => new SamsonWardPatient
                {
                    PatientId = r.PatientId,
                    WardNumber = (r.WardNumber ?? string.Empty).Trim(),
                    BedNumber = string.IsNullOrWhiteSpace(r.BedNumber) ? null : r.BedNumber.Trim(),
                    Name = r.PatientFio.Trim(),
                    Sex = string.IsNullOrWhiteSpace(r.Sex) ? null : r.Sex.Trim(),
                    BirthDate = r.BirthDate,
                    MkbCode = string.IsNullOrWhiteSpace(r.MkbCode) ? null : r.MkbCode.Trim(),
                    MkbText = string.IsNullOrWhiteSpace(r.MkbText) ? null : r.MkbText.Trim(),
                    Transportability = string.IsNullOrWhiteSpace(r.Transportability) ? null : r.Transportability.Trim(),
                    AdmissionDate = r.AdmissionDate,
                    // Ухаживающий — это needs_care (заполнен caregiver в витрине).
                    // Статус («нуждается в уходе», «военнослужащий», соцстатусы) витрина
                    // пока не отдаёт: поле остаётся null, ручной выбор не затирается.
                    HasCaregiver = r.NeedsCare,
                    // Патронаж — отдельный признак витрины; только он даёт питание
                    // ухаживающему в порционнике.
                    HasPatronage = r.CareDisordered,
                    // Личность ухаживающего нужна, чтобы не задвоить порцию, когда
                    // мать указана у двух детей, а патронаж — только у одного.
                    CaregiverClientId = r.CaregiverClientId,
                    CaregiverName = string.IsNullOrWhiteSpace(r.CaregiverName)
                        ? null
                        : r.CaregiverName.Trim(),
                    VitrinaStatusCodes = null
                })
                .ToList();
        }

        // ------------------------------------------------------------------
        // Помощники
        // ------------------------------------------------------------------

        /// <summary>
        /// Время фиксации данных по отделению. В склеенном срезе (две витрины) у каждого
        /// отделения свой момент обновления; если для отделения его нет — общий
        /// <see cref="SamsonMartSlice.SnapshotAt"/>.
        /// </summary>
        private static DateTimeOffset DataAsOf(SamsonMartSlice slice, int samsonDepartmentId)
            => slice.DepartmentDataAsOf.TryGetValue(samsonDepartmentId, out var moment)
                ? moment
                : slice.SnapshotAt;

        private static bool IsStatus(SamsonMartRow row, string status)
            => string.Equals(row.PatientStatus?.Trim(), status, StringComparison.OrdinalIgnoreCase);

        /// <summary>Закрытое движение: пациент ушёл из отделения (выбыл, переведён, умер).</summary>
        private static bool IsClosed(SamsonMartRow row)
            => !IsStatus(row, "in_department");

        /// <summary>
        /// Последнее движение каждого пациента в пределах отделения. В витрине движения
        /// у одного человека может быть несколько строк (поступление и закрытие),
        /// а состояние «находится в отделении» определяется последней из них.
        /// </summary>
        private static List<SamsonMartRow> LatestPerPatient(IReadOnlyList<SamsonMartRow> rows)
            => rows
                .GroupBy(r => r.PatientId)
                .Select(group => group
                    .OrderByDescending(r => r.StatusAt ?? r.ReceivedAt ?? DateTimeOffset.MinValue)
                    .First())
                .ToList();

        private bool InDay(DateTimeOffset? moment, DateOnly reportDate)
            => moment is not null && _calendar.GetReportDay(moment.Value) == reportDate;

        private static string? Normalize(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

        private static SamsonPair Pair(int? adults, int? children)
            => new() { Adults = adults, Children = children };

        private static SamsonSocialRow SocialRow(
            List<SamsonMartRow> rows,
            Dictionary<SamsonMartRow, bool> child,
            string code,
            Func<SamsonMartRow, bool?> flag)
            => new()
            {
                Code = code,
                Adults = rows.Count(r => !child[r] && flag(r) == true),
                Children = rows.Count(r => child[r] && flag(r) == true)
            };

        private static SamsonPair OxygenPair(
            List<SamsonMartRow> rows,
            Dictionary<SamsonMartRow, bool> child,
            string oxygenType)
            => Pair(
                rows.Count(r => !child[r] && Normalize(r.OxygenType) == oxygenType),
                rows.Count(r => child[r] && Normalize(r.OxygenType) == oxygenType));

        private static int TransportCount(
            List<SamsonMartRow> rows,
            Dictionary<SamsonMartRow, bool> child,
            bool children,
            string transportability)
            => rows.Count(r => child[r] == children && Normalize(r.Transportability) == transportability);

        /// <summary>
        /// «Состояло» берётся ТОЛЬКО из нашей БД — сводки за предыдущие отчётные сутки.
        /// Витрина состоит из движений текущих суток и людей, состоявших до их начала,
        /// не содержит вовсе, поэтому тождеством движения это значение не подменяется:
        /// нет прошлой сводки — поле остаётся незаполненным (<c>null</c>).
        /// </summary>
        private static int? ResolveAtStart(string group, int? fromDatabase, List<string> notes)
        {
            if (fromDatabase is int value)
            {
                return Math.Max(0, value);
            }

            notes.Add(
                $"Сводки за предыдущие сутки нет — «Состояло» ({group}) не заполнено: " +
                "это значение берётся только из сводки предыдущих суток, в витрине его нет.");

            return null;
        }
    }

    /// <summary>Сводка отделения плюс значения, которых нет в контракте (транспортабельность).</summary>
    public sealed class SamsonDepartmentBundle
    {
        public required SamsonDepartmentReport Report { get; init; }

        /// <summary>
        /// В блоке движения часть значений неизвестна (не распознан статус строки
        /// либо нет сводки прошлых суток для «Состояло»).
        /// Маппер вызывается в нестрогом режиме: <c>null</c> поля не пишутся.
        /// </summary>
        public bool MovementIsPartial { get; init; }

        /// <summary>
        /// В срезе есть хотя бы одно значение транспортабельности. Если нет — наши
        /// шесть полей не меняются: в «Самсоне» этого разреза может не быть вовсе.
        /// </summary>
        public bool TransportabilityPresent { get; init; }

        public int AmbulatoryAdults { get; init; }

        public int AmbulatoryChildren { get; init; }

        public int TransportableAdults { get; init; }

        public int TransportableChildren { get; init; }

        public int NonTransportableAdults { get; init; }

        public int NonTransportableChildren { get; init; }
    }

    /// <summary>Числа пожарной сводки, посчитанные из витрины.</summary>
    public sealed class SamsonFireBundle
    {
        public int Adults { get; init; }

        public int Children { get; init; }

        public int Care { get; init; }

        public int NonTransportableAdults { get; init; }

        public int NonTransportableChildren { get; init; }

        /// <summary>
        /// В срезе есть транспортабельность. Если нет (источник без клинических
        /// подробностей) — нетранспортабельных не пишем, иначе затрём ручной ввод нулями.
        /// </summary>
        public bool NonTransportableKnown { get; init; }

        public DateTimeOffset AsOf { get; init; }

        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    }

    /// <summary>Пациент для разреза «Палаты» (только то, что витрина действительно отдаёт).</summary>
    public sealed class SamsonWardPatient
    {
        /// <summary>
        /// Идентификатор пациента в витрине (<c>client_id</c>). По нему пациент
        /// сопоставляется с нашей записью (<c>Patient.SamsonId</c>). <c>0</c> —
        /// витрина идентификатор не отдала: сопоставить нечем.
        /// </summary>
        public required int PatientId { get; init; }

        public required string WardNumber { get; init; }

        /// <summary>Номер койки в боксе из витрины (<c>bed_custom</c>); <c>null</c> — неизвестен.</summary>
        public string? BedNumber { get; init; }

        public required string Name { get; init; }

        public string? Sex { get; init; }

        public DateOnly? BirthDate { get; init; }

        public string? MkbCode { get; init; }

        public string? MkbText { get; init; }

        /// <summary>Код транспортабельности из витрины: ambulatory / transportable / non_transportable.</summary>
        public string? Transportability { get; init; }

        public DateOnly? AdmissionDate { get; init; }

        /// <summary>
        /// Ухаживающий (<c>needs_care</c>: у пациента заполнен caregiver). Сохраняется
        /// всегда, но на питание больше не влияет: порцию ухаживающего даёт только
        /// патронаж.
        /// </summary>
        public bool? HasCaregiver { get; init; }

        /// <summary>
        /// Патронаж (<c>patronage</c> в витрине). <c>null</c> — в витрине не размечен,
        /// сохранённое значение не трогаем. Это единственный признак, по которому
        /// ухаживающий получает порцию ОВД в порционнике.
        /// </summary>
        public bool? HasPatronage { get; init; }

        /// <summary>
        /// Идентификатор ухаживающего в витрине; нужен для проверки, что один
        /// и тот же ухаживающий уже учтён по другому ребёнку.
        /// </summary>
        public int? CaregiverClientId { get; init; }

        /// <summary>ФИО ухаживающего (запасной ключ, если id не заполнен).</summary>
        public string? CaregiverName { get; init; }

        /// <summary>
        /// Витринные статусы пациента (беременность, соцстатусы). В текущей витрине
        /// их нет, поэтому <c>null</c>: ручной набор импорт не затирает. Когда источник
        /// появится, сюда будут складываться коды из секции <c>PatientStatuses</c>
        /// с <c>Source = Vitrina</c>; импорт заменит только их, ручные сохранит.
        /// </summary>
        public IReadOnlyList<string>? VitrinaStatusCodes { get; init; }
    }
}
