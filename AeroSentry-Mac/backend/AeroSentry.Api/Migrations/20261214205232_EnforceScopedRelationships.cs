using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class EnforceScopedRelationships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DetectionEvents_WallCells_CellId",
                table: "DetectionEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId",
                table: "Drones");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_Cameras_CameraId",
                table: "Walls");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_LaserGrids_LaserGridId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_CameraId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_LaserGridId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Drones_LaserGridId",
                table: "Drones");

            migrationBuilder.DropIndex(
                name: "IX_DetectionEvents_CellId",
                table: "DetectionEvents");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_WallCells_Id_WallId",
                table: "WallCells",
                columns: new[] { "Id", "WallId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_LaserGrids_Id_PropertyId",
                table: "LaserGrids",
                columns: new[] { "Id", "PropertyId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Cameras_Id_PropertyId",
                table: "Cameras",
                columns: new[] { "Id", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Walls_CameraId_PropertyId",
                table: "Walls",
                columns: new[] { "CameraId", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Walls_LaserGridId_PropertyId",
                table: "Walls",
                columns: new[] { "LaserGridId", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Drones_LaserGridId_PropertyId",
                table: "Drones",
                columns: new[] { "LaserGridId", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_CellId_WallId",
                table: "DetectionEvents",
                columns: new[] { "CellId", "WallId" });

            migrationBuilder.AddForeignKey(
                name: "FK_DetectionEvents_WallCells_CellId_WallId",
                table: "DetectionEvents",
                columns: new[] { "CellId", "WallId" },
                principalTable: "WallCells",
                principalColumns: new[] { "Id", "WallId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId_PropertyId",
                table: "Drones",
                columns: new[] { "LaserGridId", "PropertyId" },
                principalTable: "LaserGrids",
                principalColumns: new[] { "Id", "PropertyId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Walls_Cameras_CameraId_PropertyId",
                table: "Walls",
                columns: new[] { "CameraId", "PropertyId" },
                principalTable: "Cameras",
                principalColumns: new[] { "Id", "PropertyId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Walls_LaserGrids_LaserGridId_PropertyId",
                table: "Walls",
                columns: new[] { "LaserGridId", "PropertyId" },
                principalTable: "LaserGrids",
                principalColumns: new[] { "Id", "PropertyId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DetectionEvents_WallCells_CellId_WallId",
                table: "DetectionEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId_PropertyId",
                table: "Drones");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_Cameras_CameraId_PropertyId",
                table: "Walls");

            migrationBuilder.DropForeignKey(
                name: "FK_Walls_LaserGrids_LaserGridId_PropertyId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_CameraId_PropertyId",
                table: "Walls");

            migrationBuilder.DropIndex(
                name: "IX_Walls_LaserGridId_PropertyId",
                table: "Walls");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_WallCells_Id_WallId",
                table: "WallCells");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_LaserGrids_Id_PropertyId",
                table: "LaserGrids");

            migrationBuilder.DropIndex(
                name: "IX_Drones_LaserGridId_PropertyId",
                table: "Drones");

            migrationBuilder.DropIndex(
                name: "IX_DetectionEvents_CellId_WallId",
                table: "DetectionEvents");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Cameras_Id_PropertyId",
                table: "Cameras");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_CameraId",
                table: "Walls",
                column: "CameraId");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_LaserGridId",
                table: "Walls",
                column: "LaserGridId");

            migrationBuilder.CreateIndex(
                name: "IX_Drones_LaserGridId",
                table: "Drones",
                column: "LaserGridId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectionEvents_CellId",
                table: "DetectionEvents",
                column: "CellId");

            migrationBuilder.AddForeignKey(
                name: "FK_DetectionEvents_WallCells_CellId",
                table: "DetectionEvents",
                column: "CellId",
                principalTable: "WallCells",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Drones_LaserGrids_LaserGridId",
                table: "Drones",
                column: "LaserGridId",
                principalTable: "LaserGrids",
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
        }
    }
}
