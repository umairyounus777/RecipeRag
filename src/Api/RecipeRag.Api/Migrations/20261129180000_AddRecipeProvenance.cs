using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RecipeRag.Api.Data;

#nullable disable

namespace RecipeRag.Api.Migrations;

[DbContext(typeof(RecipeDbContext))]
[Migration("20261129180000_AddRecipeProvenance")]
public partial class AddRecipeProvenance : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS vector;");
        migrationBuilder.AddColumn<string>(
            name: "SourceName", table: "Recipes", type: "character varying(200)", maxLength: 200,
            nullable: false, defaultValue: "RecipeRag demo collection");
        migrationBuilder.AddColumn<string>(
            name: "SourceUrl", table: "Recipes", type: "character varying(2000)", maxLength: 2000,
            nullable: true);
        migrationBuilder.Sql("ALTER TABLE \"Recipes\" ADD COLUMN \"Embedding\" vector(1536);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE \"Recipes\" DROP COLUMN \"Embedding\";");
        migrationBuilder.DropColumn(name: "SourceUrl", table: "Recipes");
        migrationBuilder.DropColumn(name: "SourceName", table: "Recipes");
    }
}
