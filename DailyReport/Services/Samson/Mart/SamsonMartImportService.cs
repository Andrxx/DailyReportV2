using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Reporting;
using DailyReport.Services.Reports;
using DailyReport.Services.Transportability;
using DailyReport.Services.Wards;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Импорт данных из ВИТРИНЫ «Самсона» в нашу SQLite. Заменяет HTTP-коннектор
    /// на фактическом транспорте, не меняя ни контрактный DTO, ни маппер, ни правила
    /// <c>null</c>/<c>0</c>: витрина → агрегатор → <see cref="SamsonDepartmentReport"/> →
    /// <see cref="SamsonReportMapper.Apply"/> → <c>DepReports</c>.
    ///
    /// Сценарии (все — по явному действию пользователя, фоновых опросов нет):
    /// - <see cref="ImportDepartmentAsync"/> — сводка отделения (разрез 1);
    /// - <see cref="ImportFireAsync"/> — пожарная сводка по всем подразделениям среза (разрез 2);
    /// - <see cref="ImportFireDepartmentAsync"/> — численность ОДНОГО подразделения
    ///   пожарной сводки (форма <c>/firereport/{DepartmentId}</c>);
    /// - <see cref="ImportWardPatientsAsync"/> — пациенты палат отделения (разрез 3).
    ///
    /// Витрина хранит ТОЛЬКО текущий срез: история накапливается у нас, в SQLite,
    /// существующим upsert'ом по <c>(depNumber, reportDate)</c>.
    /// Недоступность витрины ломает только кнопку импорта: страницы и сводка читают
    /// нашу базу и продолжают работать.
    /// </summary>
    public sealed class SamsonMartImportService
    {
        private static readonly string[] Statuses = { "in_department", "discharged", "transferred_out", "died" };
        private static readonly string[] Arrivals = { "new", "from_other_mo", "transfer_in" };
        private static readonly string[] Departures = { "home", "to_other_mo", "transfer_ward", "died" };
        private static readonly string[] OxygenTypes = { "ivl", "nivl", "nivl_vpo", "nivl_mask", "face_mask" };

        private readonly ISamsonMartReader _reader;
        private readonly SamsonMartAggregator _aggregator;
        private readonly SamsonReportMapper _mapper;
        private readonly DepReportService _reports;
        private readonly FireReportService _fireReports;
        private readonly PatientService _patients;
        private readonly SamsonPatientErrorStore _patientErrors;
        private readonly ApplicationContext _context;
        private readonly ReportingCalendar _calendar;
        private readonly FireReportingCalendar _fireCalendar;
        private readonly TransportabilityCatalog _transportability;

        public SamsonMartImportService(
            ISamsonMartReader reader,
            SamsonMartAggregator aggregator,
            SamsonReportMapper mapper,
            DepReportService reports,
            FireReportService fireReports,
            PatientService patients,
            SamsonPatientErrorStore patientErrors,
            ApplicationContext context,
            ReportingCalendar calendar,
            FireReportingCalendar fireCalendar,
            TransportabilityCatalog transportability)
        {
            _reader = reader;
            _aggregator = aggregator;
            _mapper = mapper;
            _reports = reports;
            _fireReports = fireReports;
            _patients = patients;
            _patientErrors = patientErrors;
            _context = context;
            _calendar = calendar;
            _fireCalendar = fireCalendar;
            _transportability = transportability;
        }

        // ------------------------------------------------------------------
        // Разрез 1: сводка отделения
        // ------------------------------------------------------------------

        public async Task<SamsonMartDepartmentImportResult> ImportDepartmentAsync(
            int departmentId,
            string? ourDepartmentName,
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            var name = ourDepartmentName?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return SamsonMartDepartmentImportResult.Failed(
                    "Не передано имя отделения — загрузка из «Самсона» невозможна.");
            }

            if (!SamsonDepartmentMap.TryGetSamsonId(departmentId, out var samsonId))
            {
                return SamsonMartDepartmentImportResult.Failed(
                    $"Отделение «{name}» не сопоставлено с витриной МИАС: в таблице соответствия его нет.");
            }

            var read = await _reader.ReadAsync(reportDate, cancellationToken);

            if (!read.Success || read.Slice is null)
            {
                return SamsonMartDepartmentImportResult.Failed(
                    read.Error ?? "Витрина «Самсона» недоступна.");
            }

            var slice = read.Slice;
            var sliceError = ValidateSlice(slice);
            if (sliceError is not null)
            {
                return SamsonMartDepartmentImportResult.Failed(sliceError);
            }

            var rows = slice.Rows.Where(r => r.DepartmentId == samsonId).ToList();

            if (rows.Count == 0)
            {
                return SamsonMartDepartmentImportResult.Failed(
                    $"В витрине МИАС нет данных по отделению «{name}». Сводка не изменена.");
            }

            var samsonName = rows[0].DepartmentName?.Trim();
            if (!SamsonDepartmentMap.TryResolve(samsonId, samsonName, out var resolved) || resolved != departmentId)
            {
                return SamsonMartDepartmentImportResult.Failed(
                    $"Витрина вернула отделение «{samsonName}», а в таблице соответствия оно ведёт не к «{name}». Сводка не изменена.");
            }

            var notes = new List<string>();

            // Строка с закрытым движением, но без времени изменения: момент выбытия
            // неизвестен, поэтому в движение суток она не попадёт. Нераспознанные
            // строки здесь не трогаем — о них отдельно сообщает агрегатор.
            foreach (var row in rows)
            {
                if (!row.StatusRecognized)
                {
                    continue;
                }

                if (string.Equals(row.PatientStatus?.Trim(), "in_department", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (row.StatusAt is null)
                {
                    notes.Add(
                        $"У пациента {row.PatientId} статус «{row.PatientStatus}» без времени изменения: движение по нему не учтено.");
                }
            }

            // «Состояло» — ТОЛЬКО из нашей сводки за предыдущие отчётные сутки.
            // Витрина этого значения не отдаёт: если прошлой сводки нет, агрегатор
            // оставляет поле незаполненным и сообщает об этом в предупреждениях.
            var previousDate = reportDate.AddDays(-1);
            var previous = _reports.GetByNumberNoTracking(departmentId, previousDate);

            if (previous is not null)
            {
                notes.Add(
                    $"«Состояло» взято из сводки за {previousDate:dd.MM.yyyy}: " +
                    $"{previous.present} / {previous.presentChildrens} (взрослые / дети).");
            }

            var bundle = _aggregator.BuildDepartmentReport(
                slice,
                rows,
                samsonId,
                name,
                reportDate,
                previous?.present,
                previous?.presentChildrens);

            var existing = _reports.GetByNumber(departmentId, reportDate);
            var target = existing ?? new DepReport
            {
                depNumber = departmentId,
                reportDate = reportDate
            };

            // Часть движения может быть неизвестна (не распознан статус строки,
            // нет прошлой сводки): для неё нестрогий режим, иначе маппер отклонит импорт.
            var mapping = _mapper.Apply(bundle.Report, target, name, reportDate, bundle.MovementIsPartial);

            if (!mapping.Success)
            {
                return SamsonMartDepartmentImportResult.Failed(
                    mapping.Error ?? "Не удалось разобрать данные витрины.",
                    mapping.Warnings);
            }

            // Транспортабельности в контракте МИС нет — переносим отдельно, и только
            // если в срезе по этому разрезу есть данные (иначе ручной ввод не затираем).
            if (bundle.TransportabilityPresent)
            {
                target.ambulatory = bundle.AmbulatoryAdults;
                target.ambulatoryChildrens = bundle.AmbulatoryChildren;
                target.transportable = bundle.TransportableAdults;
                target.transportableChildrens = bundle.TransportableChildren;
                target.nonTransportable = bundle.NonTransportableAdults;
                target.nonTransportableChildrens = bundle.NonTransportableChildren;
            }
            else
            {
                notes.Add("В витрине нет данных о транспортабельности — эти поля оставлены как были.");
            }

            target.depNumber = departmentId;
            target.reportDate = reportDate;
            target.date = _calendar.LocalNow;

            _reports.AddOrUpdate(target);

            var warnings = new List<string>(mapping.Warnings);
            warnings.AddRange(notes);

            return new SamsonMartDepartmentImportResult
            {
                Success = true,
                Created = existing is null,
                DepartmentName = name,
                SamsonDepartmentId = samsonId,
                ReportDate = reportDate,
                SnapshotAt = bundle.Report.AsOf,
                Warnings = warnings
            };
        }

        // ------------------------------------------------------------------
        // Разрез 2: пожарная сводка
        // ------------------------------------------------------------------

        /// <summary>
        /// Записывает численность людей по всем подразделениям, которые есть в срезе.
        /// Подразделения без строк в витрине НЕ обнуляются: их ручной ввод сохраняется
        /// (лаборатория, охрана, общежитие и т. д. в витрину не входят).
        /// «Время сводки» = время фиксации данных из витрины, а не момент нажатия кнопки.
        /// </summary>
        public Task<SamsonFireImportResult> ImportFireAsync(CancellationToken cancellationToken = default)
            => ImportFireCoreAsync(null, null, cancellationToken);

        /// <summary>
        /// То же самое, но только по ОДНОМУ подразделению — для формы
        /// <c>/firereport/{DepartmentId}</c>. Остальные подразделения не трогаются,
        /// даже если в срезе по ним есть строки.
        /// Подразделение, которого нет в таблице соответствия или нет в срезе витрины, —
        /// это отказ с понятным сообщением, а не молчаливое «пропущено».
        /// </summary>
        public Task<SamsonFireImportResult> ImportFireDepartmentAsync(
            int departmentId,
            string? ourDepartmentName,
            CancellationToken cancellationToken = default)
            => ImportFireCoreAsync(departmentId, ourDepartmentName, cancellationToken);

        private async Task<SamsonFireImportResult> ImportFireCoreAsync(
            int? onlyDepartmentId,
            string? ourDepartmentName,
            CancellationToken cancellationToken)
        {
            var day = _fireCalendar.Today;

            IEnumerable<SamsonDepartmentMap.Entry> entries = SamsonDepartmentMap.Entries;

            if (onlyDepartmentId is int departmentId)
            {
                if (!SamsonDepartmentMap.Contains(departmentId))
                {
                    var name = string.IsNullOrWhiteSpace(ourDepartmentName)
                        ? $"#{departmentId}"
                        : $"«{ourDepartmentName!.Trim()}»";

                    return SamsonFireImportResult.Failed(
                        $"Подразделение {name} не сопоставлено с витриной МИАС: " +
                        "в таблице соответствия его нет. Сводка не изменена.");
                }

                entries = entries.Where(e => e.OurDepartmentId == departmentId).ToList();
            }

            var read = await _reader.ReadAsync(day, cancellationToken);

            if (!read.Success || read.Slice is null)
            {
                return SamsonFireImportResult.Failed(read.Error ?? "Витрина «Самсона» недоступна.");
            }

            var slice = read.Slice;
            var sliceError = ValidateSlice(slice);
            if (sliceError is not null)
            {
                return SamsonFireImportResult.Failed(sliceError);
            }

            var created = 0;
            var updated = 0;
            var skipped = 0;
            var notes = new List<string>();

            foreach (var entry in entries)
            {
                var rows = slice.Rows.Where(r => r.DepartmentId == entry.SamsonId).ToList();

                if (rows.Count == 0)
                {
                    if (onlyDepartmentId is not null)
                    {
                        var name = string.IsNullOrWhiteSpace(ourDepartmentName)
                            ? entry.SamsonName
                            : ourDepartmentName!.Trim();

                        return SamsonFireImportResult.Failed(
                            $"В витрине МИАС нет данных по подразделению «{name}». Сводка не изменена.");
                    }

                    skipped++;
                    notes.Add($"«{entry.SamsonName}»: в витрине данных нет, строка не изменена.");
                    continue;
                }

                var bundle = _aggregator.BuildFire(slice, entry.SamsonId, rows, day);

                var fixedAt = TimeZoneInfo.ConvertTime(bundle.AsOf, _calendar.TimeZone).DateTime;

                var existing = _fireReports.GetByNumber(entry.OurDepartmentId, day);
                var target = existing ?? new FireReport
                {
                    DepNumber = entry.OurDepartmentId,
                    ReportDate = day
                };

                target.Adult = bundle.Adults;
                target.Children = bundle.Children;
                target.Care = bundle.Care;

                // В витрине нет транспортабельности: нетранспортабельных
                // не трогаем, иначе затрём ручной ввод нулями.
                if (bundle.NonTransportableKnown)
                {
                    target.NonTransportableAdults = bundle.NonTransportableAdults;
                    target.NonTransportableChildren = bundle.NonTransportableChildren;
                }

                // Врачи/мёдсёстры/санитары/тех.персонал в витрине не запрашиваются —
                // их вводит пользователь, поэтому не трогаем даже у новой строки.
                target.Date = fixedAt;

                _fireReports.AddOrUpdate(target);

                if (existing is null)
                {
                    created++;
                }
                else
                {
                    updated++;
                }
            }

            var departmentName = onlyDepartmentId is int single
                ? string.IsNullOrWhiteSpace(ourDepartmentName)
                    ? SamsonDepartmentMap.Entries.First(e => e.OurDepartmentId == single).SamsonName
                    : ourDepartmentName!.Trim()
                : null;

            return new SamsonFireImportResult
            {
                Success = true,
                ReportDate = day,
                SnapshotAt = slice.SnapshotAt,
                DepartmentName = departmentName,
                Created = created,
                Updated = updated,
                Skipped = skipped,
                Notes = notes
            };
        }

        // ------------------------------------------------------------------
        // Разрез 3: пациенты палат
        // ------------------------------------------------------------------

        /// <summary>
        /// Переносит пациентов отделения из витрины на доску палат.
        /// Пациент сопоставляется ТОЛЬКО по <c>SamsonId</c> (<c>client_id</c> витрины):
        /// ФИО не уникально и идентификатором не является. Витрина — единственный
        /// источник истины по составу пациентов: кого в срезе нет, тот удаляется
        /// (см. <see cref="RemovePatientsMissingFromSlice"/>). Ручные поля (диета,
        /// финансирование, разрешения, флаги) у сопоставленного пациента сохраняются.
        /// </summary>
        public async Task<SamsonWardImportResult> ImportWardPatientsAsync(
            int departmentId,
            string? ourDepartmentName,
            CancellationToken cancellationToken = default)
        {
            var read = await _reader.ReadAsync(_calendar.Today, cancellationToken);

            if (!read.Success || read.Slice is null)
            {
                return SamsonWardImportResult.Failed(read.Error ?? "Витрина «Самсона» недоступна.");
            }

            return ImportWardPatientsFromSlice(read.Slice, departmentId, ourDepartmentName);
        }

        /// <summary>
        /// Импорт пациентов палат из УЖЕ ПРОЧИТАННОГО среза. Нужен глобальному
        /// gate: один цикл обновления читает витрину ОДИН раз, а затем импортирует
        /// одно или несколько отделений из того же среза. Иначе второе чтение
        /// нарушило бы ограничение «не чаще одного обращения к витрине в 30 секунд».
        /// </summary>
        public SamsonWardImportResult ImportWardPatientsFromSlice(
            SamsonMartSlice slice,
            int departmentId,
            string? ourDepartmentName = null,
            bool deleteStale = true)
        {
            var name = ResolveDepartmentName(departmentId, ourDepartmentName);
            if (string.IsNullOrEmpty(name))
            {
                return SamsonWardImportResult.Failed("Не передано имя отделения.");
            }

            if (!SamsonDepartmentMap.TryGetSamsonId(departmentId, out _))
            {
                return SamsonWardImportResult.Failed(
                    $"Отделение «{name}» не сопоставлено с витриной МИАС.");
            }

            var sliceError = ValidateSlice(slice);
            if (sliceError is not null)
            {
                return SamsonWardImportResult.Failed(sliceError);
            }

            var rows = slice.Rows
                .Where(r => SamsonDepartmentMap.ResolveOurDepartment(r.DepartmentId, r.DepartmentName) == departmentId)
                .ToList();

            if (rows.Count == 0)
            {
                return SamsonWardImportResult.Failed(
                    $"В витрине МИАС нет данных по отделению «{name}».");
            }

            var incoming = _aggregator.BuildWardPatients(rows);

            if (incoming.Count == 0)
            {
                return SamsonWardImportResult.Failed(
                    $"В витрине нет пациентов отделения «{name}», которые находятся в отделении.");
            }

            var wardNumbers = _context.Wards
                .AsNoTracking()
                .Where(w => w.Department == departmentId)
                .Select(w => w.Number)
                .ToList();

            var stored = _patients.GetPatientsByDepartment(departmentId);

            var created = 0;
            var updated = 0;
            var skipped = 0;
            var notes = new List<string>();
            var issues = new List<SamsonPatientIssue>();

            foreach (var row in incoming)
            {
                var wardNumber = (row.WardNumber ?? string.Empty).Trim();

                // Пациент без палаты (витрина не отдала место) или с местом, которого
                // нет в нашем справочнике (бокс МИС без такой палаты), не отбрасывается:
                // он попадает на доску в блок «не распределённые» / «не сопоставленные
                // с Самсоном». Место «Бокс N» считается палатой N (решение 06.12.2026).
                if (wardNumber.Length > 0
                    && !wardNumbers.Any(n => string.Equals((n ?? string.Empty).Trim(), wardNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    notes.Add($"Бокс/место «{wardNumber}» не сопоставлено с палатой — «{row.Name}» показан в отдельном блоке.");
                }

                var age = SamsonMartAge.Format(row.BirthDate, _calendar.Today);
                var admission = row.AdmissionDate ?? _calendar.Today;

                // Витрина не отдала идентификатор пациента — сопоставить нечем.
                // По ФИО НЕ ищем: однофамильцы склеились бы, а «правильный» пациент
                // остался бы без обновления. Ошибку показываем на доске.
                if (row.PatientId <= 0)
                {
                    skipped++;
                    issues.Add(new SamsonPatientIssue(
                        row.Name,
                        "В витрине МИАС нет идентификатора пациента — сопоставить нечем, строка пропущена."));
                    continue;
                }

                var current = stored.FirstOrDefault(p => p.SamsonId == row.PatientId)
                    // Пациент мог перейти в другое отделение: ищем его по id витрины
                    // во всей таблице, чтобы перенести запись, а не создать дубль
                    // (иначе пропали бы диета, финансирование и разрешения).
                    ?? _context.Patients
                        .AsNoTracking()
                        .FirstOrDefault(p => p.SamsonId == row.PatientId);

                if (current is null)
                {
                    var patient = new Patient
                    {
                        SamsonId = row.PatientId,
                        Department = departmentId,
                        WardNumber = wardNumber,
                        Name = row.Name,
                        Male = row.Sex ?? string.Empty,
                        sAge = age,
                        Diagnos = row.MkbText ?? string.Empty,
                        MkbCode = row.MkbCode,
                        BedNumber = row.BedNumber,
                        Transportability = NormalizeTransportability(row.Transportability),
                        BirthDate = row.BirthDate,
                        HospitalisationDate = admission.ToDateTime(TimeOnly.MinValue),
                        HasCaregiver = row.HasCaregiver ?? false,
                        HasPatronage = row.HasPatronage ?? false,
                        CaregiverClientId = row.CaregiverClientId,
                        CaregiverName = string.IsNullOrWhiteSpace(row.CaregiverName)
                            ? null
                            : row.CaregiverName.Trim()
                    };

                    if (_patients.Add(patient, allowUnplaced: true, out var addError))
                    {
                        // Витринные статусы (когда появятся): ручных у нового пациента
                        // ещё нет, поэтому набор соберётся только из них.
                        _patients.ImportStatuses(patient.Id, row.VitrinaStatusCodes);
                        created++;
                    }
                    else
                    {
                        skipped++;
                        issues.Add(new SamsonPatientIssue(row.Name, $"не добавлен: {addError}"));
                    }

                    continue;
                }

                var draft = new Patient
                {
                    Id = current.Id,
                    Department = departmentId,
                    // Витрина не отдала место — сохраняем уже выбранную у нас палату:
                    // иначе ручной перенос на доске («не распределён» → палата) стирался
                    // бы при каждом следующем обновлении витрины. При ПЕРЕВОДЕ в другое
                    // отделение старую палату не переносим: номер относится к прежнему
                    // отделению и здесь палатой не является.
                    WardNumber = wardNumber.Length > 0
                        ? wardNumber
                        : current.Department == departmentId
                            ? (current.WardNumber ?? string.Empty)
                            : string.Empty,
                    Name = row.Name,
                    Male = row.Sex ?? current.Male,
                    sAge = age,
                    Diagnos = row.MkbText ?? current.Diagnos,
                    BedNumber = row.BedNumber,
                    Transportability = NormalizeTransportability(row.Transportability),
                    BirthDate = row.BirthDate,
                    // Дата госпитализации фиксируется при оформлении: в витрине её может
                    // не быть, тогда оставляем сохранённую, а не подставляем сегодняшнюю.
                    HospitalisationDate = row.AdmissionDate is DateOnly date
                        ? date.ToDateTime(TimeOnly.MinValue)
                        : current.HospitalisationDate,
                    HasRash = current.HasRash,
                    HasCareRisk = current.HasCareRisk,
                    IsUntochable = current.IsUntochable
                };

                if (!_patients.Update(draft, allowUnplaced: true, out var updateError))
                {
                    skipped++;
                    issues.Add(new SamsonPatientIssue(row.Name, $"не обновлён: {updateError}"));
                    continue;
                }

                // PatientService.Update код МКБ не переносит (его не знает старая форма),
                // поэтому пишем отдельно — как и задумано при появлении MkbCode.
                SetMkbCode(current.Id, row.MkbCode);

                // Ухаживающий (needs_care) — тоже отдельное поле: Update его не переносит,
                // чтобы форма палат не затирала значение из витрины. null — не трогаем.
                if (row.HasCaregiver is bool hasCaregiver)
                {
                    _patients.SetHasCaregiver(current.Id, hasCaregiver);
                }

                // Личность ухаживающего: id и ФИО. Нужна только для проверки
                // «ухаживающий уже учтён по другому ребёнку?». Если витрина
                // не дала ни id, ни имени — сохраняем null.
                if (row.HasCaregiver is not null)
                {
                    _patients.SetCaregiverIdentity(
                        current.Id,
                        row.CaregiverClientId,
                        row.CaregiverName);
                }

                // Патронаж (patronage) — отдельное поле и единственный признак,
                // по которому ухаживающий получает питание. null — не трогаем.
                if (row.HasPatronage is bool hasPatronage)
                {
                    _patients.SetHasPatronage(current.Id, hasPatronage);
                }

                // Статусы пациента: пока витрина их не отдаёт (null), ручной набор
                // сохраняется. Когда источник появится, импорт заменит только
                // витринные коды (Source = Vitrina), ручные пометки останутся.
                _patients.ImportStatuses(current.Id, row.VitrinaStatusCodes);

                updated++;
            }

            // Витрина — единственный источник истины: кого в её срезе нет, того
            // на доске быть не должно. В глобальном цикле удаление делает
            // RemovePatientsMissingFromSlice (после всех отделений), иначе перенос
            // пациента между отделениями удалял бы запись до её переноса.
            var deleted = deleteStale
                ? RemoveStaleInDepartment(departmentId, incoming)
                : 0;

            _patientErrors.Set(departmentId, issues);

            return new SamsonWardImportResult
            {
                Success = true,
                DepartmentId = departmentId,
                DepartmentName = name,
                SnapshotAt = slice.SnapshotAt,
                Created = created,
                Updated = updated,
                Deleted = deleted,
                Skipped = skipped,
                Notes = notes,
                PatientIssues = issues
            };
        }

        /// <summary>
        /// Удаляет пациентов отделения, которых нет в пришедшем наборе витрины.
        /// Пациенты без <c>SamsonId</c> тоже удаляются: сопоставить их с витриной
        /// невозможно, а она — единственный источник истины по составу пациентов.
        /// </summary>
        private int RemoveStaleInDepartment(
            int departmentId,
            IReadOnlyList<SamsonWardPatient> incoming)
        {
            var keep = incoming
                .Where(r => r.PatientId > 0)
                .Select(r => r.PatientId)
                .ToHashSet();

            var stale = _context.Patients
                .Where(p => p.Department == departmentId)
                .ToList()
                .Where(p => p.SamsonId is not int samsonId || !keep.Contains(samsonId))
                .ToList();

            return RemovePatients(stale);
        }

        /// <summary>
        /// Удаляет пациентов, которых нет в срезе витрины. Область — ТОЛЬКО отделения,
        /// представленные в срезе (есть хотя бы одна строка): отделение, которого в
        /// витрине нет вовсе, не трогаем, иначе сбой ETL вычистил бы доску целиком.
        /// Вызывается глобальным обновлением ОДИН раз, после импорта всех отделений.
        /// </summary>
        public int RemovePatientsMissingFromSlice(SamsonMartSlice slice)
        {
            var covered = slice.Rows
                .Select(r => SamsonDepartmentMap.ResolveOurDepartment(r.DepartmentId, r.DepartmentName))
                .Where(id => id > 0)
                .Distinct()
                .ToArray();

            if (covered.Length == 0)
            {
                return 0;
            }

            var keep = slice.Rows
                .Where(r => r.PatientId > 0)
                .Select(r => r.PatientId)
                .ToHashSet();

            var stale = _context.Patients
                .Where(p => covered.Contains(p.Department))
                .ToList()
                .Where(p => p.SamsonId is not int samsonId || !keep.Contains(samsonId))
                .ToList();

            return RemovePatients(stale);
        }

        private int RemovePatients(IReadOnlyList<Patient> stale)
        {
            if (stale.Count == 0)
            {
                return 0;
            }

            _context.Patients.RemoveRange(stale);
            _context.SaveChanges();
            return stale.Count;
        }

        // ------------------------------------------------------------------
        // Проверки и помощники
        // ------------------------------------------------------------------

        /// <summary>
        /// Имя отделения: переданное снаружи либо взятое из нашей БД. Глобальному
        /// gate имя заранее неизвестно — он импортирует по идентификатору, поэтому
        /// подстановка нужна здесь, а не в вызывающем коде.
        /// </summary>
        private string? ResolveDepartmentName(int departmentId, string? ourDepartmentName)
        {
            var name = ourDepartmentName?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            return _context.Departments
                .AsNoTracking()
                .Where(d => d.Id == departmentId)
                .Select(d => d.Name)
                .FirstOrDefault();
        }

        /// <summary>
        /// Проверки среза из § 8 согласованной схемы витрины. Возвращает текст отказа
        /// либо <c>null</c>. Предупреждения (нет <c>status_at</c> у выбывшего) сюда
        /// не входят: они не блокируют импорт.
        /// </summary>
        private string? ValidateSlice(SamsonMartSlice slice)
        {
            if (slice.Rows.Count == 0)
            {
                return "Витрина «Самсона» вернула пустой срез: ни одной строки нет. Импорт не выполнен.";
            }

            if (slice.SnapshotAt == default)
            {
                return "В витрине не указано время фиксации данных (snapshot_at). Импорт не выполнен.";
            }

            if (slice.SchemaVersion > 1)
            {
                return $"Витрина вернула версию схемы {slice.SchemaVersion}, а поддерживается 1. Импорт не выполнен.";
            }

            var snapshots = slice.Rows.Select(r => r.SnapshotAt).Distinct().Count();
            if (snapshots > 1)
            {
                return "В витрине смешаны два среза: у строк разное snapshot_at. Импорт не выполнен.";
            }

            var duplicate = slice.Rows
                .GroupBy(r => (r.DepartmentId, r.PatientId))
                .FirstOrDefault(g => g.Count() > 1);

            if (duplicate is not null)
            {
                return $"В витрине повторяется пациент {duplicate.Key.PatientId} " +
                       $"в отделении {duplicate.Key.DepartmentId}. Импорт не выполнен.";
            }

            foreach (var row in slice.Rows)
            {
                var status = Normalize(row.PatientStatus);
                if (status is null || !Statuses.Contains(status))
                {
                    return $"Витрина: неизвестный patient_status «{row.PatientStatus}» у пациента {row.PatientId}.";
                }

                var arrival = Normalize(row.ArrivalType);
                if (arrival is not null && !Arrivals.Contains(arrival))
                {
                    return $"Витрина: неизвестный arrival_type «{row.ArrivalType}» у пациента {row.PatientId}.";
                }

                var departure = Normalize(row.DepartureType);
                if (departure is not null && !Departures.Contains(departure))
                {
                    return $"Витрина: неизвестный departure_type «{row.DepartureType}» у пациента {row.PatientId}.";
                }

                var oxygen = Normalize(row.OxygenType);
                if (oxygen is not null && !OxygenTypes.Contains(oxygen))
                {
                    return $"Витрина: неизвестный oxygen_type «{row.OxygenType}» у пациента {row.PatientId}.";
                }

                var transport = Normalize(row.Transportability);
                if (transport is not null && !_transportability.TryNormalize(transport, out _))
                {
                    return $"Витрина: неизвестная transportability «{row.Transportability}» у пациента {row.PatientId}.";
                }
            }

            return null;
        }

        private static string? Normalize(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

        /// <summary>Код транспортабельности по справочнику; неизвестное значение — <c>null</c>.</summary>
        private string? NormalizeTransportability(string? value)
            => _transportability.TryNormalize(value, out var code) ? code : null;

        /// <summary>Код МКБ: единственное поле, которое обновление пациента не переносит.</summary>
        private void SetMkbCode(int patientId, string? mkbCode)
        {
            var stored = _context.Patients.FirstOrDefault(p => p.Id == patientId);
            if (stored is null)
            {
                return;
            }

            stored.MkbCode = mkbCode;
            _context.SaveChanges();
        }
    }
}
