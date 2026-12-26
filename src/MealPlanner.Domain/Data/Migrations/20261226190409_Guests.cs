using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261226190409_Guests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Guests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                Likes = table.Column<List<string>>(type: "text[]", nullable: false),
                Dislikes = table.Column<List<string>>(type: "text[]", nullable: false),
                DietaryRestrictions = table.Column<List<string>>(type: "text[]", nullable: false),
                IdentityUserId = table.Column<string>(type: "text", nullable: true),
                LinkTokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LinkExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Guests", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "GuestDinners",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuestDinners", x => x.Id);
                table.ForeignKey(
                    name: "FK_GuestDinners_Guests_GuestId",
                    column: x => x.GuestId,
                    principalTable: "Guests",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GuestDinners_GuestId_Date",
            table: "GuestDinners",
            columns: new[] { "GuestId", "Date" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Guests_LinkTokenHash",
            table: "Guests",
            column: "LinkTokenHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuestDinners");

        migrationBuilder.DropTable(
            name: "Guests");
    }
}
