using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RecipeRag.Api.Migrations;

/// <inheritdoc />
public partial class _20261122203245_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Recipes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Cuisine = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                PrepMinutes = table.Column<int>(type: "integer", nullable: false),
                CookMinutes = table.Column<int>(type: "integer", nullable: false),
                Servings = table.Column<int>(type: "integer", nullable: false),
                Ingredients = table.Column<string[]>(type: "text[]", nullable: false),
                Instructions = table.Column<string[]>(type: "text[]", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Recipes", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_Cuisine",
            table: "Recipes",
            column: "Cuisine");

        migrationBuilder.CreateIndex(
            name: "IX_Recipes_Name",
            table: "Recipes",
            column: "Name");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Recipes");
    }
}
