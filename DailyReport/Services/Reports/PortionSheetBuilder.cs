using DailyReport.Models.Reports;
using DailyReport.Models.WardsModels;
using DailyReport.Services.PatientStatuses;
using DailyReport.Services.Places;

namespace DailyReport.Services.Reports
{
    /// <summary>
    /// Расчёт печатного порционника (форма № 1-84) по пациентам отделения.
    ///
    /// Правила:
    /// - блок строк задаёт <see cref="Patient.FundingType"/>: ОМС / бюджет / платно;
    /// - внутри блока строка — по возрасту, колонка — по диете;
    /// - взрослые (18+) и дети старше года попадают в свою возрастную строку;
    /// - дети до года распределяются по колонкам-возрастам: до 6 мес. — «0-6мес»,
    ///   6–12 мес. — «6-12мес», а при безмолочной диете — «6-12 мес б/м»;
    /// - «Всего:» — сумма трёх блоков; «Кол-во больных» — только пациенты;
    /// - ухаживающий получает порцию ОВД в блоке финансирования пациента только
    ///   при заполненном патронаже (<see cref="Patient.HasPatronage"/>); возраст,
    ///   статус «нуждается в уходе» и <see cref="Patient.HasCaregiver"/> не
    ///   учитываются. Старый расчёт (<see cref="CaregiverGetsMeal"/>) оставлен
    ///   устаревшим фоллбэком;
    ///   в «Кол-во больных» и возрастные строки ухаживающий не входит;
    /// - статус с эффектом <see cref="PatientStatusPortion.Military"/> в платном блоке
    ///   относит пациента к отдельной строке «В т.ч. военные» вместо строки
    ///   взрослых или детей; военнослужащие есть только в платном блоке и считаются
    ///   отдельно от взрослых, отдельно от детей. Их порция входит в «Всего платно» и
    ///   «Всего» один раз, отдельной строкой-подытогом она не дублируется;
    /// - ухаживающий входит в «Всего…» и в «Кол-во больных» этих строк; в возрастные
    ///   строки и «В т.ч. взрослые/дети» не входит;
    /// - пациенты без диеты, финансирования или с неразборчивым возрастом пропускаются,
    ///   печать при этом блокируется на уровне страницы.
    /// </summary>
    public static class PortionSheetBuilder
    {
        /// <summary>
        /// Граница учётных суток порционника — 06:00. Отличается от сводки, где
        /// отсечка 07:00 оставлена как лаг на исправление ошибок. Порционнику лаг
        /// не нужен: документ на следующие сутки должен быть готов к 06:00.
        /// </summary>
        public static readonly TimeOnly DayCutoff = new(6, 0);

        /// <summary>
        /// До 4 лет ухаживающему порция положена по одному признаку `HasCaregiver`;
        /// с 4 лет нужен ещё статус с эффектом Caregiver. Используется только
        /// устаревшим <see cref="CaregiverGetsMeal"/>; актуальное правило — патронаж.
        /// Значение — в месяцах.
        /// </summary>
        public const int CaregiverMaxAgeMonths = 4 * 12;

        private enum AgeGroup
        {
            Adult,
            Age0To6,
            Age6To12,
            Age1To3,
            Age3To7,
            Age7To11,
            Age11To18
        }

        /// <summary>
        /// Актуальное правило (12.12.2026): ухаживающему питание положено только
        /// при заполненном патронаже (<see cref="Patient.HasPatronage"/>). Возраст,
        /// статус «нуждается в уходе» и признак <see cref="Patient.HasCaregiver"/>
        /// игнорируются. Финансирование — блок порционника: без него пациент не
        /// попадает в бланк вовсе.
        /// </summary>
        public static bool PatronageGetsMeal(Patient patient)
            => patient.HasPatronage && patient.FundingType is not null;

        /// <summary>
        /// Устаревший расчёт ухаживающего (до 12.12.2026): <c>HasCaregiver</c> +
        /// возраст младше 4 лет либо статус с эффектом
        /// <see cref="PatientStatusPortion.Caregiver"/>. Оставлен как возможный
        /// фоллбэк; в актуальном расчёте не используется — см.
        /// <see cref="PatronageGetsMeal"/>.
        /// </summary>
        [Obsolete("Устаревший расчёт ухаживающего (HasCaregiver + возраст/статус). " +
                  "Оставлен как фоллбэк; актуально PatronageGetsMeal.")]
        public static bool CaregiverGetsMeal(Patient patient, PatientStatusCatalog statuses)
        {
            if (!patient.HasCaregiver || patient.FundingType is null)
            {
                return false;
            }

            if (PatientAge.TryGetTotalMonths(patient, out var months)
                && months < CaregiverMaxAgeMonths)
            {
                return true;
            }

            return statuses.HasPortion(patient.StatusCodes, PatientStatusPortion.Caregiver);
        }

