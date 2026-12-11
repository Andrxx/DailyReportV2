using DailyReport.Models;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Places;
using DailyReport.Services.Reporting;
using DailyReport.Services.Wards;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Documents;

/// <summary>
/// Порционник (первый документ раздела «Документация»).
///
/// Правила:
/// - данные берутся из фактов палат (<c>Wards</c>/<c>Patients</c>), сводка не читается;
/// - диета — поле самого пациента (<c>Patients.Diet</c>), отдельной таблицы нет;
/// - набор диет — колонки бланка порционника (<see cref="PatientDietCatalog"/>);
/// - сохранение возможно только когда диета назначена ВСЕМ пациентам отделения:
///   иначе новая строка отчёта не пройдёт, а печать не выполняется;
/// - проверка полноты идёт ДО правки записей: при отказе ничего не меняется
///   (иначе изменённые сущности остались бы в трекере и попали в следующее сохранение).
/// </summary>
public sealed class MenuDocumentService
{
    private readonly ApplicationContext _context;
    private readonly WardService _wards;
    private readonly PatientService _patients;
    private readonly ReportingCalendar _calendar;

    public MenuDocumentService(
        ApplicationContext context,
        WardService wards,
        PatientService patients,
        ReportingCalendar calendar)
    {
        _context = context;
        _wards = wards;
        _patients = patients;
        _calendar = calendar;
    }

    /// <summary>Подпись диеты для экрана и печати. Пустая диета — пустая строка.</summary>
    public static string DietText(PatientDiet? diet) => PatientDietCatalog.Label(diet);

    /// <summary>
    /// Снимок порционника отделения. <c>null</c> — отделения нет.
    /// Палаты возвращаются в обычном порядке, показываются только те, где есть пациенты.
    /// </summary>
    public MenuDocumentData? Get(int departmentId)
    {
        var department = _context.Departments
            .AsNoTracking()
            .Include(d => d.Settings)
            .FirstOrDefault(d => d.Id == departmentId);

        if (department is null)
        {
            return null;
        }

        var wards = _wards.GetWardsByDepartment(departmentId);
        var patients = _patients.GetPatientsByDepartment(departmentId);

        var patientsByWard = patients
            .GroupBy(p => NormalizeWard(p.WardNumber))
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var data = new MenuDocumentData
        {
            DepartmentId = department.Id,
            DepartmentName = department.Name ?? string.Empty,
            ReportDate = _calendar.Today
        };

        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ward in wards)
        {
            var key = NormalizeWard(ward.Number);
            if (!patientsByWard.TryGetValue(key, out var wardPatients) || wardPatients.Count == 0)
            {
                continue;
            }

            shown.Add(key);
            data.Wards.Add(BuildWard(ward.Number, wardPatients));
        }

        // Пациенты, чья палата не найдена среди палат отделения (например, палату удалили):
        // не теряем их из порционника, показываем отдельной группой с тем же номером.
        foreach (var group in patientsByWard.Where(g => !shown.Contains(g.Key)))
        {
            var number = group.Value.FirstOrDefault()?.WardNumber ?? group.Key;
            data.Wards.Add(BuildWard(number, group.Value));
        }

        return data;
    }

    /// <summary>
    /// Сохранение диет. Значения берутся из переданного словаря, отсутствующие —
    /// из БД. Отказ (пустая или недопустимая диета) не меняет ни одной записи.
    /// </summary>
    public bool SaveDiets(int departmentId, IReadOnlyDictionary<int, PatientDiet?> diets, out string error)
    {
        error = string.Empty;

        var patients = _patients.GetPatientsByDepartment(departmentId);

        if (patients.Count == 0)
        {
            error = "В отделении нет пациентов: назначать диеты некому.";
            return false;
        }

        // Проверка ДО правки: иначе часть записей уже поменялась бы при отказе.
        foreach (var patient in patients)
        {
            var diet = diets.TryGetValue(patient.Id, out var value) ? value : patient.Diet;

            if (diet is null)
            {
                error = $"Не указана диета у пациента «{patient.Name}». Заполните диеты у всех пациентов.";
                return false;
            }

            if (!Enum.IsDefined(diet.Value))
            {
                error = $"Неизвестная диета у пациента «{patient.Name}».";
                return false;
            }
        }

        foreach (var patient in patients)
        {
            var diet = diets.TryGetValue(patient.Id, out var value) ? value : patient.Diet;

            if (!_patients.SetDiet(patient.Id, diet, out var setError))
            {
                error = setError;
                return false;
            }
        }

        return true;
    }

    private static MenuWard BuildWard(string number, List<Patient> patients)
    {
        return new MenuWard
        {
            Number = number,
            Patients = patients
                .OrderBy(p => p.Id)
                .Select(p => new MenuPatient
                {
                    Id = p.Id,
                    Name = p.Name ?? string.Empty,
                    AgeText = PatientAge.Format(p),
                    Diagnosis = BuildDiagnosis(p),
                    Diet = p.Diet
                })
                .ToList()
        };
    }

    /// <summary>Диагноз для бумаги: код МКБ, затем текст (как на доске отделения).</summary>
    private static string BuildDiagnosis(Patient patient)
    {
        var code = (patient.MkbCode ?? string.Empty).Trim();
        var text = (patient.Diagnos ?? string.Empty).Trim();

        if (code.Length > 0 && text.Length > 0)
        {
            return $"{code} {text}";
        }

        if (code.Length > 0)
        {
            return code;
        }

        return text.Length > 0 ? text : "—";
    }

    private static string NormalizeWard(string? wardNumber) =>
        (wardNumber ?? string.Empty).Trim();
}
