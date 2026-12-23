using System.Globalization;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Places;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using DailyReport.Services.Samson.Mart;
using DailyReport.Services.Security;
using DailyReport.Services.Transportability;
using DailyReport.Services.Wards;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace DailyReport.Components.Pages.Places;

public enum SamsonPlaceStatus
{
    /// <summary>0 пациентов, палата открыта.</summary>
    Free,

    /// <summary>0 &lt; пациентов &lt; мест, палата открыта.</summary>
    Partial,

    /// <summary>пациентов = мест, палата открыта — это норма, не ошибка.</summary>
    Full,

    /// <summary>пациентов &gt; мест — единственное «красное» состояние.</summary>
    Overflow,

    /// <summary><c>CanPut=false</c> — независимо от числа пациентов.</summary>
    Closed
}

/// <summary>Бокс страницы «Пациенты (Самсон)»: пациенты и вычисляемые состояние/заполненность.</summary>
public class SamsonWardCard
{
    public SamsonWardCard(Ward ward, List<Patient> patients, bool isVirtual = false, string? title = null)
    {
        Ward = ward;
        Patients = patients;
        IsVirtual = isVirtual;
        Title = title ?? $"Бокс {ward.Number}";
    }

    public Ward Ward { get; }

    public List<Patient> Patients { get; }

    /// <summary>
    /// Карточка создана на лету: «не распределено» либо место витрины, которого нет
    /// в справочнике палат. У такой карточки нет записи в <c>Wards</c>: её нельзя
    /// закрыть, и перетаскивать в неё пациентов нельзя.
    /// </summary>
    public bool IsVirtual { get; }

    /// <summary>Заголовок карточки: «Бокс N», «не распределено» либо имя места витрины.</summary>
    public string Title { get; }

    /// <summary>Пояснение к виртуальной карточке: почему пациенты попали не в бокс.</summary>
    public string VirtualNote => string.IsNullOrWhiteSpace(Ward.Number)
        ? "место не указано в витрине"
        : "места нет в справочнике боксов";

    /// <summary>Строк в таблице: max(мест, пациентов).</summary>
    public int RowCount => Math.Max(Ward.Capacity, Patients.Count);

    /// <summary>Свободно мест: max(0, мест − пациентов).</summary>
    public int FreeSlots => Math.Max(0, Ward.Capacity - Patients.Count);

    public Patient? PatientAt(int index) =>
        index >= 0 && index < Patients.Count ? Patients[index] : null;

    public int Percent
    {
        get
        {
            if (Ward.Capacity <= 0)
            {
                return Patients.Count > 0 ? 100 : 0;
            }

            return Math.Min(100, (int)Math.Round(Patients.Count * 100.0 / Ward.Capacity));
        }
    }

    public SamsonPlaceStatus Status =>
        !Ward.CanPut ? SamsonPlaceStatus.Closed
        : Patients.Count > Ward.Capacity ? SamsonPlaceStatus.Overflow
        : Patients.Count == 0 ? SamsonPlaceStatus.Free
        : Patients.Count >= Ward.Capacity ? SamsonPlaceStatus.Full
        : SamsonPlaceStatus.Partial;

    public string StatusText => Status switch
    {
        SamsonPlaceStatus.Closed => "закрыт",
        SamsonPlaceStatus.Overflow => "переполнен",
        SamsonPlaceStatus.Full => "заполнен",
        SamsonPlaceStatus.Partial => "частично занят",
        _ => "свободен"
    };

    public string StatusClass => Status switch
    {
        SamsonPlaceStatus.Closed => "samson-card--closed",
        SamsonPlaceStatus.Overflow => "samson-card--overflow",
        SamsonPlaceStatus.Full => "samson-card--full",
        SamsonPlaceStatus.Partial => "samson-card--partial",
        _ => "samson-card--free"
    };
}

/// <summary>
/// Витрина пациентов «Пациенты (Самсон)» (формализовано и реализовано 20.10.2026,
/// переименована из «Места(Самсон)» 06.12.2026).
/// Паспортные данные пациента — только чтение; флаги, статус палаты и перетаскивание
/// доступны. Добавление/удаление пациентов не используется — методы сервисов остаются
/// нетронутыми (см. AGENTS.md).
/// </summary>
public partial class SamsonPlacesBoard : IAsyncDisposable
{
    [Inject] private WardService WardService { get; set; } = default!;

    [Inject] private PatientService PatientService { get; set; } = default!;

    [Inject] private PatientStatusCatalog PatientStatuses { get; set; } = default!;

    [Inject] private TransportabilityCatalog Transportabilities { get; set; } = default!;

