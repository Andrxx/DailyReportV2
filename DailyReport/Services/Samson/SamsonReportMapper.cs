using System.Globalization;
using DailyReport.Models.Reports;

namespace DailyReport.Services.Samson
{
    /// <summary>Итог разбора контрактного ответа МИС.</summary>
    public sealed class SamsonMappingResult
    {
        /// <summary>Разбор прошёл, значения можно записывать.</summary>
        public bool Success { get; init; }

        /// <summary>Причина отказа. Заполнена только при <see cref="Success"/> = false.</summary>
        public string? Error { get; init; }

        /// <summary>
        /// Предупреждения: данные приняты, но есть аномалии (тождество движения,
        /// кривой код МКБ, предупреждения самого адаптера МИС).
        /// </summary>
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        public static SamsonMappingResult Failed(string error, IReadOnlyList<string>? warnings = null)
            => new()
            {
                Error = error,
                Warnings = warnings ?? Array.Empty<string>()
            };
    }

    /// <summary>
    /// Разбор контрактного ответа МИС «Самсон» и перенос значений в <see cref="DepReport"/>.
    ///
    /// Правило <c>null</c> / <c>0</c> (главное):
    /// - <c>null</c> — МИС данных не прислала, поле в БД НЕ МЕНЯЕТСЯ (ручной ввод цел);
    /// - <c>0</c> — явное посчитанное значение, пишется как есть.
    ///
    /// Порядок работы: сначала ПОЛНАЯ проверка ответа, затем запись. Поэтому отказ
    /// никогда не оставляет частично изменённую строку — SetValues может быть
    /// отложен на следующее сохранение формы.
    ///
    /// Что не затрагивается никогда: дежурная м/с, транспортабельность (6 полей),
    /// «Прикреплено в ОРИТ», <c>oBrease</c> и все <c>optional*</c> строки —
    /// в контракт они не входят (см. § 9 контракта).
    /// </summary>
    public sealed class SamsonReportMapper
    {
        /// <summary>
        /// Разбирает ответ и записывает в <paramref name="target"/> только те поля,
        /// которые пришли от МИС. При отказе <paramref name="target"/> не меняется.
        /// </summary>
        /// <param name="report">Контрактный объект <c>DepartmentReport</c>.</param>
        /// <param name="target">Строка нашей БД (отслеживаемая или новая).</param>
        /// <param name="expectedDepartmentName">Имя отделения из нашего справочника.</param>
        /// <param name="expectedDate">Отчётные сутки, за которые запрошена сводка.</param>
        /// <param name="allowPartialMovement">
        /// Разрешить НЕПОЛНЫЙ блок движения: отсутствующие значения (<c>null</c>) тогда
        /// не считаются ошибкой и не пишутся в БД. Включается ТОЛЬКО источником,
        /// который принципиально не может отдать все 14 значений: витрина движений
        /// не всегда позволяет распознать статус строки, а «Состояло» берётся только
        /// из нашей сводки прошлых суток. По умолчанию <c>false</c> — контракт МИС
        /// остаётся строгим: там отсутствие любого значения движения по-прежнему
        /// отказ импорта.
        /// </param>
        public SamsonMappingResult Apply(
            SamsonDepartmentReport? report,
            DepReport target,
            string expectedDepartmentName,
            DateOnly expectedDate,
            bool allowPartialMovement = false)
        {
            ArgumentNullException.ThrowIfNull(target);

            var warnings = new List<string>();

            if (report is null)
            {
                return SamsonMappingResult.Failed("МИС не вернула сводку отделения.", warnings);
            }

            AddServerWarnings(report, warnings);

            try
            {
                ValidateSchemaVersion(report, warnings);
                ValidateDate(report, expectedDate, warnings);
                ValidateDepartmentName(report, expectedDepartmentName, warnings);
                ValidateSource(report);
                ValidateAsOf(report);

                var movement = report.Movement
                    ?? throw new MappingException("В ответе МИС нет обязательного блока movement — движение заполнить нечем.");

                var setters = new List<Action<DepReport>>();

                var movementValues = ReadMovement(movement, warnings, allowPartialMovement);
                setters.Add(targetReport => ApplyMovement(targetReport, movementValues));

                AddDiagnosesSetters(report.Diagnoses, warnings, setters);
                AddSocialSetters(report.Social, warnings, setters);
                AddOxygenSetters(report.Oxygen, warnings, setters);
                AddCareSetters(report.Care, warnings, setters);

                // Запись строго после успешной проверки всего ответа.
                foreach (var setter in setters)
                {
                    setter(target);
                }

                return new SamsonMappingResult { Success = true, Warnings = warnings };
            }
            catch (MappingException exception)
            {
                return SamsonMappingResult.Failed(exception.Message, warnings);
            }
        }

