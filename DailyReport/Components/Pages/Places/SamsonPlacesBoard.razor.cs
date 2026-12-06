using System.Globalization;
using DailyReport.Models;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Places;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using DailyReport.Services.Samson.Mart;
using DailyReport.Services.Wards;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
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

public enum PatientAccess
{
    Leave,
    Visit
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

    [Inject] private ApplicationContext Context { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;

    [Inject] private ReportingCalendar Calendar { get; set; } = default!;

    /// <summary>
    /// Ошибки сопоставления пациентов последнего импорта из витрины. Хранятся
    /// в памяти (как время обновления), поэтому доска видит их и после перехода
    /// по страницам — до следующего импорта отделения.
    /// </summary>
    [Inject] private SamsonPatientErrorStore PatientErrors { get; set; } = default!;

    [Parameter] public int DepartmentId { get; set; }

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

    /// <summary>Дата в заголовке листа — текущие отчётные сутки.</summary>
    public string VisitDateText => Calendar.Today.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Документы отделения, которые ещё не реализованы. Показываются неактивными
    /// кнопками рядом с «Листом посещения», чтобы ряд был виден целиком.
    /// </summary>
    public static readonly IReadOnlyList<string> PendingDocuments = new[]
    {
        "Порционник",
        "Сводка по пациентам",
        "Отчёт по боксам",
        "Температурный лист",
        "Лист назначений"
    };

    public string? Error { get; set; }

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

    protected override void OnParametersSet()
    {
        Department = DepartmentServices.GetById(DepartmentId, Context);
        Error = null;
        LoadCards();
    }

    private void LoadCards()
    {
        if (Department is null)
        {
            Cards = new();
            VirtualCards = new();
            DepartmentPatients = new();
            VisitRows = Array.Empty<VisitSheetRow>();
            return;
        }

        var patients = PatientService.GetPatientsByDepartment(DepartmentId);
        DepartmentPatients = patients;

        var wards = WardService.GetWardsByDepartment(DepartmentId);

        VisitRows = VisitSheetBuilder.Build(wards, patients);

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
    /// Назначение стола (диеты) прямо из строки доски. Пустой вариант списка —
    /// «стол не назначен» (<c>null</c>). Паспортные данные не меняются: пишется
    /// только поле <c>Diet</c> отдельным методом сервиса.
    /// </summary>
    public void SetDiet((int PatientId, int? Diet) change)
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
    /// Разрешения пациента («разрешён выход», «разрешено посещение»). Пишутся
    /// отдельным методом сервиса: форма палат об этих полях не знает.
    /// </summary>
    public void SetAccess((int PatientId, PatientAccess Access, bool Value) change)
    {
        var canLeave = change.Access == PatientAccess.Leave ? (bool?)change.Value : null;
        var canVisit = change.Access == PatientAccess.Visit ? (bool?)change.Value : null;

        Error = PatientService.SetAccess(change.PatientId, canLeave, canVisit, out var error) ? null : error;
        LoadCards();
    }

    /// <summary>
    /// Печать «Листа посещения»: <c>wwwroot/js/visitprint.js</c> показывает скрытый
    /// документ, убирает доску и шапку, вызывает печать и после <c>afterprint</c>
    /// возвращает страницу как было.
    /// </summary>
    public async Task PrintVisitSheet()
    {
        try
        {
            await Js.InvokeVoidAsync("visitPrint");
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
    /// Код МКБ для колонки «Диагноз»: только код, без названия. У исторических
    /// записей код выводится из текста; если это невозможно — «—».
    /// </summary>
    public static string DiagnosisOf(Patient patient) =>
        PatientDiagnosis.CodeFor(patient.MkbCode, patient.Diagnos) ?? "—";

    /// <summary>
    /// У кого-то в отделении не назначен стол — при уходе со страницы показываем
    /// НЕ блокирующее предупреждение: уйти без заполнения или остаться и назначить.
    /// Учитываются и пациенты вне палат: они тоже на этой странице.
    /// </summary>
    public bool HasUnsetDiets => DepartmentPatients.Any(p => p.Diet is null);

    /// <summary>Переход внутри приложения при незаполненных столах — через подтверждение.</summary>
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

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        selfRef = DotNetObjectReference.Create(this);
        dragger = await Js.InvokeAsync<IJSObjectReference>("import", "./js/placeDrag.js");
        await dragger.InvokeVoidAsync("init", selfRef);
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

    // --- обновление пациентов из витрины «Самсона» (разрез 3) ---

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
