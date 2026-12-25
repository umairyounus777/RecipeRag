using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RecipeRag.Api.Data;

#nullable disable

namespace RecipeRag.Api.Migrations;

[DbContext(typeof(RecipeDbContext))]
[Migration("20261203180000_AddRecipeIngestionReview")]
public partial class AddRecipeIngestionReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "CanonicalSourceUrl", table: "Recipes", type: "character varying(2000)", maxLength: 2000, nullable: true);
        migrationBuilder.AddColumn<string>(name: "ContentHash", table: "Recipes", type: "character varying(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "LicenseInfo", table: "Recipes", type: "character varying(1000)", maxLength: 1000, nullable: true);
        migrationBuilder.AddColumn<string>(name: "ParserName", table: "Recipes", type: "character varying(100)", maxLength: 100, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "RetrievedAt", table: "Recipes", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(name: "ReviewStatus", table: "Recipes", type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Published");
        migrationBuilder.CreateIndex(name: "IX_Recipes_CanonicalSourceUrl", table: "Recipes", column: "CanonicalSourceUrl", unique: true, filter: "\"CanonicalSourceUrl\" IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_Recipes_ContentHash", table: "Recipes", column: "ContentHash", unique: true, filter: "\"ContentHash\" IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Recipes_CanonicalSourceUrl", table: "Recipes");
        migrationBuilder.DropIndex(name: "IX_Recipes_ContentHash", table: "Recipes");
        migrationBuilder.DropColumn(name: "CanonicalSourceUrl", table: "Recipes");
        migrationBuilder.DropColumn(name: "ContentHash", table: "Recipes");
        migrationBuilder.DropColumn(name: "LicenseInfo", table: "Recipes");
        migrationBuilder.DropColumn(name: "ParserName", table: "Recipes");
        migrationBuilder.DropColumn(name: "RetrievedAt", table: "Recipes");
        migrationBuilder.DropColumn(name: "ReviewStatus", table: "Recipes");
    }
}