        // ------------------------------------------------------------------
        // Проверки служебных полей
        // ------------------------------------------------------------------

        private static void ValidateSchemaVersion(SamsonDepartmentReport report, List<string> warnings)
        {
            var version = report.SchemaVersion?.Trim();
            if (string.IsNullOrEmpty(version))
            {
                throw new MappingException(
                    "В ответе МИС нет schemaVersion — версию контракта проверить нельзя.");
            }

            var majorText = version.Split('.', 2)[0];
            if (!int.TryParse(majorText, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
            {
                throw new MappingException($"Версия контракта МИС «{version}» не распознана.");
            }

            if (major != 1)
            {
                throw new MappingException(
                    $"Версия контракта МИС «{version}» не поддерживается: ожидается 1.x.");
            }

            // Минорная версия может быть новее: новые блоки просто игнорируются,
            // поэтому 1.x принимается без отказа и без шума в предупреждениях.
            _ = warnings;
        }

        private static void ValidateDate(SamsonDepartmentReport report, DateOnly expectedDate, List<string> warnings)
        {
            var raw = report.Date?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                throw new MappingException("В ответе МИС нет date — отчётные сутки не подтверждены.");
            }

            if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new MappingException(
                    $"Дата в ответе МИС «{raw}» не распознана: ожидается YYYY-MM-DD.");
            }

            if (date != expectedDate)
            {
                throw new MappingException(
                    $"МИС вернула сутки {date:dd.MM.yyyy}, ожидались {expectedDate:dd.MM.yyyy}. " +
                    "Сводка не сохранена.");
            }

            _ = warnings;
        }

        private static void ValidateDepartmentName(
            SamsonDepartmentReport report,
            string expectedDepartmentName,
            List<string> warnings)
        {
            var expected = expectedDepartmentName?.Trim();
            if (string.IsNullOrEmpty(expected))
            {
                throw new MappingException(
                    "Не передано имя отделения — сопоставление сводки с нашим справочником невозможно.");
            }

            var actual = report.DepartmentName?.Trim();
            if (string.IsNullOrEmpty(actual))
            {
                throw new MappingException("В ответе МИС не указано имя отделения (departmentName).");
            }

            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new MappingException(
                    $"МИС вернула отделение «{actual}», ожидалось «{expected}». Сводка не сохранена.");
            }

            _ = warnings;
        }

        private static void ValidateSource(SamsonDepartmentReport report)
        {
            if (report.Source is null)
            {
                throw new MappingException(
                    "В ответе МИС нет блока source — не видно, по какому узлу посчитано отделение.");
            }

            if (report.Source.OrgStructureId is null)
            {
                throw new MappingException("В блоке source нет orgStructureId — узел отделения не определён.");
            }
        }

        /// <summary>
        /// Время фиксации данных — обязательное поле контракта (§ 1.5): сводка на случай ЧС.
        /// Отсутствие не «добираем» временем импорта: оператор должен видеть, на какой
        /// момент посчитаны люди, иначе снимок суточной давности выглядит как текущее состояние.
        /// </summary>
        private static void ValidateAsOf(SamsonDepartmentReport report)
        {
            if (report.AsOf is null)
            {
                throw new MappingException(
                    "В ответе МИС нет asOf — неизвестно, на какой момент зафиксированы данные. " +
                    "Сводка не сохранена: подставлять время импорта вместо времени фиксации нельзя.");
            }
        }

        // ------------------------------------------------------------------
        // Движение
        // ------------------------------------------------------------------

