using System.Text.RegularExpressions;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Transportability;

namespace DailyReport.Services.Places;

/// <summary>Строка печатной формы «Сведения о пациентах».</summary>
public sealed class PatientInfoRow
{
    /// <summary>Номер койки; у свободного места — номер места, у пациента без койки — «Н».</summary>
    public string Bed { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Age { get; init; } = string.Empty;

    /// <summary>Код МКБ (без текста диагноза).</summary>
    public string Diagnosis { get; init; } = string.Empty;

    /// <summary>Койко-день.</summary>
    public string BedDay { get; init; } = string.Empty;

    /// <summary>Короткая подпись транспортабельности: А / Т / НТ.</summary>
    public string Transportability { get; init; } = string.Empty;

    /// <summary>Социальные статусы через запятую.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>Краевой (КР) или инокраевой (ИН).</summary>
    public string Region { get; init; } = string.Empty;

    /// <summary>Вид оплаты.</summary>
    public string Funding { get; init; } = string.Empty;

    /// <summary>Стол (диета).</summary>
    public string Diet { get; init; } = string.Empty;

    /// <summary>Свободное место: печатается только номер койки.</summary>
    public bool IsEmpty { get; init; }
}

/// <summary>Блок печатной формы: бокс и строки.</summary>
public sealed class PatientInfoWard
{
    public string Ward { get; init; } = string.Empty;

    /// <summary>Блок «Не распределено»: пациенты без места в витрине.</summary>
    public bool IsUnplaced { get; init; }

    public IReadOnlyList<PatientInfoRow> Rows { get; init; } = Array.Empty<PatientInfoRow>();
}

/// <summary>
/// Построение печатной формы «Сведения о пациентах» (отдельный документ,
/// не связанный с «Списком пациентов»).
///
/// Правила:
/// - строк на бокс — по числу мест (<see cref="Ward.Capacity"/>);
/// - свободные места печатаются строками с номером койки;
/// - пациенты раскладываются по <c>bed_custom</c>; нечисловая койка
///   («кроватка», «кювез») занимает первое свободное место;
/// - пациенты без койки печатаются с «Н»;
/// - пациенты без палаты в витрине (NULL/пусто) — отдельный блок
///   «Не распределено»;
/// - место из витрины, которого нет в справочнике, — отдельный блок
///   с настоящим именем места;
/// - бокс 777 не печатается;
/// - ухаживающие отдельными строками не печатаются.
/// </summary>
public static class PatientInfoSheetBuilder
{
    private static readonly Regex BedNumberRegex = new(
        @"^\s*(\d+)",
        RegexOptions.Compiled);

    private const string OutRegionCode = "out_region";
    private const string Missing = "не задано";
    private const string NoBed = "Н";
    private const string UnplacedTitle = "Не распределено";

    public static IReadOnlyList<PatientInfoWard> Build(
        IEnumerable<Ward> wards,
        IEnumerable<Patient> patients,
        PatientStatusCatalog statuses,
        TransportabilityCatalog transportability,
        DateOnly reportDate)
    {
        var patientsByWard = patients
            .Where(patient => !VisitSheetBuilder.IsSpecialWard(patient.WardNumber))
            .GroupBy(
                patient => VisitSheetBuilder.NormalizeWardNumber(patient.WardNumber),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var known = new List<PatientInfoWard>();
        var knownNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ward in wards)
        {
            var number = VisitSheetBuilder.NormalizeWardNumber(ward.Number);

            if (VisitSheetBuilder.IsSpecialWard(number))
            {
                continue;
            }

            if (!knownNumbers.Add(number))
            {
                continue;
            }

            patientsByWard.TryGetValue(number, out var wardPatients);
            wardPatients ??= new List<Patient>();

            known.Add(BuildWard(
                WardText(number),
                capacity: ward.Capacity,
                wardPatients,
                statuses,
                transportability,
                reportDate,
                isUnplaced: false));
        }

        var unknown = new List<PatientInfoWard>();
        PatientInfoWard? unplaced = null;

        foreach (var group in patientsByWard)
        {
            if (knownNumbers.Contains(group.Key))
            {
                continue;
            }

            if (group.Key.Length == 0)
            {
                unplaced = BuildWard(
                    UnplacedTitle,
                    capacity: group.Value.Count,
                    group.Value,
                    statuses,
                    transportability,
                    reportDate,
                    isUnplaced: true);
                continue;
            }

            unknown.Add(BuildWard(
                group.Key,
                capacity: group.Value.Count,
                group.Value,
                statuses,
                transportability,
                reportDate,
                isUnplaced: false));
        }

        var result = known
            .OrderBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Group)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Number)
            .ThenBy(ward => VisitSheetBuilder.WardSort(ward.Ward).Text, StringComparer.CurrentCulture)
            .Concat(unknown.OrderBy(ward => ward.Ward, StringComparer.CurrentCulture))
            .ToList();

