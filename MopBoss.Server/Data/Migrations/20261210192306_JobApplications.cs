using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MopBoss.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class JobApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reference = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    PreferredContact = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Availability = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Experience = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    HasTransportation = table.Column<bool>(type: "bit", nullable: false),
                    About = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    EmailStatus = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    EmailAttempts = table.Column<int>(type: "int", nullable: false),
                    NextEmailAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmailLockedUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EmailSentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EmailError = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobApplications", x => x.Id);
                    table.CheckConstraint("CK_JobApplications_PreferredContact", "[PreferredContact] IN ('Call','Text','Email')");
                    table.CheckConstraint("CK_JobApplications_Status", "[Status] IN ('New','Contacted','Hired','NotAFit')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_CreatedAtUtc",
                table: "JobApplications",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_EmailStatus_NextEmailAtUtc",
                table: "JobApplications",
                columns: new[] { "EmailStatus", "NextEmailAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_IdempotencyKey",
                table: "JobApplications",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_PayloadHash_CreatedAtUtc",
                table: "JobApplications",
                columns: new[] { "PayloadHash", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_Reference",
                table: "JobApplications",
                column: "Reference",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobApplications");
        }
    }
}