        public static PortionSheetData Build(
            IReadOnlyList<Patient> patients,
            PatientStatusCatalog statuses)
        {
            var data = new PortionSheetData();

            // Расшифровка зондового питания: статус probe_feeding + диета пациента.
            // Эти пациенты остаются в основной таблице по своей диете; строка под
            // таблицей показывает пищеблоку, сколько из них кормят через зонд.
            var probeCounts = new Dictionary<PatientDiet, int>();
            foreach (var patient in patients)
            {
                if (!IsProbeFeeding(patient) || patient.Diet is not { } probeDiet)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(PatientDietCatalog.Label(probeDiet)))
                {
                    continue;
                }

                probeCounts[probeDiet] = probeCounts.TryGetValue(probeDiet, out var count)
                    ? count + 1
                    : 1;
            }

            foreach (var diet in PatientDietCatalog.All)
            {
                if (probeCounts.TryGetValue(diet, out var count) && count > 0)
                {
                    data.ProbeDiets.Add(new PortionProbeDietCount
                    {
                        Label = PatientDietCatalog.Label(diet),
                        Count = count
                    });
                }
            }

            foreach (var patient in patients)
            {
                if (patient.FundingType is not { } funding)
                {
                    continue;
                }

                var hasAge = PatientAge.TryGetTotalMonths(patient, out var months);

                // Ухаживающий получает ОВД в блоке финансирования пациента независимо
                // от диеты самого пациента. Актуальное правило — только патронаж.
                if (PatronageGetsMeal(patient))
                {
                    AddCaregiver(data, funding);
                }

                if (patient.Diet is not { } diet)
                {
                    continue;
                }

                if (!hasAge)
                {
                    continue;
                }

                var group = Classify(months);
                var column = DietColumn(diet, group);
                if (column is null)
                {
                    continue;
                }

                // Военнослужащие — отдельная строка только платного блока:
                // пациент считается в ней вместо взрослых/детей.
                var military = funding == FundingType.Paid
                    && statuses.HasPortion(patient.StatusCodes, PatientStatusPortion.Military);

                Add(data, funding, group, column.Value, military);
            }

            return data;
        }

        private static AgeGroup Classify(int months)
        {
            if (months < 6)
            {
                return AgeGroup.Age0To6;
            }

            if (months < 12)
            {
                return AgeGroup.Age6To12;
            }

            var years = months / 12;

            if (years < 3)
            {
                return AgeGroup.Age1To3;
            }

            if (years < 7)
            {
                return AgeGroup.Age3To7;
            }

            if (years < 11)
            {
                return AgeGroup.Age7To11;
            }

            if (years < 18)
            {
                return AgeGroup.Age11To18;
            }

            return AgeGroup.Adult;
        }

        /// <summary>
        /// Колонка диеты. У детей до года колонку задаёт возраст, а не выбранная диета:
        /// до 6 мес. — «0-6мес», 6–12 мес. — «6-12мес» / «6-12 мес б/м» (безмолочная).
        /// </summary>
        private static int? DietColumn(PatientDiet diet, AgeGroup group)
        {
            if (group == AgeGroup.Age0To6)
            {
                return PortionSheetLayout.DietAge0To6;
            }

            if (group == AgeGroup.Age6To12)
            {
                return diet is PatientDiet.Vbd9Bm or PatientDiet.ShdBm
                    ? PortionSheetLayout.DietAge6To12Bm
                    : PortionSheetLayout.DietAge6To12;
            }

            return diet switch
            {
                PatientDiet.Ovd => PortionSheetLayout.DietOvd,
                PatientDiet.Vbd9 => PortionSheetLayout.DietVbd9,
                PatientDiet.Vbd9Bm => PortionSheetLayout.DietVbd9Bm,
                PatientDiet.Shd => PortionSheetLayout.DietShd,
                PatientDiet.ShdBm => PortionSheetLayout.DietShdBm,
                _ => null
            };
        }

        private static void Add(
            PortionSheetData data,
            FundingType funding,
            AgeGroup group,
            int column,
            bool military)
        {
            var totalRow = TotalRow(funding);
            if (totalRow < 0)
            {
                return;
            }

            // «Всего:» — сумма трёх блоков, поэтому пишем и в общую строку.
            // «Всего платно» тоже равно сумме категорий: каждый пациент
            // учитывается в строке блока ровно один раз.
            Increment(data, PortionSheetLayout.Total, column);
            Increment(data, totalRow, column);

            // Военнослужащие — отдельная категория платного блока, не взрослые
            // и не дети: строка «В т.ч. военные» уже входит в «Всего платно».
            if (military)
            {
                if (funding == FundingType.Paid)
                {
                    Increment(data, PortionSheetLayout.PaidMilitary, column);
                }

                return;
            }

            if (group == AgeGroup.Adult)
            {
                var adultsRow = funding switch
                {
                    FundingType.Oms => PortionSheetLayout.OmsAdults,
                    FundingType.Budget => PortionSheetLayout.BudgetAdults,
                    _ => PortionSheetLayout.PaidAdults
                };
                Increment(data, adultsRow, column);
                return;
            }

            var childrenRow = funding switch
            {
                FundingType.Oms => PortionSheetLayout.OmsChildren,
                FundingType.Budget => PortionSheetLayout.BudgetChildren,
                _ => PortionSheetLayout.PaidChildren
            };
            Increment(data, childrenRow, column);

            var ageRow = AgeRow(funding, group);
            if (ageRow >= 0)
            {
                Increment(data, ageRow, column);
            }
        }

