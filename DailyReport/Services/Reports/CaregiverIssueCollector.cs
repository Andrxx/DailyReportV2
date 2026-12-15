using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Places;

namespace DailyReport.Services.Reports
{
    /// <summary>
    /// Диагностика ухаживающих для порционника: находит ухаживающих, для которых
    /// ни у одного ребёнка в отделении не отмечен патронаж. Расчёт порционника
    /// не меняется — это только предупреждение.
    ///
    /// Связь идёт по личности ухаживающего (id, затем ФИО), а не по фамилиям
    /// детей: у братьев фамилии могут различаться, а мать одна.
    /// </summary>
    public static class CaregiverIssueCollector
    {
        /// <summary>
        /// Ухаживающие без учтённого патронажа. Одна запись — один ухаживающий.
        /// Учитываются только дети младше 4 лет и пациенты со статусом
        /// «нуждается в уходе»: для остальных патронаж не обязателен.
        /// </summary>
        public static IReadOnlyList<PortionIssueCaregiver> Collect(
            IReadOnlyList<Patient> patients,
            PatientStatusCatalog statuses)
        {
            var coveredIds = new HashSet<int>();
            var coveredNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (var patient in patients)
            {
                if (!patient.HasPatronage)
                {
                    continue;
                }

                if (patient.CaregiverClientId is int coveredId)
                {
                    coveredIds.Add(coveredId);
                }

                var coveredName = NormalizeCaregiverName(patient.CaregiverName);
                if (coveredName.Length > 0)
                {
                    coveredNames.Add(coveredName);
                }
            }

            var groups = new Dictionary<string, CaregiverGroup>(StringComparer.Ordinal);

            foreach (var patient in patients)
            {
                if (!patient.HasCaregiver || patient.HasPatronage)
                {
                    continue;
                }

                var ageKnown = PatientAge.TryGetTotalMonths(patient, out var months);
                var eligible = (ageKnown && months < PortionSheetBuilder.CaregiverMaxAgeMonths)
                    || statuses.HasPortion(patient.StatusCodes, PatientStatusPortion.Caregiver);

                // Взрослому без статуса «нуждается в уходе» патронаж не обязателен:
                // ухаживающий может быть, но питание ему не положено.
                if (!eligible)
                {
                    continue;
                }

                var name = NormalizeCaregiverName(patient.CaregiverName);
                var hasIdentity = patient.CaregiverClientId is not null || name.Length > 0;

                // Витрина не дала личность ухаживающего (старые записи до
                // обновления). Сравнить «этот же ухаживающий уже учтён?» нельзя,
                // поэтому не выдаём ложное «ухаживающий потерян». Такое состояние
                // покрывает замечание mart_stale.
                if (!hasIdentity)
                {
                    continue;
                }

                var covered = (patient.CaregiverClientId is int caregiverId
                        && coveredIds.Contains(caregiverId))
                    || (name.Length > 0 && coveredNames.Contains(name));

                if (covered)
                {
                    continue;
                }

                var key = patient.CaregiverClientId is int id
                    ? $"id:{id}"
                    : $"name:{name}";

                if (!groups.TryGetValue(key, out var group))
                {
                    group = new CaregiverGroup(patient.CaregiverName, new List<Patient>());
                    groups[key] = group;
                }

                group.Patients.Add(patient);
            }

            return groups.Values
                .OrderBy(group => group.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .Select(group => new PortionIssueCaregiver
                {
                    CaregiverName = (group.Name ?? string.Empty).Trim(),
                    Missing = new[] { PortionIssueCodes.Patronage },
                    Children = group.Patients
                        .OrderBy(patient => patient.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(patient => new PortionIssueChild
                        {
                            Name = (patient.Name ?? string.Empty).Trim(),
                            Department = patient.Department,
                            Ward = (patient.WardNumber ?? string.Empty).Trim()
                        })
                        .ToList()
                })
                .ToList();
        }

        /// <summary>Ключ сравнения ухаживающих по ФИО: регистр и лишние пробелы не важны.</summary>
        private static string NormalizeCaregiverName(string? name) =>
            string.IsNullOrWhiteSpace(name)
                ? string.Empty
                : string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .ToLowerInvariant();

        private sealed class CaregiverGroup
        {
            public CaregiverGroup(string? name, List<Patient> patients)
            {
                Name = name;
                Patients = patients;
            }

            public string? Name { get; }

            public List<Patient> Patients { get; }
        }
    }
}
