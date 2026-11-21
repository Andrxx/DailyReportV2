using DailyReport.Models;
using DailyReport.Models.PersonelFolder;
using DailyReport.Services.Reports;
using DailyReport.Services.Reporting;
using DailyReport.Services.Samson.Mart;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using FireReportEntity = DailyReport.Models.Reports.FireReport;

namespace DailyReport.Components.Pages.Reports
{
    /// <summary>
    /// Итоговая пожарная сводка по больнице (разрез 2) за текущие отчётные сутки пожарной
    /// сводки (граница 06:00). Основной режим — только чтение: БД не изменяется.
    /// Долгохранимые подразделения (охрана, общежитие) показывают последнюю сохранённую
    /// строку, остальные — строку за текущие сутки.
    ///
    /// Единственная запись с этой страницы — кнопка «Загрузить из Самсона»: она переносит
    /// в нашу базу численность людей из витрины МИС (срез на момент фиксации). Ввод
    /// персонала, ухода и тех.персонала остаётся ручным — этих данных в витрине нет.
    /// </summary>
    public partial class FireSumReport
    {
        [Inject] private FireReportService FireReportService { get; set; } = null!;
        [Inject] private DutyNurseService DutyNurseService { get; set; } = null!;
        [Inject] private FireReportingCalendar FireCalendar { get; set; } = null!;
        [Inject] private ApplicationContext Context { get; set; } = null!;
        [Inject] private IJSRuntime JsRuntime { get; set; } = null!;
        [Inject] private SamsonMartImportService SamsonMartImporter { get; set; } = null!;

        /// <summary>Отчётные сутки пожарной сводки открытой таблицы.</summary>
        public DateOnly ReportDate { get; set; }

        /// <summary>Строки сводки: по одной на подразделение, в порядке ShowOrder.</summary>
        public List<FireRow> Rows { get; set; } = new();

        /// <summary>
        /// Дежурные медсёстры и контакты технических служб текущих суток, сгруппированные по
        /// подразделениям. Выводятся ВСЕ подразделения пожарной сводки в порядке ShowOrder,
        /// даже если контактов нет: пустое подразделение видно по подписи «Не назначены».
        /// </summary>
        public List<NurseGroup> NurseGroups { get; set; } = new();

        /// <summary>Ячейка сводки: «—», если сводка подразделения не подана.</summary>
        public static string Cell(int? value) => value?.ToString() ?? "—";

        protected override void OnInitialized()
        {
            Load();
        }

        /// <summary>
        /// Чтение строк сводки и списка контактов. Вызывается при открытии страницы и после
        /// загрузки из «Самсона», поэтому вынесено из <see cref="OnInitialized"/>.
        /// </summary>
        private void Load()
        {
            ReportDate = FireCalendar.Today;

            Rows = DepartmentServices.GetFireReportDepartments(Context)
                .Select(dep => new FireRow(dep, PickReport(dep)))
                .ToList();

            // Дежурные сёстры — по подразделениям в порядке ShowOrder. Показываем все
            // подразделения (как в первой версии). К дежурным сёстрам отделения добавляются
            // контакты технических служб из конфигурации (AddedNurses) с тем же department.
            var nurses = DutyNurseService.GetForDay();
            var added = DutyNurseService.GetConfiguredNurses();
            NurseGroups = Rows
                .Select(row => new NurseGroup(
                    row.Department.Name ?? string.Empty,
                    nurses.Where(n => n.department == row.Department.Id)
                        .Select(n => new NurseEntry(n.name ?? string.Empty, n.Phone))
                        .Concat(added.Where(a => a.Department == row.Department.Id)
                            .Select(a => new NurseEntry(a.Name, a.Phone)))
                        .ToList(),
                    row.Department.Settings?.Type == DepartmentType.Utility))
                .ToList();
        }

        // --- загрузка численности из витрины «Самсона» (разрез 2) ---

        /// <summary>Идёт загрузка: кнопка неактивна, повторное нажатие не проходит.</summary>
        private bool Importing { get; set; }

        /// <summary>Сообщение об успешной загрузке (сколько создано/обновлено/пропущено).</summary>
        private string? ImportMessage { get; set; }

        /// <summary>Причина отказа загрузки.</summary>
        private string? ImportError { get; set; }

        /// <summary>Подсказка на кнопке.</summary>
        public string ImportButtonHint => Importing
            ? "Идёт загрузка пожарной сводки из «Самсона»…"
            : "Запросить численность людей по подразделениям из витрины «Самсона» " +
              "(время сводки — момент фиксации данных в витрине).";