        /// <summary>
        /// Порция ухаживающего (только при патронаже): всегда ОВД, в блоке
        /// финансирования пациента. Входит в «Всего…» блока и в строку
        /// «Ухаживающие», а также в «Кол-во больных» этих итоговых строк;
        /// в возрастные строки и «В т.ч. взрослые/дети» не входит.
        /// </summary>
        private static void AddCaregiver(PortionSheetData data, FundingType funding)
        {
            var totalRow = TotalRow(funding);
            var caregiverRow = CaregiverRow(funding);
            if (totalRow < 0 || caregiverRow < 0)
            {
                return;
            }

            data.DietCounts[PortionSheetLayout.Total, PortionSheetLayout.DietOvd]++;
            data.DietCounts[totalRow, PortionSheetLayout.DietOvd]++;
            data.DietCounts[caregiverRow, PortionSheetLayout.DietOvd]++;

            // Ухаживающий — это дополнительная порция/человек в общем количестве:
            // строки «Всего» и «Всего …» теперь считают и его. Возрастные строки
            // остаются только по пациентам.
            data.PatientCounts[PortionSheetLayout.Total]++;
            data.PatientCounts[totalRow]++;
            data.PatientCounts[caregiverRow]++;
        }

        private static int TotalRow(FundingType funding) => funding switch
        {
            FundingType.Oms => PortionSheetLayout.OmsTotal,
            FundingType.Budget => PortionSheetLayout.BudgetTotal,
            FundingType.Paid => PortionSheetLayout.PaidTotal,
            _ => -1
        };

        private static int CaregiverRow(FundingType funding) => funding switch
        {
            FundingType.Oms => PortionSheetLayout.OmsCaregivers,
            FundingType.Budget => PortionSheetLayout.BudgetCaregivers,
            FundingType.Paid => PortionSheetLayout.PaidCaregivers,
            _ => -1
        };

        /// <summary>
        /// Возрастная строка блока: во всех трёх блоках (ОМС, бюджет, платно)
        /// шесть одинаковых групп детей.
        /// </summary>
        private static int AgeRow(FundingType funding, AgeGroup group)
        {
            var rows = funding switch
            {
                FundingType.Oms => (Age0To6: PortionSheetLayout.OmsAge0To6,
                    Age6To12: PortionSheetLayout.OmsAge6To12,
                    Age1To3: PortionSheetLayout.OmsAge1To3,
                    Age3To7: PortionSheetLayout.OmsAge3To7,
                    Age7To11: PortionSheetLayout.OmsAge7To11,
                    Age11To18: PortionSheetLayout.OmsAge11To18),
                FundingType.Budget => (Age0To6: PortionSheetLayout.BudgetAge0To6,
                    Age6To12: PortionSheetLayout.BudgetAge6To12,
                    Age1To3: PortionSheetLayout.BudgetAge1To3,
                    Age3To7: PortionSheetLayout.BudgetAge3To7,
                    Age7To11: PortionSheetLayout.BudgetAge7To11,
                    Age11To18: PortionSheetLayout.BudgetAge11To18),
                _ => (Age0To6: PortionSheetLayout.PaidAge0To6,
                    Age6To12: PortionSheetLayout.PaidAge6To12,
                    Age1To3: PortionSheetLayout.PaidAge1To3,
                    Age3To7: PortionSheetLayout.PaidAge3To7,
                    Age7To11: PortionSheetLayout.PaidAge7To11,
                    Age11To18: PortionSheetLayout.PaidAge11To18)
            };

            return group switch
            {
                AgeGroup.Age0To6 => rows.Age0To6,
                AgeGroup.Age6To12 => rows.Age6To12,
                AgeGroup.Age1To3 => rows.Age1To3,
                AgeGroup.Age3To7 => rows.Age3To7,
                AgeGroup.Age7To11 => rows.Age7To11,
                AgeGroup.Age11To18 => rows.Age11To18,
                _ => -1
            };
        }

        private static void Increment(PortionSheetData data, int row, int column)
        {
            data.DietCounts[row, column]++;
            data.PatientCounts[row]++;
        }

        private static bool IsProbeFeeding(Patient patient)
            => patient.StatusCodes.Any(code => string.Equals(
                code,
                PatientStatusCatalog.ProbeFeedingCode,
                StringComparison.OrdinalIgnoreCase));
    }
}
