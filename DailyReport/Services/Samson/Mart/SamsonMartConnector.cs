using System.Data;
using DailyReport.Services.Reporting;
using DailyReport.Services.Transportability;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// БОЕВОЕ чтение витрины МИАС <c>public.fact_active_movement</c> (PostgreSQL)
    /// через ADO.NET. Включается флагом <c>Samson:Transport = Postgres</c> вместо
    /// моков; остальные слои (агрегатор, маппер, импорт, кнопки) не меняются.
    ///
    /// Почему ADO.NET, а не EF: витрина — ЧУЖАЯ база. Миграции к ней не применяются,
    /// сущности не отслеживаются, <c>dotnet ef</c> её видеть не должен. Поэтому здесь
    /// только <see cref="NpgsqlConnection"/> и ЯВНЫЙ список колонок: пропавшая или
    /// переименованная колонка даёт понятную ошибку, а не тихо съезжает в чужое поле.
    ///
    /// Что важно знать про эту витрину (сверено с боевой БД):
    /// - это СРЕЗ «кто лежит сейчас», а не журнал: выбывших, переведённых и умерших
    ///   в таблице нет, загрузчик удаляет пропавшие строки. Поэтому
    ///   <see cref="SamsonMartSlice.ClosedMovementsMissing"/> = <c>true</c>, и агрегатор
    ///   вернёт по «Выбыло/Умерло/Переведено в» <c>null</c>, а не нули;
    /// - <c>status_text</c> — ТРАНСПОРТАБЕЛЬНОСТЬ, а не статус пациента;
    /// - <c>main_diagnosis</c>/<c>secondary_diagnosis</c> всегда NULL, реальный источник
    ///   диагноза — <c>diag_final</c>, затем <c>diag_preliminary</c>;
    /// - числового id отделения нет, отделение приходит ТЕКСТОМ (<c>1 отделение</c>),
    ///   поэтому имя сопоставляется таблицей <see cref="SamsonDepartmentMap"/>;
    /// - устойчивого id палаты нет: <c>placement_name</c> — это «Бокс N», и по решению
    ///   от 06.12.2026 номер бокса считается номером НАШЕЙ палаты («Бокс 12» → палата
    ///   «12»). Бокс, которого нет в справочнике палат отделения («Бокс 777», «Рем зал»),
    ///   пациентом не отбрасывается: он попадает в блок «не распределённые» /
    ///   «не сопоставленные с Самсоном». <c>WardId</c> остаётся <c>null</c> — в витрине
    ///   такого идентификатора нет;
    /// - все временные колонки — <c>timestamp WITHOUT time zone</c>: это НАСТЕННОЕ время
    ///   больницы, а не UTC. Npgsql отдаёт его как <see cref="DateTime"/> с
    ///   <see cref="DateTimeKind.Unspecified"/>; пояс применяется здесь, в
    ///   <see cref="ReadMoment"/>;
    /// - <c>now()</c>/<c>CURRENT_TIMESTAMP</c> на сервере БД отстают на 3 часа
    ///   (часы сервера в UTC, БД считает себя в Москве), поэтому время фиксации берётся
    ///   ТОЛЬКО из <c>load_tracking.last_loaded_at</c>.
    /// </summary>
    public sealed class SamsonMartConnector : ISamsonMartReader
    {
        /// <summary>
        /// Колонки перечислены явно и в фиксированном порядке. <c>LEFT JOIN</c> на
        /// <c>load_tracking</c> обязателен: если отметки загрузчика нет, время фиксации
        /// неизвестно, и импорт обязан отказаться, а не подставить своё время.
        /// </summary>
        private const string SelectSql = """
            SELECT f.client_id,
                   f.action_id,
                   f.patient_full_name,
                   f.patient_birth_date,
                   f.patient_sex,
                   f.admission_datetime,
                   f.movement_datetime,
                   f.prev_department,
                   f.department_name,
                   f.placement_name,
                   f.bed_custom,
                   f.status_text,
                   f.caregiver_client_id,
                   f.caregiver_full_name,
                   f.patronage,
                   f.pregnancy_week,
                   f.diag_final,
                   f.diag_preliminary,
                   lt.last_loaded_at
            FROM public.fact_active_movement f
            LEFT JOIN public.load_tracking lt
                   ON lt.table_name = 'fact_active_movement'
            ORDER BY f.client_id, f.movement_datetime DESC, f.action_id DESC
            """;

        private readonly SamsonOptions _options;
        private readonly ReportingCalendar _calendar;
        private readonly TransportabilityCatalog _transportability;

        public SamsonMartConnector(
            IOptions<SamsonOptions> options,
            ReportingCalendar calendar,
            TransportabilityCatalog transportability)
        {
            _options = options.Value;
            _calendar = calendar;
            _transportability = transportability;
        }

        public async Task<SamsonMartReadResult> ReadAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            // Витрина хранит ТОЛЬКО текущий срез и истории не имеет: отчётные сутки
            // здесь не влияют ни на что. Параметр оставлен ради общего контракта.
            _ = reportDate;

            if (string.IsNullOrWhiteSpace(_options.ConnectionString))
            {
                return SamsonMartReadResult.Failed(
                    "Не задана строка подключения к витрине МИАС (Samson__ConnectionString). " +
                    "Данные в нашей базе не менялись.");
            }

            try
            {
                await using var connection = new NpgsqlConnection(_options.ConnectionString);
                await connection.OpenAsync(cancellationToken);

                await using var command = connection.CreateCommand();
                command.CommandText = SelectSql;
                command.CommandTimeout = _options.CommandTimeoutSeconds > 0
                    ? _options.CommandTimeoutSeconds
                    : 15;

                // Один statement видит таблицу одним согласованным снимком PostgreSQL:
                // отдельная транзакция REPEATABLE READ не требуется.
                await using var reader = await command.ExecuteReaderAsync(
                    CommandBehavior.SingleResult,
                    cancellationToken);

                var ordinals = ReadOrdinals(reader);

                var rows = new List<SamsonMartRow>();
                var seenPatients = new HashSet<int>();
                DateTimeOffset? snapshotAt = null;

                while (await reader.ReadAsync(cancellationToken))
                {
                    // Пациент без внешнего id не идентифицируется: пропускаем, чтобы
                    // не склеить его с другим по «пустому» ключу.
                    if (reader.IsDBNull(ordinals.ClientId))
                    {
                        continue;
                    }

                    var patientId = reader.GetInt32(ordinals.ClientId);

                    // Один пациент = одна строка среза. Если в витрине всё же окажется
                    // несколько действий одного пациента, оставляем последнее движение
                    // (ORDER BY выше) — иначе проверка среза отвергнет импорт.
                    if (!seenPatients.Add(patientId))
                    {
                        continue;
                    }

                    var snapshot = ReadMoment(reader, ordinals.LastLoadedAt, "last_loaded_at");
                    if (snapshot is null)
                    {
                        return SamsonMartReadResult.Failed(
                            "В витрине МИАС нет времени фиксации данных " +
                            "(load_tracking.last_loaded_at пуст или отметки о загрузке нет). " +
                            "Импорт не выполнен, данные в нашей базе не менялись.");
                    }

                    if (snapshotAt is null)
                    {
                        snapshotAt = snapshot;
                    }
                    else if (snapshotAt != snapshot)
                    {
                        return SamsonMartReadResult.Failed(
                            "В витрине МИАС смешаны два среза: у строк разное время фиксации. " +
                            "Импорт не выполнен, данные в нашей базе не менялись.");
                    }

                    rows.Add(ReadRow(reader, ordinals, patientId, snapshot.Value));
                }

                if (rows.Count == 0 || snapshotAt is null)
                {
                    return SamsonMartReadResult.Failed(
                        "Витрина «Самсона» (fact_active_movement) пуста: ни одной строки нет. " +
                        "Данные в нашей базе не менялись.");
                }

                return SamsonMartReadResult.Ok(new SamsonMartSlice
                {
                    SnapshotAt = snapshotAt.Value,
                    SchemaVersion = 1,
                    Rows = rows,

                    // Срез «кто лежит сейчас»: закрытых движений в нём нет по природе.
                    ClosedMovementsMissing = true,

                    DepartmentDataAsOf = rows
                        .Select(r => r.DepartmentId)
                        .Distinct()
                        .ToDictionary(id => id, _ => snapshotAt.Value)
                });
            }
            catch (OperationCanceledException)
            {
                // Отмену не превращаем в «сбой витрины»: её обрабатывает вызывающий.
                throw;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedColumn)
            {
                return SamsonMartReadResult.Failed(
                    "В витрине МИАС нет ожидаемой колонки: " +
                    $"{ex.MessageText.Trim()} Импорт не выполнен, данные в нашей базе не менялись.");
            }
            catch (InvalidOperationException ex)
            {
                var message = ex.Message.Trim();
                if (!message.Contains("Импорт не выполнен", StringComparison.Ordinal))
                {
                    message += " Импорт не выполнен, данные в нашей базе не менялись.";
                }

                return SamsonMartReadResult.Failed(message);
            }
            catch (Exception ex)
            {
                return SamsonMartReadResult.Failed(
                    "Витрина «Самсона» недоступна: " + ex.Message.Trim() +
                    " Импорт не выполнен, данные в нашей базе не менялись.");
            }
        }

        private SamsonMartRow ReadRow(
            NpgsqlDataReader reader,
            Ordinals ordinals,
            int patientId,
            DateTimeOffset snapshotAt)
        {
            var departmentName = ReadText(reader, ordinals.DepartmentName)?.Trim() ?? string.Empty;

            // Наше отделение по текстовому имени витрины (1 отделение → 1, ОРИТ №1 → 90).
            // Числового id отделения в витрине нет. Несопоставленное имя («Приемно-
            // диагностическое отделение») получает DepartmentId = 0: импорт пропустит
            // его с предупреждением, отделение не создастся и не переименуется.
            var ourDepartmentId = SamsonDepartmentMap.ResolveOurDepartment(0, departmentName);
            var samsonDepartmentId = ourDepartmentId > 0
                && SamsonDepartmentMap.TryGetSamsonId(ourDepartmentId, out var mapped)
                    ? mapped
                    : 0;

            var arrivalsFrom = ReadText(reader, ordinals.PrevDepartment)?.Trim();

            return new SamsonMartRow
            {
                SnapshotAt = snapshotAt,
                SchemaVersion = 1,

                // Кислорода и соцстатусов (кроме беременности) в витрине нет.
                ClinicalDetailsMissing = true,

                // В срезе «кто лежит сейчас» все строки — находящиеся в отделении.
                StatusRecognized = true,

                DepartmentId = samsonDepartmentId,
                DepartmentName = departmentName,

                PatientId = patientId,
                PatientFio = ReadText(reader, ordinals.PatientFullName)?.Trim() ?? string.Empty,
                BirthDate = ReadDate(reader, ordinals.PatientBirthDate),
                Sex = ReadSex(reader, ordinals.PatientSex),
                AdmissionDate = ReadDatePart(reader, ordinals.AdmissionDatetime),

                // «Бокс N» витрины — это номер НАШЕЙ палаты N (решение 06.12.2026).
                // Всё, что не сводится к числу («Рем зал») или числу без такой палаты
                // («Бокс 777»), импорт покажет в блоке «не распределённые».
                WardNumber = ParseWardNumber(ReadText(reader, ordinals.PlacementName)),
                BedNumber = NormalizeBedNumber(ReadText(reader, ordinals.BedCustom)),
                WardId = null,

                MkbCode = ReadMkbCode(reader, ordinals),
                MkbText = null,

                PatientStatus = "in_department",
                StatusAt = null,
                ReceivedAt = ReadMoment(reader, ordinals.MovementDatetime, "movement_datetime"),
                ArrivalType = string.IsNullOrEmpty(arrivalsFrom) ? "new" : "transfer_in",
                DepartureType = null,

                NeedsCare = ReadNeedsCare(reader, ordinals),
                CareDisordered = ReadPatronage(reader, ordinals.Patronage),
                CaregiverClientId = reader.IsDBNull(ordinals.CaregiverClientId)
                    ? null
                    : reader.GetInt32(ordinals.CaregiverClientId),
                CaregiverName = ReadText(reader, ordinals.CaregiverFullName)?.Trim(),
                OxygenType = null,

                // status_text — транспортабельность, а не статус пациента.
                Transportability = MapTransportability(
                    ReadText(reader, ordinals.StatusText)),

                IsPregnant = ReadPregnancy(reader, ordinals.PregnancyWeek),

                // Остальных соцстатусов в витрине нет — ручной ввод не затираем.
                IsRestZone = null,
                IsOutRegion = null,
                IsForeignCitizen = null,
                IsLnrDnr = null,
                IsOtherUkraine = null,

                // Наши признаки (сыпь, риск ВБИ, «от главного») из витрины не приходят.
                HasRash = null,
                HasCareRisk = null,
                IsUntouchable = null
            };
        }

        private static Ordinals ReadOrdinals(NpgsqlDataReader reader) => new(
            ClientId: reader.GetOrdinal("client_id"),
            ActionId: reader.GetOrdinal("action_id"),
            PatientFullName: reader.GetOrdinal("patient_full_name"),
            PatientBirthDate: reader.GetOrdinal("patient_birth_date"),
            PatientSex: reader.GetOrdinal("patient_sex"),
            AdmissionDatetime: reader.GetOrdinal("admission_datetime"),
            MovementDatetime: reader.GetOrdinal("movement_datetime"),
            PrevDepartment: reader.GetOrdinal("prev_department"),
            DepartmentName: reader.GetOrdinal("department_name"),
            PlacementName: reader.GetOrdinal("placement_name"),
            BedCustom: reader.GetOrdinal("bed_custom"),
            StatusText: reader.GetOrdinal("status_text"),
            CaregiverClientId: reader.GetOrdinal("caregiver_client_id"),
            CaregiverFullName: reader.GetOrdinal("caregiver_full_name"),
            Patronage: reader.GetOrdinal("patronage"),
            PregnancyWeek: reader.GetOrdinal("pregnancy_week"),
            DiagFinal: reader.GetOrdinal("diag_final"),
            DiagPreliminary: reader.GetOrdinal("diag_preliminary"),
            LastLoadedAt: reader.GetOrdinal("last_loaded_at"));

        /// <summary>
        /// <c>placement_name</c> витрины → номер нашей палаты. В бою это «Бокс 12»
        /// (регистр буквы плавает: «бокс 1» тоже встречается), поэтому префикс снимается,
        /// а из остатка берётся целое число. Нечисловое имя («Рем зал», «сестринская»)
        /// сохраняется как есть: это место из витрины, которого нет в справочнике,
        /// и печатные формы должны показать его отдельным блоком, а не «не распределено».
        /// NULL и пустая строка — места действительно нет.
        /// </summary>
        private static string? ParseWardNumber(string? placement)
        {
            var value = placement?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            const string BoxPrefix = "бокс";
            if (value.StartsWith(BoxPrefix, StringComparison.OrdinalIgnoreCase))
            {
                value = value[BoxPrefix.Length..].Trim();
            }

            if (value.Length == 0)
            {
                return null;
            }

            foreach (var symbol in value)
            {
                if (!char.IsAsciiDigit(symbol))
                {
                    // Нечисловое место не сопоставляем с палатой, но имя сохраняем.
                    return value;
                }
            }

            // Ведущие нули срезаем: «Бокс 07» и «Бокс 7» — одна и та же палата.
            var normalized = value.TrimStart('0');
            return normalized.Length == 0 ? "0" : normalized;
        }

        /// <summary>
        /// Номер койки из <c>bed_custom</c>: это уже текст («1», «6 Д», «кроватка»).
        /// Пустая строка и NULL — номера нет.
        /// </summary>
        private static string? NormalizeBedNumber(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        /// <summary>«М» / «Ж»; неизвестное значение — <c>null</c> («данных нет»).</summary>
        private static string? ReadSex(NpgsqlDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            return reader.GetInt32(ordinal) switch
            {
                1 => "М",
                2 => "Ж",
                _ => null
            };
        }

        /// <summary>
        /// Основной диагноз: <c>diag_final</c>, затем <c>diag_preliminary</c>, приведённый
        /// к виду для записи (<c>j18.9</c> → <c>J18.9</c>): точка сохраняется.
        /// </summary>
        private static string? ReadMkbCode(NpgsqlDataReader reader, Ordinals ordinals)
        {
            foreach (var ordinal in new[] { ordinals.DiagFinal, ordinals.DiagPreliminary })
            {
                var code = SamsonMkbClassifier.NormalizeForStorage(ReadText(reader, ordinal));
                if (code.Length > 0)
                {
                    return code;
                }
            }

            return null;
        }

        /// <summary>
        /// Лицо по уходу есть, если заполнен его внешний id или ФИО. Пустая строка
        /// в <c>caregiver_full_name</c> — это «лица нет», а не «неизвестно».
        /// </summary>
        private static bool ReadNeedsCare(NpgsqlDataReader reader, Ordinals ordinals)
        {
            if (!reader.IsDBNull(ordinals.CaregiverClientId))
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(ReadText(reader, ordinals.CaregiverFullName));
        }

        /// <summary>
        /// <c>patronage</c> — узкий подвид ухода («до 4 лет и инвалиды»): «Да» → есть,
        /// «Нет» → нет, пусто/NULL → данных нет (не затираем ручной ввод).
        /// </summary>
        private static bool? ReadPatronage(NpgsqlDataReader reader, int ordinal)
        {
            var value = ReadText(reader, ordinal)?.Trim().ToLowerInvariant();
            return value switch
            {
                "да" => true,
                "нет" => false,
                _ => null
            };
        }

        /// <summary><c>pregnancy_week &gt; 0</c> — беременна; 0 и NULL — нет данных о беременности.</summary>
        private static bool? ReadPregnancy(NpgsqlDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            return reader.GetInt32(ordinal) > 0 ? true : null;
        }

        /// <summary>
        /// <c>status_text</c> реальной витрины — ТРАНСПОРТАБЕЛЬНОСТЬ. Код берётся
        /// из справочника <c>Transportability</c> по <c>SourceValues</c>; незнакомый
        /// текст не угадывается и даёт <c>null</c> («данных нет»).
        /// </summary>
        private string? MapTransportability(string? text)
            => _transportability.TryResolveSource(text, out var code) ? code : null;

        private static string? ReadText(NpgsqlDataReader reader, int ordinal)
            => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        private static DateOnly? ReadDate(NpgsqlDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            var value = reader.GetValue(ordinal);
            return value switch
            {
                DateOnly date => date,
                DateTime dateTime => DateOnly.FromDateTime(dateTime),
                _ => throw new InvalidOperationException(
                    $"В витрине МИАС колонка даты имеет неожиданный тип {value.GetType().Name}.")
            };
        }

        /// <summary>Только дата из <c>timestamp</c> (время приёма в стационар нам не нужно).</summary>
        private static DateOnly? ReadDatePart(NpgsqlDataReader reader, int ordinal)
            => reader.IsDBNull(ordinal) ? null : DateOnly.FromDateTime(reader.GetDateTime(ordinal));

        /// <summary>
        /// Время среза. Колонки витрины — <c>timestamp WITHOUT time zone</c>: Npgsql отдаёт
        /// их как <see cref="DateTime"/> с <see cref="DateTimeKind.Unspecified"/>, и это
        /// НАСТЕННОЕ время больницы. Пояс применяется только к такому значению;
        /// <c>Utc</c>/<c>Local</c> (если колонку когда-нибудь заведут как <c>timestamptz</c>)
        /// уже несут смещение и повторно его не получают.
        /// </summary>
        private DateTimeOffset? ReadMoment(NpgsqlDataReader reader, int ordinal, string column)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            var value = reader.GetValue(ordinal);

            if (value is DateTimeOffset moment)
            {
                return moment;
            }

            if (value is DateTime wall)
            {
                return wall.Kind switch
                {
                    DateTimeKind.Utc => new DateTimeOffset(wall),
                    DateTimeKind.Local => new DateTimeOffset(wall),
                    _ => new DateTimeOffset(
                        DateTime.SpecifyKind(wall, DateTimeKind.Unspecified),
                        _calendar.TimeZone.GetUtcOffset(wall))
                };
            }

            throw new InvalidOperationException(
                $"В витрине МИАС колонка {column} имеет неожиданный тип " +
                $"{value.GetType().Name}: ожидался timestamp.");
        }

        private sealed record Ordinals(
            int ClientId,
            int ActionId,
            int PatientFullName,
            int PatientBirthDate,
            int PatientSex,
            int AdmissionDatetime,
            int MovementDatetime,
            int PrevDepartment,
            int DepartmentName,
            int PlacementName,
            int BedCustom,
            int StatusText,
            int CaregiverClientId,
            int CaregiverFullName,
            int Patronage,
            int PregnancyWeek,
            int DiagFinal,
            int DiagPreliminary,
            int LastLoadedAt);
    }
}