        /// <summary>
        /// Переносит численность людей по всем подразделениям, которые есть в срезе витрины.
        /// Подразделений, которых в срезе нет (лаборатория, охрана, общежитие), это НЕ
        /// касается: их ручной ввод сохраняется. Персонал (врачи, м/с, санитары, тех.персонал)
        /// и уход из витрины не приходят — остаются как были.
        ///
        /// Подтверждение — как у остальных импортов: если хоть одна строка за текущие сутки
        /// уже есть, значения по этим подразделениям будут заменены.
        /// </summary>
        private async Task ImportFromSamson()
        {
            if (Importing) return;

            ImportError = null;
            ImportMessage = null;
            Importing = true;
            await InvokeAsync(StateHasChanged);

            try
            {
                // Спрашиваем только если за ТЕКУЩИЕ сутки строки уже есть: у долгохранимых
                // подразделений (охрана, общежитие) в строке лежит последняя сохранённая
                // запись за прошлые дни — её замена происходит без потери данных за сутки.
                if (Rows.Any(r => r.Report?.ReportDate == ReportDate))
                {
                    // Пока спрашиваем — кнопка снова активна, иначе диалог выглядит
                    // как зависшая страница. После ответа возвращаем признак загрузки.
                    Importing = false;
                    await InvokeAsync(StateHasChanged);

                    var proceed = await JsRuntime.InvokeAsync<bool>("confirm",
                        "Загрузить пожарную сводку из «Самсона»?\n" +
                        "За эти сутки уже заполнены подразделения — численность людей по ним будет заменена " +
                        "данными витрины. Персонал, уход и нетранспортабельные останутся как есть.");

                    if (!proceed) return;

                    Importing = true;
                    await InvokeAsync(StateHasChanged);
                }

                var result = await SamsonMartImporter.ImportFireAsync();

                if (!result.Success)
                {
                    ImportError = result.Message;
                    return;
                }

                ImportMessage = result.Message;
                Load();
            }
            catch (Exception ex)
            {
                ImportError = "Не удалось загрузить пожарную сводку из «Самсона»: " + ex.Message;
            }
            finally
            {
                Importing = false;
            }
        }

        /// <summary>
        /// Сводка подразделения для строки: долгохранимым берётся последняя сохранённая
        /// строка, остальным — строка за текущие отчётные сутки.
        /// </summary>
        private FireReportEntity? PickReport(Department dep)
        {
            return dep.Settings?.Type.IsLongStoredFireReport() == true
                ? FireReportService.GetLastByNumber(dep.Id)
                : FireReportService.GetByNumber(dep.Id, ReportDate);
        }

        /// <summary>Печать только списка контактов (дежурные сёстры и тех.службы).</summary>
        private async Task PrintPersonnel()
        {
            await JsRuntime.InvokeVoidAsync("firePrint", "personnel");
        }

        /// <summary>Печать только таблицы итоговой сводки.</summary>
        private async Task PrintTable()
        {
            await JsRuntime.InvokeVoidAsync("firePrint", "table");
        }

        /// <summary>Строка пожарной сводки. Числа null, пока сводка подразделения не подана.</summary>
        public sealed record FireRow(Department Department, FireReportEntity? Report)
        {
            public int? Adult => Report?.Adult;

            public int? Children => Report?.Children;

            public int? Care => Report?.Care;

            /// <summary>Нетранспортабельные взрослые — подмножество <see cref="Adult"/>, только показ.</summary>
            public int? NonTransportableAdults => Report?.NonTransportableAdults;

            /// <summary>Нетранспортабельные дети — подмножество <see cref="Children"/>, только показ.</summary>
            public int? NonTransportableChildren => Report?.NonTransportableChildren;

            public int? Doctors => Report?.Doctors;

            public int? Nurses => Report?.Nurses;

            public int? Sanitarians => Report?.Sanitarians;

            /// <summary>
            /// Технический персонал (охрана, проживающие в общежитии) — поле `Personel`.
            /// Уже входит в «Всего человек», поэтому в итоги отдельно не добавляется.
            /// </summary>
            public int? Personel => Report?.Personel;

            /// <summary>«Всего взр» — как в первой версии: взрослые плюс лица по уходу.</summary>
            public int? TotalAdults => Report is null ? null : Report.Adult + Report.Care;

            /// <summary>«Всего дет» — как в первой версии: дети без ухода.</summary>
            public int? TotalChildren => Report?.Children;

            /// <summary>«Всего человек»: все категории вместе, включая персонал.</summary>
            public int? TotalPeople => Report is null ? null
                : Report.Adult + Report.Children + Report.Care + Report.Doctors + Report.Nurses
                  + Report.Sanitarians + Report.Personel;

            /// <summary>Время сохранения сводки.</summary>
            public string? Time => Report is null ? null : Report.Date.ToString("HH:mm dd.MM.yy");
        }

        /// <summary>
        /// Дежурные сёстры и контакты одного подразделения для списка сводки.
        /// <paramref name="SkipInPrint"/> — техническое/хозяйственное подразделение (общежитие):
        /// на экране блок остаётся, на бумаге не печатается.
        /// </summary>
        public sealed record NurseGroup(string DepartmentName, List<NurseEntry> Entries, bool SkipInPrint);

        /// <summary>Один контакт в списке сводки: ФИО (или название службы) и телефон.</summary>
        public sealed record NurseEntry(string Name, string? Phone);
    }
}