CREATE TRIGGER dbo.ValidateWallWrite ON dbo.Walls AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
               JOIN dbo.Cameras a ON a.Id=i.CameraId JOIN dbo.Cameras b ON b.Id=d.CameraId WHERE a.PropertyId<>b.PropertyId)
        THROW 51109, 'A wall cannot move to a camera in another property.', 1;
    EXEC dbo.ValidateTopology;
END;
GO
CREATE TRIGGER dbo.ValidateCameraWrite ON dbo.Cameras AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.PropertyId<>d.PropertyId)
        THROW 51109, 'A camera cannot change property.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateGridWrite ON dbo.LaserGrids AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.LockTopology;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.PropertyId<>d.PropertyId)
        THROW 51109, 'A laser grid cannot change property.', 1;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN dbo.Drones d ON d.LaserGridId=i.Id
        JOIN dbo.FlightLogs f ON f.DroneId=d.Id
        WHERE f.EndedAtUtc IS NULL AND (f.TargetX>i.Columns OR f.TargetY>i.Rows)
    ) THROW 51109, 'An active flight target would be outside the smaller grid.', 1;
    DELETE s FROM dbo.GridSquares s JOIN inserted i ON i.Id=s.LaserGridId
        WHERE (s.[Row]>=i.Rows OR s.Col>=i.Columns)
          AND NOT EXISTS (SELECT 1 FROM dbo.WallCellSquares r WHERE r.GridSquareId=s.Id);
    EXEC dbo.ValidateTopology;
END;
GO
CREATE TRIGGER dbo.ValidateDroneWrite ON dbo.Drones AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
               WHERE i.LaserGridId<>d.LaserGridId OR i.IsSimulated<>d.IsSimulated)
        THROW 51109, 'A drone cannot change its registered grid or simulation mode.', 1;
    EXEC dbo.ValidateTopology;
END;
GO
CREATE TRIGGER dbo.ValidateCellParent ON dbo.WallCells AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.WallId<>d.WallId)
        THROW 51109, 'A cell cannot change its wall.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateGridSquareWrite ON dbo.GridSquares AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
               WHERE i.LaserGridId<>d.LaserGridId OR i.[Row]<>d.[Row] OR i.Col<>d.Col)
        THROW 51109, 'A grid square cannot change coordinates.', 1;
    EXEC dbo.ValidateTopology;
END;
GO
CREATE TRIGGER dbo.ValidateRouteWrite ON dbo.WallCellSquares AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.ValidateTopology;
    IF EXISTS (
        SELECT 1 FROM dbo.WallCellSquares r JOIN (SELECT DISTINCT WallCellId FROM inserted) c ON c.WallCellId=r.WallCellId
        GROUP BY r.WallCellId HAVING MIN(r.[Order])<>0 OR MAX(r.[Order])<>COUNT(*)-1
    ) THROW 51109, 'Route steps must be consecutive and start at zero.', 1;
END;
GO
CREATE PROCEDURE dbo.ValidateOwnership
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.LockTopology;
    IF EXISTS (SELECT 1 FROM dbo.Users u JOIN dbo.Users o ON o.Id=u.OwnerAdminId WHERE u.Role='Guard' AND o.Role<>'Admin')
        OR EXISTS (SELECT 1 FROM dbo.Properties p JOIN dbo.Users u ON u.Id=p.OwnerAdminId WHERE u.Role<>'Admin')
        THROW 51109, 'A property or guard must be owned by an admin.', 1;

    IF EXISTS (
        SELECT 1 FROM dbo.PropertyGuards a JOIN dbo.Users u ON u.Id=a.GuardId JOIN dbo.Properties p ON p.Id=a.PropertyId
        WHERE u.Role<>'Guard' OR u.OwnerAdminId IS NULL OR u.OwnerAdminId<>p.OwnerAdminId
    ) THROW 51109, 'A property assignment must reference a guard under the same admin.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateUserWrite ON dbo.Users AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.Role<>d.Role)
        THROW 51109, 'An existing account cannot change roles.', 1;
    EXEC dbo.ValidateOwnership;
