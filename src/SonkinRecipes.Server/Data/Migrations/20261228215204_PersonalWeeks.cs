using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SonkinRecipes.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261228215204_PersonalWeeks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // SQLite cannot change a primary key, so the weeks move to a new table.
        migrationBuilder.RenameTable(name: "Weeks", newName: "SharedWeeks");

        migrationBuilder.CreateTable(
            name: "Weeks",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Weeks", x => new { x.OwnerId, x.Id });
                table.ForeignKey(
                    name: "FK_Weeks_Users_OwnerId",
                    column: x => x.OwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Everyone could see and change these weeks, and nothing says who planned them.
        // So everyone gets a copy of their own, and nobody loses a plan.
        migrationBuilder.Sql("INSERT INTO Weeks (OwnerId, Id, Json) SELECT Users.Id, SharedWeeks.Id, SharedWeeks.Json FROM SharedWeeks CROSS JOIN Users;");

        migrationBuilder.DropTable(name: "SharedWeeks");

        migrationBuilder.CreateTable(
            name: "WeekShares",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                MemberId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WeekShares", x => new { x.OwnerId, x.MemberId });
                table.ForeignKey(
                    name: "FK_WeekShares_Users_MemberId",
                    column: x => x.MemberId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_WeekShares_Users_OwnerId",
                    column: x => x.OwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WeekShares_MemberId",
            table: "WeekShares",
            column: "MemberId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "WeekShares");

        migrationBuilder.RenameTable(name: "Weeks", newName: "PersonalWeeks");

        migrationBuilder.CreateTable(
            name: "Weeks",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Weeks", x => x.Id);
            });

        // There is only room for one of each week, so the first account's goes before the others.
        migrationBuilder.Sql("INSERT OR IGNORE INTO Weeks (Id, Json) SELECT Id, Json FROM PersonalWeeks ORDER BY OwnerId;");

        migrationBuilder.DropTable(name: "PersonalWeeks");
    }
}
