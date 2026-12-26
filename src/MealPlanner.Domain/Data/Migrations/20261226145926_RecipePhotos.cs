using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <inheritdoc />
public partial class _20261226145926_RecipePhotos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PhotoUrl",
            table: "Recipes",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "RecipePhotos",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                Token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Jpeg = table.Column<byte[]>(type: "bytea", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipePhotos", x => x.Id);
                table.ForeignKey(
                    name: "FK_RecipePhotos_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RecipePhotos_RecipeId",
            table: "RecipePhotos",
            column: "RecipeId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecipePhotos_Token",
            table: "RecipePhotos",
            column: "Token",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RecipePhotos");

        migrationBuilder.DropColumn(
            name: "PhotoUrl",
            table: "Recipes");
    }
}
