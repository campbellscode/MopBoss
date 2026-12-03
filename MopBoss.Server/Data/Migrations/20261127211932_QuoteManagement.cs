using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MopBoss.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class QuoteManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                table: "QuoteRequests",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FollowUpDueUtc",
                table: "QuoteRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "QuotedPrice",
                table: "QuoteRequests",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "QuoteRequests",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScheduledForUtc",
                table: "QuoteRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "QuoteActivity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuoteRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    FromStatus = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    ToStatus = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteActivity", x => x.Id);
                    table.CheckConstraint("CK_QuoteActivity_Amount", "[Amount] IS NULL OR [Amount] >= 0");
                    table.ForeignKey(
                        name: "FK_QuoteActivity_QuoteRequests_QuoteRequestId",
                        column: x => x.QuoteRequestId,
                        principalTable: "QuoteRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteRequests_FollowUpDueUtc",
                table: "QuoteRequests",
                column: "FollowUpDueUtc",
                filter: "[FollowUpDueUtc] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteActivity_CreatedAtUtc",
                table: "QuoteActivity",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteActivity_QuoteRequestId_Id",
                table: "QuoteActivity",
                columns: new[] { "QuoteRequestId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuoteActivity");

            migrationBuilder.DropIndex(
                name: "IX_QuoteRequests_FollowUpDueUtc",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "FollowUpDueUtc",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "QuotedPrice",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "ScheduledForUtc",
                table: "QuoteRequests");
        }
    }
}
