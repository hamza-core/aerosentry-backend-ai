using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertDroneTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FlightLogs_Trigger",
                table: "FlightLogs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlightLogs_Trigger",
                table: "FlightLogs",
                sql: "[Trigger] IN ('Laser','Manual','Alert')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FlightLogs_Trigger",
                table: "FlightLogs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlightLogs_Trigger",
                table: "FlightLogs",
                sql: "[Trigger] IN ('Laser','Manual')");
        }
    }
}
