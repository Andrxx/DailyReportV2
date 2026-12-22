using System.Globalization;
using DailyReport.Models;
using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using DailyReport.Services.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace DailyReport.Components.Pages.Places;

/// <summary>Строка формы редактирования порционника: подпись и редактируемые ячейки.</summary>
public sealed class PortionEditRow
{
    public string Label { get; init; } = string.Empty;

    public PortionRowKind Kind { get; init; }

    public string Count { get; set; } = string.Empty;

    public List<PortionEditCell> Diets { get; init; } = new();
}

/// <summary>Редактируемая ячейка бланка (строка, чтобы пустое значение печаталось пустым).</summary>
public sealed class PortionEditCell
{
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// Ручное редактирование снимка порционника за отчётные сутки. Бланк повторяет
/// печатную форму (32 строки × 8 диет + «Кол-во больных»). Меняются только
/// значения бланка (JSON снимка) и отметка <c>EditedAt</c>; замечания снимка
/// не пересчитываются и не изменяются. Если снимка за сутки нет — форма пустая,
/// а сохранение создаёт документ вручную с замечанием <c>manual</c>.
/// </summary>
public partial class PortionEdit : ComponentBase
{
    [Inject] private ApplicationContext Context { get; set; } = default!;

    [Inject] private PortionDocumentService PortionDocuments { get; set; } = default!;

    [Inject] private ReportingCalendar Calendar { get; set; } = default!;

    [Inject] private IAccessControl AccessControl { get; set; } = default!;

    [Inject] private PortionEditSession Session { get; set; } = default!;

    [Inject] private CurrentUserService CurrentUser { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    [Inject] private ILogger<PortionEdit> Logger { get; set; } = default!;

    [Parameter] public int DepartmentId { get; set; }

    public bool AccessDenied { get; private set; }
    public bool LoginRequired { get; private set; }
    public string AccessDeniedMessage { get; private set; } = "У вас нет доступа к этой странице.";

    /// <summary>Отчётные сутки в ссылке (?date=yyyy-MM-dd); по умолчанию вчерашние.</summary>
    [SupplyParameterFromQuery(Name = "date")]
    public string? DateQuery { get; set; }

    public Department? Department { get; private set; }

    /// <summary>Отчётные сутки редактируемого снимка.</summary>
    public DateOnly ReportDate { get; set; }

    public List<PortionEditRow> Rows { get; private set; } = new();

    public string DutyNurse { get; set; } = string.Empty;

    public bool Exists { get; private set; }

    public bool PayloadBroken { get; private set; }

    public DateTime? EditedAt { get; private set; }

    /// <summary>Замечания снимка за выбранные сутки: аудит исходных данных.</summary>
    public PortionSnapshotStatus? SnapshotStatus { get; private set; }

    public bool Saving { get; private set; }

    public string? Error { get; private set; }

    public string? Message { get; private set; }

    public string? UnlockError { get; private set; }

    private string _password = string.Empty;
    private bool _dateInitialized;
    private bool _loaded;

    public string ReportDateText =>
        ReportDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public string DocumentDateText =>
        ReportDate.AddDays(1).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + "г.";

    public string? EditedAtText =>
        EditedAt?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public string? AccessUnavailableReason =>
        AccessControl.GetUnavailableReason(AccessRights.PortionEdit);

    /// <summary>
    /// Максимальные отчётные сутки для правки — вчерашний день: за текущие и
    /// будущие сутки снимок ещё не сформирован автоматически (он создаётся
    /// в 05:58 за прошедшие сутки), поэтому сохранение за них запрещено.
    /// </summary>
    public DateOnly MaxReportDate =>
        DateOnly.FromDateTime(Calendar.LocalNow).AddDays(-1);

    public string MaxReportDateIso =>
        MaxReportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public string MaxReportDateText =>
        MaxReportDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary><c>true</c> — выбраны текущие или будущие отчётные сутки.</summary>
    public bool IsReportDateBlocked => ReportDate > MaxReportDate;

    public string DateBlockedMessage =>
        $"Порционник можно редактировать только за прошедшие отчётные сутки (по {MaxReportDateText} включительно). "
        + "За текущие и будущие сутки автоматический снимок ещё не сформирован — сохранение недоступно.";

    protected override async Task OnParametersSetAsync()
    {
        var access = await CurrentUser.CheckDepartmentPageAsync(DepartmentId, requiresAuthWhenFlagOn: true);
        if (access != PageAccessResult.Allowed)
        {
            AccessDenied = true;
            LoginRequired = access == PageAccessResult.LoginRequired;
            AccessDeniedMessage = LoginRequired
                ? "Для доступа к редактированию порционника войдите в систему."
                : "Нет доступа к редактированию порционника этого отделения.";
            Department = null;
            Rows = new();
            return;
        }

        AccessDenied = false;
        LoginRequired = false;
        Department = DepartmentServices.GetById(DepartmentId, Context);

        if (!_dateInitialized)
        {
            _dateInitialized = true;
            if (!DateOnly.TryParseExact(
                    DateQuery,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsed))
            {
                parsed = DateOnly.FromDateTime(Calendar.LocalNow).AddDays(-1);
            }

            ReportDate = parsed;
        }

        if (Department is null)
        {
            return;
        }

        if (Session.IsUnlocked)
        {
            await LoadAsync();
        }
    }

    private async Task UnlockAsync()
    {
        UnlockError = null;

        if (!AccessControl.IsGranted(AccessRights.PortionEdit, _password))
        {
            UnlockError = "Неверный пароль.";
            _password = string.Empty;
            return;
        }

        _password = string.Empty;
        Session.Unlock();
        await LoadAsync();
        StateHasChanged();
    }

    private async Task OnUnlockKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await UnlockAsync();
        }
    }