        if (unplaced is not null)
        {
            result.Add(unplaced);
        }

        return result;
    }

    private static PatientInfoWard BuildWard(
        string wardTitle,
        int capacity,
        List<Patient> patients,
        PatientStatusCatalog statuses,
        TransportabilityCatalog transportability,
        DateOnly reportDate,
        bool isUnplaced)
    {
        var bedCount = Math.Max(capacity, patients.Count);
        if (bedCount < 0)
        {
            bedCount = 0;
        }

        var slots = new Patient?[bedCount + 1];
        var overflow = new List<Patient>();

        var ordered = patients
            .OrderBy(patient => BedSortKey(patient.BedNumber))
            .ThenBy(patient => (patient.Name ?? string.Empty).Trim(), StringComparer.CurrentCulture)
            .ThenBy(patient => patient.Id);

        foreach (var patient in ordered)
        {
            if (TryBedSlot(patient.BedNumber, bedCount, out var bed) && slots[bed] is null)
            {
                slots[bed] = patient;
            }
            else
            {
                overflow.Add(patient);
            }
        }

        var freeSlots = Enumerable
            .Range(1, bedCount)
            .Where(bed => slots[bed] is null)
            .ToList();

        var extra = new List<Patient>();
        for (var i = 0; i < overflow.Count; i++)
        {
            if (i < freeSlots.Count)
            {
                slots[freeSlots[i]] = overflow[i];
            }
            else
            {
                extra.Add(overflow[i]);
            }
        }

        var rows = new List<PatientInfoRow>(bedCount + extra.Count);
        for (var bed = 1; bed <= bedCount; bed++)
        {
            rows.Add(BuildRow(slots[bed], bed.ToString(), statuses, transportability, reportDate));
        }

        foreach (var patient in extra)
        {
            rows.Add(BuildRow(patient, null, statuses, transportability, reportDate));
        }

        return new PatientInfoWard
        {
            Ward = wardTitle,
            IsUnplaced = isUnplaced,
            Rows = rows
        };
    }

    private static PatientInfoRow BuildRow(
        Patient? patient,
        string? emptyBed,
        PatientStatusCatalog statuses,
        TransportabilityCatalog transportability,
        DateOnly reportDate)
    {
        if (patient is null)
        {
            return new PatientInfoRow
            {
                Bed = emptyBed ?? string.Empty,
                IsEmpty = true
            };
        }

        return new PatientInfoRow
        {
            Bed = string.IsNullOrWhiteSpace(patient.BedNumber) ? NoBed : patient.BedNumber.Trim(),
            Name = ValueOrMissing(patient.Name),
            Age = AgeText(patient, reportDate),
            Diagnosis = ValueOrMissing(patient.MkbCode),
            BedDay = patient.HospitalisationDate == default
                ? Missing
                : StateSheetBuilder.BedDay(patient, reportDate).ToString(),
            Transportability = TransportabilityText(patient.Transportability, transportability),
            Status = SocialStatus(patient, statuses),
            Region = RegionStatus(patient),
            Funding = FundingText(patient.FundingType),
            Diet = DietText(patient.Diet)
        };
    }

    private static int BedSortKey(string? bedNumber)
    {
        var text = bedNumber?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return int.MaxValue;
        }

        var match = BedNumberRegex.Match(text);
        return match.Success && int.TryParse(match.Groups[1].Value, out var bed)
            ? bed
            : int.MaxValue;
    }

    private static bool TryBedSlot(string? bedNumber, int bedCount, out int bed)
    {
        bed = 0;
        var text = bedNumber?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var match = BedNumberRegex.Match(text);
        return match.Success
            && int.TryParse(match.Groups[1].Value, out bed)
            && bed >= 1
            && bed <= bedCount;
    }

    /// <summary>
    /// Возраст для печати: взрослым (с 4 лет) — полные годы, 1–4 года — годы
    /// и месяцы, до года — месяцы и дни. Без даты рождения — прежний текст
    /// <c>sAge</c>.
    /// </summary>
    private static string AgeText(Patient patient, DateOnly reportDate)
    {
        if (patient.BirthDate is not DateOnly birth || birth > reportDate)
        {
            return ValueOrMissing(PatientListSheetBuilder.AgeText(patient));
        }

        var years = reportDate.Year - birth.Year;
        if (reportDate < birth.AddYears(years))
        {
            years--;
        }

        years = Math.Max(0, years);

        if (years >= 4)
        {
            return years.ToString();
        }

        var totalMonths = (reportDate.Year - birth.Year) * 12 + reportDate.Month - birth.Month;
        if (reportDate.Day < birth.Day)
        {
            totalMonths--;
        }

        totalMonths = Math.Max(0, totalMonths);

        if (years >= 1)
        {
            return $"{years} г {totalMonths - years * 12} м";
        }

        var anchor = birth.AddMonths(totalMonths);
        var days = Math.Max(0, reportDate.DayNumber - anchor.DayNumber);

        if (totalMonths == 0)
        {
            return $"{days} дн";
        }

        return days > 0
            ? $"{totalMonths} мес {days} дн"
            : $"{totalMonths} мес";
    }

    private static string SocialStatus(Patient patient, PatientStatusCatalog statuses)
    {
        if (patient.StatusCodes.Count == 0)
        {
            return Missing;
        }

        var labels = statuses.All
            .Where(definition => !string.Equals(
                definition.Code, OutRegionCode, StringComparison.OrdinalIgnoreCase))
            .Where(definition => patient.StatusCodes.Any(code =>
                string.Equals(code, definition.Code, StringComparison.OrdinalIgnoreCase)))
            .Select(definition => definition.Label)
            .ToList();

        return labels.Count == 0 ? Missing : string.Join(", ", labels);
    }

    private static string RegionStatus(Patient patient)
    {
        if (patient.StatusCodes.Count == 0)
        {
            return Missing;
        }

        return patient.StatusCodes.Any(code =>
            string.Equals(code, OutRegionCode, StringComparison.OrdinalIgnoreCase))
                ? "ИН"
                : "КР";
    }

    private static string TransportabilityText(string? code, TransportabilityCatalog catalog)
        => catalog.TryNormalize(code, out var normalized)
            ? catalog.ShortLabel(normalized)
            : catalog.EmptyLabel;

    private static string FundingText(FundingType? funding) => funding switch
    {
        FundingType.Oms => "ОМС",
        FundingType.Budget => "Бюджет",
        FundingType.Paid => "Платный",
        _ => Missing
    };

    private static string DietText(PatientDiet? diet)
    {
        var label = PatientDietCatalog.Label(diet);
        return string.IsNullOrWhiteSpace(label) ? Missing : label;
    }

    private static string ValueOrMissing(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? Missing : trimmed;
    }

    private static string WardText(string wardNumber)
        => wardNumber.Length == 0 ? UnplacedTitle : wardNumber;
}
