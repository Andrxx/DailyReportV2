using System.Data;
using DailyReport.Services.Reporting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DailyReport.Services.Samson.Mart
{
    /// <summary>
    /// Чтение СОГЛАСОВАННОЙ витрины сводки <c>mart_patient_slice</c> (PostgreSQL)
    /// через ADO.NET.
    ///
    /// Почему ADO.NET, а не EF: витрина — ЧУЖАЯ база. К ней не применяются миграции,
    /// её сущности не отслеживаются, <c>dotnet ef</c> не должен её видеть. Поэтому
    /// здесь только <see cref="NpgsqlConnection"/> + явный список колонок
    /// (никакого <c>SELECT *</c>: пропавшая или переименованная колонка должна дать
    /// понятную ошибку, а не тихо съехать в чужое поле).
    ///
    /// Смысловой шов: этот класс знает ТОЛЬКО физическую схему и типы колонок.
    /// Правила «как из строки получается наша строка» — в
    /// <see cref="SamsonSummaryMartMapper"/>. Дальше работает существующая цепочка
    /// <see cref="SamsonMartAggregator"/> → <see cref="SamsonReportMapper"/> →
    /// <c>DepReports</c>, поэтому подключение боевой витрины сводится к строке
    /// подключения и флагу <c>Samson:Transport = Postgres</c>, а не к переписыванию
    /// импорта.
    ///
    /// Правила чтения:
    /// - ОДИН запрос = один срез. Загрузчик витрины пишет одной транзакцией
    ///   (<c>DELETE</c> + <c>INSERT</c> + <c>COMMIT</c>), поэтому смеси двух пачек
    ///   в одном <c>SELECT</c> быть не может; дополнительно проверяем, что
    ///   <c>snapshot_at</c> у всех строк совпадает;
    /// - время фиксации — ТОЛЬКО <c>snapshot_at</c> из витрины, момент нашего чтения
    ///   не подставляется никогда;
    /// - <c>NULL</c> и пустая строка остаются <c>null</c>: «данных нет» и «ноль» —
    ///   разные вещи;
    /// - только <c>SELECT</c>: запись в витрину запрещена.
    /// </summary>
    public sealed class SamsonSummaryMartReader : ISamsonMartReader
    {
        /// <summary>Колонки перечислены явно и в фиксированном порядке.</summary>
        private const string SelectSql = """
            SELECT snapshot_at,
                   schema_version,
                   department_id,
                   department_name,
                   patient_id,
                   patient_fio,
                   birth_date,
                   sex,
                   admission_date,
                   ward_number,
                   ward_id,
                   mkb_code,
                   mkb_text,
                   patient_status,
                   status_at,
                   received_at,
                   arrival_type,
                   departure_type,
                   needs_care,
                   care_disordered,
                   oxygen_type,
                   transportability,
                   is_pregnant,
                   is_rest_zone,
                   is_out_region,
                   is_foreign_citizen,
                   is_lnr_dnr,
                   is_other_ukraine,
                   has_rash,
                   has_care_risk,
                   is_untouchable
            FROM public.mart_patient_slice
            """;

        private readonly SamsonOptions _options;
        private readonly ReportingCalendar _calendar;

        public SamsonSummaryMartReader(
            IOptions<SamsonOptions> options,
            ReportingCalendar calendar)
        {
            _options = options.Value;
            _calendar = calendar;
        }

        public async Task<SamsonMartReadResult> ReadAsync(
            DateOnly reportDate,
            CancellationToken cancellationToken = default)
        {
            // reportDate здесь не нужен: витрина хранит ТОЛЬКО текущий срез и
            // истории не имеет. Параметр оставлен ради общего контракта (моки
            // якорят к нему времена событий), импорт за прошлые сутки из этой
            // витрины невозможен по её природе.
            _ = reportDate;

            if (string.IsNullOrWhiteSpace(_options.ConnectionString))
            {
                return SamsonMartReadResult.Failed(
                    "Не задана строка подключения к витрине «Самсона» (Samson__ConnectionString). " +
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

                // Один statement — один согласованный снимок таблицы в PostgreSQL,
                // отдельная транзакция REPEATABLE READ не требуется.
                await using var reader = await command.ExecuteReaderAsync(
                    CommandBehavior.SingleResult,
                    cancellationToken);

                var ordinals = ReadOrdinals(reader);
                var rows = new List<SamsonMartRow>();
                DateTimeOffset? snapshotAt = null;
                int? version = null;

                while (await reader.ReadAsync(cancellationToken))
                {
                    var record = ReadRecord(reader, ordinals);

                    var snapshot = record.SnapshotAt
                        ?? throw new InvalidOperationException(
                            "В витрине «Самсона» пустое время фиксации данных (snapshot_at). " +
                            "Импорт не выполнен.");

                    if (snapshotAt is null)
                    {
                        snapshotAt = snapshot;
                    }
                    else if (snapshotAt != snapshot)
                    {
                        return SamsonMartReadResult.Failed(
                            "В витрине «Самсона» смешаны два среза: у строк разное snapshot_at. " +
                            "Импорт не выполнен, данные в нашей базе не менялись.");
                    }

                    if (version is null)
                    {
                        version = record.SchemaVersion;
                    }
                    else if (version != record.SchemaVersion)
                    {
                        return SamsonMartReadResult.Failed(
                            "В витрине «Самсона» смешаны две версии схемы: у строк разный schema_version. " +
                            "Импорт не выполнен, данные в нашей базе не менялись.");
                    }

                    rows.Add(SamsonSummaryMartMapper.Map(record));
                }

                if (rows.Count == 0 || snapshotAt is null)
                {
                    return SamsonMartReadResult.Failed(
                        "Витрина «Самсона» (mart_patient_slice) пуста: ни одной строки нет. " +
                        "Данные в нашей базе не менялись.");
                }

                return SamsonMartReadResult.Ok(new SamsonMartSlice
                {
                    SnapshotAt = snapshotAt.Value,
                    SchemaVersion = version ?? 1,
                    Rows = rows,

                    // Согласованная витрина включает выбывших, переведённых и умерших,
                    // поэтому закрытые движения известны.
                    ClosedMovementsMissing = false,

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
                    "В витрине «Самсона» нет ожидаемой колонки: " +
                    $"{ex.MessageText.Trim()} Импорт не выполнен, данные в нашей базе не менялись.");
            }
            catch (InvalidOperationException ex)
            {
                // Сюда попадают ошибки правил маппинга (пустое snapshot_at, id не
                // помещается в наш int, неожиданный тип колонки). Их сообщение уже
                // говорит, что импорт не выполнен, поэтому не маскируем его словом
                // «витрина недоступна»: причина другая.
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

        private SamsonSummaryMartRecord ReadRecord(NpgsqlDataReader reader, Ordinals ordinals) => new()
        {
            SnapshotAt = ReadMoment(reader, ordinals.SnapshotAt, "snapshot_at"),
            SchemaVersion = reader.IsDBNull(ordinals.SchemaVersion)
                ? 1
                : Convert.ToInt32(reader.GetValue(ordinals.SchemaVersion)),

            DepartmentId = reader.GetInt64(ordinals.DepartmentId),
            DepartmentName = ReadText(reader, ordinals.DepartmentName),

            PatientId = reader.GetInt64(ordinals.PatientId),
            PatientFio = ReadText(reader, ordinals.PatientFio),
            BirthDate = ReadDate(reader, ordinals.BirthDate),
            Sex = ReadText(reader, ordinals.Sex),
            AdmissionDate = ReadDate(reader, ordinals.AdmissionDate),
            WardNumber = ReadText(reader, ordinals.WardNumber),
            WardId = reader.IsDBNull(ordinals.WardId) ? null : reader.GetInt64(ordinals.WardId),
            MkbCode = ReadText(reader, ordinals.MkbCode),
            MkbText = ReadText(reader, ordinals.MkbText),

            PatientStatus = ReadText(reader, ordinals.PatientStatus),
            StatusAt = ReadMoment(reader, ordinals.StatusAt, "status_at"),
            ReceivedAt = ReadMoment(reader, ordinals.ReceivedAt, "received_at"),
            ArrivalType = ReadText(reader, ordinals.ArrivalType),
            DepartureType = ReadText(reader, ordinals.DepartureType),

            NeedsCare = ReadBool(reader, ordinals.NeedsCare),
            CareDisordered = ReadBool(reader, ordinals.CareDisordered),
            OxygenType = ReadText(reader, ordinals.OxygenType),
            Transportability = ReadText(reader, ordinals.Transportability),

            IsPregnant = ReadBool(reader, ordinals.IsPregnant),
            IsRestZone = ReadBool(reader, ordinals.IsRestZone),
            IsOutRegion = ReadBool(reader, ordinals.IsOutRegion),
            IsForeignCitizen = ReadBool(reader, ordinals.IsForeignCitizen),
            IsLnrDnr = ReadBool(reader, ordinals.IsLnrDnr),
            IsOtherUkraine = ReadBool(reader, ordinals.IsOtherUkraine),

            HasRash = ReadBool(reader, ordinals.HasRash),
            HasCareRisk = ReadBool(reader, ordinals.HasCareRisk),
            IsUntouchable = ReadBool(reader, ordinals.IsUntouchable)
        };

        private static Ordinals ReadOrdinals(NpgsqlDataReader reader) => new(
            SnapshotAt: reader.GetOrdinal("snapshot_at"),
            SchemaVersion: reader.GetOrdinal("schema_version"),
            DepartmentId: reader.GetOrdinal("department_id"),
            DepartmentName: reader.GetOrdinal("department_name"),
            PatientId: reader.GetOrdinal("patient_id"),
            PatientFio: reader.GetOrdinal("patient_fio"),
            BirthDate: reader.GetOrdinal("birth_date"),
            Sex: reader.GetOrdinal("sex"),
            AdmissionDate: reader.GetOrdinal("admission_date"),
            WardNumber: reader.GetOrdinal("ward_number"),
            WardId: reader.GetOrdinal("ward_id"),
            MkbCode: reader.GetOrdinal("mkb_code"),
            MkbText: reader.GetOrdinal("mkb_text"),
            PatientStatus: reader.GetOrdinal("patient_status"),
            StatusAt: reader.GetOrdinal("status_at"),
            ReceivedAt: reader.GetOrdinal("received_at"),
            ArrivalType: reader.GetOrdinal("arrival_type"),
            DepartureType: reader.GetOrdinal("departure_type"),
            NeedsCare: reader.GetOrdinal("needs_care"),
            CareDisordered: reader.GetOrdinal("care_disordered"),
            OxygenType: reader.GetOrdinal("oxygen_type"),
            Transportability: reader.GetOrdinal("transportability"),
            IsPregnant: reader.GetOrdinal("is_pregnant"),
            IsRestZone: reader.GetOrdinal("is_rest_zone"),
            IsOutRegion: reader.GetOrdinal("is_out_region"),
            IsForeignCitizen: reader.GetOrdinal("is_foreign_citizen"),
            IsLnrDnr: reader.GetOrdinal("is_lnr_dnr"),
            IsOtherUkraine: reader.GetOrdinal("is_other_ukraine"),
            HasRash: reader.GetOrdinal("has_rash"),
            HasCareRisk: reader.GetOrdinal("has_care_risk"),
            IsUntouchable: reader.GetOrdinal("is_untouchable"));

        private static string? ReadText(NpgsqlDataReader reader, int ordinal)
            => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        private static bool? ReadBool(NpgsqlDataReader reader, int ordinal)
            => reader.IsDBNull(ordinal) ? null : reader.GetBoolean(ordinal);

        private static DateOnly? ReadDate(NpgsqlDataReader reader, int ordinal)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            // Npgsql отдаёт date как DateOnly; запасной вариант — DateTime
            // (например, если колонку завели как timestamp без времени).
            var value = reader.GetValue(ordinal);
            return value switch
            {
                DateOnly date => date,
                DateTime dateTime => DateOnly.FromDateTime(dateTime),
                _ => throw new InvalidOperationException(
                    $"В витрине «Самсона» колонка даты имеет неожиданный тип {value.GetType().Name}.")
            };
        }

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

            // Npgsql отдаёт timestamptz как DateTime с Kind = Utc. Такой момент
            // нельзя считать «местным временем больницы»: получился бы сдвиг на
            // смещение пояса. Пояс применяется ТОЛЬКО к DateTime без вида
            // (колонка заведена как timestamp БЕЗ пояса).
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
                $"В витрине «Самсона» колонка {column} имеет неожиданный тип " +
                $"{value.GetType().Name}: ожидался timestamptz.");
        }

        private sealed record Ordinals(
            int SnapshotAt,
            int SchemaVersion,
            int DepartmentId,
            int DepartmentName,
            int PatientId,
            int PatientFio,
            int BirthDate,
            int Sex,
            int AdmissionDate,
            int WardNumber,
            int WardId,
            int MkbCode,
            int MkbText,
            int PatientStatus,
            int StatusAt,
            int ReceivedAt,
            int ArrivalType,
            int DepartureType,
            int NeedsCare,
            int CareDisordered,
            int OxygenType,
            int Transportability,
            int IsPregnant,
            int IsRestZone,
            int IsOutRegion,
            int IsForeignCitizen,
            int IsLnrDnr,
            int IsOtherUkraine,
            int HasRash,
            int HasCareRisk,
            int IsUntouchable);
    }
}
