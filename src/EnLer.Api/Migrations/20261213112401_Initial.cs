using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace EnLer.Api.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Groups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    NameKey = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Groups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Words",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GroupId = table.Column<int>(type: "INTEGER", nullable: false),
                    Term = table.Column<string>(type: "TEXT", nullable: false),
                    TermKey = table.Column<string>(type: "TEXT", nullable: false),
                    Translation = table.Column<string>(type: "TEXT", nullable: false),
                    Example = table.Column<string>(type: "TEXT", nullable: false),
                    DueAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IntervalDays = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Words", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Words_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Reviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WordId = table.Column<int>(type: "INTEGER", nullable: false),
                    Rating = table.Column<int>(type: "INTEGER", nullable: false),
                    ReviewedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    NextDueAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reviews_Words_WordId",
                        column: x => x.WordId,
                        principalTable: "Words",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Groups",
                columns: new[] { "Id", "Name", "NameKey" },
                values: new object[,]
                {
                    { 1, "Work", "WORK" },
                    { 2, "Travel", "TRAVEL" },
                    { 3, "Decisions", "DECISIONS" }
                });

            migrationBuilder.InsertData(
                table: "Words",
                columns: new[] { "Id", "DueAt", "Example", "GroupId", "IntervalDays", "Term", "TermKey", "Translation" },
                values: new object[,]
                {
                    { 1, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "I take responsibility for the project.", 1, 0, "take responsibility", "TAKE RESPONSIBILITY", "брати на себе відповідальність" },
                    { 2, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Call me if you run into trouble.", 2, 0, "run into trouble", "RUN INTO TROUBLE", "зіткнутися з труднощами" },
                    { 3, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "We need to come up with a solution.", 3, 0, "come up with a solution", "COME UP WITH A SOLUTION", "знайти рішення" },
                    { 4, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "We stayed late to meet a deadline.", 1, 0, "meet a deadline", "MEET A DEADLINE", "вкластися у строк" },
                    { 5, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "You'll make progress with practice.", 1, 0, "make progress", "MAKE PROGRESS", "досягати успіхів" },
                    { 6, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Let's book a flight to Rome.", 2, 0, "book a flight", "BOOK A FLIGHT", "забронювати авіаквиток" },
                    { 7, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Take a map so you don't get lost.", 2, 0, "get lost", "GET LOST", "заблукати" },
                    { 8, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Let's weigh the options before we decide.", 3, 0, "weigh the options", "WEIGH THE OPTIONS", "зважити варіанти" },
                    { 9, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "It's time to make a choice.", 3, 0, "make a choice", "MAKE A CHOICE", "зробити вибір" },
                    { 10, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "I rarely work overtime.", 1, 0, "work overtime", "WORK OVERTIME", "працювати понаднормово" },
                    { 11, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "We can check in online.", 2, 0, "check in", "CHECK IN", "зареєструватися" },
                    { 12, new DateTime(1970, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Call me if you change your mind.", 3, 0, "change your mind", "CHANGE YOUR MIND", "передумати" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Groups_NameKey",
                table: "Groups",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_WordId",
                table: "Reviews",
                column: "WordId");

            migrationBuilder.CreateIndex(
                name: "IX_Words_GroupId_TermKey",
                table: "Words",
                columns: new[] { "GroupId", "TermKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Reviews");

            migrationBuilder.DropTable(
                name: "Words");

            migrationBuilder.DropTable(
                name: "Groups");
        }
    }
}