        /// <summary>
        /// Читает блок движения. В строгом режиме все 14 значений обязательны
        /// (контракт МИС); в режиме <paramref name="allowPartial"/> отсутствующие
        /// остаются <c>null</c> — такие поля в БД не пишутся.
        /// </summary>
        private static MovementValues ReadMovement(
            SamsonMovement movement,
            List<string> warnings,
            bool allowPartial)
        {
            int? Read(int? value, string field)
                => allowPartial ? Take(value, field) : Require(value, field);

            var values = new MovementValues
            {
                AtStartAdults = Read(movement.AtStart?.Adults, "movement.atStart.adults"),
                AtStartChildren = Read(movement.AtStart?.Children, "movement.atStart.children"),
                AdmittedAdults = Read(movement.Admitted?.Adults, "movement.admitted.adults"),
                AdmittedChildren = Read(movement.Admitted?.Children, "movement.admitted.children"),
                TransferredInAdults = Read(movement.TransferredIn?.Adults, "movement.transferredIn.adults"),
                TransferredInChildren = Read(movement.TransferredIn?.Children, "movement.transferredIn.children"),
                TransferredOutAdults = Read(movement.TransferredOut?.Adults, "movement.transferredOut.adults"),
                TransferredOutChildren = Read(movement.TransferredOut?.Children, "movement.transferredOut.children"),
                DischargedAdults = Read(movement.Discharged?.Adults, "movement.discharged.adults"),
                DischargedChildren = Read(movement.Discharged?.Children, "movement.discharged.children"),
                DiedAdults = Read(movement.Died?.Adults, "movement.died.adults"),
                DiedChildren = Read(movement.Died?.Children, "movement.died.children"),
                AtEndAdults = Read(movement.AtEnd?.Adults, "movement.atEnd.adults"),
                AtEndChildren = Read(movement.AtEnd?.Children, "movement.atEnd.children")
            };

            // Тождество проверяется только при ПОЛНОМ наборе: если часть движения
            // неизвестна (источник не определил её однозначно), расчёт по нему
            // бессмыслен и дал бы ложную аномалию.
            if (values.HasFullSet)
            {
                CheckMovementIdentity(
                    "взрослые",
                    values.AtEndAdults!.Value,
                    values.AtStartAdults!.Value + values.AdmittedAdults!.Value + values.TransferredInAdults!.Value
                    - values.TransferredOutAdults!.Value - values.DischargedAdults!.Value - values.DiedAdults!.Value,
                    warnings);

                CheckMovementIdentity(
                    "дети",
                    values.AtEndChildren!.Value,
                    values.AtStartChildren!.Value + values.AdmittedChildren!.Value + values.TransferredInChildren!.Value
                    - values.TransferredOutChildren!.Value - values.DischargedChildren!.Value - values.DiedChildren!.Value,
                    warnings);
            }

            return values;
        }

        /// <summary>
        /// Контрольное тождество контракта (§ 6.2). Расхождение НЕ блокирует импорт:
        /// «Состоит» берём из МИС и формулой не пересчитываем, но оператор должен видеть аномалию.
        /// </summary>
        private static void CheckMovementIdentity(string group, int atEnd, int calculated, List<string> warnings)
        {
            if (atEnd == calculated)
            {
                return;
            }

            warnings.Add(
                $"Тождество движения не сходится ({group}): «Состоит» по МИС {atEnd}, " +
                $"расчёт по движению {calculated}.");
        }

        private static void ApplyMovement(DepReport target, MovementValues values)
        {
            if (values.AtStartAdults is int atStartAdults) target.existed = atStartAdults;
            if (values.AtStartChildren is int atStartChildren) target.existedChildren = atStartChildren;
            if (values.AdmittedAdults is int admittedAdults) target.income = admittedAdults;
            if (values.AdmittedChildren is int admittedChildren) target.incomeChildrens = admittedChildren;
            if (values.TransferredInAdults is int transferredInAdults) target.movedInDep = transferredInAdults;
            if (values.TransferredInChildren is int transferredInChildren) target.movedInDepChildrens = transferredInChildren;
            if (values.TransferredOutAdults is int transferredOutAdults) target.movedOutDep = transferredOutAdults;
            if (values.TransferredOutChildren is int transferredOutChildren) target.movedOutDepChildrens = transferredOutChildren;
            if (values.DischargedAdults is int dischargedAdults) target.outcome = dischargedAdults;
            if (values.DischargedChildren is int dischargedChildren) target.outcomeChildrens = dischargedChildren;
            if (values.DiedAdults is int diedAdults) target.died = diedAdults;
            if (values.DiedChildren is int diedChildren) target.diedChildrens = diedChildren;
            if (values.AtEndAdults is int atEndAdults) target.present = atEndAdults;
            if (values.AtEndChildren is int atEndChildren) target.presentChildrens = atEndChildren;
        }