    private async Task OnReportDateChangedAsync()
    {
        if (Session.IsUnlocked && Department is not null)
        {
            await LoadAsync();
        }
    }

    /// <summary>Читает снимок за выбранные сутки и заполняет форму.</summary>
    private async Task LoadAsync()
    {
        Error = null;
        Message = null;
        Exists = false;
        PayloadBroken = false;
        EditedAt = null;
        SnapshotStatus = null;
        DutyNurse = string.Empty;
        Rows = BuildEmptyRows();
        _loaded = false;

        try
        {
            var status = await PortionDocuments.GetStatusAsync(DepartmentId, ReportDate);
            Exists = status.Exists;
            EditedAt = status.EditedAt;
            SnapshotStatus = status;

            var payload = await PortionDocuments.GetAsync(DepartmentId, ReportDate);
            if (payload is not null)
            {
                var data = payload.ToData();
                if (data is not null)
                {
                    FillRows(data);
                    DutyNurse = payload.DutyNurse ?? string.Empty;
                }
            }
            else if (Exists)
            {
                // Документ есть, но JSON не читается/не совпадает с раскладкой.
                PayloadBroken = true;
            }
        }
        catch (Exception exception)
        {
            Logger.LogWarning(
                exception,
                "Не удалось прочитать снимок порционника для редактирования (отделение {Department}, {ReportDate}).",
                DepartmentId,
                ReportDate);
            Error = $"Не удалось прочитать снимок порционника: {exception.Message}";
        }

        _loaded = true;
    }

    private static List<PortionEditRow> BuildEmptyRows()
    {
        var rows = new List<PortionEditRow>(PortionSheetLayout.Rows.Count);

        foreach (var layout in PortionSheetLayout.Rows)
        {
            var diets = new List<PortionEditCell>(PortionSheetLayout.DietColumnCount);
            for (var c = 0; c < PortionSheetLayout.DietColumnCount; c++)
            {
                diets.Add(new PortionEditCell());
            }

            rows.Add(new PortionEditRow
            {
                Label = layout.Label,
                Kind = layout.Kind,
                Diets = diets
            });
        }

        return rows;
    }

    private void FillRows(PortionSheetData data)
    {
        Rows = BuildEmptyRows();

        for (var r = 0; r < Rows.Count; r++)
        {
            Rows[r].Count = FormatValue(data.Count(r));

            for (var c = 0; c < Rows[r].Diets.Count; c++)
            {
                Rows[r].Diets[c].Value = FormatValue(data.Diet(r, c));
            }
        }
    }

    private static string FormatValue(int value) =>
        value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Сохраняет введённые значения в JSON снимка и ставит отметку ручной правки.</summary>
    private async Task SaveAsync()
    {
        if (Saving)
        {
            return;
        }

        Error = null;
        Message = null;

        if (IsReportDateBlocked)
        {
            Error = DateBlockedMessage;
            return;
        }

        if (!TryBuildData(out var data, out var parseError))
        {
            Error = parseError;
            return;
        }

        Saving = true;

        try
        {
            var result = await PortionDocuments.SaveEditedAsync(
                DepartmentId,
                ReportDate,
                data,
                DutyNurse);

            if (!result.Success)
            {
                Error = result.Error ?? "Не удалось сохранить снимок.";
                return;
            }

            await LoadAsync();

            var stamp = result.EditedAt?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            Message = result.Created
                ? $"Документ создан вручную ({stamp})."
                : $"Изменения сохранены ({stamp}).";
        }
        catch (Exception exception)
        {
            Logger.LogError(
                exception,
                "Ошибка ручного сохранения снимка порционника (отделение {Department}, {ReportDate}).",
                DepartmentId,
                ReportDate);
            Error = $"Не удалось сохранить снимок: {exception.Message}";
        }
        finally
        {
            Saving = false;
        }
    }

    private bool TryBuildData(out PortionSheetData data, out string? error)
    {
        data = new PortionSheetData();

        for (var r = 0; r < Rows.Count && r < PortionSheetLayout.Rows.Count; r++)
        {
            var row = Rows[r];

            if (!TryParseCell(row.Count, out var count))
            {
                error = $"Строка «{row.Label}», колонка «Кол-во больных»: значение «{row.Count}» не является целым неотрицательным числом.";
                return false;
            }

            data.PatientCounts[r] = count;

            for (var c = 0; c < PortionSheetLayout.DietColumnCount; c++)
            {
                var text = c < row.Diets.Count ? row.Diets[c].Value : string.Empty;

                if (!TryParseCell(text, out var diet))
                {
                    error = $"Строка «{row.Label}», колонка «{PatientDietCatalog.PortionSheetDietColumns[c]}»: значение «{text}» не является целым неотрицательным числом.";
                    return false;
                }

                data.DietCounts[r, c] = diet;
            }
        }

        error = null;
        return true;
    }

    private static bool TryParseCell(string? text, out int value)
    {
        var raw = (text ?? string.Empty).Trim();

        if (raw.Length == 0)
        {
            value = 0;
            return true;
        }

        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            || value < 0
            || value > 99999)
        {
            value = 0;
            return false;
        }

        return true;
    }

    private void GoBack()
    {
        Nav.NavigateTo($"/samson/places/{DepartmentId}");
    }
}
