using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddLaserLive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeviceId",
                table: "LaserGrids",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginCorner",
                table: "LaserGrids",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "TopLeft");

            migrationBuilder.CreateTable(
                name: "LaserCuts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LaserGridId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    X = table.Column<int>(type: "int", nullable: true),
                    Y = table.Column<int>(type: "int", nullable: true),
                    CutX = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CutY = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Simulated = table.Column<bool>(type: "bit", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LaserCuts", x => x.Id);
                    table.CheckConstraint("CK_LaserCuts_X", "[X] IS NULL OR [X] >= 0");
                    table.CheckConstraint("CK_LaserCuts_Y", "[Y] IS NULL OR [Y] >= 0");
                    table.ForeignKey(
                        name: "FK_LaserCuts_LaserGrids_LaserGridId",
                        column: x => x.LaserGridId,
                        principalTable: "LaserGrids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LaserGrids_DeviceId",
                table: "LaserGrids",
                column: "DeviceId",
                unique: true,
                filter: "[DeviceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LaserGrids_OriginCorner",
                table: "LaserGrids",
                sql: "[OriginCorner] IN ('TopLeft','TopRight','BottomLeft','BottomRight')");

            migrationBuilder.CreateIndex(
                name: "IX_LaserCuts_LaserGridId_AtUtc",
                table: "LaserCuts",
                columns: new[] { "LaserGridId", "AtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LaserCuts");

            migrationBuilder.DropIndex(
                name: "IX_LaserGrids_DeviceId",
                table: "LaserGrids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LaserGrids_OriginCorner",
                table: "LaserGrids");

            migrationBuilder.DropColumn(
                name: "DeviceId",
                table: "LaserGrids");

            migrationBuilder.DropColumn(
                name: "OriginCorner",
                table: "LaserGrids");
        }
    }
}