        // ------------------------------------------------------------------
        // Нозологии
        // ------------------------------------------------------------------

        private static void AddDiagnosesSetters(
            List<SamsonDiagnosisRow>? rows,
            List<string> warnings,
            List<Action<DepReport>> setters)
        {
            // Блока нет — значит данных нет: нозологии остаются как есть (ручной ввод цел).
            if (rows is null)
            {
                warnings.Add("Блок diagnoses отсутствует — нозологии оставлены без изменений.");
                return;
            }

            var adults = new int[12];
            var children = new int[12];

            foreach (var row in rows)
            {
                if (row is null)
                {
                    warnings.Add("В списке diagnoses есть пустая запись — пропущена.");
                    continue;
                }

                if (!SamsonMkbClassifier.IsWellFormed(row.Mkb))
                {
                    warnings.Add($"Код МКБ «{row.Mkb}» не распознан как код МКБ-10 — учтён в «Прочие».");
                }

                if (row.Adults is null || row.Children is null)
                {
                    warnings.Add($"В diagnoses[{row.Mkb}] не указано число взрослых или детей — считаем 0.");
                }

                var index = (int)SamsonMkbClassifier.Classify(row.Mkb);
                adults[index] += Take(row.Adults, $"diagnoses[{row.Mkb}].adults") ?? 0;
                children[index] += Take(row.Children, $"diagnoses[{row.Mkb}].children") ?? 0;
            }

            // Пустой массив — это присланные данные «диагнозов нет», а не отсутствие блока.
            // Нозологии обнуляются целиком, иначе в сводке остались бы числа прошлого импорта.
            if (rows.Count == 0)
            {
                warnings.Add("Список diagnoses пуст — нозологии обнулены.");
            }

            setters.Add(target =>
            {
                target.U071 = adults[(int)SamsonNozologyRow.U071];
                target.U071Childrens = children[(int)SamsonNozologyRow.U071];
                target.U072 = adults[(int)SamsonNozologyRow.U072];
                target.U072Childrens = children[(int)SamsonNozologyRow.U072];
                target.ORVI = adults[(int)SamsonNozologyRow.Orvi];
                target.ORVIChildrens = children[(int)SamsonNozologyRow.Orvi];
                target.grippe = adults[(int)SamsonNozologyRow.Grippe];
                target.grippeChildrens = children[(int)SamsonNozologyRow.Grippe];
                target.pneumonia = adults[(int)SamsonNozologyRow.Pneumonia];
                target.pneumoniaChildrens = children[(int)SamsonNozologyRow.Pneumonia];
                target.OKI = adults[(int)SamsonNozologyRow.Oki];
                target.OKIChildrens = children[(int)SamsonNozologyRow.Oki];
                target.meningit = adults[(int)SamsonNozologyRow.Meningit];
                target.meningitChildrens = children[(int)SamsonNozologyRow.Meningit];
                target.hepatit = adults[(int)SamsonNozologyRow.Hepatit];
                target.hepatitChildrens = children[(int)SamsonNozologyRow.Hepatit];
                target.HIV = adults[(int)SamsonNozologyRow.Hiv];
                target.HIVCildrens = children[(int)SamsonNozologyRow.Hiv];
                target.other = adults[(int)SamsonNozologyRow.Other];
                target.otherChildrens = children[(int)SamsonNozologyRow.Other];
                target.sepsis = adults[(int)SamsonNozologyRow.Sepsis];
                target.sepsisChildren = children[(int)SamsonNozologyRow.Sepsis];
                target.measles = adults[(int)SamsonNozologyRow.Measles];
                target.measlesChildren = children[(int)SamsonNozologyRow.Measles];
            });
        }

