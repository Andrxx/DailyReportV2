using DailyReport.Models.PersonelFolder;
using DailyReport.Services.Documents;
using DailyReport.Services.Personnel;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace DailyReport.Components.Pages.Documents
{
    /// <summary>
    /// Порционник: палаты отделения с пациентами, столы по Певзнеру и дежурная м/с.
    ///
    /// Правила документа:
    /// - стол — поле пациента в БД (<c>Patients.Diet</c>), в форме палат не редактируется;
    /// - сохранение и печать выполняются только когда стол назначен всем пациентам и
    ///   выбрана дежурная медсестра; иначе показывается предупреждение, ничего не пишется;
    /// - «Печать» сначала сохраняет столы и только потом открывает печать браузера;
    /// - медсестра подставляется из сводки отделения за те же отчётные сутки, её выбор
    ///   в документе сводку НЕ меняет (хранится в состоянии документа).
    /// </summary>
    public partial class MenuDocument
    {
        [Inject] private MenuDocumentService MenuService { get; set; } = null!;
        [Inject] private PersonelService PersonelService { get; set; } = null!;
        [Inject] private DepReportService DepReportService { get; set; } = null!;
        [Inject] private IJSRuntime JsRuntime { get; set; } = null!;

        [Parameter] public int DepartmentId { get; set; }

        [Parameter] public string Key { get; set; } = string.Empty;

        /// <summary>Ключ документа неизвестен каталогу.</summary>
        public bool UnknownDocument { get; private set; }

        /// <summary>Данные порционника; <c>null</c> — отделения нет.</summary>
        public MenuDocumentData? Document { get; private set; }

        /// <summary>Медсёстры справочника: сначала своего отделения, затем остальные.</summary>
        public List<Personel> Nurses { get; private set; } = new();

        /// <summary>Выбранная дежурная медицинская сестра.</summary>
        public string DutyNurse { get; private set; } = string.Empty;

        public string? ErrorMessage { get; private set; }

        public string? SuccessMessage { get; private set; }

        /// <summary>Идёт сохранение — кнопки блокируются.</summary>
        public bool Saving { get; private set; }

        /// <summary>Полоса отклика на кнопке «Сохранить» (как на странице сводки).</summary>
        private bool SaveSweep { get; set; }

        protected override async Task OnParametersSetAsync()
        {
            UnknownDocument = DocumentCatalog.Find(Key) is null;
            if (UnknownDocument)
            {
                return;
            }

            Document = await Task.Run(() => MenuService.Get(DepartmentId));
            if (Document is null)
            {
                return;
            }

            Nurses = await Task.Run(LoadNurses);

            var report = await Task.Run(() =>
                DepReportService.GetByNumberNoTracking(DepartmentId, Document.ReportDate));

            DutyNurse = report?.dutyNurse ?? string.Empty;
        }

        /// <summary>Выбор стола: пустое значение — стол не назначен.</summary>
        private void SetDiet(MenuPatient patient, string? value)
        {
            patient.Diet = int.TryParse(value, out var diet)
                && diet >= MenuDocumentService.MinDiet
                && diet <= MenuDocumentService.MaxDiet
                    ? diet
                    : null;

            ErrorMessage = null;
            SuccessMessage = null;
        }

        private void SetNurse(string? value)
        {
            DutyNurse = (value ?? string.Empty).Trim();
            ErrorMessage = null;
            SuccessMessage = null;
        }

        private async Task Save()
        {
            if (!await SaveInternalAsync(showSuccess: true))
            {
                return;
            }

            // Отклик только после успешной записи; StateHasChanged обязателен:
            // Blazor не перерисовывает компонент между await внутри обработчика.
            SaveSweep = true;
            await InvokeAsync(StateHasChanged);
            await Task.Delay(1000);
            SaveSweep = false;
        }

        /// <summary>Печать: сначала автосохранение, затем печать браузера.</summary>
        private async Task Print()
        {
            if (!await SaveInternalAsync(showSuccess: false))
            {
                return;
            }

            await JsRuntime.InvokeVoidAsync("window.print");
        }

        /// <summary>
        /// Проверка блокирующих условий. Сообщение показывается пользователю,
        /// сохранение и печать при отказе НЕ выполняются.
        /// </summary>
        private bool Validate(out string message)
        {
            message = string.Empty;

            if (Document is null)
            {
                message = "Документ не загружен.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(DutyNurse))
            {
                message = "Выберите дежурную медицинскую сестру: без неё сохранение и печать не выполняются.";
                return false;
            }

            var missing = Document.MissingDietCount;
            if (missing > 0)
            {
                message = $"Стол не указан у {missing} пациент(ов). Заполните столы у всех пациентов — иначе сохранение и печать не выполняются.";
                return false;
            }

            return true;
        }

        private async Task<bool> SaveInternalAsync(bool showSuccess)
        {
            ErrorMessage = null;
            SuccessMessage = null;

            if (!Validate(out var validation))
            {
                ErrorMessage = validation;
                return false;
            }

            var diets = Document!.Wards
                .SelectMany(w => w.Patients)
                .ToDictionary(p => p.Id, p => p.Diet);

            Saving = true;
            try
            {
                var result = await Task.Run(() =>
                {
                    var error = string.Empty;
                    var saved = MenuService.SaveDiets(DepartmentId, diets, out error);
                    return (saved, error);
                });

                if (!result.saved)
                {
                    ErrorMessage = result.error;
                    return false;
                }

                if (showSuccess)
                {
                    SuccessMessage = "Столы сохранены.";
                }

                return true;
            }
            finally
            {
                Saving = false;
            }
        }

        /// <summary>
        /// Медсёстры справочника, отсортированные для селектора: сначала своего отделения,
        /// затем чужие; внутри обеих групп — по алфавиту (как на странице сводки).
        /// </summary>
        private List<Personel> LoadNurses()
        {
            return PersonelService.GetByPersType("Медсестра")
                .OrderByDescending(BelongsToDepartment)
                .ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Принадлежит ли сотрудник справочника текущему отделению. В справочнике отделение —
        /// произвольный текст: сравниваем по названию или по числу в начале строки
        /// («7 отделение» → 7), как в старых записях.
        /// </summary>
        private bool BelongsToDepartment(Personel person)
        {
            if (Document is null)
            {
                return false;
            }

            var departmentText = (person.Department ?? string.Empty).Trim();
            if (departmentText.Length == 0)
            {
                return false;
            }

            if (string.Equals(departmentText, Document.DepartmentName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var digits = new string(departmentText.TakeWhile(char.IsDigit).ToArray());
            return digits.Length > 0
                && int.TryParse(digits, out var number)
                && number == DepartmentId;
        }
    }
}
