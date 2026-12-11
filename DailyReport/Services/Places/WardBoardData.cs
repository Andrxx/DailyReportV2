using System.Globalization;
using System.Text.RegularExpressions;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Wards;

namespace DailyReport.Services.Places;

public enum WardBoardStatus
{
    Free,
    Partial,
    Full,
    Overflow,
    Closed
}

public static class WardBoardStatusRules
{
    public static WardBoardStatus Get(int capacity, int patients, bool canPut) =>
        !canPut ? WardBoardStatus.Closed
        : patients > capacity ? WardBoardStatus.Overflow
        : patients == 0 ? WardBoardStatus.Free
        : patients >= capacity ? WardBoardStatus.Full
        : WardBoardStatus.Partial;

    public static string Text(WardBoardStatus status) => status switch
    {
        WardBoardStatus.Closed => "закрыт",
        WardBoardStatus.Overflow => "переполнен",
        WardBoardStatus.Full => "заполнен",
        WardBoardStatus.Partial => "частично занят",
        _ => "свободен"
    };

    public static string CssClass(WardBoardStatus status) => status switch
    {
        WardBoardStatus.Closed => "samson-dash-ward--closed",
        WardBoardStatus.Overflow => "samson-dash-ward--overflow",
        WardBoardStatus.Full => "samson-dash-ward--full",
        WardBoardStatus.Partial => "samson-dash-ward--partial",
        _ => "samson-dash-ward--free"
    };
}

public sealed class WardBoardData
{
    public List<WardBoardDepartment> Departments { get; init; } = new();

    public int BedsTotal => Departments.Sum(d => d.Beds);

    public int OccupiedTotal => Departments.Sum(d => d.Occupied);

    public int FreeTotal => Departments.Sum(d => d.Free);

    public int ClosedTotal => Departments.Sum(d => d.Closed);

    public int OverflowTotal => Departments.Sum(d => d.Overflow);
}

public sealed class WardBoardDepartment
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public List<WardBoardWard> Wards { get; init; } = new();

    public int Beds => Wards.Sum(w => w.Capacity);

    public int Occupied => Wards.Sum(w => w.Occupied);

    public int Free => Math.Max(0, Beds - Occupied);

    public int Closed => Wards.Count(w => !w.CanPut);

    public int Overflow => Wards.Count(w => w.OverflowCount > 0);

    /// <summary>Пациенты без места (витрина не отдала палату). В занятость палат не входят.</summary>
    public int Unplaced { get; init; }

    /// <summary>
    /// Пациенты с местом, которого нет в нашем справочнике палат (бокс МИС).
    /// На доске они в отдельном блоке, в занятость палат тоже не входят.
    /// </summary>
    public int Unmapped { get; init; }
}

public sealed class WardBoardWard
{
    public string Number { get; init; } = string.Empty;

    public int Capacity { get; init; }

    public bool CanPut { get; init; }

    public List<WardBoardPatient> Patients { get; init; } = new();

    public int Occupied => Patients.Count;

    public int FreeSlots => Math.Max(0, Capacity - Occupied);

    public int OverflowCount => Math.Max(0, Occupied - Capacity);

    public WardBoardStatus Status => WardBoardStatusRules.Get(Capacity, Occupied, CanPut);

    public string StatusText => WardBoardStatusRules.Text(Status);

    public string StatusClass => WardBoardStatusRules.CssClass(Status);
}

public sealed class WardBoardPatient
{
    public string Male { get; init; } = string.Empty;

    public string AgeText { get; init; } = string.Empty;

    /// <summary>Код МКБ из базы (может быть пустым у исторических записей).</summary>
    public string MkbCode { get; init; } = string.Empty;

    /// <summary>Свободный текст диагноза из базы — только для добора кода, на экран не выводится.</summary>
    public string Diagnos { get; init; } = string.Empty;

    /// <summary>
    /// Код МКБ для показа: <see cref="MkbCode"/>, а при его отсутствии — код, выведенный
    /// из исторического текста <see cref="Diagnos"/>; «—», если кода нет вообще.
    /// </summary>
    public string DisplayCode => PatientDiagnosis.CodeFor(MkbCode, Diagnos) ?? "—";

    public DateTime HospitalisationDate { get; init; }

    /// <summary>Сыпь.</summary>
    public bool HasRash { get; init; }

    /// <summary>Риск ВБИ.</summary>
    public bool HasCareRisk { get; init; }

    /// <summary>«От главного» (в модели поле называется IsUntochable).</summary>
    public bool IsUntochable { get; init; }

    public bool HasFlags => HasRash || HasCareRisk || IsUntochable;
}

public static class PatientAge
{
    private static readonly Regex AgeRegex = new(
        @"(\d+)\s*(г|год|л|лет|мес|дн|день|дней)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Format(Patient patient) =>
        Format(patient.sAge, patient.Age, patient.AgeMonts);

    /// <summary>
    /// Возраст пациента в полных месяцах — для раскладки порционника по возрастным
    /// строкам. Основной источник — строка <c>sAge</c> («1 мес.», «2 г.»), потому что
    /// поля <c>Age</c>/<c>AgeMonts</c> в текущей БД не заполнены. <c>false</c> — возраст
    /// не удалось разобрать.
    /// </summary>
    public static bool TryGetTotalMonths(Patient patient, out int months)
    {
        months = 0;

        var text = (patient.sAge ?? string.Empty).Trim();
        if (text.Length > 0)
        {
            var match = AgeRegex.Match(text);
            if (match.Success)
            {
                var value = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var unit = match.Groups[2].Value;

                if (unit.StartsWith("мес", StringComparison.OrdinalIgnoreCase))
                {
                    months = value;
                }
                else if (unit.StartsWith("д", StringComparison.OrdinalIgnoreCase))
                {
                    months = 0;
                }
                else
                {
                    months = value * 12;
                }

                return true;
            }

            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
            {
                months = Math.Max(numeric, 0) * 12;
                return true;
            }
        }

        if (patient.AgeMonts is > 0)
        {
            months = patient.AgeMonts.Value;
            return true;
        }

        if (patient.Age > 0)
        {
            months = patient.Age * 12;
            return true;
        }

        return false;
    }

    public static string Format(string? sAge, int age, int? ageMonths)
    {
        var text = (sAge ?? string.Empty).Trim();

        if (text.Length > 0)
        {
            var match = AgeRegex.Match(text);
            if (match.Success)
            {
                return FormatNumber(
                    int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                    match.Groups[2].Value,
                    age,
                    ageMonths);
            }

            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
            {
                return numeric > 0 ? $"{numeric} г." : FromFields(age, ageMonths);
            }

            return text;
        }

        return FromFields(age, ageMonths);
    }

    private static string FormatNumber(int value, string unit, int age, int? ageMonths)
    {
        if (unit.StartsWith("мес", StringComparison.OrdinalIgnoreCase))
        {
            return $"{value} мес.";
        }

        if (unit.StartsWith("д", StringComparison.OrdinalIgnoreCase))
        {
            return $"{value} дн.";
        }

        return value > 0 ? $"{value} г." : FromFields(age, ageMonths);
    }

    private static string FromFields(int age, int? ageMonths)
    {
        if (ageMonths is > 0)
        {
            return $"{ageMonths} мес.";
        }

        return age > 0 ? $"{age} г." : "0 дн.";
    }
}