        // ------------------------------------------------------------------
        // Социальные статусы
        // ------------------------------------------------------------------

        private static void AddSocialSetters(
            List<SamsonSocialRow>? rows,
            List<string> warnings,
            List<Action<DepReport>> setters)
        {
            // Необязательный блок: нет его — соцстатусы остаются ручными.
            if (rows is null)
            {
                return;
            }

            foreach (var row in rows)
            {
                if (row is null)
                {
                    continue;
                }

                var code = row.Code?.Trim();
                var field = $"social[{code}]";

                switch (code?.ToUpperInvariant())
                {
                    case "OUTREGIONS":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.outRegions = v,
                            (r, v) => r.outRegionsChildrens = v,
                            setters);
                        break;

                    case "FOREIN":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.forein = v,
                            (r, v) => r.foreinChildrens = v,
                            setters);
                        break;

                    case "LNR_DNR":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.LNR_DNR = v,
                            (r, v) => r.LNR_DNRChildrens = v,
                            setters);
                        break;

                    case "OTHERUKRANE":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.otherUkrane = v,
                            (r, v) => r.otherUkraneChildren = v,
                            setters);
                        break;

                    case "RESTZONE":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.restZone = v,
                            (r, v) => r.restZoneChildrens = v,
                            setters);
                        break;

                    case "PREGNANT":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.pregnant = v,
                            (r, v) => r.pregnantChildrens = v,
                            setters);
                        break;

                    case "INCOMEHOSPITAL":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.incomeHospital = v,
                            (r, v) => r.incomeHospitalChildrens = v,
                            setters);
                        break;

                    case "OUTCOMEHOSPITAL":
                        AddPairSetters(row.Adults, row.Children, field,
                            (r, v) => r.outcomeHospital = v,
                            (r, v) => r.outcomeHospitalChildrens = v,
                            setters);
                        break;

                    default:
                        warnings.Add($"Неизвестный код социального статуса «{code}» — пропущен.");
                        break;
                }
            }
        }

        // ------------------------------------------------------------------
        // Кислород и уход
        // ------------------------------------------------------------------

        private static void AddOxygenSetters(
            SamsonOxygen? oxygen,
            List<string> warnings,
            List<Action<DepReport>> setters)
        {
            // Необязательный блок: нет его — кислород остаётся ручным.
            if (oxygen is null)
            {
                return;
            }

            AddPairSetters(oxygen.Ivl?.Adults, oxygen.Ivl?.Children, "oxygen.ivl",
                (r, v) => r.oIVL = v,
                (r, v) => r.oIVLChildrens = v,
                setters);

            AddPairSetters(oxygen.Nivl?.Adults, oxygen.Nivl?.Children, "oxygen.nivl",
                (r, v) => r.oNIVL = v,
                (r, v) => r.oNIVLChildrens = v,
                setters);

            AddPairSetters(oxygen.NivlVpo?.Adults, oxygen.NivlVpo?.Children, "oxygen.nivlVpo",
                (r, v) => r.oNIVLVPO = v,
                (r, v) => r.oNIVLVPOChildrens = v,
                setters);

            AddPairSetters(oxygen.NivlMask?.Adults, oxygen.NivlMask?.Children, "oxygen.nivlMask",
                (r, v) => r.oNIVLMask = v,
                (r, v) => r.oNIVLMaskChildrens = v,
                setters);

            AddPairSetters(oxygen.FaceMask?.Adults, oxygen.FaceMask?.Children, "oxygen.faceMask",
                (r, v) => r.oMask = v,
                (r, v) => r.oMaskChildren = v,
                setters);

            _ = warnings;
        }

        private static void AddCareSetters(
            SamsonCare? care,
            List<string> warnings,
            List<Action<DepReport>> setters)
        {
            // Необязательный блок: нет его — уход остаётся ручным.
            if (care is null)
            {
                return;
            }

            var total = Take(care.Total, "care.total");
            if (total is int totalValue)
            {
                setters.Add(r => r.care = totalValue);
            }

            var under4 = Take(care.Under4OrDisabledChildren, "care.under4OrDisabledChildren");
            if (under4 is int under4Value)
            {
                setters.Add(r => r.careDisodered = under4Value);
            }

            _ = warnings;
        }

        // ------------------------------------------------------------------
        // Общие помощники
        // ------------------------------------------------------------------

        /// <summary>
        /// Добавляет запись полей пары. Каждое значение пишется независимо:
        /// <c>null</c> — поле не трогаем, число — пишем.
        /// </summary>
        private static void AddPairSetters(
            int? adults,
            int? children,
            string field,
            Action<DepReport, int> setAdults,
            Action<DepReport, int> setChildren,
            List<Action<DepReport>> setters)
        {
            var adultsValue = Take(adults, field + ".adults");
            if (adultsValue is int adultsNumber)
            {
                setters.Add(r => setAdults(r, adultsNumber));
            }

            var childrenValue = Take(children, field + ".children");
            if (childrenValue is int childrenNumber)
            {
                setters.Add(r => setChildren(r, childrenNumber));
            }
        }

        /// <summary>
        /// Необязательное число: <c>null</c> — значения не было, отрицательное — ошибка контракта.
        /// </summary>
        private static int? Take(int? value, string field)
        {
            if (value is null)
            {
                return null;
            }

            if (value.Value < 0)
            {
                throw new MappingException(
                    $"Поле {field} содержит отрицательное значение ({value.Value}); " +
                    "все числа контракта — целые неотрицательные. Сводка не сохранена.");
            }

            return value;
        }

        /// <summary>Обязательное число движения.</summary>
        private static int Require(int? value, string field)
        {
            if (value is null)
            {
                throw new MappingException($"В ответе МИС отсутствует обязательное поле {field}.");
            }

            return Take(value, field)!.Value;
        }

        /// <summary>Предупреждения адаптера переносим в отчёт как есть.</summary>
        private static void AddServerWarnings(SamsonDepartmentReport report, List<string> warnings)
        {
            if (report.Warnings is null)
            {
                return;
            }

            foreach (var warning in report.Warnings)
            {
                if (warning is null)
                {
                    continue;
                }

                var code = warning.Code?.Trim();
                var message = warning.Message?.Trim();

                if (string.IsNullOrEmpty(code) && string.IsNullOrEmpty(message))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(message))
                {
                    warnings.Add($"МИС ({code}): предупреждение без текста.");
                }
                else if (string.IsNullOrEmpty(code))
                {
                    warnings.Add($"МИС: {message}");
                }
                else
                {
                    warnings.Add($"МИС ({code}): {message}");
                }
            }
        }

        /// <summary>Причина отказа разбора: сообщение показывается оператору как есть.</summary>
        private sealed class MappingException(string message) : Exception(message);

        /// <summary>Проверенные значения движения — для записи и контроля тождества.</summary>
        private sealed class MovementValues
        {
            public int? AtStartAdults { get; init; }
            public int? AtStartChildren { get; init; }
            public int? AdmittedAdults { get; init; }
            public int? AdmittedChildren { get; init; }
            public int? TransferredInAdults { get; init; }
            public int? TransferredInChildren { get; init; }
            public int? TransferredOutAdults { get; init; }
            public int? TransferredOutChildren { get; init; }
            public int? DischargedAdults { get; init; }
            public int? DischargedChildren { get; init; }
            public int? DiedAdults { get; init; }
            public int? DiedChildren { get; init; }
            public int? AtEndAdults { get; init; }
            public int? AtEndChildren { get; init; }

            /// <summary>Все 14 значений на месте — только тогда тождество движения имеет смысл.</summary>
            public bool HasFullSet =>
                AtStartAdults is not null && AtStartChildren is not null &&
                AdmittedAdults is not null && AdmittedChildren is not null &&
                TransferredInAdults is not null && TransferredInChildren is not null &&
                TransferredOutAdults is not null && TransferredOutChildren is not null &&
                DischargedAdults is not null && DischargedChildren is not null &&
                DiedAdults is not null && DiedChildren is not null &&
                AtEndAdults is not null && AtEndChildren is not null;
        }
    }
}
