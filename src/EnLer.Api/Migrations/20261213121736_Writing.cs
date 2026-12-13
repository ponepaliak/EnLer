using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnLer.Api.Migrations
{
    /// <inheritdoc />
    public partial class Writing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Writing",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Situation = table.Column<string>(type: "TEXT", nullable: true),
                    Planned = table.Column<bool>(type: "INTEGER", nullable: false),
                    Answer = table.Column<string>(type: "TEXT", nullable: true),
                    Submitted = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Grammar = table.Column<bool>(type: "INTEGER", nullable: true),
                    Natural = table.Column<bool>(type: "INTEGER", nullable: true),
                    Context = table.Column<bool>(type: "INTEGER", nullable: true),
                    Feedback = table.Column<string>(type: "TEXT", nullable: true),
                    Correction = table.Column<string>(type: "TEXT", nullable: true),
                    Disputed = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Writing", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WritingTarget",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WordId = table.Column<int>(type: "INTEGER", nullable: false),
                    Term = table.Column<string>(type: "TEXT", nullable: false),
                    Translation = table.Column<string>(type: "TEXT", nullable: false),
                    Group = table.Column<string>(type: "TEXT", nullable: false),
                    Example = table.Column<string>(type: "TEXT", nullable: false),
                    Hint = table.Column<bool>(type: "INTEGER", nullable: false),
                    Verdict = table.Column<string>(type: "TEXT", nullable: true),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    SelfCheck = table.Column<bool>(type: "INTEGER", nullable: true),
                    WritingAttemptId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WritingTarget", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WritingTarget_Writing_WritingAttemptId",
                        column: x => x.WritingAttemptId,
                        principalTable: "Writing",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_WritingTarget_WritingAttemptId",
                table: "WritingTarget",
                column: "WritingAttemptId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WritingTarget");

            migrationBuilder.DropTable(
                name: "Writing");
        }
    }
}
