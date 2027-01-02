using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueenZone.Data.Migrations;

/// <inheritdoc />
public partial class _20270102131117_IndexNewsCandidateTitleHash : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "TitleHash",
            table: "NewsCandidates",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_NewsCandidates_TitleHash_DiscoveredAt_Id",
            table: "NewsCandidates",
            columns: new[] { "TitleHash", "DiscoveredAt", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_NewsCandidates_TitleHash_DiscoveredAt_Id",
            table: "NewsCandidates");

        migrationBuilder.DropColumn(
            name: "TitleHash",
            table: "NewsCandidates");
    }
}
