using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DailyReport.Models;
using DailyReport.Models.WardsModels;
using DailyReport.Services.Places;
using DailyReport.Services.Reporting;
using DailyReport.Services.Transportability;
using Microsoft.EntityFrameworkCore;

namespace DailyReport.Services.Kpp;

/// <summary>
/// Собирает текущий снимок «Листа посещений» для КПП из нашей БД.
/// Использует те же правила, что печатный документ отделения
/// (<see cref="VisitSheetBuilder"/>): все пациенты отделений, участвующих в
/// размещении по палатам, кроме особого бокса 777; все палаты, включая пустые
/// места. В снимке пациенты сгруппированы по отделениям и палатам, внутри
/// палаты отсортированы по койкам; ухаживающие собраны отдельно по палатам,
/// добавлены транспортабельность полным словом и сводные количества.
/// </summary>
public sealed class KppVisitSheetService
{
    private static readonly JsonSerializerOptions VersionJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Regex BedNumberRegex = new(
        @"^\s*(\d+)",
        RegexOptions.Compiled);

    private readonly ApplicationContext _context;
    private readonly ReportingCalendar _calendar;
    private readonly TransportabilityCatalog _transportability;

    public KppVisitSheetService(
        ApplicationContext context,
        ReportingCalendar calendar,
        TransportabilityCatalog transportability)
    {
        _context = context;
        _calendar = calendar;
        _transportability = transportability;
    }

    /// <summary>
    /// Формирует актуальный снимок по данным нашей БД. Снимок собирается заново
    /// на каждый запрос (история не хранится). Включены все палаты и пустые
    /// места палат как в печатном «Листе посещения», номера коек пациентов,
    /// транспортабельность полным словом и ухаживающие с указанием палаты.
    /// </summary>
    public async Task<KppVisitSheetSnapshot> BuildAsync(CancellationToken cancellationToken = default)
    {
        var reportDate = _calendar.Today;
        var dataAt = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _calendar.TimeZone);

        var departments = await _context.Departments
            .AsNoTracking()
            .Include(department => department.Settings)
            .Where(department => department.Settings != null && department.Settings.ShowOnWards)
            .OrderBy(department => department.ShowOrder)
            .ThenBy(department => department.Id)
            .ToListAsync(cancellationToken);

        var departmentIds = departments.Select(department => department.Id).ToList();

        var wards = await _context.Wards
            .AsNoTracking()
            .Where(ward => departmentIds.Contains(ward.Department))
            .ToListAsync(cancellationToken);

        var patients = await _context.Patients
            .AsNoTracking()
            .Where(patient => departmentIds.Contains(patient.Department))
            .ToListAsync(cancellationToken);

