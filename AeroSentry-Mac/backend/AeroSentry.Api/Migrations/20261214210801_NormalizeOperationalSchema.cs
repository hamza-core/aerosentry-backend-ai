using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeOperationalSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId_PropertyId",
                table: "Drones");

            migrationBuilder.DropForeignKey(
                name: "FK_Drones_Properties_PropertyId",
                table: "Drones");

            migrationBuilder.DropForeignKey(
                name: "FK_WallCellSquares_LaserGrids_LaserGridId",
                table: "WallCellSquares");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_Cameras_CameraId_PropertyId",
                table: "Walls");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_LaserGrids_LaserGridId_PropertyId",
                table: "Walls");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_Properties_PropertyId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_CameraId_PropertyId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_LaserGridId_PropertyId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_PropertyId_Name",
                table: "Walls");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WallCellSquares",
                table: "WallCellSquares");

            migrationBuilder.DropIndex(
                name: "IX_WallCellSquares_LaserGridId_Row_Col",
                table: "WallCellSquares");

            migrationBuilder.DropIndex(
                name: "IX_WallCellSquares_WallCellId_Order",
                table: "WallCellSquares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_LaserGrids_Id_PropertyId",
                table: "LaserGrids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlightLogs_Result",
                table: "FlightLogs");

            migrationBuilder.DropIndex(
                name: "IX_Drones_LaserGridId_PropertyId",
                table: "Drones");

            migrationBuilder.DropIndex(
                name: "IX_Drones_PropertyId_Name",
                table: "Drones");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Cameras_Id_PropertyId",
                table: "Cameras");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_Status",
                table: "Alerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AlertActions_FromStatus",
                table: "AlertActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AlertActions_ToStatus",
                table: "AlertActions");

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "AlertActions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_WallCellSquares",
                table: "WallCellSquares",
                columns: new[] { "WallCellId", "Order" });

            migrationBuilder.CreateTable(
                name: "AlertActionTypes",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ToStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AdminOnly = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertActionTypes", x => x.Code);
                    table.CheckConstraint("CK_AlertActionTypes_Status", "[ToStatus] IN ('New','Acknowledged','FalseAlarm','Closed','Escalated','ConfirmedAuthorized')");
                });

            migrationBuilder.CreateTable(
                name: "FlightAlerts",
                columns: table => new
                {
                    FlightLogId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AlertId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlightAlerts", x => new { x.FlightLogId, x.AlertId });
                    table.ForeignKey(
                        name: "FK_FlightAlerts_Alerts_AlertId",
                        column: x => x.AlertId,
                        principalTable: "Alerts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FlightAlerts_FlightLogs_FlightLogId",
                        column: x => x.FlightLogId,
                        principalTable: "FlightLogs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GridSquares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LaserGridId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Row = table.Column<int>(type: "int", nullable: false),
                    Col = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GridSquares", x => x.Id);
                    table.CheckConstraint("CK_GridSquares_Position", "[Row] >= 0 AND [Col] >= 0");
                    table.ForeignKey(
                        name: "FK_GridSquares_LaserGrids_LaserGridId",
                        column: x => x.LaserGridId,
                        principalTable: "LaserGrids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LaserCutBeams",
                columns: table => new
                {
                    LaserCutId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsX = table.Column<bool>(type: "bit", nullable: false),
                    BeamIndex = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LaserCutBeams", x => new { x.LaserCutId, x.IsX, x.BeamIndex });
                    table.CheckConstraint("CK_LaserCutBeams_Index", "[BeamIndex] >= 0");
                    table.ForeignKey(
                        name: "FK_LaserCutBeams_LaserCuts_LaserCutId",
                        column: x => x.LaserCutId,
                        principalTable: "LaserCuts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WallCellCorners",
                columns: table => new
                {
                    WallCellId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    X = table.Column<double>(type: "float", nullable: false),
                    Y = table.Column<double>(type: "float", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WallCellCorners", x => new { x.WallCellId, x.Position });
                    table.CheckConstraint("CK_WallCellCorners_Point", "[Position] BETWEEN 0 AND 3 AND [X] BETWEEN 0 AND 1 AND [Y] BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_WallCellCorners_WallCells_WallCellId",
                        column: x => x.WallCellId,
                        principalTable: "WallCells",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WallPoints",
                columns: table => new
                {
                    WallId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsTop = table.Column<bool>(type: "bit", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    X = table.Column<double>(type: "float", nullable: false),
                    Y = table.Column<double>(type: "float", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WallPoints", x => new { x.WallId, x.IsTop, x.Position });
                    table.CheckConstraint("CK_WallPoints_Point", "[Position] BETWEEN 0 AND 99 AND [X] BETWEEN 0 AND 1 AND [Y] BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_WallPoints_Walls_WallId",
                        column: x => x.WallId,
                        principalTable: "Walls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AlertTransitions",
                columns: table => new
                {
                    Action = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertTransitions", x => new { x.Action, x.FromStatus });
                    table.CheckConstraint("CK_AlertTransitions_Status", "[FromStatus] IN ('New','Acknowledged','FalseAlarm','Closed','Escalated','ConfirmedAuthorized')");
                    table.ForeignKey(
                        name: "FK_AlertTransitions_AlertActionTypes_Action",
                        column: x => x.Action,
                        principalTable: "AlertActionTypes",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                });

            RunScript(migrationBuilder, "OperationalBackfill.sql");

            migrationBuilder.DropColumn(
                name: "BottomPointsJson",
                table: "Walls");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "Walls");

            migrationBuilder.DropColumn(
                name: "TopPointsJson",
                table: "Walls");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "WallCellSquares");

            migrationBuilder.DropColumn(
                name: "Col",
                table: "WallCellSquares");

            migrationBuilder.DropColumn(
                name: "Row",
                table: "WallCellSquares");

            migrationBuilder.DropColumn(
                name: "CornersJson",
                table: "WallCells");

            migrationBuilder.DropColumn(
                name: "CutX",
                table: "LaserCuts");

            migrationBuilder.DropColumn(
                name: "CutY",
                table: "LaserCuts");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "Drones");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "FromStatus",
                table: "AlertActions");

            migrationBuilder.DropColumn(
                name: "ToStatus",
                table: "AlertActions");

            migrationBuilder.RenameColumn(
                name: "LaserGridId",
                table: "WallCellSquares",
                newName: "GridSquareId");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_CameraId",
                table: "Walls",
                column: "CameraId");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_LaserGridId",
                table: "Walls",
                column: "LaserGridId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Walls_CameraGridPosition",
                table: "Walls",
                sql: "([CameraGridRow] IS NULL AND [CameraGridCol] IS NULL) OR ([LaserGridId] IS NOT NULL AND [CameraGridRow] IS NOT NULL AND [CameraGridCol] IS NOT NULL AND [CameraGridRow] >= 0 AND [CameraGridCol] >= 0)");

            migrationBuilder.CreateIndex(
                name: "IX_WallCellSquares_GridSquareId",
                table: "WallCellSquares",
                column: "GridSquareId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WallCellSquares_Order",
                table: "WallCellSquares",
                sql: "[Order] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_WallCells_WallId_Position",
                table: "WallCells",
                columns: new[] { "WallId", "Position" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WallCells_Position",
                table: "WallCells",
                sql: "[Position] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "([Role] = 'Admin' AND [OwnerAdminId] IS NULL) OR ([Role] = 'Guard' AND [OwnerAdminId] IS NOT NULL AND [OwnerAdminId] <> [Id])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PersonPhotos_Sample",
                table: "PersonPhotos",
                sql: "[FaceWidth] > 0 AND DATALENGTH([Image]) > 0 AND DATALENGTH([Embedding]) = 2048 AND ([Angle] IN ('Front','Left','Right','Up','Down') OR ([Angle] LIKE 'Frame[0-9][0-9]' AND LEN([Angle]) = 7 AND RIGHT([Angle], 2) <> '00'))");

            migrationBuilder.CreateIndex(
                name: "IX_FlightLogs_DroneId",
                table: "FlightLogs",
                column: "DroneId",
                unique: true,
                filter: "[EndedAtUtc] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlightLogs_Lifecycle",
                table: "FlightLogs",
                sql: "[FollowedMoves] >= 0 AND ([ArrivedAtUtc] IS NULL OR [ArrivedAtUtc] >= [StartedAtUtc]) AND (([EndedAtUtc] IS NULL AND [Result] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [Result] IS NOT NULL AND [EndedAtUtc] >= [StartedAtUtc] AND ([ArrivedAtUtc] IS NULL OR [EndedAtUtc] >= [ArrivedAtUtc])))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlightLogs_Result",
                table: "FlightLogs",
                sql: "[Result] IS NULL OR [Result] IN ('Completed','Recalled','Interrupted')");

            migrationBuilder.CreateIndex(
                name: "IX_Drones_LaserGridId",
                table: "Drones",
                column: "LaserGridId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectionEvents_Frame",
                table: "DetectionEvents",
                sql: "[FrameNumber] >= 0 AND [TimestampSeconds] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuthorizedPeople_Embedding",
                table: "AuthorizedPeople",
                sql: "DATALENGTH([MeanEmbedding]) = 2048");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_RecognitionFields",
                table: "Alerts",
                sql: "([RecognizedPersonName] IS NULL AND [RecognizedPersonCategory] IS NULL AND [RecognitionScore] IS NULL AND [RecognizedPersonId] IS NULL AND [AutoResponseSkipped] = 0) OR ([RecognizedPersonName] IS NOT NULL AND LEN([RecognizedPersonName]) > 0 AND [RecognizedPersonCategory] IS NOT NULL AND [RecognizedPersonCategory] IN ('Resident','Visitor','Guard','Other') AND [RecognitionScore] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_AlertActions_Action",
                table: "AlertActions",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_AlertActions_AlertId_Sequence",
                table: "AlertActions",
                columns: new[] { "AlertId", "Sequence" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AlertActions_Sequence",
                table: "AlertActions",
                sql: "[Sequence] >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_FlightAlerts_AlertId",
                table: "FlightAlerts",
                column: "AlertId");

            migrationBuilder.CreateIndex(
                name: "IX_GridSquares_LaserGridId_Row_Col",
                table: "GridSquares",
                columns: new[] { "LaserGridId", "Row", "Col" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AlertActions_AlertActionTypes_Action",
                table: "AlertActions",
                column: "Action",
                principalTable: "AlertActionTypes",
                principalColumn: "Code",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId",
                table: "Drones",
                column: "LaserGridId",
                principalTable: "LaserGrids",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WallCellSquares_GridSquares_GridSquareId",
                table: "WallCellSquares",
                column: "GridSquareId",
                principalTable: "GridSquares",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Walls_Cameras_CameraId",
                table: "Walls",
                column: "CameraId",
                principalTable: "Cameras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Walls_LaserGrids_LaserGridId",
                table: "Walls",
                column: "LaserGridId",
                principalTable: "LaserGrids",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            RunScript(migrationBuilder, "OperationalProcedures.sql");
            RunScript(migrationBuilder, "OperationalRules.sql");
            migrationBuilder.Sql("EXEC dbo.ValidateTopology; EXEC dbo.ValidateOwnership;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Restore the verified database backup to roll back the operational schema.");
        }

        private static void RunScript(MigrationBuilder migrationBuilder, string fileName)
        {
            var assembly = typeof(NormalizeOperationalSchema).Assembly;
            using var stream = assembly.GetManifestResourceStream("AeroSentry.Api.Migrations.Sql." + fileName)
                ?? throw new InvalidOperationException("Missing migration SQL: " + fileName);
            using var reader = new System.IO.StreamReader(stream);
            foreach (var batch in System.Text.RegularExpressions.Regex.Split(reader.ReadToEnd(), @"(?im)^GO[ 	]*?$"))
            {
                if (!string.IsNullOrWhiteSpace(batch))
                {
                    migrationBuilder.Sql("EXEC(N'" + batch.Replace("'", "''") + "');");
                }
            }
        }
    }
}
