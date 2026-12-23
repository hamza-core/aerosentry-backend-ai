using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeAlertRecognition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            const string alertTrigger = """
            ALTER TRIGGER dbo.ValidateAlertWrite ON dbo.Alerts AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id=d.Id WHERE i.Id IS NULL)
                    THROW 51109, 'Alert history cannot be deleted.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.Id=i.Id
                    WHERE d.Id IS NULL AND i.RecognizedPersonId IS NULL AND i.RecognitionScore IS NOT NULL
                ) THROW 51109, 'New alert recognition must reference an enrollment.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
                    WHERE EXISTS (SELECT i.DetectionEventId,i.CreatedAtUtc,
                        i.RecognitionScore,i.AutoResponseSkipped
                        EXCEPT SELECT d.DetectionEventId,d.CreatedAtUtc,
                        d.RecognitionScore,d.AutoResponseSkipped)
                        OR (i.RecognizedPersonId IS NOT NULL AND (d.RecognizedPersonId IS NULL OR i.RecognizedPersonId<>d.RecognizedPersonId))
                ) THROW 51109, 'Recorded alert facts are immutable.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN dbo.DetectionEvents e ON e.Id=i.DetectionEventId
                    JOIN dbo.Walls w ON w.Id=e.WallId JOIN dbo.Cameras c ON c.Id=w.CameraId
                    JOIN dbo.AuthorizedPeople p ON p.Id=i.RecognizedPersonId WHERE p.PropertyId<>c.PropertyId
                ) THROW 51109, 'The recognized person belongs to another property.', 1;
            END;
            """;
            migrationBuilder.Sql("EXEC(N'" + alertTrigger.Replace("'", "''") + "');");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Alerts_RecognitionFields",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "RecognizedPersonCategory",
                table: "Alerts");

            migrationBuilder.DropColumn(
                name: "RecognizedPersonName",
                table: "Alerts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Alerts_RecognitionFields",
                table: "Alerts",
                sql: "[RecognitionScore] IS NOT NULL OR ([RecognizedPersonId] IS NULL AND [AutoResponseSkipped] = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new System.NotSupportedException("Restore the verified backup to recover the former recognition snapshots.");
        }
    }
}
