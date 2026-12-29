using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SonkinRecipes.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261228224118_Stars : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Stars",
            columns: table => new
            {
                UserId = table.Column<string>(type: "TEXT", nullable: false),
                RecipeId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Stars", x => new { x.UserId, x.RecipeId });
                table.ForeignKey(
                    name: "FK_Stars_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Stars_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Stars_RecipeId",
            table: "Stars",
            column: "RecipeId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Stars");
    }
}
