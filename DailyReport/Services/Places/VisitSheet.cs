using System.Globalization;
using DailyReport.Models.WardsModels;

namespace DailyReport.Services.Places;

/// <summary>Строка печатного «Листа посещения».</summary>
public sealed class VisitSheetRow
{
    public string Ward { get; init; } = string.Empty;

    /// <summary>
    /// Полное нормализованное имя палаты/бокса без сокращения до 4 символов
    /// (для экранных списков и снимка КПП; в печатном бланке используется
    /// укороченный <see cref="Ward"/>).
    /// </summary>
    public string WardName { get; init; } = string.Empty;

    /// <summary>Номер койки пациента (для пустого места палаты — пусто).</summary>
    public string Bed { get; init; } = string.Empty;

    /// <summary>Код транспортабельности из БД (для пустого места палаты — пусто).</summary>
    public string TransportabilityCode { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Age { get; init; } = string.Empty;

    /// <summary>Текст посещений: «разрешены», «смена ухаживающего»; у запрета — пусто.</summary>
    public string Visit { get; init; } = string.Empty;

    /// <summary>«запрещено», если выход запрещён; иначе пусто.</summary>
    public string Leave { get; init; } = string.Empty;

    /// <summary>Свободное место бокса: пациента нет, печатается пустая строка.</summary>
    public bool IsEmpty => Name.Length == 0;
}

/// <summary>
/// «Лист посещения больных»: ВСЕ пациенты отделения, кроме особого бокса 777,
/// сгруппированные по боксам. В каждом боксе столько строк, сколько в нём мест
/// (но не меньше числа фактических пациентов): свободные места печатаются
/// пустыми строками. Раскладка — одна таблица на всю ширину A4; браузер сам
/// переносит её на следующий лист и повторяет шапку.
/// </summary>
public static class VisitSheetBuilder
{
    /// <summary>
    /// Особый бокс: есть почти во всех отделениях, показан на экране, но в печатные
    /// формы автоматически НЕ попадает. Для каждого нового документа включать его
    /// или нет — отдельное решение пользователя. В «Лист посещения» и «Список
    /// пациентов» не входит ни сам бокс, ни его пациенты (решения 06.12.2026
    /// и 11.12.2026).
    ///
    /// Смысл бокса 777: в нём числятся пациенты, на которых заведены истории
    /// болезни, но физически в стационаре их нет. В документальном учёте они есть
    /// (например, в порционнике для буфета), а в фактическом — нет. «Список
    /// пациентов» — лист фактического учёта, поэтому этот бокс в нём не печатается.
    /// </summary>
    public const string SpecialWardNumber = "777";

    public static IReadOnlyList<VisitSheetRow> Build(
        IEnumerable<Ward> wards,
        IEnumerable<Patient> patients)
    {
        var allPatients = patients.ToList();

        // 777 — особый бокс: на экране показывается, в печать не идёт.
        var printable = allPatients
            .Where(patient => !IsSpecialWard(patient.WardNumber))
            .ToList();

        var patientsByWard = printable
            .GroupBy(patient => NormalizeWardNumber(patient.WardNumber), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var boxes = new List<Box>();
        var knownNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ward in wards)
        {
            var number = NormalizeWardNumber(ward.Number);

            if (IsSpecialWard(number))
            {
                continue;
            }

            // Дубль номера в справочнике не должен печатать бокс дважды.
            if (!knownNumbers.Add(number))
            {
                continue;
            }

            patientsByWard.TryGetValue(number, out var wardPatients);
            wardPatients ??= new List<Patient>();

            boxes.Add(new Box(
                number,
                Math.Max(ward.Capacity, wardPatients.Count),
                wardPatients));
        }

        // Боксы, которых нет в справочнике (дополнительные места с «техбуквенной»
        // нумерацией и т. п.), печатаются по факту: строк столько, сколько пациентов.
        // Сюда же попадает группа с пустым номером — «не распределено» (в конце).
        foreach (var group in patientsByWard)
        {
            if (knownNumbers.Contains(group.Key))
            {
                continue;
            }

            boxes.Add(new Box(group.Key, group.Value.Count, group.Value));
        }

        boxes.Sort((left, right) => CompareBoxes(left.Number, right.Number));

        var rows = new List<VisitSheetRow>();

        foreach (var box in boxes)
        {
            var wardLabel = WardLabel(box.Number);
            var wardName = WardName(box.Number);
            var boxPatients = box.Patients
                .OrderBy(patient => (patient.Name ?? string.Empty).Trim(), StringComparer.CurrentCulture)
                .ThenBy(patient => patient.Id)
                .ToList();

            for (var index = 0; index < box.RowCount; index++)
            {
                if (index < boxPatients.Count)
                {
                    var patient = boxPatients[index];

                    rows.Add(new VisitSheetRow
                    {
                        Ward = wardLabel,
                        WardName = wardName,
                        Bed = (patient.BedNumber ?? string.Empty).Trim(),
                        TransportabilityCode = (patient.Transportability ?? string.Empty).Trim(),
                        Name = (patient.Name ?? string.Empty).Trim(),
                        Age = PatientAge.Format(patient),
                        Visit = PatientVisitCatalog.SheetText(patient.Visit),
                        Leave = patient.CanLeave ? string.Empty : "запрещено"
                    });
                }
                else
                {
                    // Свободное место: номер бокса остаётся, остальные клетки пустые.
                    rows.Add(new VisitSheetRow { Ward = wardLabel, WardName = wardName });
                }
            }
        }

        return rows;
    }

