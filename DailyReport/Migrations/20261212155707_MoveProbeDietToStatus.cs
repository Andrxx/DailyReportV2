using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DailyReport.Migrations;

/// <inheritdoc />
public partial class _20261212155707_MoveProbeDietToStatus : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Диета «зонд» убрана из справочника: старые значения (6) переводим
        // в статус «Зондовое питание» (probe_feeding) и очищаем диету.
        migrationBuilder.Sql("""
            UPDATE "Patients"
            SET "StatusCodes" = CASE
                WHEN "StatusCodes" LIKE '%probe_feeding%' THEN "StatusCodes"
                WHEN "StatusCodes" IS NULL OR TRIM("StatusCodes") IN ('', '[]') THEN '["probe_feeding"]'
                ELSE json_insert("StatusCodes", '$[#]', 'probe_feeding')
            END,
            "Diet" = NULL
            WHERE "Diet" = 6;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Откат данных не предусмотрен: диета «зонд» удалена из справочника,
        // а статус «Зондовое питание» остаётся у пациента.
    }
}
