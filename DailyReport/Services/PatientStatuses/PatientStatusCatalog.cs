using DailyReport.Models.WardsModels;

namespace DailyReport.Services.PatientStatuses
{
    /// <summary>
    /// Справочник статусов пациента. Читается из секции <c>PatientStatuses</c> в
    /// <c>appsettings.json</c>: добавление или переименование статуса не требует
    /// правки модели и миграции. В БД у пациента хранится набор кодов
    /// (<see cref="Patient.StatusCodes"/>), а здесь — их порядок, подписи и эффект
    /// в порционнике.
    ///
    /// Если секция отсутствует или пуста, используется встроенный набор
    /// <see cref="Defaults"/>, чтобы страница не осталась без статусов. Некорректные
    /// записи (пустой/повторный код) пропускаются с предупреждением в лог.
    /// </summary>
    public sealed class PatientStatusCatalog
    {
        /// <summary>Код статуса «Зондовое питание»: пациент получает питание через зонд.</summary>
        public const string ProbeFeedingCode = "probe_feeding";

        /// <summary>Встроенный набор на случай отсутствия секции в конфиге.</summary>
        public static readonly IReadOnlyList<PatientStatusDefinition> Defaults = new[]
        {
            new PatientStatusDefinition
            {
                Code = "needs_care",
                Label = "Нуждается в уходе",
                Order = 10,
                Portion = PatientStatusPortion.Caregiver,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = "military",
                Label = "Военнослужащий",
                Order = 20,
                Portion = PatientStatusPortion.Military,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = "child_invalid",
                Label = "Ребёнок-инвалид",
                Order = 30,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = "invalid",
                Label = "Инвалид",
                Order = 40,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = "diabetes",
                Label = "Сахарный диабет",
                Order = 45,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = ProbeFeedingCode,
                Label = "Зондовое питание",
                Order = 47,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Manual
            },
            new PatientStatusDefinition
            {
                Code = "pregnant",
                Label = "Беременная",
                Order = 50,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            },
            new PatientStatusDefinition
            {
                Code = "rest_zone",
                Label = "Из зоны отдыха",
                Order = 60,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            },
            new PatientStatusDefinition
            {
                Code = "out_region",
                Label = "Инокраевой",
                Order = 70,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            },
            new PatientStatusDefinition
            {
                Code = "foreign",
                Label = "Иностранный гражданин",
                Order = 80,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            },
            new PatientStatusDefinition
            {
                Code = "lnr_dnr",
                Label = "Прибыл из ЛНР/ДНР/ХО/ЗО",
                Order = 90,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            },
            new PatientStatusDefinition
            {
                Code = "other_ua",
                Label = "Прибыл из иных территорий Украины",
                Order = 100,
                Portion = PatientStatusPortion.None,
                Source = PatientStatusSource.Vitrina
            }
        };

        private readonly Dictionary<string, PatientStatusDefinition> _byCode =
            new(StringComparer.OrdinalIgnoreCase);

        public PatientStatusCatalog(
            IEnumerable<PatientStatusDefinition>? definitions,
            ILogger<PatientStatusCatalog> logger)
        {
            var source = (definitions ?? Array.Empty<PatientStatusDefinition>())
                .Where(d => !string.IsNullOrWhiteSpace(d.Code))
                .OrderBy(d => d.Order)
                .ThenBy(d => d.Label, StringComparer.CurrentCulture)
                .ToList();

            if (source.Count == 0)
            {
                logger.LogWarning(
                    "Секция PatientStatuses не задана или пуста — используется встроенный набор статусов.");
                source = Defaults.ToList();
            }

            var valid = new List<PatientStatusDefinition>(source.Count);

            foreach (var definition in source)
            {
                var code = definition.Code.Trim().ToLowerInvariant();
                var label = (definition.Label ?? string.Empty).Trim();

                if (label.Length == 0)
                {
                    logger.LogWarning("Статус пациента «{Code}» пропущен: пустая подпись.", code);
                    continue;
                }

                if (_byCode.ContainsKey(code))
                {
                    logger.LogWarning("Статус пациента «{Code}» пропущен: код повторяется.", code);
                    continue;
                }

                var normalized = new PatientStatusDefinition
                {
                    Code = code,
                    Label = label,
                    Order = definition.Order,
                    Portion = definition.Portion,
                    Source = definition.Source,
                    Active = definition.Active
                };

                _byCode.Add(code, normalized);
                valid.Add(normalized);
            }

            if (valid.Count == 0)
            {
                logger.LogWarning(
                    "В секции PatientStatuses нет корректных записей — используется встроенный набор статусов.");
                valid = Defaults.ToList();

                foreach (var definition in valid)
                {
                    _byCode[definition.Code] = definition;
                }
            }

            All = valid;
            Active = valid.Where(d => d.Active).ToList();
        }

