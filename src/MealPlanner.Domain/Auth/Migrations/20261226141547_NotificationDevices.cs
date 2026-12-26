using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Auth.Migrations;

/// <inheritdoc />
public partial class _20261226141547_NotificationDevices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificationDevices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "text", nullable: false),
                Address = table.Column<string>(type: "text", nullable: false),
                PublicKey = table.Column<string>(type: "text", nullable: false),
                Secret = table.Column<string>(type: "text", nullable: false),
                Site = table.Column<string>(type: "text", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationDevices", x => x.Id);
                table.ForeignKey(
                    name: "FK_NotificationDevices_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "NotificationKeys",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                PublicKey = table.Column<string>(type: "text", nullable: false),
                PrivateKey = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationKeys", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDevices_Address",
            table: "NotificationDevices",
            column: "Address",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDevices_UserId",
            table: "NotificationDevices",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NotificationDevices");

        migrationBuilder.DropTable(
            name: "NotificationKeys");
    }
}
