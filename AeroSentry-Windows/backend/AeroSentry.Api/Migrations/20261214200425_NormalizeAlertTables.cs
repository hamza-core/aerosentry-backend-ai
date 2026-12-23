using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeAlertTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_DetectionEvents_DetectionEventId",
                table: "Alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_Properties_PropertyId",
                table: "Alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_WallCells_CellId",
                table: "Alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_Walls_WallId",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_CellId",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_PropertyId_CreatedAtUtc",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_WallId",
                table: "Alerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_Probability",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Simulated",
                table: "FlightLogs");

            migrationBuilder.DropColumn(
                name: "CellId",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "CellLabel",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "Probability",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "WallId",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "ByName",
                table: "AlertActions");

            migrationBuilder.DropColumn(
                name: "ByRole",
                table: "AlertActions");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_CreatedAtUtc",
                table: "Alerts",
                column: "CreatedAtUtc");

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_DetectionEvents_DetectionEventId",
                table: "Alerts",
                column: "DetectionEventId",
                principalTable: "DetectionEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_DetectionEvents_DetectionEventId",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_CreatedAtUtc",
                table: "Alerts");

            migrationBuilder.AddColumn<bool>(
                name: "Simulated",
                table: "FlightLogs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CellId",
                table: "Alerts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CellLabel",
                table: "Alerts",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Probability",
                table: "Alerts",
                type: "float",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<Guid>(
                name: "PropertyId",
                table: "Alerts",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "WallId",
                table: "Alerts",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "ByName",
                table: "AlertActions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ByRole",
                table: "AlertActions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            // Reconstruct the removed columns from their current sources before restoring the foreign keys.
            migrationBuilder.Sql(@"
                UPDATE a
                SET a.PropertyId = w.PropertyId, a.WallId = e.WallId, a.CellId = e.CellId,
                    a.CellLabel = e.CellLabel, a.Probability = e.Probability
                FROM Alerts a
                JOIN DetectionEvents e ON e.Id = a.DetectionEventId
                JOIN Walls w ON w.Id = e.WallId;

                UPDATE a
                SET a.ByName = u.FullName, a.ByRole = u.Role
                FROM AlertActions a
                JOIN Users u ON u.Id = a.ByUserId;

                UPDATE f
                SET f.Simulated = d.IsSimulated
                FROM FlightLogs f
                JOIN Drones d ON d.Id = f.DroneId;");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_CellId",
                table: "Alerts",
                column: "CellId");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_PropertyId_CreatedAtUtc",
                table: "Alerts",
                columns: new[] { "PropertyId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_WallId",
                table: "Alerts",
                column: "WallId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_Probability",
                table: "Alerts",
                sql: "[Probability] >= 0 AND [Probability] <= 1");

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_DetectionEvents_DetectionEventId",
                table: "Alerts",
                column: "DetectionEventId",
                principalTable: "DetectionEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_Properties_PropertyId",
                table: "Alerts",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_WallCells_CellId",
                table: "Alerts",
                column: "CellId",
                principalTable: "WallCells",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_Walls_WallId",
                table: "Alerts",
                column: "WallId",
                principalTable: "Walls",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