        var sections = new List<KppVisitSheetDepartment>();
        var globalPatientCount = 0;
        var globalCaregivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var department in departments)
        {
            var departmentWards = wards
                .Where(ward => ward.Department == department.Id)
                .ToList();

            var departmentPatients = patients
                .Where(patient => patient.Department == department.Id)
                .ToList();

            var sheetRows = VisitSheetBuilder.Build(departmentWards, departmentPatients);
            var caregiversByWard = BuildCaregiversByWard(departmentPatients);
            var departmentCaregivers = CollectCaregiverIdentities(departmentPatients);

            var wardGroups = new List<WardGroup>();

            foreach (var row in sheetRows)
            {
                var group = wardGroups.FirstOrDefault(item =>
                    string.Equals(item.Ward, row.WardName, StringComparison.OrdinalIgnoreCase));

                if (group is null)
                {
                    group = new WardGroup(row.WardName);
                    wardGroups.Add(group);
                }

                group.Rows.Add(row);
            }

            var wardSections = new List<KppVisitSheetWard>(wardGroups.Count);
            var departmentPatientCount = 0;

            foreach (var group in wardGroups)
            {
                var patientsInWard = group.Rows
                    .Where(row => !row.IsEmpty)
                    .OrderBy(row => BedSortKey(row.Bed).Group)
                    .ThenBy(row => BedSortKey(row.Bed).Number)
                    .ThenBy(row => BedSortKey(row.Bed).Text, StringComparer.CurrentCulture)
                    .ThenBy(row => row.Name, StringComparer.CurrentCulture)
                    .ToList();

                var patientRows = patientsInWard
                    .Select(row => new KppVisitSheetPatient
                    {
                        Bed = row.Bed,
                        Name = row.Name,
                        Age = row.Age,
                        Transportability = TransportabilityText(row.TransportabilityCode),
                        Visit = row.Visit,
                        Leave = row.Leave
                    })
                    .ToList();

                // Свободные места палат остаются пустыми строками в конце палаты.
                for (var index = patientsInWard.Count; index < group.Rows.Count; index++)
                {
                    patientRows.Add(new KppVisitSheetPatient());
                }

                var caregiverNames = caregiversByWard.TryGetValue(group.Ward, out var names)
                    ? names
                    : new List<string>();

                var caregivers = caregiverNames
                    .Select(name => new KppVisitSheetCaregiver { Name = name })
                    .ToList();

                departmentPatientCount += patientsInWard.Count;

                wardSections.Add(new KppVisitSheetWard
                {
                    Ward = group.Ward,
                    Counts = new KppVisitSheetCounts
                    {
                        PatientCount = patientsInWard.Count,
                        CaregiverCount = caregivers.Count,
                        TotalPeople = patientsInWard.Count + caregivers.Count
                    },
                    Patients = patientRows,
                    Caregivers = caregivers
                });
            }

            if (wardSections.Count == 0 && departmentCaregivers.Count == 0)
            {
                continue;
            }

            globalPatientCount += departmentPatientCount;
            globalCaregivers.UnionWith(departmentCaregivers);

            sections.Add(new KppVisitSheetDepartment
            {
                DepartmentId = department.Id,
                DepartmentName = (department.Name ?? string.Empty).Trim(),
                Counts = new KppVisitSheetCounts
                {
                    PatientCount = departmentPatientCount,
                    CaregiverCount = departmentCaregivers.Count,
                    TotalPeople = departmentPatientCount + departmentCaregivers.Count
                },
                Wards = wardSections
            });
        }

        var version = ComputeVersion(reportDate, sections);

        return new KppVisitSheetSnapshot
        {
            Version = version,
            DataAt = dataAt,
            ReportDate = reportDate,
            Title = $"Лист посещения больных на {reportDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}",
            Counts = new KppVisitSheetCounts
            {
                PatientCount = globalPatientCount,
                CaregiverCount = globalCaregivers.Count,
                TotalPeople = globalPatientCount + globalCaregivers.Count
            },
            Departments = sections
        };
    }

    /// <summary>
    /// Ухаживающие по палатам: ФИО и палата. Пациенты особого бокса 777 не
    /// участвуют; повтор одного ухаживающего за несколькими детьми в той же
    /// палате схлопывается по <c>CaregiverClientId</c>, при отсутствии id — по
    /// нормализованному ФИО.
    /// </summary>
    private static Dictionary<string, List<string>> BuildCaregiversByWard(
        IReadOnlyList<Patient> departmentPatients)
    {
        var groups = new Dictionary<string, Dictionary<string, string>>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var patient in departmentPatients)
        {
            if (VisitSheetBuilder.IsSpecialWard(patient.WardNumber))
            {
                continue;
            }

            var name = (patient.CaregiverName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            var wardName = VisitSheetBuilder.WardName(patient.WardNumber);
            if (!groups.TryGetValue(wardName, out var byIdentity))
            {
                byIdentity = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                groups[wardName] = byIdentity;
            }

            var identity = CaregiverIdentity(patient, name);
            if (!byIdentity.TryGetValue(identity, out var existing)
                || string.Compare(name, existing, StringComparison.CurrentCulture) < 0)
            {
                byIdentity[identity] = name;
            }
        }

        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ward, byIdentity) in groups)
        {
            result[ward] = byIdentity.Values
                .OrderBy(name => name, StringComparer.CurrentCulture)
                .ToList();
        }

        return result;
    }

    /// <summary>Уникальные ухаживающие отделения (для сводного количества).</summary>
    private static HashSet<string> CollectCaregiverIdentities(
        IReadOnlyList<Patient> departmentPatients)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var patient in departmentPatients)
        {
            if (VisitSheetBuilder.IsSpecialWard(patient.WardNumber))
            {
                continue;
            }

            var name = (patient.CaregiverName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            result.Add(CaregiverIdentity(patient, name));
        }

        return result;
    }

    private static string CaregiverIdentity(Patient patient, string name) =>
        patient.CaregiverClientId is int clientId
            ? $"id:{clientId}"
            : $"name:{NormalizeCaregiverName(name).ToUpperInvariant()}";

    private static string NormalizeCaregiverName(string name) =>
        string.Join(
            ' ',
            name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private string TransportabilityText(string? code) =>
        _transportability.TryNormalize(code, out var normalized)
            ? _transportability.Label(normalized)
            : _transportability.EmptyLabel;

    /// <summary>
    /// Ключ порядка коек: сначала числовые номера по возрастанию, затем
    /// нечисловые подписи («кроватка», «кювез») по тексту, затем без койки.
    /// </summary>
    private static (int Group, int Number, string Text) BedSortKey(string? bed)
    {
        var text = (bed ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return (2, 0, string.Empty);
        }

        var match = BedNumberRegex.Match(text);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var number))
        {
            return (0, number, text);
        }

        return (1, 0, text);
    }

    /// <summary>
    /// Версия содержимого: SHA-256 от зафиксированных данных (без времени
    /// формирования). Одинаковые данные дают одинаковую версию.
    /// </summary>
    private static string ComputeVersion(
        DateOnly reportDate,
        IReadOnlyList<KppVisitSheetDepartment> departments)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                reportDate,
                departments
            },
            VersionJsonOptions);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private sealed class WardGroup
    {
        public WardGroup(string ward)
        {
            Ward = ward;
        }

        public string Ward { get; }

        public List<VisitSheetRow> Rows { get; } = new();
    }
}