        /// <summary>Все статусы в порядке селектора, включая скрытые.</summary>
        public IReadOnlyList<PatientStatusDefinition> All { get; }

        /// <summary>Статусы, доступные для выбора (скрытые не входят).</summary>
        public IReadOnlyList<PatientStatusDefinition> Active { get; }

        /// <summary>Подпись статуса; для неизвестного кода возвращается сам код.</summary>
        public string Label(string? code)
            => code is not null && _byCode.TryGetValue(code, out var definition)
                ? definition.Label
                : code ?? string.Empty;

        /// <summary>
        /// Приводит код к каноническому виду (нижний регистр). Неизвестный или
        /// пустой код — <c>false</c>.
        /// </summary>
        public bool TryNormalize(string? code, out string normalized)
        {
            normalized = string.Empty;

            if (string.IsNullOrWhiteSpace(code))
            {
                return false;
            }

            var trimmed = code.Trim();
            if (!_byCode.TryGetValue(trimmed, out var definition))
            {
                return false;
            }

            normalized = definition.Code;
            return true;
        }

        /// <summary>
        /// Проверка набора из UI: все коды должны быть известны. Дубли убираются,
        /// результат — в порядке справочника.
        /// </summary>
        public bool TryNormalizeSelection(
            IEnumerable<string>? codes,
            out List<string> normalized,
            out string? unknownCode)
        {
            normalized = new List<string>();
            unknownCode = null;

            if (codes is null)
            {
                return true;
            }

            var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var code in codes)
            {
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                if (!TryNormalize(code, out var canonical))
                {
                    unknownCode = code.Trim();
                    return false;
                }

                requested.Add(canonical);
            }

            normalized = All
                .Where(d => requested.Contains(d.Code))
                .Select(d => d.Code)
                .ToList();

            return true;
        }

        /// <summary>
        /// Пересобирает только витринные статусы: ручные коды из <paramref name="current"/>
        /// сохраняются, витринные заменяются тем, что пришло в <paramref name="vitrina"/>.
        /// Неизвестные витринные коды игнорируются.
        /// </summary>
        public List<string> MergeForImport(
            IEnumerable<string>? current,
            IEnumerable<string>? vitrina)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (current is not null)
            {
                foreach (var code in current)
                {
                    if (TryNormalize(code, out var canonical)
                        && _byCode[canonical].Source == PatientStatusSource.Manual)
                    {
                        result.Add(canonical);
                    }
                }
            }

            if (vitrina is not null)
            {
                foreach (var code in vitrina)
                {
                    if (TryNormalize(code, out var canonical)
                        && _byCode[canonical].Source == PatientStatusSource.Vitrina)
                    {
                        result.Add(canonical);
                    }
                }
            }

            return All
                .Where(d => result.Contains(d.Code))
                .Select(d => d.Code)
                .ToList();
        }

        /// <summary>Есть ли у пациента статус с указанным эффектом в порционнике.</summary>
        public bool HasPortion(IEnumerable<string>? codes, PatientStatusPortion portion)
        {
            if (codes is null || portion == PatientStatusPortion.None)
            {
                return false;
            }

            foreach (var code in codes)
            {
                if (TryNormalize(code, out var canonical)
                    && _byCode[canonical].Portion == portion)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