END;
GO
CREATE TRIGGER dbo.ValidatePropertyWrite ON dbo.Properties AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.ValidateOwnership;
END;
GO
CREATE TRIGGER dbo.ValidateGuardAssignment ON dbo.PropertyGuards AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.ValidateOwnership;
END;
GO
CREATE TRIGGER dbo.ValidateAuthorizedPersonWrite ON dbo.AuthorizedPeople AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id WHERE i.PropertyId<>d.PropertyId)
        THROW 51109, 'An enrollment cannot move to another property.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateAlertWrite ON dbo.Alerts AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id=d.Id WHERE i.Id IS NULL)
        THROW 51109, 'Alert history cannot be deleted.', 1;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
        WHERE EXISTS (SELECT i.DetectionEventId,i.CreatedAtUtc,i.RecognizedPersonName,i.RecognizedPersonCategory,
            i.RecognitionScore,i.AutoResponseSkipped
            EXCEPT SELECT d.DetectionEventId,d.CreatedAtUtc,d.RecognizedPersonName,d.RecognizedPersonCategory,
            d.RecognitionScore,d.AutoResponseSkipped)
            OR (i.RecognizedPersonId IS NOT NULL AND (d.RecognizedPersonId IS NULL OR i.RecognizedPersonId<>d.RecognizedPersonId))
    ) THROW 51109, 'Recorded alert facts are immutable.', 1;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN dbo.DetectionEvents e ON e.Id=i.DetectionEventId
        JOIN dbo.Walls w ON w.Id=e.WallId JOIN dbo.Cameras c ON c.Id=w.CameraId
        JOIN dbo.AuthorizedPeople p ON p.Id=i.RecognizedPersonId WHERE p.PropertyId<>c.PropertyId
    ) THROW 51109, 'The recognized person belongs to another property.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateDetectionEventUpdate ON dbo.DetectionEvents AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
        WHERE EXISTS (SELECT i.WallId,i.CellLabel,i.Probability,i.Threshold,i.FrameNumber,i.TimestampSeconds,i.MlSessionId,
            i.DetectedAtUtc,i.AlarmSnapshot
            EXCEPT SELECT d.WallId,d.CellLabel,d.Probability,d.Threshold,d.FrameNumber,d.TimestampSeconds,d.MlSessionId,
            d.DetectedAtUtc,d.AlarmSnapshot)
            OR (i.CellId IS NOT NULL AND (d.CellId IS NULL OR i.CellId<>d.CellId))
    ) THROW 51109, 'Recorded detection facts are immutable.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateAlertActionWrite ON dbo.AlertActions AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted) THROW 51109, 'Alert actions are append-only.', 1;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN dbo.Alerts a ON a.Id=i.AlertId JOIN dbo.AlertActionTypes t ON t.Code=i.Action
        JOIN dbo.DetectionEvents e ON e.Id=a.DetectionEventId JOIN dbo.Walls w ON w.Id=e.WallId
        JOIN dbo.Cameras c ON c.Id=w.CameraId JOIN dbo.Properties p ON p.Id=c.PropertyId
        JOIN dbo.Users u ON u.Id=i.ByUserId
        LEFT JOIN dbo.AlertActions previous ON previous.AlertId=i.AlertId AND previous.Sequence=i.Sequence-1
        LEFT JOIN dbo.AlertActionTypes previousType ON previousType.Code=previous.Action
        WHERE u.IsActive=0 OR (i.Sequence>1 AND previous.Id IS NULL)
            OR i.AtUtc<a.CreatedAtUtc OR i.AtUtc<previous.AtUtc
            OR NOT EXISTS (SELECT 1 FROM dbo.AlertTransitions x WHERE x.Action=i.Action AND x.FromStatus=ISNULL(previousType.ToStatus,'New'))
            OR NOT ((u.Role='Admin' AND p.OwnerAdminId=u.Id) OR (u.Role='Guard' AND t.AdminOnly=0
                AND EXISTS (SELECT 1 FROM dbo.PropertyGuards pg WHERE pg.PropertyId=p.Id AND pg.GuardId=u.Id)))
    ) THROW 51109, 'The alert transition or actor is invalid.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateFlightWrite ON dbo.FlightLogs AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted i LEFT JOIN deleted old ON old.Id=i.Id JOIN dbo.Drones d ON d.Id=i.DroneId
        JOIN dbo.LaserGrids g ON g.Id=d.LaserGridId WHERE old.Id IS NULL AND (i.TargetX>g.Columns OR i.TargetY>g.Rows)
    ) THROW 51100, 'The flight target is outside the grid.', 1;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.Id=i.Id
        WHERE i.DroneId<>d.DroneId OR i.[Trigger]<>d.[Trigger] OR i.TargetX<>d.TargetX
            OR i.TargetY<>d.TargetY OR i.StartedAtUtc<>d.StartedAtUtc
            OR i.FollowedMoves<d.FollowedMoves
            OR (d.EndedAtUtc IS NOT NULL AND EXISTS (SELECT i.ArrivedAtUtc,i.EndedAtUtc,i.Result,i.FollowedMoves
                EXCEPT SELECT d.ArrivedAtUtc,d.EndedAtUtc,d.Result,d.FollowedMoves))
    ) THROW 51109, 'A flight cannot change its original dispatch or rewrite a completed flight.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateFlightAlertWrite ON dbo.FlightAlerts AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted i JOIN dbo.FlightLogs f ON f.Id=i.FlightLogId JOIN dbo.Drones d ON d.Id=f.DroneId
        JOIN dbo.LaserGrids g ON g.Id=d.LaserGridId JOIN dbo.Alerts a ON a.Id=i.AlertId
        JOIN dbo.DetectionEvents e ON e.Id=a.DetectionEventId JOIN dbo.Walls w ON w.Id=e.WallId
        JOIN dbo.Cameras c ON c.Id=w.CameraId
        WHERE c.PropertyId<>g.PropertyId OR w.LaserGridId IS NULL OR w.LaserGridId<>g.Id OR f.EndedAtUtc IS NOT NULL
    ) THROW 51109, 'The alert must be on the active flight''s grid.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateLaserCutWrite ON dbo.LaserCuts AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.LaserGrids g ON g.Id=i.LaserGridId WHERE i.X>g.Columns OR i.Y>g.Rows)
        THROW 51100, 'The laser cut position is outside the grid.', 1;
