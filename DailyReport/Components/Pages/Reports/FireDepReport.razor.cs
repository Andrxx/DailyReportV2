using DailyReport.Models;
using DailyReport.Models.PersonelFolder;
using DailyReport.Models.Reports;
using DailyReport.Services.Personnel;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using DailyReport.Services.Samson.Mart;
using DailyReport.Services.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using FireReportEntity = DailyReport.Models.Reports.FireReport;

namespace DailyReport.Components.Pages.Reports
{
    /// <summary>
    /// Форма пожарной сводки подразделения (разрез 2). Сутки у пожарной сводки свои
    /// (граница 06:00), прошлые даты не открываются — форма показывает только
    /// текущие отчётные сутки.
    /// Долгохранимым подразделениям (охрана, общежитие) в форме показывается последняя
    /// сохранённая строка: значение задаётся один раз и берётся в сводке до его изменения.
    /// </summary>
    public partial class FireDepReport
    {
        [Inject] private FireReportService FireReportService { get; set; } = null!;
        [Inject] private DutyNurseService DutyNurseService { get; set; } = null!;
        [Inject] private PersonelService PersonelService { get; set; } = null!;
        [Inject] private FireReportingCalendar FireCalendar { get; set; } = null!;
        [Inject] private ApplicationContext Context { get; set; } = null!;
        [Inject] private IJSRuntime JsRuntime { get; set; } = null!;
        [Inject] private SamsonMartImportService SamsonImporter { get; set; } = null!;
        [Inject] private CurrentUserService CurrentUser { get; set; } = null!;

        [Parameter] public int DepartmentId { get; set; }

        public bool AccessDenied { get; private set; }
        public bool LoginRequired { get; private set; }
        public string AccessDeniedMessage { get; private set; } = "У вас нет доступа к этой странице.";

        public Department? Department { get; set; }

        public FireReportEntity? Report { get; set; }

        /// <summary>Дежурные сёстры отделения за текущие отчётные сутки пожарной сводки.</summary>
        public List<DutyNurse> Nurses { get; set; } = new();

        /// <summary>Медсёстры из справочника персонала — список выбора дежурной.</summary>
        public List<Personel> NurseOptions { get; set; } = new();

        /// <summary>ФИО медсестры, выбранное для добавления.</summary>
        public string NurseDraftName { get; set; } = string.Empty;

        /// <summary>Сообщение об ошибке добавления дежурной медсестры.</summary>
        public string NurseError { get; set; } = string.Empty;

        /// <summary>Отчётные сутки пожарной сводки открытой строки.</summary>
        public DateOnly ReportDate { get; set; }

        /// <summary>Долгохранимое подразделение — охрана и общежитие.</summary>
        public bool IsLongStored => Department?.Settings?.Type.IsLongStoredFireReport() == true;

        /// <summary>Подразделение участвует в пожарной сводке (разрез 2).</summary>
        public bool IsFireDepartment => Department?.Settings?.ShowOnFireReport == true;

        /// <summary>Отметка о времени последнего сохранения.</summary>
        public string SavedTime { get; private set; } = string.Empty;

        /// <summary>Отклик на успешное сохранение: полоса по кнопке, как в сводке отделения.</summary>
        private bool SaveSweep { get; set; }

        // --- загрузка численности из витрины МИАС (разрез 2) ---

        /// <summary>Идёт загрузка: кнопка неактивна, повторное нажатие не проходит.</summary>
        private bool Importing { get; set; }

        /// <summary>Сообщение об успешной загрузке.</summary>
        private string? ImportMessage { get; set; }

        /// <summary>Причина отказа загрузки.</summary>
        private string? ImportError { get; set; }

        /// <summary>Подсказка на кнопке загрузки.</summary>
        public string ImportButtonHint => Importing
            ? "Идёт загрузка численности из «Самсона»…"
            : "Запросить численность людей (взрослые, дети, уход, нетранспортабельные) " +
              "из витрины МИАС. Персонал остаётся ручным вводом.";

        protected override async Task OnInitializedAsync()
        {
            var access = await CurrentUser.CheckDepartmentPageAsync(DepartmentId, requiresAuthWhenFlagOn: false);
            if (access != PageAccessResult.Allowed)
            {
                AccessDenied = true;
                LoginRequired = access == PageAccessResult.LoginRequired;
                AccessDeniedMessage = LoginRequired
                    ? "Для доступа к странице войдите в систему."
                    : "Нет доступа к этому подразделению.";
                return;
            }

            Department = DepartmentServices.GetById(DepartmentId, Context);
            if (Department is null) return;

            ReportDate = FireCalendar.Today;
            LoadReport();

            NurseOptions = PersonelService.GetByPersType("Медсестра");
            LoadNurses();
        }

        private void LoadNurses()
        {
            Nurses = DutyNurseService.GetForDepartment(DepartmentId);
        }