    [Inject] private ApplicationContext Context { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;

    [Inject] private ReportingCalendar Calendar { get; set; } = default!;

    [Inject] private DepReportService DepReports { get; set; } = default!;

    [Inject] private DutyNurseService DutyNurses { get; set; } = default!;

    [Inject] private PortionDocumentService PortionDocuments { get; set; } = default!;

    [Inject] private ILogger<SamsonPlacesBoard> Logger { get; set; } = default!;

    [Inject] private IConfiguration Configuration { get; set; } = default!;

    [Inject] private IAccessControl AccessControl { get; set; } = default!;

    [Inject] private PortionEditSession EditSession { get; set; } = default!;

    [Inject] private CurrentUserService CurrentUser { get; set; } = default!;

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    /// <summary>
    /// Ошибки сопоставления пациентов последнего импорта из витрины. Хранятся
    /// в памяти (как время обновления), поэтому доска видит их и после перехода
    /// по страницам — до следующего импорта отделения.
    /// </summary>
    [Inject] private SamsonPatientErrorStore PatientErrors { get; set; } = default!;

    [Parameter] public int DepartmentId { get; set; }

    public bool AccessDenied { get; private set; }

    public bool LoginRequired { get; private set; }

    public string AccessDeniedMessage { get; private set; } = "У вас нет доступа к этой странице.";

    public bool CanDeletePatients { get; private set; }

    public Department? Department { get; set; }

    public List<SamsonWardCard> Cards { get; set; } = new();

    /// <summary>
    /// Карточки, созданные на лету из пациентов вне известных палат:
    /// «не распределено» и по одной на каждое незнакомое место витрины.
    /// Показываются только когда в них есть пациенты — в отличие от обычных палат.
    /// </summary>
    public List<SamsonWardCard> VirtualCards { get; private set; } = new();

    /// <summary>Все пациенты отделения, включая тех, кто не попал ни в одну палату.</summary>
    public List<Patient> DepartmentPatients { get; private set; } = new();

    /// <summary>
    /// Строки печатного «Листа посещения»: все пациенты отделения (кроме особого
    /// бокса 777), по боксам, с пустыми строками на свободные места. Строятся там
    /// же, где перечитываются пациенты, поэтому всегда совпадают с доской.
    /// </summary>
    public IReadOnlyList<VisitSheetRow> VisitRows { get; private set; } = Array.Empty<VisitSheetRow>();

    /// <summary>Дата печати в шапке «Листа посещения»; обновляется перед печатью.</summary>
    public string VisitPrintDateText { get; private set; } = string.Empty;

    /// <summary>Название отделения в печатном порционнике: 1–8 → «N ИО», ОРИТ — «ОРИТ».</summary>
    public string PortionDepartmentName => Department?.ToPortionName() ?? string.Empty;

    /// <summary>
    /// Палаты печатного «Списка пациентов»: палата, ФИО, возраст, статусы, код МКБ
    /// и стол. Строк на палату — по числу мест плюс строки ухаживающих; строятся
    /// там же, где перечитываются пациенты, поэтому совпадают с доской.
    /// </summary>
    public IReadOnlyList<PatientListWard> PatientListRows { get; private set; } = Array.Empty<PatientListWard>();

    /// <summary>Дата в шапке списка пациентов.</summary>
    public string PatientListDateText => Calendar.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Строки печатной формы «Сведения о пациентах». Строятся там же, где
    /// перечитываются пациенты, и не влияют на существующие документы.
    /// </summary>
    public IReadOnlyList<PatientInfoWard> PatientInfoRows { get; private set; } = Array.Empty<PatientInfoWard>();

    /// <summary>Отчётная дата в шапке «Сведений о пациентах».</summary>
    public string PatientInfoReportDateText =>
        Calendar.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Момент формирования документа; обновляется при нажатии печати.</summary>
    public DateTimeOffset PatientInfoFormedAt { get; private set; }

    /// <summary>Дата и время формирования документа для шапки.</summary>
    public string PatientInfoFormedAtText =>
        PatientInfoFormedAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Палаты печатного «Листа состояния»: палата, ФИО, возраст, код МКБ, койко-день
    /// и пустые ячейки измерений (утро/вечер: SpO₂, Т, А/Д, глюкоза, выпил, выделил)
    /// с примечанием. Строится там же, где перечитываются пациенты, поэтому
    /// совпадает с доской.
    /// </summary>
    public IReadOnlyList<StateSheetWard> StateSheetRows { get; private set; } = Array.Empty<StateSheetWard>();

    /// <summary>
    /// Диапазон дат в шапке листа состояния: отчётные сутки и следующий день
    /// («11–12 декабря 2026 г.»), как на бумажном бланке.
    /// </summary>
    public string StateSheetDateText
    {
        get
        {
            var from = Calendar.Today;
            var to = from.AddDays(1);

            if (from.Year == to.Year && from.Month == to.Month)
            {
                return $"{from.Day}–{to.Day} {MonthGenitive(to.Month)} {to.Year} г.";
            }

            if (from.Year == to.Year)
            {
                return $"{from.Day} {MonthGenitive(from.Month)} – {to.Day} {MonthGenitive(to.Month)} {to.Year} г.";
            }

            return $"{from.Day} {MonthGenitive(from.Month)} {from.Year} г. – {to.Day} {MonthGenitive(to.Month)} {to.Year} г.";
        }
    }

    /// <summary>«Отделение № 1 — Первое отделение»: номер отчётного отделения и название.</summary>
    public string StateSheetDepartmentText =>
        string.IsNullOrWhiteSpace(Department?.Name)
            ? $"Отделение № {DepartmentId}"
            : $"Отделение № {DepartmentId} — {Department.Name}";

    private static readonly string[] MonthsGenitive =
    {
        string.Empty,
        "января", "февраля", "марта", "апреля", "мая", "июня",
        "июля", "августа", "сентября", "октября", "ноября", "декабря"
    };

    private static string MonthGenitive(int month) =>
        month is >= 1 and <= 12 ? MonthsGenitive[month] : string.Empty;

    /// <summary>
    /// Организация в шапке печатных документов (секция <c>Printing</c> в
    /// appsettings.json). Пусто — шапка печатается без этой строки.
    /// </summary>
    public string PrintOrganization => Configuration["Printing:Organization"] ?? string.Empty;

    /// <summary>Разложенные по строкам и колонкам значения печатного порционника (текущие данные).</summary>
    public PortionSheetData PortionData { get; private set; } = new();

    /// <summary>
    /// Данные, которые сейчас выведены в скрытом бланке порционника. Для печати
    /// по текущим данным — <see cref="PortionData"/>, для печати снимка — данные
    /// из сохранённого JSON. Обновляются до вызова печати.
    /// </summary>
    public PortionSheetData PortionPrintData { get; set; } = new();

    /// <summary>
    /// Строка расшифровки зондового питания под таблицей порционника:
    /// «Зондовое питание: ОВД - 2, ВБД 9 б/м - 1». Пусто — строки нет.
    /// </summary>
    public string PortionProbeText
    {
        get
        {
            if (PortionPrintData.ProbeDiets.Count == 0)
            {
                return string.Empty;
            }

            var parts = PortionPrintData.ProbeDiets
                .Select(item => $"{item.Label} - {item.Count}");
            return "Зондовое питание: " + string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Подпись кнопки снимка: «Порционник на 13.12.2026». Дата — текущее число;
    /// данные берутся за предыдущие учётные сутки.
    /// </summary>
    public string PortionDocumentDateText =>
        DateOnly.FromDateTime(Calendar.LocalNow).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Подпись кнопки живого порционника: «Порционник на 14.12.2026». Дата —
    /// следующее число от текущих учётных суток порционника (граница 06:00);
    /// та же дата печатается в шапке бланка.
    /// </summary>
    public string PortionNextDateText =>
        NextPortionDocumentDay().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Признак «после рендера нужно вызвать печать порционника».</summary>
    private bool _printRequested;

    /// <summary>
    /// Дата в шапке порционника (живая печать): следующее число от текущих УЧЁТНЫХ
    /// СУТОК порционника (граница 06:00, <see cref="PortionSheetBuilder.DayCutoff"/>).
    /// Для печати снимка дата берётся из сохранённого документа.
    /// </summary>
    public string PortionDateText { get; private set; } = string.Empty;

    /// <summary>
    /// ФИО дежурной медсестры для нижней подписи порционника. Сначала берётся
    /// из обычной сводки отделения за текущие отчётные сутки; если там пусто —
    /// из пожарной сводки (дежурные сёстры на текущие сутки пожарной сводки).
    /// Пустое значение допустимо: печать не блокируется.
    /// </summary>
    public string PortionDutyNurse { get; private set; } = string.Empty;

    public string? Error { get; set; }

    /// <summary>
    /// Сообщение по кнопке «Порционник на …»: снимка нет, снимок повреждён или
    /// не создана таблица. Показывается рядом с кнопками.
    /// </summary>
    public string? PortionSnapshotMessage { get; private set; }

    /// <summary>
    /// Снимок порционника за предыдущие учётные сутки: зафиксированные замечания
    /// и отметка ручной правки. Загружается при открытии доски, чтобы ошибка
    /// витрины была видна до нажатия кнопки печати.
    /// </summary>
    public PortionSnapshotStatus? YesterdayPortionSnapshot { get; private set; }

    /// <summary>Отчётные сутки снимка — вчерашняя дата (данные на текущее число).</summary>
    public string PortionSnapshotReportDateText =>
        DateOnly.FromDateTime(Calendar.LocalNow)
            .AddDays(-1)
            .ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Время ручной правки снимка для плашки; <c>null</c> — снимок не правился.</summary>
    public string? PortionSnapshotEditedAtText =>
        YesterdayPortionSnapshot?.EditedAt?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Показывать ли запрос пароля для перехода к редактированию порционника.</summary>
    public bool ShowPortionEditPrompt { get; private set; }

    /// <summary>Введённый пароль редактирования (в разметку не выводится).</summary>
    public string PortionEditPassword { get; set; } = string.Empty;

    /// <summary>Ошибка ввода пароля; <c>null</c> — ошибки нет.</summary>
    public string? PortionEditError { get; private set; }

    /// <summary>Причина, по которой редактирование недоступно, или <c>null</c>.</summary>
    public string? PortionEditUnavailableReason =>
        AccessControl.GetUnavailableReason(AccessRights.PortionEdit);

    /// <summary>
    /// Пациенты витрины, которых не удалось сопоставить с нашими записями.
    /// Показываются красным под списком пациентов: по ФИО импорт не подставляет,
    /// поэтому такие строки остаются неразобранными до решения с администратором МИС.
    /// </summary>
    public IReadOnlyList<SamsonPatientIssue> PatientIssues =>
        Department is null ? Array.Empty<SamsonPatientIssue>() : PatientErrors.Get(DepartmentId);

    public bool IsWardDepartment => Department?.Settings?.ShowOnWards == true;

    public int BedsTotal => Cards.Sum(card => card.Ward.Capacity);

    public int OccupiedTotal => Cards.Sum(card => card.Patients.Count);

    public int FreeTotal => Cards.Sum(card => card.FreeSlots);

    public int ClosedWards => Cards.Count(card => !card.Ward.CanPut);

    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();

        var access = await CurrentUser.CheckDepartmentPageAsync(DepartmentId, requiresAuthWhenFlagOn: true);
        if (access != PageAccessResult.Allowed)
        {
            AccessDenied = true;
            LoginRequired = access == PageAccessResult.LoginRequired;
            AccessDeniedMessage = LoginRequired
                ? "Для доступа к разделу «Пациенты» войдите в систему."
                : "Нет доступа к пациентам этого отделения.";
            CanDeletePatients = false;
            Department = null;
            Cards = new();
            VirtualCards = new();
            DepartmentPatients = new();
            VisitRows = Array.Empty<VisitSheetRow>();
            PatientListRows = Array.Empty<PatientListWard>();
            PatientInfoRows = Array.Empty<PatientInfoWard>();
            StateSheetRows = Array.Empty<StateSheetWard>();
            PortionData = new PortionSheetData();
            PortionCaregiverIssues = Array.Empty<PortionIssueCaregiver>();
            YesterdayPortionSnapshot = null;
            return;
        }

        AccessDenied = false;
        LoginRequired = false;
        CanDeletePatients = await CurrentUser.CanDeletePatientAsync(DepartmentId);
        Department = DepartmentServices.GetById(DepartmentId, Context);
        Error = null;
        PatientInfoFormedAt = Calendar.LocalNow;
        VisitPrintDateText = Calendar.LocalNow.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        LoadCards();
        RefreshPortionDutyNurse();
        RefreshPortionStamp();
        await LoadYesterdayPortionSnapshotAsync();
    }

    /// <summary>
    /// Читает замечания вчерашнего снимка и отметку его ручной правки. Ошибка
    /// чтения не ломает доску: предупреждение просто не показывается.
    /// </summary>
    private async Task LoadYesterdayPortionSnapshotAsync()
    {
        if (Department is null)
        {
            YesterdayPortionSnapshot = null;
            return;
        }

        try
        {
            var reportDate = DateOnly.FromDateTime(Calendar.LocalNow).AddDays(-1);
            YesterdayPortionSnapshot = await PortionDocuments.GetStatusAsync(DepartmentId, reportDate);
        }
        catch (Exception exception)
        {
            YesterdayPortionSnapshot = null;
            Logger.LogWarning(
                exception,
                "Не удалось прочитать замечания снимка порционника (отделение {Department}).",
                DepartmentId);
        }
    }

    private void LoadCards()
    {
        if (Department is null)
        {
            Cards = new();
            VirtualCards = new();
            DepartmentPatients = new();
            VisitRows = Array.Empty<VisitSheetRow>();
            PatientListRows = Array.Empty<PatientListWard>();
            PatientInfoRows = Array.Empty<PatientInfoWard>();
            StateSheetRows = Array.Empty<StateSheetWard>();
            PortionData = new PortionSheetData();
            PortionCaregiverIssues = Array.Empty<PortionIssueCaregiver>();
            return;
        }

        var patients = PatientService.GetPatientsByDepartment(DepartmentId);
        DepartmentPatients = patients;

        // Неблокирующая диагностика текущего среза: кого из ухаживающих
        // не учли из-за отсутствия патронажа.
        PortionCaregiverIssues = CaregiverIssueCollector.Collect(patients, PatientStatuses);

        var wards = WardService.GetWardsByDepartment(DepartmentId);

        VisitRows = VisitSheetBuilder.Build(wards, patients);

        PatientListRows = PatientListSheetBuilder.Build(wards, patients, PatientStatuses);

        PatientInfoRows = PatientInfoSheetBuilder.Build(
            wards,
            patients,
            PatientStatuses,
            Transportabilities,
            Calendar.Today);

        StateSheetRows = StateSheetBuilder.Build(wards, patients, Calendar.Today);

        PortionData = PortionSheetBuilder.Build(patients, PatientStatuses);
        PortionPrintData = PortionData;

        Cards = wards
            .Select(ward => new SamsonWardCard(ward, PatientsInWard(patients, ward.Number)))
            .ToList();

        var wardNumbers = new HashSet<string>(
            wards.Select(w => (w.Number ?? string.Empty).Trim()),
            StringComparer.OrdinalIgnoreCase);

        // Виртуальные карточки: пациенты без места — одна общая «не распределено»;
        // незнакомые места витрины («сестринская», «Бокс 777») — по карточке на место.
        // Пустых карточек не бывает: они строятся только из пациентов.
        var virtualCards = new List<SamsonWardCard>();

        var unplaced = patients
            .Where(p => string.IsNullOrWhiteSpace(p.WardNumber))
            .ToList();

        if (unplaced.Count > 0)
        {
            virtualCards.Add(CreateVirtualCard("не распределено", string.Empty, unplaced));
        }

        var unmappedGroups = patients
            .Where(p => !string.IsNullOrWhiteSpace(p.WardNumber))
            .Where(p => !wardNumbers.Contains(p.WardNumber.Trim()))
            .GroupBy(p => p.WardNumber.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in unmappedGroups)
        {
            virtualCards.Add(CreateVirtualCard(
                $"Бокс «{group.Key}»",
                group.Key,
                group.ToList()));
        }

        VirtualCards = virtualCards;
    }

    /// <summary>
    /// Карточка места, которого нет в справочнике палат. Вместимость равна числу
    /// пациентов (свободных мест неизвестно), поэтому состояние считается по обычным
    /// правилам — «заполнена», а не «переполнена».
    /// </summary>
    private SamsonWardCard CreateVirtualCard(string title, string number, List<Patient> patients)
        => new(
            new Ward
            {
                Id = 0,
                Department = DepartmentId,
                Number = number,
                Capacity = patients.Count,
                CanPut = true
            },
            patients,
            isVirtual: true,
            title: title);

    private static List<Patient> PatientsInWard(List<Patient> patients, string wardNumber)
    {
        var number = (wardNumber ?? string.Empty).Trim();

        return patients
            .Where(p => string.Equals((p.WardNumber ?? string.Empty).Trim(), number, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public void ToggleClosed(SamsonWardCard card)
    {
        Error = WardService.SetCanPut(card.Ward.Id, !card.Ward.CanPut, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Назначение диеты прямо из строки доски. Пустой вариант списка —
    /// «диета не назначена» (<c>null</c>). Паспортные данные не меняются: пишется
    /// только поле <c>Diet</c> отдельным методом сервиса.
    /// </summary>
    public void SetDiet((int PatientId, PatientDiet? Diet) change)
    {
        Error = PatientService.SetDiet(change.PatientId, change.Diet, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Тип финансирования пациента (ОМС / бюджет / платно) прямо из строки доски.
    /// Пустой вариант — «не задано» (<c>null</c>). Пишется отдельным методом сервиса:
    /// форма палат об этом поле не знает.
    /// </summary>
    public void SetFundingType((int PatientId, FundingType? Funding) change)
    {
        Error = PatientService.SetFundingType(change.PatientId, change.Funding, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Статусы пациента прямо из строки доски. Ручные статусы выбираются чекбоксами;
    /// витринные тоже можно поставить вручную, пока витрина их не отдаёт — тогда
    /// импорт будет считать их витринными и обновлять. Пустой набор — статусов нет.
    /// Пишется отдельным методом сервиса, чтобы форма палат его не затирала.
    /// </summary>
    public void SetStatuses((int PatientId, IReadOnlyList<string> Codes) change)
    {
        Error = PatientService.SetStatuses(change.PatientId, change.Codes, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Разрешён ли выход из отделения. Пишется отдельным методом сервиса:
    /// форма палат об этом поле не знает.
    /// </summary>
    public void SetLeave((int PatientId, bool Value) change)
    {
        Error = PatientService.SetAccess(change.PatientId, change.Value, null, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Посещения пациента: запрещены / разрешены / смена ухаживающего. Пишется
    /// отдельным методом сервиса; в «Листе посещения» печатаются только два
    /// последних варианта.
    /// </summary>
    public void SetVisit((int PatientId, PatientVisit Visit) change)
    {
        Error = PatientService.SetAccess(change.PatientId, null, change.Visit, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Удаление локальной записи пациента из нашей БД. Доступно администратору,
    /// сотруднику и оператору в пределах доступного отделения. Перед удалением —
    /// явное подтверждение через alert/confirm; журнал действий будет отдельным этапом.
    /// </summary>
    public async Task DeletePatientAsync(int patientId)
    {
        Error = null;

        if (!await CurrentUser.CanDeletePatientAsync(DepartmentId))
        {
            Error = "Недостаточно прав для удаления пациента.";
            return;
        }

        var patient = DepartmentPatients.FirstOrDefault(p => p.Id == patientId);
        if (patient is null)
        {
            Error = "Пациент не найден.";
            return;
        }

        var name = string.IsNullOrWhiteSpace(patient.Name) ? $"#{patient.Id}" : patient.Name.Trim();
        var samsonId = patient.SamsonId?.ToString() ?? "не указан";
        var message =
            $"Удалить локальную запись пациента «{name}»?\n" +
            $"SamsonId: {samsonId}\n\n" +
            "Будут удалены локальные данные пациента: диета, финансирование, разрешения, " +
            "статусы и отметки. Если пациент ещё есть в витрине МИАС, при следующем " +
            "обновлении он появится снова уже новой записью.";

        bool confirmed;
        try
        {
            confirmed = await Js.InvokeAsync<bool>("confirm", message);
        }
        catch (JSDisconnectedException)
        {
            return;
        }

        if (!confirmed)
        {
            return;
        }

        // Повторная проверка после подтверждения: роль/доступ могли измениться.
        if (!await CurrentUser.CanDeletePatientAsync(DepartmentId))
        {
            Error = "Недостаточно прав для удаления пациента.";
            return;
        }

        if (!PatientService.Delete(patientId, out var error))
        {
            Error = string.IsNullOrWhiteSpace(error) ? "Не удалось удалить пациента." : error;
            return;
        }

        LoadCards();
    }

    /// <summary>
    /// Печать «Листа посещения»: <c>wwwroot/js/visitprint.js</c> показывает скрытый
    /// документ, убирает доску и шапку, вызывает печать и после <c>afterprint</c>
    /// возвращает страницу как было.
    /// </summary>
    public async Task PrintVisitSheet()
    {
        VisitPrintDateText = Calendar.LocalNow.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        await InvokeAsync(StateHasChanged);

        try
        {
            await Js.InvokeVoidAsync("visitPrint", VisitPrintDateText);
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — печатать уже нечего
        }
        catch (JSException)
        {
            // скрипт не загрузился (нет соединения со статикой) — молча выходим
        }
    }

    /// <summary>
    /// Печать «Списка пациентов»: <c>wwwroot/js/patientlistprint.js</c> показывает
    /// скрытый документ, убирает доску и шапку, вызывает печать и после
    /// <c>afterprint</c> возвращает страницу как было. Без диеты и финансирования
    /// список не печатается: предупреждение над кнопками подсвечивается.
    /// </summary>
    public async Task PrintPatientList()
    {
        if (HasDocumentIssues)
        {
            await FocusPrintWarningAsync("document-warning");
            return;
        }

        try
        {
            await Js.InvokeVoidAsync("patientListPrint");
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — печатать уже нечего
        }
        catch (JSException)
        {
            // скрипт не загрузился (нет соединения со статикой) — молча выходим
        }
    }

    /// <summary>
    /// Печать «Сведений о пациентах»: отдельный документ, старые формы не трогаются.
    /// Перед печатью фиксируется момент формирования (дата и время), чтобы в шапке
    /// были актуальные часы и минуты.
    /// </summary>
    public async Task PrintPatientInfo()
    {
        PatientInfoFormedAt = Calendar.LocalNow;
        await InvokeAsync(StateHasChanged);

        try
        {
            await Js.InvokeVoidAsync("patientInfoPrint", PatientInfoFormedAtText);
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — печатать уже нечего
        }
        catch (JSException)
        {
            // скрипт не загрузился (нет соединения со статикой) — молча выходим
        }
    }

    /// <summary>
    /// Печать «Листа состояния»: <c>wwwroot/js/stateprint.js</c> показывает
    /// скрытый документ, убирает доску и шапку, вызывает печать и после
    /// <c>afterprint</c> возвращает страницу как было. Бланк заполняют от руки,
    /// поэтому проверки диеты/финансирования здесь нет — печать не блокируется.
    /// </summary>
    public async Task PrintStateSheet()
    {
        try
        {
            await Js.InvokeVoidAsync("statePrint");
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — печатать уже нечего
        }
        catch (JSException)
        {
            // скрипт не загрузился (нет соединения со статикой) — молча выходим
        }
    }

    /// <summary>
    /// Печать бланка «Порционник» (форма № 1-84): <c>wwwroot/js/portionprint.js</c>
    /// показывает скрытый бланк, подставляет дату следующего дня (порционник
    /// печатается на завтра) и вызывает печать. Значения считаются
    /// <see cref="PortionSheetBuilder"/>. Если у части пациентов не заполнены
    /// диета/финансирование или не разбирается возраст, печать не открывается:
    /// предупреждение над кнопкой подсвечивается.
    /// </summary>
    public async Task PrintPortionSheet()
    {
        if (HasDocumentIssues)
        {
            await FocusPrintWarningAsync("document-warning");
            return;
        }

        if (HasPortionAgeIssues)
        {
            await FocusPrintWarningAsync("portion-age-warning");
            return;
        }

        Error = null;
        PortionSnapshotMessage = null;
        PortionPrintData = PortionData;
        RefreshPortionDutyNurse();
        RefreshPortionStamp();
        _printRequested = true;
        StateHasChanged();
    }

    /// <summary>
    /// Печать снимка порционника за предыдущие учётные сутки. Документ берётся
    /// из таблицы <c>Documents</c>; в шапке — текущее число, данные — на 06:00
    /// прошедших суток. Если снимка нет, показываем сообщение и ничего не печатаем.
    /// </summary>
    public async Task PrintPortionSnapshot()
    {
        var documentDate = DateOnly.FromDateTime(Calendar.LocalNow);
        var reportDate = documentDate.AddDays(-1);

        PortionSnapshotMessage = null;
        Error = null;

        PortionSnapshotPayload? payload;

        try
        {
            payload = await PortionDocuments.GetAsync(DepartmentId, reportDate);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            PortionSnapshotMessage =
                "Таблица снимков документов не создана. Примените миграцию AddDocumentSnapshots " +
                "(страница «Миграции») и повторите попытку.";
            return;
        }
        catch (Exception exception)
        {
            PortionSnapshotMessage = $"Не удалось прочитать снимок порционника: {exception.Message}";
            return;
        }

        var data = payload?.ToData();
        if (payload is null || data is null)
        {
            PortionSnapshotMessage =
                $"Снимок порционника за {reportDate:dd.MM.yyyy} не сформирован. " +
                "Напечатайте текущие данные или обратитесь к администратору.";
            return;
        }

        PortionPrintData = data;
        PortionDateText = (payload.DocumentDate != default ? payload.DocumentDate : documentDate)
            .ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + "г.";
        PortionDutyNurse = payload.DutyNurse;
        await LoadYesterdayPortionSnapshotAsync();
        _printRequested = true;
        StateHasChanged();
    }

    /// <summary>
    /// Причины, по которым нельзя напечатать ни порционник, ни список пациентов:
    /// не заполнены диета и/или финансирование. Показываются над кнопками;
    /// незаполненные поля на доске при этом обведены красной рамкой.
    /// </summary>
    public IReadOnlyList<string> DocumentIssues
    {
        get
        {
            if (DepartmentPatients.Count == 0)
            {
                return Array.Empty<string>();
            }

            var issues = new List<string>();
            AddDocumentIssue(issues, p => p.Diet is null, "Не назначена диета");
            AddDocumentIssue(issues, p => p.FundingType is null, "Не указано финансирование");
            return issues;
        }
    }

    public bool HasDocumentIssues => DocumentIssues.Count > 0;

    /// <summary>
    /// Дополнительная причина для порционника: возраст не разбирается, поэтому
    /// пациент не раскладывается по возрастным строкам. Список пациентов печатает
    /// возраст как есть и этой причиной не блокируется.
    /// </summary>
    public IReadOnlyList<string> PortionAgeIssues
    {
        get
        {
            if (DepartmentPatients.Count == 0)
            {
                return Array.Empty<string>();
            }

            var issues = new List<string>();
            AddDocumentIssue(issues, p => !PatientAge.TryGetTotalMonths(p, out _), "Не удалось определить возраст");
            return issues;
        }
    }

    public bool HasPortionAgeIssues => PortionAgeIssues.Count > 0;

    /// <summary>
    /// Ухаживающие, для которых в текущем срезе порционника не отмечен патронаж.
    /// Это неблокирующее предупреждение: печать текущего порционника разрешена.
    /// </summary>
    public IReadOnlyList<PortionIssueCaregiver> PortionCaregiverIssues { get; private set; } =
        Array.Empty<PortionIssueCaregiver>();

    public bool HasPortionCaregiverIssues => PortionCaregiverIssues.Count > 0;

    private void AddDocumentIssue(List<string> issues, Func<Patient, bool> isMissing, string label)
    {
        var missing = DepartmentPatients.Count(isMissing);
        if (missing == 0)
        {
            return;
        }

        issues.Add($"{label} у {missing} {PatientWord(missing)} из {DepartmentPatients.Count}.");
    }

    /// <summary>Склонение для «у 1 пациента», «у 2 пациентов».</summary>
    public static string PatientWord(int count) =>
        (count % 100 is >= 11 and <= 14) || count % 10 != 1
            ? "пациентов"
            : "пациента";

    /// <summary>Название отсутствующих данных для списка замечаний снимка.</summary>
    public static string IssueLabel(string code) => code switch
    {
        PortionIssueCodes.Diet => "не назначена диета",
        PortionIssueCodes.Funding => "не указано финансирование",
        PortionIssueCodes.Age => "не удалось определить возраст",
        PortionIssueCodes.DietUnknown => "диета вне справочника",
        PortionIssueCodes.Patronage => "не отмечен патронаж",
        PortionIssueCodes.MartStale => "данные витрины устарели",
        PortionIssueCodes.Manual => "документ создан вручную",
        _ => "неполные данные"
    };

    /// <summary>Строка списка замечаний: ФИО, палата и чего не хватало в снимке.</summary>
    public static string IssueText(PortionIssuePatient problem)
    {
        var ward = string.IsNullOrWhiteSpace(problem.Ward)
            ? "палата не указана"
            : $"пал. {problem.Ward}";

        var missing = problem.Missing.Count == 0
            ? "неполные данные"
            : string.Join(", ", problem.Missing.Select(IssueLabel));

        return $"{problem.Name} ({ward}) — {missing}";
    }

    /// <summary>
    /// Строка замечания по ухаживающему: ФИО и дети, по которым не отмечен
    /// патронаж. Одна строка — один ухаживающий.
    /// </summary>
    public static string CaregiverIssueText(PortionIssueCaregiver problem)
    {
        var caregiver = string.IsNullOrWhiteSpace(problem.CaregiverName)
            ? "Ухаживающий (имя не указано)"
            : $"Ухаживающий {problem.CaregiverName}";

        var children = problem.Children.Count == 0
            ? "дети не указаны"
            : string.Join("; ", problem.Children.Select(child =>
            {
                var ward = string.IsNullOrWhiteSpace(child.Ward)
                    ? "палата не указана"
                    : $"пал. {child.Ward}";
                return $"{child.Name} ({ward})";
            }));

        return $"{caregiver} — дети: {children} — не отмечен патронаж";
    }

    /// <summary>Строка замечания к документу; если текст не сохранён — код.</summary>
    public static string WarningText(PortionIssueWarning warning) =>
        string.IsNullOrWhiteSpace(warning.Message) ? warning.Code : warning.Message;

    /// <summary>Прокручивает страницу на один экран вверх.</summary>
    public Task ScrollUpAsync() => ScrollPageAsync("up");

    /// <summary>Прокручивает страницу на один экран вниз.</summary>
    public Task ScrollDownAsync() => ScrollPageAsync("down");

    private async Task ScrollPageAsync(string direction)
    {
        try
        {
            await Js.InvokeVoidAsync("pageScroll", direction);
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — прокручивать нечего
        }
        catch (JSException)
        {
            // скрипт недоступен: страница остаётся рабочей
        }
    }

    /// <summary>Открывает запрос пароля рядом с кнопками печати.</summary>
    public void OpenPortionEditPrompt()
    {
        PortionEditError = null;
        PortionEditPassword = string.Empty;
        ShowPortionEditPrompt = true;
        _focusPortionEditPassword = true;
    }

    public void CancelPortionEditPrompt()
    {
        PortionEditError = null;
        PortionEditPassword = string.Empty;
        ShowPortionEditPrompt = false;
    }

    /// <summary>
    /// Проверяет пароль и переходит к форме редактирования снимка за те же
    /// отчётные сутки, что печатает кнопка «Порционник на …» (вчерашние).
    /// </summary>
    public void ConfirmPortionEditPrompt()
    {
        PortionEditError = null;

        if (!AccessControl.IsGranted(AccessRights.PortionEdit, PortionEditPassword))
        {
            PortionEditError = "Неверный пароль.";
            PortionEditPassword = string.Empty;
            // после ошибки возвращаем фокус в поле, чтобы не искать его курсором
            _focusPortionEditPassword = true;
            return;
        }

        PortionEditPassword = string.Empty;
        ShowPortionEditPrompt = false;
        EditSession.Unlock();

        var reportDate = DateOnly.FromDateTime(Calendar.LocalNow).AddDays(-1);
        var date = reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        Navigation.NavigateTo($"/samson/places/{DepartmentId}/portion/edit?date={date}");
    }

    public async Task OnPortionEditPasswordKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            ConfirmPortionEditPrompt();
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>Подсветить предупреждение у кнопки, когда печать не открылась.</summary>
    private async Task FocusPrintWarningAsync(string elementId)
    {
        try
        {
            await Js.InvokeVoidAsync("printWarningFocus", elementId);
        }
        catch (JSDisconnectedException)
        {
            // контур закрыт — подсвечивать уже нечего
        }
        catch (JSException)
        {
            // скрипт не загрузился (нет соединения со статикой) — молча выходим
        }
    }

    /// <summary>Значение ячейки бланка: ноль печатается пустым, как на бумажной форме.</summary>
    public static string PortionValue(int value) =>
        value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Дата в шапке порционника — следующее число от ТЕКУЩИХ УЧЁТНЫХ СУТОК
    /// порционника (граница 06:00, <see cref="PortionSheetBuilder.DayCutoff"/>),
    /// а не от календарной даты и не от отсечки сводки 07:00.
    /// Пример: в 03:00 13.12 учётные сутки ещё 12.12, поэтому печатается 13.12;
    /// с 06:00 13.12 учётные сутки сменятся на 13.12 и будет печататься 14.12.
    /// Техническое время создания в бланк не выводится.
    /// </summary>
    private void RefreshPortionStamp()
    {
        PortionDateText = NextPortionDocumentDay()
            .ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + "г.";
    }

    private DateOnly NextPortionDocumentDay() =>
        Calendar
            .GetReportDay(DateTimeOffset.Now, PortionSheetBuilder.DayCutoff)
            .AddDays(1);

    /// <summary>
    /// Подставляет дежурную медсестру в нижнюю подпись порционника. Обычная
    /// сводка важнее пожарной: в ней дежурную м/с выбирают вручную. Если строки
    /// сводки нет или поле пустое — берём только первую дежурную сестру
    /// пожарной сводки за текущие сутки, остальных игнорируем.
    /// </summary>
    private void RefreshPortionDutyNurse()
    {
        var fromReport = DepReports
            .GetByNumberNoTracking(DepartmentId, Calendar.Today)?
            .dutyNurse;

        if (!string.IsNullOrWhiteSpace(fromReport))
        {
            PortionDutyNurse = fromReport.Trim();
            return;
        }

        PortionDutyNurse = DutyNurses.GetFirstForDepartment(DepartmentId);
    }

    /// <summary>
    /// Код МКБ для колонки «Диагноз»: только код, без названия. У исторических
    /// записей код выводится из текста; если это невозможно — «—».
    /// </summary>
    public static string DiagnosisOf(Patient patient) =>
        PatientDiagnosis.CodeFor(patient.MkbCode, patient.Diagnos) ?? "—";

    /// <summary>
    /// У кого-то в отделении не назначена диета — при уходе со страницы показываем
    /// НЕ блокирующее предупреждение: уйти без заполнения или остаться и назначить.
    /// Учитываются и пациенты вне палат: они тоже на этой странице.
    /// </summary>
    public bool HasUnsetDiets => DepartmentPatients.Any(p => p.Diet is null);

    /// <summary>Переход внутри приложения при незаполненных диетах — через подтверждение.</summary>
    private async Task OnInternalNavigation(LocationChangingContext context)
    {
        if (!HasUnsetDiets)
        {
            return;
        }

        var confirmed = await Js.InvokeAsync<bool>(
            "confirm",
            "У некоторых пациентов не назначена диета. Покинуть страницу без заполнения?");

        if (!confirmed)
        {
            context.PreventNavigation();
        }
    }

    private IJSObjectReference? dragger;
    private DotNetObjectReference<SamsonPlacesBoard>? selfRef;
    private bool _focusPortionEditPassword;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            selfRef = DotNetObjectReference.Create(this);
            dragger = await Js.InvokeAsync<IJSObjectReference>("import", "./js/placeDrag.js");
            await dragger.InvokeVoidAsync("init", selfRef);
        }

        // Печать запускаем после рендера, когда бланк уже содержит нужные данные
        // (текущие или из снимка) и дату в шапке.
        if (_printRequested)
        {
            _printRequested = false;

            try
            {
                await Js.InvokeVoidAsync("portionPrint", PortionDateText, PortionDutyNurse);
            }
            catch (JSDisconnectedException)
            {
                // контур закрыт — печатать уже нечего
            }
            catch (JSException)
            {
                // скрипт не загрузился (нет соединения со статикой) — молча выходим
            }
        }

        // Запрос пароля открывается под кнопками печати внизу длинной доски:
        // прокручиваем его в видимую область и ставим фокус в поле пароля.
        if (_focusPortionEditPassword && ShowPortionEditPrompt)
        {
            _focusPortionEditPassword = false;

            try
            {
                await Js.InvokeVoidAsync("focusAndScroll", "boardPortionEditPassword");
            }
            catch (JSDisconnectedException)
            {
                // контур закрыт — фокусировать нечего
            }
            catch (JSException)
            {
                // скрипт недоступен — поле всё равно отрисовано
            }
        }
    }

    /// <summary>
    /// Дроп из <c>wwwroot/js/placeDrag.js</c>: перенос только внутри отделения
    /// (меняется <c>WardNumber</c>). В закрытую или переполненную палату — с подтверждением.
    /// </summary>
    [JSInvokable]
    public async Task DropPatient(int patientId, string wardNumber)
    {
        if (Department is null)
        {
            return;
        }

        wardNumber = (wardNumber ?? string.Empty).Trim();

        var patient = DepartmentPatients.FirstOrDefault(p => p.Id == patientId);

        if (patient is null)
        {
            return;
        }

        var sourceNumber = (patient.WardNumber ?? string.Empty).Trim();
        if (string.Equals(sourceNumber, wardNumber, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var target = Cards.FirstOrDefault(card =>
            string.Equals((card.Ward.Number ?? string.Empty).Trim(), wardNumber, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            Error = $"Бокс «{wardNumber}» в этом отделении не найден.";
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (!target.Ward.CanPut || target.Patients.Count >= target.Ward.Capacity)
        {
            var reason = !target.Ward.CanPut ? "закрыта" : "переполнена";
            var confirmed = await Js.InvokeAsync<bool>(
                "confirm", $"Бокс {target.Ward.Number} {reason} — перенести пациента «{patient.Name}»?");

            if (!confirmed)
            {
                return;
            }
        }

        Error = PatientService.MoveToWard(patientId, wardNumber, out var error) ? null : error;
        LoadCards();
        await InvokeAsync(StateHasChanged);
    }

    // --- обновление пациентов из витрины МИАС (разрез 3) ---

    /// <summary>
    /// Вызывается полосой <see cref="DailyReport.Components.Shared.MartRefreshBar"/> после УСПЕШНОГО обновления
    /// витрины: доска перечитывает пациентов из нашей SQLite. В саму витрину страница
    /// не ходит — чтение и импорт делает <c>IMartRefreshService</c> под общим gate.
    /// </summary>
    public Task ReloadBoard()
    {
        LoadCards();
        return InvokeAsync(StateHasChanged);
    }

    public async ValueTask DisposeAsync()
    {
        if (dragger is not null)
        {
            try
            {
                await dragger.InvokeVoidAsync("release");
                await dragger.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // контур уже закрыт (перезагрузка/уход со страницы) — чистить нечего
            }
        }

        selfRef?.Dispose();
    }
}
