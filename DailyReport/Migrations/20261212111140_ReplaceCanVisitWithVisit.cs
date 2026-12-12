using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DailyReport.Migrations;

/// <inheritdoc />
public partial class _20261212111140_ReplaceCanVisitWithVisit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Старое булево поле посещений удаляем вместе со значениями: у всех
        // пациентов посещения запрещены по умолчанию и в бланк не печатаются.
        migrationBuilder.DropColumn(
            name: "CanVisit",
            table: "Patients");

        migrationBuilder.AddColumn<int>(
            name: "Visit",
            table: "Patients",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Visit",
            table: "Patients");

        migrationBuilder.AddColumn<bool>(
            name: "CanVisit",
            table: "Patients",
            type: "INTEGER",
            nullable: false,
            defaultValue: true);
    }
}
