using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MopBoss.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ServiceKey",
                table: "QuoteRequests",
                type: "varchar(40)",
                unicode: false,
                maxLength: 40,
                nullable: true);

            // Existing requests keep their stored name; the built-in services get their ids.
            // EXEC: the column is added in the same batch, so the UPDATE compiles separately.
            migrationBuilder.Sql(
                """
                EXEC(N'UPDATE dbo.QuoteRequests SET ServiceKey = CASE Service
                    WHEN N''Residential Cleaning'' THEN ''residential''
                    WHEN N''Deep Cleaning'' THEN ''deep''
                    WHEN N''Move-In / Move-Out'' THEN ''move-in-move-out''
                    WHEN N''Recurring Housekeeping'' THEN ''recurring''
                    WHEN N''Specialty Cleaning'' THEN ''specialty''
                END
                WHERE ServiceKey IS NULL;');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ServiceKey",
                table: "QuoteRequests");
        }
    }
}