    /// <summary>Этот номер — особый бокс, который не печатается автоматически.</summary>
    public static bool IsSpecialWard(string? wardNumber) =>
        string.Equals(NormalizeWardNumber(wardNumber), SpecialWardNumber, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Номер бокса без служебного префикса «бокс»/«палата» (витрина отдаёт
    /// уже число, но старые/ручные записи могут содержать «Бокс 12»).
    /// </summary>
    internal static string NormalizeWardNumber(string? wardNumber)
    {
        var text = (wardNumber ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        foreach (var prefix in new[] { "бокс", "палата" })
        {
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = text[prefix.Length..].TrimStart(' ', '\u00A0', '.', '-', '№');

            if (rest.Length > 0)
            {
                return rest;
            }
        }

        return text;
    }

    /// <summary>
    /// Номер бокса в колонку 3–4 знака: числа как есть, нестандартное имя
    /// обрезается до первых четырёх символов, без бокса — «Н».
    /// </summary>
    public static string WardLabel(string? wardNumber)
    {
        var text = NormalizeWardNumber(wardNumber);

        if (text.Length == 0)
        {
            return "Н";
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return text;
        }

        return text.Length <= 4 ? text : text[..4];
    }

    /// <summary>
    /// Полное имя палаты/бокса: числовой номер как есть, нечисловое имя
    /// («Рем зал») — целиком, без места — «Н».
    /// </summary>
    public static string WardName(string? wardNumber)
    {
        var text = NormalizeWardNumber(wardNumber);
        return text.Length == 0 ? "Н" : text;
    }

    private static int CompareBoxes(string? left, string? right)
    {
        var leftSort = WardSort(left);
        var rightSort = WardSort(right);

        var result = leftSort.Group.CompareTo(rightSort.Group);
        if (result != 0)
        {
            return result;
        }

        result = leftSort.Number.CompareTo(rightSort.Number);
        if (result != 0)
        {
            return result;
        }

        return string.Compare(leftSort.Text, rightSort.Text, StringComparison.CurrentCulture);
    }

    /// <summary>
    /// Ключ порядка: 0 — числовые боксы по возрастанию числа, 1 — именованные
    /// по алфавиту, 2 — пациенты без места в самом конце. Общий для печатных
    /// документов отделения.
    /// </summary>
    internal static (int Group, int Number, string Text) WardSort(string? wardNumber)
    {
        var text = NormalizeWardNumber(wardNumber);

        if (text.Length == 0)
        {
            return (2, 0, string.Empty);
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return (0, number, text);
        }

        return (1, 0, text);
    }

    private sealed record Box(string Number, int RowCount, List<Patient> Patients);
}
