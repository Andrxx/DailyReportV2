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
/// - стол — поле самого пациента (<c>Patients.Diet</c>), отдельной таблицы нет;
/// - сохранение возможно только когда стол назначен ВСЕМ пациентам отделения:
///   иначе новая строка отчёта не пройдёт, а печать не выполняется;
/// - проверка полноты идёт ДО правки записей: при отказе ничего не меняется
///   (иначе изменённые сущности остались бы в трекере и попали в следующее сохранение).
/// </summary>
public sealed class MenuDocumentService
{
    /// <summary>Первый стол по Певзнеру.</summary>
    public const int MinDiet = 1;

    /// <summary>Последний стол по Певзнеру. Всего 15 столов (5а отдельным не считаем).</summary>
    public const int MaxDiet = 15;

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

    /// <summary>Подпись стола для экрана и печати. Пустой стол — пустая строка.</summary>
    public static string DietText(int? diet) =>
        diet is >= MinDiet and <= MaxDiet ? $"Стол {diet}" : string.Empty;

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
    /// Сохранение столов. Значения берутся из переданного словаря, отсутствующие —
    /// из БД. Отказ (пустой или недопустимый стол) не меняет ни одной записи.
    /// </summary>
    public bool SaveDiets(int departmentId, IReadOnlyDictionary<int, int?> diets, out string error)
    {
        error = string.Empty;

        var patients = _patients.GetPatientsByDepartment(departmentId);

        if (patients.Count == 0)
        {
            error = "В отделении нет пациентов: назначать столы некому.";
            return false;
        }

        // Проверка ДО правки: иначе часть записей уже поменялась бы при отказе.
        foreach (var patient in patients)
        {
            var diet = diets.TryGetValue(patient.Id, out var value) ? value : patient.Diet;

            if (diet is null)
            {
                error = $"Не указан стол у пациента «{patient.Name}». Заполните столы у всех пациентов.";
                return false;
            }

            if (diet < MinDiet || diet > MaxDiet)
            {
                error = $"Стол у пациента «{patient.Name}» вне диапазона {MinDiet}–{MaxDiet}.";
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
