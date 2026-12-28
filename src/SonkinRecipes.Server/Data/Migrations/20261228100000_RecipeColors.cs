using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SonkinRecipes.Server.Data.Migrations;

/// <summary>Gives the recipes from before there were colours one each, in turn. The tables stay the same.</summary>
[DbContext(typeof(AppDb))]
[Migration("20261228100000_RecipeColors")]
public class RecipeColors : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE Recipes SET Json = json_set(Json, '$.color', CASE turn.Place % 6
            WHEN 0 THEN 'sky' WHEN 1 THEN 'butter' WHEN 2 THEN 'sage' WHEN 3 THEN 'rhubarb' WHEN 4 THEN 'plum' ELSE 'apricot' END)
        FROM (SELECT Id, ROW_NUMBER() OVER (ORDER BY UpdatedAt, Id) - 1 AS Place FROM Recipes) AS turn
        WHERE turn.Id = Recipes.Id AND json_extract(Recipes.Json, '$.color') IS NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("UPDATE Recipes SET Json = json_remove(Json, '$.color');");
}
