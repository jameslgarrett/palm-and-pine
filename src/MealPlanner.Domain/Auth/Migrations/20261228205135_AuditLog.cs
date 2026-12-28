using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Auth.Migrations;

/// <inheritdoc />
public partial class _20261228205135_AuditLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "MadeByUserId",
            table: "PasswordLinks",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ActorId = table.Column<string>(type: "text", nullable: true),
                Actor = table.Column<string>(type: "text", nullable: true),
                AccountId = table.Column<string>(type: "text", nullable: true),
                Account = table.Column<string>(type: "text", nullable: true),
                SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                SessionEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                HouseholdId = table.Column<Guid>(type: "uuid", nullable: true),
                Household = table.Column<string>(type: "text", nullable: true),
                What = table.Column<string>(type: "text", nullable: false),
                Refused = table.Column<bool>(type: "boolean", nullable: false),
                FromBackup = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AuditChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                Table = table.Column<string>(type: "text", nullable: false),
                RowId = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: true),
                Before = table.Column<string>(type: "jsonb", nullable: true),
                After = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditChanges", x => x.Id);
                table.ForeignKey(
                    name: "FK_AuditChanges_AuditEntries_EntryId",
                    column: x => x.EntryId,
                    principalTable: "AuditEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditChanges_EntryId",
            table: "AuditChanges",
            column: "EntryId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEntries_SessionId",
            table: "AuditEntries",
            column: "SessionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AuditChanges");

        migrationBuilder.DropTable(
            name: "AuditEntries");

        migrationBuilder.DropColumn(
            name: "MadeByUserId",
            table: "PasswordLinks");
    }
}