END;
GO
CREATE TRIGGER dbo.ValidateLaserCutBeamWrite ON dbo.LaserCutBeams AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.LaserCuts c ON c.Id=i.LaserCutId JOIN dbo.LaserGrids g ON g.Id=c.LaserGridId
               WHERE i.BeamIndex >= CASE WHEN i.IsX=1 THEN g.Columns ELSE g.Rows END)
        THROW 51100, 'The cut beam does not exist on the grid.', 1;
END;
GO
CREATE ROLE aerosentry_runtime;
GRANT SELECT ON SCHEMA::dbo TO aerosentry_runtime;
GRANT INSERT ON dbo.Users TO aerosentry_runtime;
GRANT UPDATE ON dbo.Users (IsActive, PasswordHash) TO aerosentry_runtime;
GRANT DELETE ON dbo.Users TO aerosentry_runtime;
GRANT INSERT, UPDATE ON dbo.Properties TO aerosentry_runtime;
GRANT INSERT, DELETE ON dbo.PropertyGuards TO aerosentry_runtime;
GRANT INSERT, UPDATE, DELETE ON dbo.Cameras TO aerosentry_runtime;
GRANT INSERT, UPDATE, DELETE ON dbo.LaserGrids TO aerosentry_runtime;
GRANT INSERT, DELETE ON dbo.Drones TO aerosentry_runtime;
GRANT UPDATE ON dbo.Walls (DetectionEnabled, DetectionThreshold) TO aerosentry_runtime;
GRANT DELETE ON dbo.Walls TO aerosentry_runtime;
GRANT INSERT ON dbo.DetectionEvents TO aerosentry_runtime;
GRANT INSERT ON dbo.Alerts TO aerosentry_runtime;
GRANT UPDATE ON dbo.Alerts (RecognizedPersonId) TO aerosentry_runtime;
GRANT UPDATE ON dbo.AuthorizedPeople (Name, Phone, Category, ValidUntil, Note, AccessDisabled) TO aerosentry_runtime;
GRANT DELETE ON dbo.AuthorizedPeople TO aerosentry_runtime;
GRANT INSERT ON dbo.LaserCuts TO aerosentry_runtime;
GRANT INSERT ON dbo.LaserCutBeams TO aerosentry_runtime;
GRANT UPDATE ON dbo.FlightLogs (ArrivedAtUtc, EndedAtUtc, Result) TO aerosentry_runtime;
GRANT EXECUTE ON dbo.SaveWall TO aerosentry_runtime;
GRANT EXECUTE ON dbo.SaveWallAnnotation TO aerosentry_runtime;
GRANT EXECUTE ON dbo.SaveWallCells TO aerosentry_runtime;
GRANT EXECUTE ON dbo.SaveWallCellRoute TO aerosentry_runtime;
GRANT EXECUTE ON dbo.DeleteOwnedProperty TO aerosentry_runtime;
GRANT EXECUTE ON dbo.RecordAlertAction TO aerosentry_runtime;
GRANT EXECUTE ON dbo.StartFlight TO aerosentry_runtime;
GRANT EXECUTE ON dbo.RedirectFlight TO aerosentry_runtime;
GRANT EXECUTE ON dbo.EnrollPerson TO aerosentry_runtime;
GRANT EXECUTE, REFERENCES ON TYPE::dbo.EnrollmentSamples TO aerosentry_runtime;
