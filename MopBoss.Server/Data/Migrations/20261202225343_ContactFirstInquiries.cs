using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MopBoss.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ContactFirstInquiries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_QuoteRequests_Status",
                table: "QuoteRequests");

            migrationBuilder.AlterColumn<string>(
                name: "SquareFeet",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "Property",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "Frequency",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<int>(
                name: "Bedrooms",
                table: "QuoteRequests",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<int>(
                name: "Bathrooms",
                table: "QuoteRequests",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<string>(
                name: "AppointmentDetails",
                table: "QuoteRequests",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionNotes",
                table: "QuoteRequests",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreferredContact",
                table: "QuoteRequests",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PropertyAddress",
                table: "QuoteRequests",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WalkthroughAtUtc",
                table: "QuoteRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuoteRequests_WalkthroughAtUtc",
                table: "QuoteRequests",
                column: "WalkthroughAtUtc",
                filter: "[WalkthroughAtUtc] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuoteRequests_PreferredContact",
                table: "QuoteRequests",
                sql: "[PreferredContact] IS NULL OR [PreferredContact] IN ('Call','Text','Email')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuoteRequests_Status",
                table: "QuoteRequests",
                sql: "[Status] IN ('New','Contacted','WalkthroughScheduled','WalkthroughCompleted','Quoted','Scheduled','Completed','Cancelled')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_QuoteRequests_WalkthroughAtUtc",
                table: "QuoteRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_QuoteRequests_PreferredContact",
                table: "QuoteRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_QuoteRequests_Status",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "AppointmentDetails",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "InspectionNotes",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "PreferredContact",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "PropertyAddress",
                table: "QuoteRequests");

            migrationBuilder.DropColumn(
                name: "WalkthroughAtUtc",
                table: "QuoteRequests");

            migrationBuilder.AlterColumn<string>(
                name: "SquareFeet",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Property",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Frequency",
                table: "QuoteRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "Bedrooms",
                table: "QuoteRequests",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "Bathrooms",
                table: "QuoteRequests",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuoteRequests_Status",
                table: "QuoteRequests",
                sql: "[Status] IN ('New','Contacted','Quoted','Scheduled','Completed','Cancelled')");
        }
    }
}
