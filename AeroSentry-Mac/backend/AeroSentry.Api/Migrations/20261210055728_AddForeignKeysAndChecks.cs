using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddForeignKeysAndChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Before the new foreign keys: a database made with the older version may hold references to rows
            // that were deleted. Without this clean-up, adding a foreign key would fail on such a database.
            // Cell and person: the alert keeps the label / name as text, so only the broken link is removed.
            migrationBuilder.Sql(@"UPDATE Alerts SET CellId = NULL
                WHERE CellId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM WallCells c WHERE c.Id = Alerts.CellId)");
            migrationBuilder.Sql(@"UPDATE DetectionEvents SET CellId = NULL
                WHERE CellId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM WallCells c WHERE c.Id = DetectionEvents.CellId)");
            migrationBuilder.Sql(@"UPDATE Alerts SET RecognizedPersonId = NULL
                WHERE RecognizedPersonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM AuthorizedPeople p WHERE p.Id = Alerts.RecognizedPersonId)");
            // Action history of a deleted user: the row stays (ByName and ByRole still say who it was),
            // and it is linked to the owner of the property, because the column can not be empty.
            migrationBuilder.Sql(@"UPDATE x SET x.ByUserId = pr.OwnerAdminId
                FROM AlertActions x
                JOIN Alerts a ON a.Id = x.AlertId
                JOIN Properties pr ON pr.Id = a.PropertyId
                WHERE NOT EXISTS (SELECT 1 FROM Users u WHERE u.Id = x.ByUserId)");

            migrationBuilder.AlterColumn<string>(
                name: "Role",
                table: "Users",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "FullName",
                table: "Users",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Walls_DetectionThreshold",
                table: "Walls",
                sql: "[DetectionThreshold] IS NULL OR ([DetectionThreshold] >= 0 AND [DetectionThreshold] <= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Walls_FrameSize",
                table: "Walls",
                sql: "[FrameWidth] > 0 AND [FrameHeight] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WallCells_Length",
                table: "WallCells",
                sql: "[LengthMeters] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "[Role] IN ('Admin','Guard')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Properties_CoordinatePair",
                table: "Properties",
                sql: "([Latitude] IS NULL AND [Longitude] IS NULL) OR ([Latitude] IS NOT NULL AND [Longitude] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Properties_Latitude",
                table: "Properties",
                sql: "[Latitude] IS NULL OR ([Latitude] >= -90 AND [Latitude] <= 90)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Properties_Longitude",
                table: "Properties",
                sql: "[Longitude] IS NULL OR ([Longitude] >= -180 AND [Longitude] <= 180)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LaserGrids_Columns",
                table: "LaserGrids",
                sql: "[Columns] >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LaserGrids_Rows",
                table: "LaserGrids",
                sql: "[Rows] >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LaserGrids_SquareSize",
                table: "LaserGrids",
                sql: "[SquareSizeMeters] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_CellId",
                table: "DetectionEvents",
                column: "CellId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectionEvents_Probability",
                table: "DetectionEvents",
                sql: "[Probability] >= 0 AND [Probability] <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DetectionEvents_Threshold",
                table: "DetectionEvents",
                sql: "[Threshold] >= 0 AND [Threshold] <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Cameras_Port",
                table: "Cameras",
                sql: "[Port] >= 1 AND [Port] <= 65535");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Cameras_SourceType",
                table: "Cameras",
                sql: "[SourceType] IN ('MobileApp','Onvif','Rtsp')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuthorizedPeople_Category",
                table: "AuthorizedPeople",
                sql: "[Category] IN ('Resident','Visitor','Guard','Other')");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_CellId",
                table: "Alerts",
                column: "CellId");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_RecognizedPersonId",
                table: "Alerts",
                column: "RecognizedPersonId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_Probability",
                table: "Alerts",
                sql: "[Probability] >= 0 AND [Probability] <= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_RecognitionScore",
                table: "Alerts",
                sql: "[RecognitionScore] IS NULL OR ([RecognitionScore] >= 0 AND [RecognitionScore] <= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_Status",
                table: "Alerts",
                sql: "[Status] IN ('New','Acknowledged','FalseAlarm','Closed','Escalated','ConfirmedAuthorized')");

            migrationBuilder.CreateIndex(
                name: "IX_AlertActions_ByUserId",
                table: "AlertActions",
                column: "ByUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AlertActions_FromStatus",
                table: "AlertActions",
                sql: "[FromStatus] IN ('New','Acknowledged','FalseAlarm','Closed','Escalated','ConfirmedAuthorized')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AlertActions_ToStatus",
                table: "AlertActions",
                sql: "[ToStatus] IN ('New','Acknowledged','FalseAlarm','Closed','Escalated','ConfirmedAuthorized')");

            migrationBuilder.AddForeignKey(
                name: "FK_AlertActions_Users_ByUserId",
                table: "AlertActions",
                column: "ByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Alerts_AuthorizedPeople_RecognizedPersonId",
                table: "Alerts",
                column: "RecognizedPersonId",
                principalTable: "AuthorizedPeople",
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
                name: "FK_DetectionEvents_WallCells_CellId",
                table: "DetectionEvents",
                column: "CellId",
                principalTable: "WallCells",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AlertActions_Users_ByUserId",
                table: "AlertActions");

            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_AuthorizedPeople_RecognizedPersonId",
                table: "Alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_Alerts_WallCells_CellId",
                table: "Alerts");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectionEvents_WallCells_CellId",
                table: "DetectionEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Walls_DetectionThreshold",
                table: "Walls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Walls_FrameSize",
                table: "Walls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WallCells_Length",
                table: "WallCells");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Properties_CoordinatePair",
                table: "Properties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Properties_Latitude",
                table: "Properties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Properties_Longitude",
                table: "Properties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LaserGrids_Columns",
                table: "LaserGrids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LaserGrids_Rows",
                table: "LaserGrids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LaserGrids_SquareSize",
                table: "LaserGrids");

            migrationBuilder.DropIndex(
                name: "IX_DetectionEvents_CellId",
                table: "DetectionEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectionEvents_Probability",
                table: "DetectionEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DetectionEvents_Threshold",
                table: "DetectionEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Cameras_Port",
                table: "Cameras");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Cameras_SourceType",
                table: "Cameras");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuthorizedPeople_Category",
                table: "AuthorizedPeople");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_CellId",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_RecognizedPersonId",
                table: "Alerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_Probability",
                table: "Alerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_RecognitionScore",
                table: "Alerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_Status",
                table: "Alerts");

            migrationBuilder.DropIndex(
                name: "IX_AlertActions_ByUserId",
                table: "AlertActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AlertActions_FromStatus",
                table: "AlertActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AlertActions_ToStatus",
                table: "AlertActions");

            migrationBuilder.AlterColumn<string>(
                name: "Role",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(256)",
                oldMaxLength: 256);

            migrationBuilder.AlterColumn<string>(
                name: "FullName",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);
        }
    }
}
