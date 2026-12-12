using System.Text.RegularExpressions;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Reports;
using DailyReport.Services.Wards;

namespace DailyReport.Services.Places;

/// <summary>Строка печатного «Списка пациентов».</summary>
public sealed class PatientListRow
{
    public string Name { get; init; } = string.Empty;

    public string Age { get; init; } = string.Empty;

    /// <summary>Подписи статусов в порядке справочника; у одного пациента их может быть несколько.</summary>
    public IReadOnlyList<string> Statuses { get; init; } = Array.Empty<string>();

    /// <summary>Код МКБ (без названия); пусто, если код не определён.</summary>
    public string DiagnosCode { get; init; } = string.Empty;

    /// <summary>Стол (диета) из данных пациента; пусто, если не назначена.</summary>
    public string Diet { get; init; } = string.Empty;

    /// <summary>Строка ухаживающего: печатается после пациента, только ОВД.</summary>
    public bool IsCaregiver { get; init; }

    /// <summary>Свободное место палаты: печатается пустой строкой.</summary>
    public bool IsEmpty => !IsCaregiver && Name.Length == 0;
}

/// <summary>
/// Палата печатного списка: номер и строки. Номер печатается в первой строке
/// с <c>rowspan</c> на все строки палаты — как в бумажном бланке.
/// </summary>
public sealed class PatientListWard
{
    public string Ward { get; init; } = string.Empty;

    public IReadOnlyList<PatientListRow> Rows { get; init; } = Array.Empty<PatientListRow>();
}

/// <summary>
/// «Список пациентов» отделения (печатная форма по образцу отделения):
/// палата, ФИО, возраст, статусы, код МКБ и стол.
///
/// Правила:
/// - строк на палату столько, сколько в ней мест; пустые места печатаются пустыми
///   строками, поэтому список всегда показывает всю палату;
/// - если пациентов (вместе со строками ухаживающих) больше числа мест, строк
///   добавляется столько, сколько нужно;
/// - после пациента с ухаживающим, которому положено питание, печатается строка
///   «ухаживающий»: только стол ОВД, остальные данные пустые;
/// - статусов может быть несколько — каждый печатается с новой строки, из-за
///   этого строка пациента растягивается по высоте;
/// - палаты идут по возрастанию номера, затем именованные, затем пациенты без
///   места; порядок тот же, что в «Листе посещения»;
/// - бокс 777 (пациенты с историями болезни, физически отсутствующие в стационаре)
///   НЕ печатается: это лист фактического учёта, а не документального — в отличие
///   от порционника для буфета, где такие пациенты остаются.
/// </summary>
public static class PatientListSheetBuilder
{
    private static readonly Regex DaysRegex = new(
        @"(\d+)\s*(дн|день|дней)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<PatientListWard> Build(
        IEnumerable<Ward> wards,
        IEnumerable<Patient> patients,
        PatientStatusCatalog statuses)
    {
        // 777 — особый бокс: на экране есть, в листе фактического учёта нет.
        var patientsByWard = patients
            .Where(patient => !VisitSheetBuilder.IsSpecialWard(patient.WardNumber))
            .GroupBy(
                patient => VisitSheetBuilder.NormalizeWardNumber(patient.WardNumber),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var result = new List<PatientListWard>();
        var knownNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ward in wards)
        {
            var number = VisitSheetBuilder.NormalizeWardNumber(ward.Number);

            if (VisitSheetBuilder.IsSpecialWard(number))
            {
                continue;
            }

            // Дубль номера в справочнике не должен печатать палату дважды.
            if (!knownNumbers.Add(number))
            {
                continue;
            }

            patientsByWard.TryGetValue(number, out var wardPatients);
            wardPatients ??= new List<Patient>();

            result.Add(BuildWard(number, ward.Capacity, wardPatients, statuses));
        }

        // Палаты, которых нет в справочнике (в т.ч. «не распределено»): строк
        // столько, сколько пациентов — иначе их записи потерялись бы.
        foreach (var group in patientsByWard)
        {
            if (knownNumbers.Contains(group.Key))
            {
                continue;
            }

            result.Add(BuildWard(group.Key, group.Value.Count, group.Value, statuses));
        }

        return result
            .OrderBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Group)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Number)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Text, StringComparer.CurrentCulture)
            .ToList();
    }

    private static PatientListWard BuildWard(
        string wardNumber,
        int capacity,
        List<Patient> patients,
        PatientStatusCatalog statuses)
    {
        var rows = new List<PatientListRow>();
        var ordered = patients
            .OrderBy(patient => (patient.Name ?? string.Empty).Trim(), StringComparer.CurrentCulture)
            .ThenBy(patient => patient.Id);

        foreach (var patient in ordered)
        {
            rows.Add(new PatientListRow
            {
                Name = (patient.Name ?? string.Empty).Trim(),
                Age = AgeText(patient),
                Statuses = StatusLabels(patient, statuses),
                DiagnosCode = PatientDiagnosis.CodeFor(patient.MkbCode, patient.Diagnos) ?? string.Empty,
                Diet = PatientDietCatalog.Label(patient.Diet)
            });

            // Ухаживающему питание положено по тому же правилу, что и порция
            // в порционнике: до 4 лет — по признаку ухаживающего, с 4 лет —
            // со статусом «нуждается в уходе»; без финансирования питания нет.
            if (PortionSheetBuilder.CaregiverGetsMeal(patient, statuses))
            {
                rows.Add(new PatientListRow
                {
                    Name = "ухаживающий",
                    IsCaregiver = true,
                    Diet = PatientDietCatalog.Label(PatientDiet.Ovd)
                });
            }
        }

        // Пустые места палаты — пустые строки; переполнение — дополнительные строки.
        var rowCount = Math.Max(capacity, rows.Count);
        while (rows.Count < rowCount)
        {
            rows.Add(new PatientListRow());
        }

        return new PatientListWard
        {
            Ward = WardText(wardNumber),
            Rows = rows
        };
    }

    private static IReadOnlyList<string> StatusLabels(Patient patient, PatientStatusCatalog statuses)
    {
        if (patient.StatusCodes.Count == 0)
        {
            return Array.Empty<string>();
        }

        return statuses.All
            .Where(definition => patient.StatusCodes.Any(code =>
                string.Equals(code, definition.Code, StringComparison.OrdinalIgnoreCase)))
            .Select(definition => definition.Label)
            .ToList();
    }

    /// <summary>
    /// Возраст в колонку «Возраст»: до месяца — в днях, до года — в месяцах,
    /// дальше — в годах. Источник — <c>sAge</c> витрины; если он не разобран,
    /// остаётся как есть.
    /// </summary>
    public static string AgeText(Patient patient)
    {
        var text = (patient.sAge ?? string.Empty).Trim();

        var days = DaysRegex.Match(text);
        if (days.Success)
        {
            return $"{days.Groups[1].Value} дн.";
        }

        if (PatientAge.TryGetTotalMonths(patient, out var months))
        {
            if (months >= 12)
            {
                return $"{months / 12} г.";
            }

            if (months > 0)
            {
                return $"{months} мес.";
            }
        }

        return PatientAge.Format(patient);
    }

    /// <summary>
    /// Номер палаты для колонки: у числовых — только число, у именованных —
    /// полный текст (переносится внутри ячейки). Без места — «—».
    /// Общий для печатных документов отделения.
    /// </summary>
    internal static string WardText(string wardNumber)
        => wardNumber.Length == 0 ? "—" : wardNumber;
}