        /// <summary>
        /// Добавление дежурной медсестры: ФИО выбирается из справочника, телефон берётся
        /// из него же (как в первой версии — телефон в форме не вводится вручную).
        /// </summary>
        private async Task AddNurse()
        {
            NurseError = string.Empty;
            var name = (NurseDraftName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                NurseError = "Выберите медсестру из справочника.";
                return;
            }

            if (DutyNurseService.Exists(DepartmentId, name))
            {
                NurseError = "Эта медсестра уже назначена в этом отделении за эти сутки.";
                return;
            }

            var person = PersonelService.GetByName(name);
            var nurse = new DutyNurse
            {
                name = name,
                department = DepartmentId,
                Phone = person?.Phone
            };

            await Task.Run(() => DutyNurseService.Add(nurse));

            NurseDraftName = string.Empty;
            LoadNurses();
            await InvokeAsync(StateHasChanged);
        }

        private async Task DeleteNurse(DutyNurse nurse)
        {
            await Task.Run(() => DutyNurseService.Delete(nurse.Id));
            LoadNurses();
            await InvokeAsync(StateHasChanged);
        }

        /// <summary>
        /// Загрузка сводки за текущие отчётные сутки. Долгохранимым подразделениям
        /// при отсутствии строки за сутки подставляется последняя сохранённая —
        /// их значение живёт, пока его не изменят.
        /// </summary>
        private void LoadReport()
        {
            Report = FireReportService.GetByNumber(DepartmentId, ReportDate);

            if (Report is null && IsLongStored)
            {
                var last = FireReportService.GetLastByNumberNoTracking(DepartmentId);

                Report = new FireReportEntity
                {
                    DepNumber = DepartmentId,
                    Adult = last?.Adult ?? 0,
                    Children = last?.Children ?? 0,
                    Care = last?.Care ?? 0,
                    Doctors = last?.Doctors ?? 0,
                    Nurses = last?.Nurses ?? 0,
                    Sanitarians = last?.Sanitarians ?? 0,
                    Personel = last?.Personel ?? 0
                };
            }

            if (Report is null)
            {
                Report = new FireReportEntity { DepNumber = DepartmentId };
            }

            Report.ReportDate = ReportDate;
            SavedTime = Report.Id == 0 ? string.Empty : Report.Date.ToString("HH:mm dd.MM.yyyy");
        }

        /// <summary>Сохранение пожарной сводки. Дата суток не пересчитывается: форма её задаёт.</summary>
        private async Task Save()
        {
            if (Report is null) return;

            Report.DepNumber = DepartmentId;
            Report.ReportDate = ReportDate;
            Report.Date = FireCalendar.LocalNow;
            await Task.Run(() => FireReportService.AddOrUpdate(Report));

            // Отклик только после успешной записи. StateHasChanged обязателен: Blazor
            // не перерисовывает компонент между await внутри обработчика.
            SavedTime = Report.Date.ToString("HH:mm dd.MM.yyyy");
            SaveSweep = true;
            await InvokeAsync(StateHasChanged);
            await Task.Delay(1000);
            SaveSweep = false;
        }

        private async Task Print()
        {
            await JsRuntime.InvokeVoidAsync("window.print");
        }

        /// <summary>
        /// Загрузка численности людей подразделения из витрины МИАС и запись её
        /// в нашу БД (та же логика, что у кнопки на итоговой пожарной сводке).
        ///
        /// Из витрины приходят только взрослые, дети, лица по уходу и нетранспортабельные.
        /// Врачи, м/с, санитары и тех.персонал остаются ручным вводом и не затираются.
        /// «Время сводки» после загрузки = время фиксации данных в витрине, а не момент нажатия.
        ///
        /// Подтверждение — только если строка за ТЕКУЩИЕ сутки уже есть: у долгохранимых
        /// подразделений (охрана, общежитие) в форме показывается запись прошлых дней,
        /// её замена ничего за текущие сутки не теряет.
        /// </summary>
        private async Task ImportFromSamson()
        {
            if (Importing || Department is null) return;

            ImportError = null;
            ImportMessage = null;
            Importing = true;
            await InvokeAsync(StateHasChanged);

            try
            {
                var existing = await Task.Run(() => FireReportService.GetByNumber(DepartmentId, ReportDate));

                if (existing is not null)
                {
                    // Пока спрашиваем — кнопка снова активна, иначе диалог выглядит
                    // как зависшая страница. После ответа возвращаем признак загрузки.
                    Importing = false;
                    await InvokeAsync(StateHasChanged);

                    var proceed = await JsRuntime.InvokeAsync<bool>("confirm",
                        "Загрузить численность из «Самсона»?\n" +
                        "Сводка подразделения за эти сутки уже заполнена — взрослые, дети, уход и " +
                        "нетранспортабельные будут заменены данными витрины. Персонал останется как есть.");

                    if (!proceed) return;

                    Importing = true;
                    await InvokeAsync(StateHasChanged);
                }

                var result = await SamsonImporter.ImportFireDepartmentAsync(DepartmentId, Department.Name);

                if (!result.Success)
                {
                    ImportError = result.Message;
                    return;
                }

                ImportMessage = result.Message;

                // Перечитываем строку: форма показывает сохранённое, включая «Время сводки».
                LoadReport();
            }
            catch (Exception ex)
            {
                ImportError = "Не удалось загрузить численность из «Самсона»: " + ex.Message;
            }
            finally
            {
                Importing = false;
                await InvokeAsync(StateHasChanged);
            }
        }
    }
}