using DailyReport.Models.WardsModels;

namespace DailyReport.Services.Transportability
{
    /// <summary>
    /// Справочник транспортабельности из секции <c>Transportability</c> в
    /// <c>appsettings.json</c>. В БД у пациента хранится строковый код
    /// (<see cref="Patient.Transportability"/>), поэтому добавление нового значения
    /// не требует миграции. Здесь же — подписи, короткие подписи для печати,
    /// порядок и сопоставление с текстом витрины МИАС (<c>status_text</c>).
    ///
    /// Если секция отсутствует или пуста, используется встроенный набор
    /// <see cref="Defaults"/>. Некорректные записи (пустой/повторный код)
    /// пропускаются с предупреждением в лог.
    /// </summary>
    public sealed class TransportabilityCatalog
    {
        /// <summary>Встроенный набор на случай отсутствия секции в конфиге.</summary>
        public static readonly IReadOnlyList<TransportabilityDefinition> Defaults = new[]
        {
            new TransportabilityDefinition
            {
                Code = "ambulatory",
                Label = "Амбулаторный",
                ShortLabel = "А",
                Order = 10,
                SourceValues = new List<string> { "амбулаторный" }
            },
            new TransportabilityDefinition
            {
                Code = "transportable",
                Label = "Транспортабельный",
                ShortLabel = "Т",
                Order = 20,
                SourceValues = new List<string> { "транспортабельный" }
            },
            new TransportabilityDefinition
            {
                Code = "non_transportable",
                Label = "Не транспортабельный",
                ShortLabel = "НТ",
                Order = 30,
                SourceValues = new List<string> { "не транспортабельный" }
            }
        };

        private readonly Dictionary<string, TransportabilityDefinition> _byCode =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> _bySourceValue =
            new(StringComparer.OrdinalIgnoreCase);

        public TransportabilityCatalog(
            TransportabilityOptions? options,
            ILogger<TransportabilityCatalog> logger)
        {
            EmptyLabel = string.IsNullOrWhiteSpace(options?.EmptyLabel)
                ? "не задано"
                : options.EmptyLabel.Trim();

            var source = (options?.Options ?? new List<TransportabilityDefinition>())
                .Where(d => !string.IsNullOrWhiteSpace(d.Code))
                .OrderBy(d => d.Order)
                .ThenBy(d => d.Label, StringComparer.CurrentCulture)
                .ToList();

            if (source.Count == 0)
            {
                logger.LogWarning(
                    "Секция Transportability не задана или пуста — используется встроенный набор транспортабельности.");
                source = Defaults.ToList();
            }

            var valid = new List<TransportabilityDefinition>(source.Count);

            foreach (var definition in source)
            {
                var code = definition.Code.Trim().ToLowerInvariant();
                var label = (definition.Label ?? string.Empty).Trim();

                if (label.Length == 0)
                {
                    logger.LogWarning("Транспортабельность «{Code}» пропущена: пустая подпись.", code);
                    continue;
                }

                if (_byCode.ContainsKey(code))
                {
                    logger.LogWarning("Транспортабельность «{Code}» пропущена: код повторяется.", code);
                    continue;
                }

                var shortLabel = (definition.ShortLabel ?? string.Empty).Trim();
                var normalized = new TransportabilityDefinition
                {
                    Code = code,
                    Label = label,
                    ShortLabel = shortLabel.Length > 0 ? shortLabel : label,
                    Order = definition.Order,
                    Active = definition.Active
                };

                foreach (var sourceValue in definition.SourceValues ?? new List<string>())
                {
                    var value = NormalizeSourceValue(sourceValue);
                    if (value.Length == 0)
                    {
                        continue;
                    }

                    if (_bySourceValue.ContainsKey(value))
                    {
                        logger.LogWarning(
                            "Значение витрины «{Source}» для транспортабельности «{Code}» пропущено: уже занято.",
                            sourceValue,
                            code);
                        continue;
                    }

                    _bySourceValue[value] = code;
                }

                _byCode.Add(code, normalized);
                valid.Add(normalized);
            }

            if (valid.Count == 0)
            {
                logger.LogWarning(
                    "В секции Transportability нет корректных записей — используется встроенный набор.");
                valid = Defaults.ToList();

                foreach (var definition in valid)
                {
                    _byCode[definition.Code] = definition;

                    foreach (var sourceValue in definition.SourceValues)
                    {
                        _bySourceValue[NormalizeSourceValue(sourceValue)] = definition.Code;
                    }
                }
            }

            All = valid;
            Active = valid.Where(d => d.Active).ToList();
        }

        /// <summary>Все значения в порядке справочника, включая скрытые.</summary>
        public IReadOnlyList<TransportabilityDefinition> All { get; }

        /// <summary>Значения, доступные для выбора.</summary>
        public IReadOnlyList<TransportabilityDefinition> Active { get; }

        /// <summary>Текст для незаполненного значения.</summary>
        public string EmptyLabel { get; }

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

            if (!_byCode.TryGetValue(code.Trim(), out var definition))
            {
                return false;
            }

            normalized = definition.Code;
            return true;
        }

        /// <summary>
        /// Сопоставляет текст витрины МИАС (<c>status_text</c>) с кодом справочника.
        /// Сначала ищет по <see cref="TransportabilityDefinition.SourceValues"/>,
        /// затем — по самому коду. Пустое значение — <c>false</c>.
        /// </summary>
        public bool TryResolveSource(string? sourceText, out string code)
        {
            code = string.Empty;
            var value = NormalizeSourceValue(sourceText);

            if (value.Length == 0)
            {
                return false;
            }

            if (_bySourceValue.TryGetValue(value, out var resolved))
            {
                code = resolved;
                return true;
            }

            return TryNormalize(value, out code);
        }

        /// <summary>Подпись значения; неизвестный код возвращается как есть.</summary>
        public string Label(string? code)
            => code is not null && _byCode.TryGetValue(code, out var definition)
                ? definition.Label
                : code ?? EmptyLabel;

        /// <summary>Короткая подпись для печати; для неизвестного кода — сам код.</summary>
        public string ShortLabel(string? code)
            => code is not null && _byCode.TryGetValue(code, out var definition)
                ? definition.ShortLabel
                : code ?? EmptyLabel;

        private static string NormalizeSourceValue(string? value)
            => (value ?? string.Empty).Trim().ToLowerInvariant();
    }
}
