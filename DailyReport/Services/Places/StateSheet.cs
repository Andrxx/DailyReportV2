using DailyReport.Models.WardsModels;
using DailyReport.Services.Wards;

namespace DailyReport.Services.Places;

/// <summary>Строка печатного «Листа состояния».</summary>
public sealed class StateSheetRow
{
    public string Name { get; init; } = string.Empty;

    public string Age { get; init; } = string.Empty;

    /// <summary>Код МКБ (колонка называется «МКБ» — для экономии места без слова «диагноз»).</summary>
    public string DiagnosCode { get; init; } = string.Empty;

    /// <summary>Койко-день: разница в днях от поступления до отчётной даты; в день поступления — 0.</summary>
    public int BedDay { get; init; }

    /// <summary>Свободное место палаты: печатается пустой строкой.</summary>
    public bool IsEmpty => Name.Length == 0;
}

/// <summary>
/// Палата «Листа состояния»: номер и строки. Номер печатается в первой строке
/// с <c>rowspan</c> на все строки палаты — как в «Списке пациентов».
/// </summary>
public sealed class StateSheetWard
{
    public string Ward { get; init; } = string.Empty;

    public IReadOnlyList<StateSheetRow> Rows { get; init; } = Array.Empty<StateSheetRow>();
}

/// <summary>
/// «Лист состояния» отделения: палата, ФИО, возраст, код МКБ, койко-день и два
/// блока измерений (утро / вечер) по шесть колонок: SpO₂, T, А/Д, глюкоза,
/// «Выпил», «Выделил», плюс колонка «Примечание». Бланк печатается на A4
/// горизонтально; для первого отделения — разрыв после бокса 10 (два листа).
///
/// Правила:
/// - строк на палату столько, сколько в ней мест; свободные места — пустые строки,
///   переполнение добавляет строки (как в «Списке пациентов»);
/// - порядок палат и пациентов тот же, что в «Списке пациентов» (номер палаты,
///   внутри — по ФИО);
/// - койко-день считается от дня поступления до отчётной даты; в день поступления — 0;
/// - палата 777 (пациенты с историями болезни, физически отсутствующие) не печатается:
///   это лист фактического учёта;
/// - ухаживающие не печатаются: измерений у них нет.
/// </summary>
public static class StateSheetBuilder
{
    public static IReadOnlyList<StateSheetWard> Build(
        IEnumerable<Ward> wards,
        IEnumerable<Patient> patients,
        DateOnly reportDate)
    {
        var patientsByWard = patients
            .Where(patient => !VisitSheetBuilder.IsSpecialWard(patient.WardNumber))
            .GroupBy(
                patient => VisitSheetBuilder.NormalizeWardNumber(patient.WardNumber),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var result = new List<StateSheetWard>();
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

            result.Add(BuildWard(number, ward.Capacity, wardPatients, reportDate));
        }

        // Палаты, которых нет в справочнике (в т.ч. «не распределено»): строк
        // столько, сколько пациентов — иначе их записи потерялись бы.
        foreach (var group in patientsByWard)
        {
            if (knownNumbers.Contains(group.Key))
            {
                continue;
            }

            result.Add(BuildWard(group.Key, group.Value.Count, group.Value, reportDate));
        }

        return result
            .OrderBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Group)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Number)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Text, StringComparer.CurrentCulture)
            .ToList();
    }

    private static StateSheetWard BuildWard(
        string wardNumber,
        int capacity,
        List<Patient> patients,
        DateOnly reportDate)
    {
        var rows = new List<StateSheetRow>();

        var ordered = patients
            .OrderBy(patient => (patient.Name ?? string.Empty).Trim(), StringComparer.CurrentCulture)
            .ThenBy(patient => patient.Id);

        foreach (var patient in ordered)
        {
            rows.Add(new StateSheetRow
            {
                Name = (patient.Name ?? string.Empty).Trim(),
                Age = PatientListSheetBuilder.AgeText(patient),
                DiagnosCode = PatientDiagnosis.CodeFor(patient.MkbCode, patient.Diagnos) ?? string.Empty,
                BedDay = BedDay(patient, reportDate)
            });
        }

        // Пустые места палаты — пустые строки; переполнение — дополнительные строки.
        var rowCount = Math.Max(capacity, rows.Count);
        while (rows.Count < rowCount)
        {
            rows.Add(new StateSheetRow());
        }

        return new StateSheetWard
        {
            Ward = PatientListSheetBuilder.WardText(wardNumber),
            Rows = rows
        };
    }

    /// <summary>
    /// Койко-день: разница в днях между днём поступления и отчётной датой.
    /// Поступил сегодня — 0. Отрицательное значение (дата в будущем) считаем 0.
    /// </summary>
    public static int BedDay(Patient patient, DateOnly reportDate)
    {
        var admitted = DateOnly.FromDateTime(patient.HospitalisationDate);
        return Math.Max(0, reportDate.DayNumber - admitted.DayNumber);
    }
}
