CREATE PROCEDURE dbo.LockTopology
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @result int;
    EXEC @result = sys.sp_getapplock @Resource = N'AeroSentry.Topology', @LockMode = 'Exclusive',
         @LockOwner = 'Transaction', @LockTimeout = 10000;
    IF @result < 0 THROW 51109, 'The configuration is being updated. Retry the request.', 1;
END;
GO
CREATE PROCEDURE dbo.ValidateTopology
AS
BEGIN
    SET NOCOUNT ON;
    EXEC dbo.LockTopology;
    IF EXISTS (
        SELECT 1 FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id = w.CameraId
        GROUP BY c.PropertyId, w.Name HAVING COUNT(*) > 1
    ) THROW 51109, 'A wall with this name already exists in this property.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.Drones d JOIN dbo.LaserGrids g ON g.Id = d.LaserGridId
        GROUP BY g.PropertyId, d.Name HAVING COUNT(*) > 1
    ) THROW 51109, 'A drone with this name already exists in this property.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id = w.CameraId
        JOIN dbo.LaserGrids g ON g.Id = w.LaserGridId
        WHERE c.PropertyId <> g.PropertyId OR w.CameraGridRow >= g.Rows OR w.CameraGridCol >= g.Columns
    ) THROW 51109, 'A wall camera and grid must belong to the same property, and the camera position must be inside the grid.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.WallCellSquares r JOIN dbo.GridSquares s ON s.Id = r.GridSquareId
        JOIN dbo.WallCells c ON c.Id = r.WallCellId JOIN dbo.Walls w ON w.Id = c.WallId
        WHERE w.LaserGridId IS NULL OR w.LaserGridId <> s.LaserGridId
    ) THROW 51109, 'Every route square must belong to the wall''s grid.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.GridSquares s JOIN dbo.LaserGrids g ON g.Id = s.LaserGridId
        WHERE s.[Row] >= g.Rows OR s.Col >= g.Columns
    ) THROW 51109, 'A linked square would be outside the grid.', 1;
END;
GO
CREATE PROCEDURE dbo.SaveWallAnnotation
    @wallId uniqueidentifier, @propertyId uniqueidentifier, @frameWidth int, @frameHeight int, @lines nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC dbo.LockTopology;
    IF NOT EXISTS (SELECT 1 FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id=w.CameraId
                   WHERE w.Id=@wallId AND c.PropertyId=@propertyId)
        THROW 51104, 'Wall not found.', 1;
    IF ISJSON(@lines, ARRAY) <> 1 OR (SELECT COUNT(*) FROM OPENJSON(@lines)) <> 2
        THROW 51100, 'Supply a top and bottom wall line.', 1;
    IF EXISTS (
        SELECT 1 FROM OPENJSON(@lines) line
        WHERE line.type <> 4 OR (SELECT COUNT(*) FROM OPENJSON(line.value)) NOT BETWEEN 2 AND 100
    ) THROW 51100, 'Each wall line needs between 2 and 100 points.', 1;

    DECLARE @points TABLE(IsTop bit, Position int, X float, Y float);
    IF EXISTS (
        SELECT 1 FROM OPENJSON(@lines) line CROSS APPLY OPENJSON(line.value) point
        WHERE point.type <> 4 OR (SELECT COUNT(*) FROM OPENJSON(point.value) v WHERE v.type=2) <> 2
              OR (SELECT COUNT(*) FROM OPENJSON(point.value)) <> 2
    ) THROW 51100, 'Every wall point must contain two numbers.', 1;
    INSERT @points
    SELECT IIF(line.[key]='0',1,0), TRY_CONVERT(int,point.[key]),
           TRY_CONVERT(float,JSON_VALUE(point.value,'$[0]')),TRY_CONVERT(float,JSON_VALUE(point.value,'$[1]'))
    FROM OPENJSON(@lines) line CROSS APPLY OPENJSON(line.value) point;
    IF EXISTS (SELECT 1 FROM @points WHERE X IS NULL OR Y IS NULL OR X NOT BETWEEN 0 AND 1 OR Y NOT BETWEEN 0 AND 1)
        THROW 51100, 'Wall point coordinates must be between 0 and 1.', 1;

    UPDATE dbo.Walls SET FrameWidth=@frameWidth, FrameHeight=@frameHeight WHERE Id=@wallId;
    DELETE FROM dbo.WallPoints WHERE WallId=@wallId;
    INSERT dbo.WallPoints(WallId,IsTop,Position,X,Y)
        SELECT @wallId,IsTop,Position,X,Y FROM @points;
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.SaveWall
    @wallId uniqueidentifier, @propertyId uniqueidentifier, @create bit, @name nvarchar(200),
    @cameraId uniqueidentifier, @frameWidth int, @frameHeight int, @gridId uniqueidentifier,
    @cameraRow int, @cameraCol int, @lines nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC dbo.LockTopology;
    IF NOT EXISTS (SELECT 1 FROM dbo.Cameras WHERE Id=@cameraId AND PropertyId=@propertyId)
        THROW 51100, 'Camera not found in this property.', 1;
    IF @gridId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.LaserGrids WHERE Id=@gridId AND PropertyId=@propertyId)
        THROW 51100, 'Laser grid not found in this property.', 1;

    IF @create=1
        INSERT dbo.Walls(Id,Name,CameraId,FrameWidth,FrameHeight,LaserGridId,CameraGridRow,CameraGridCol,CreatedAtUtc,DetectionEnabled)
        VALUES(@wallId,@name,@cameraId,@frameWidth,@frameHeight,@gridId,@cameraRow,@cameraCol,SYSUTCDATETIME(),0);
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id=w.CameraId
                       WHERE w.Id=@wallId AND c.PropertyId=@propertyId)
            THROW 51104, 'Wall not found.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Walls WHERE Id=@wallId
                   AND (LaserGridId<>@gridId OR (LaserGridId IS NULL AND @gridId IS NOT NULL)
                        OR (LaserGridId IS NOT NULL AND @gridId IS NULL)))
        BEGIN
            DELETE r FROM dbo.WallCellSquares r JOIN dbo.WallCells c ON c.Id=r.WallCellId WHERE c.WallId=@wallId;
        END;
        UPDATE dbo.Walls SET Name=@name,CameraId=@cameraId,LaserGridId=@gridId,CameraGridRow=@cameraRow,CameraGridCol=@cameraCol
        WHERE Id=@wallId;
    END;

    EXEC dbo.SaveWallAnnotation @wallId,@propertyId,@frameWidth,@frameHeight,@lines;
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.SaveWallCells
    @wallId uniqueidentifier, @propertyId uniqueidentifier, @payload nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC dbo.LockTopology;
    IF NOT EXISTS (SELECT 1 FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id=w.CameraId
                   WHERE w.Id=@wallId AND c.PropertyId=@propertyId)
        THROW 51104, 'Wall not found.', 1;
    IF ISJSON(@payload, ARRAY) <> 1 THROW 51100, 'Supply a list of wall cells.', 1;

    DECLARE @cells TABLE(Position int, Label nvarchar(4000), LengthMeters float, Corners nvarchar(max), Id uniqueidentifier);
    INSERT @cells(Position,Label,LengthMeters,Corners,Id)
        SELECT CONVERT(int,j.[key]),TRIM(p.Label),p.LengthMeters,p.Corners,NEWID()
        FROM OPENJSON(@payload) j CROSS APPLY OPENJSON(j.value)
        WITH (Label nvarchar(4000),LengthMeters float,Corners nvarchar(max) AS JSON) p;
    IF EXISTS (SELECT 1 FROM @cells WHERE Label IS NULL OR LEN(Label) NOT BETWEEN 1 AND 50
               OR LengthMeters IS NULL OR LengthMeters NOT BETWEEN 0.1 AND 100000
               OR Corners IS NULL OR ISJSON(Corners, ARRAY)<>1 OR (SELECT COUNT(*) FROM OPENJSON(Corners))<>4)
        OR EXISTS (SELECT 1 FROM @cells GROUP BY Label HAVING COUNT(*)>1)
        THROW 51100, 'Cells need unique labels, valid lengths and four corners.', 1;

    IF EXISTS (
        SELECT 1 FROM @cells c CROSS APPLY OPENJSON(c.Corners) p
        WHERE p.type<>4 OR (SELECT COUNT(*) FROM OPENJSON(p.value) v WHERE v.type=2)<>2
              OR (SELECT COUNT(*) FROM OPENJSON(p.value))<>2
    ) THROW 51100, 'Every corner must contain two numbers.', 1;
    IF EXISTS (
        SELECT 1 FROM @cells c CROSS APPLY OPENJSON(c.Corners) p CROSS APPLY OPENJSON(p.value) v
        WHERE TRY_CONVERT(float,v.value) IS NULL OR TRY_CONVERT(float,v.value) NOT BETWEEN 0 AND 1
    ) THROW 51100, 'Corner coordinates must be between 0 and 1.', 1;

    UPDATE p SET Id = c.Id FROM @cells p JOIN dbo.WallCells c ON c.WallId=@wallId AND c.Label=p.Label;
    UPDATE e SET CellId=NULL FROM dbo.DetectionEvents e JOIN dbo.WallCells c ON c.Id=e.CellId
        WHERE c.WallId=@wallId AND NOT EXISTS(SELECT 1 FROM @cells p WHERE p.Id=c.Id);
    DELETE c FROM dbo.WallCells c WHERE c.WallId=@wallId AND NOT EXISTS(SELECT 1 FROM @cells p WHERE p.Id=c.Id);

    -- Move current positions away from the new positions while preserving cell identities and routes.
    DECLARE @offset int = (SELECT COUNT(*) FROM @cells) + 1 + ISNULL((SELECT MAX(Position) FROM dbo.WallCells WHERE WallId=@wallId),0);
    UPDATE dbo.WallCells SET Position=Position+@offset WHERE WallId=@wallId;
    UPDATE c SET Label=p.Label,Position=p.Position,LengthMeters=p.LengthMeters
        FROM dbo.WallCells c JOIN @cells p ON p.Id=c.Id;
    INSERT dbo.WallCells(Id,WallId,Label,Position,LengthMeters)
        SELECT p.Id,@wallId,p.Label,p.Position,p.LengthMeters FROM @cells p
        WHERE NOT EXISTS(SELECT 1 FROM dbo.WallCells c WHERE c.Id=p.Id);

    DELETE x FROM dbo.WallCellCorners x JOIN @cells p ON p.Id=x.WallCellId;
    INSERT dbo.WallCellCorners(WallCellId,Position,X,Y)
        SELECT p.Id,CONVERT(int,j.[key]),CONVERT(float,JSON_VALUE(j.value,'$[0]')),CONVERT(float,JSON_VALUE(j.value,'$[1]'))
        FROM @cells p CROSS APPLY OPENJSON(p.Corners) j;
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.SaveWallCellRoute
    @wallId uniqueidentifier, @propertyId uniqueidentifier, @cellId uniqueidentifier, @payload nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC dbo.LockTopology;
    DECLARE @gridId uniqueidentifier, @rows int, @cols int;
    IF NOT EXISTS (SELECT 1 FROM dbo.WallCells c JOIN dbo.Walls w ON w.Id=c.WallId
                   JOIN dbo.Cameras a ON a.Id=w.CameraId WHERE c.Id=@cellId AND w.Id=@wallId AND a.PropertyId=@propertyId)
        THROW 51104, 'Cell or wall not found.', 1;
    SELECT @gridId=g.Id,@rows=g.Rows,@cols=g.Columns FROM dbo.Walls w JOIN dbo.LaserGrids g ON g.Id=w.LaserGridId WHERE w.Id=@wallId;
    IF @gridId IS NULL THROW 51100, 'Select a laser grid for this wall first.', 1;
    IF ISJSON(@payload, ARRAY)<>1 THROW 51100, 'Supply a list of route squares.', 1;

    DECLARE @squares TABLE(Position int, [Row] int, Col int);
    INSERT @squares SELECT CONVERT(int,j.[key]),p.[Row],p.Col
        FROM OPENJSON(@payload) j CROSS APPLY OPENJSON(j.value) WITH ([Row] int,Col int) p;
    IF EXISTS (SELECT 1 FROM @squares WHERE [Row] IS NULL OR Col IS NULL OR [Row]<0 OR Col<0 OR [Row]>=@rows OR Col>=@cols)
        OR EXISTS (SELECT 1 FROM @squares GROUP BY [Row],Col HAVING COUNT(*)>1)
        THROW 51100, 'Route squares must be distinct and inside the laser grid.', 1;

    INSERT dbo.GridSquares(Id,LaserGridId,[Row],Col)
        SELECT NEWID(),@gridId,p.[Row],p.Col FROM @squares p
        WHERE NOT EXISTS(SELECT 1 FROM dbo.GridSquares s WHERE s.LaserGridId=@gridId AND s.[Row]=p.[Row] AND s.Col=p.Col);
    IF EXISTS (SELECT 1 FROM @squares p JOIN dbo.GridSquares s ON s.LaserGridId=@gridId AND s.[Row]=p.[Row] AND s.Col=p.Col
               JOIN dbo.WallCellSquares r ON r.GridSquareId=s.Id WHERE r.WallCellId<>@cellId)
        THROW 51109, 'A route square is already assigned to another wall cell.', 1;

    DELETE FROM dbo.WallCellSquares WHERE WallCellId=@cellId;
    INSERT dbo.WallCellSquares(WallCellId,[Order],GridSquareId)
        SELECT @cellId,p.Position,s.Id FROM @squares p JOIN dbo.GridSquares s ON s.LaserGridId=@gridId AND s.[Row]=p.[Row] AND s.Col=p.Col;
    DELETE s FROM dbo.GridSquares s WHERE s.LaserGridId=@gridId AND NOT EXISTS(SELECT 1 FROM dbo.WallCellSquares r WHERE r.GridSquareId=s.Id);
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.DeleteOwnedProperty @propertyId uniqueidentifier, @adminId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC dbo.LockTopology;
    IF NOT EXISTS(SELECT 1 FROM dbo.Properties WHERE Id=@propertyId AND OwnerAdminId=@adminId)
        THROW 51104, 'Property not found.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Alerts a JOIN dbo.DetectionEvents e ON e.Id=a.DetectionEventId
               JOIN dbo.Walls w ON w.Id=e.WallId JOIN dbo.Cameras c ON c.Id=w.CameraId WHERE c.PropertyId=@propertyId)
        THROW 51109, 'This property has alerts, so it cannot be deleted.', 1;

    DELETE w FROM dbo.Walls w JOIN dbo.Cameras c ON c.Id=w.CameraId WHERE c.PropertyId=@propertyId;
    DELETE d FROM dbo.Drones d JOIN dbo.LaserGrids g ON g.Id=d.LaserGridId WHERE g.PropertyId=@propertyId;
    DELETE FROM dbo.Properties WHERE Id=@propertyId;
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.RecordAlertAction
    @alertId uniqueidentifier, @actorId uniqueidentifier, @action nvarchar(30), @expectedStatus nvarchar(20), @note nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS(SELECT 1 FROM dbo.Alerts WITH (UPDLOCK,HOLDLOCK) WHERE Id=@alertId)
        THROW 51104, 'Alert not found.', 1;

    DECLARE @current nvarchar(20)='New', @sequence int=0;
    SELECT TOP(1) @current=t.ToStatus,@sequence=h.Sequence FROM dbo.AlertActions h
        JOIN dbo.AlertActionTypes t ON t.Code=h.Action WHERE h.AlertId=@alertId ORDER BY h.Sequence DESC;
    IF @current<>@expectedStatus THROW 51109, 'Someone else just changed this alert. Reload it and try again.', 1;
    IF NOT EXISTS(SELECT 1 FROM dbo.AlertTransitions WHERE Action=@action AND FromStatus=@current)
    BEGIN
        DECLARE @message nvarchar(2048) = CONCAT('This alert is ',@current,', so it cannot be changed with ',@action,'.');
        THROW 51109, @message, 1;
    END;

    INSERT dbo.AlertActions(Id,AlertId,Action,Sequence,ByUserId,Note,AtUtc)
        VALUES(NEWID(),@alertId,@action,@sequence+1,@actorId,NULLIF(TRIM(@note),''),SYSUTCDATETIME());
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.StartFlight
    @flightId uniqueidentifier,@droneId uniqueidentifier,@trigger nvarchar(20),@x int,@y int,@alertId uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM dbo.Drones WITH (UPDLOCK,HOLDLOCK) WHERE Id=@droneId)
        THROW 51104, 'Drone not found.', 1;
    IF (@trigger='Alert' AND @alertId IS NULL) OR (@trigger<>'Alert' AND @alertId IS NOT NULL)
        THROW 51100, 'An alert-triggered flight requires an alert.', 1;
    DECLARE @now datetime2=SYSUTCDATETIME();
    UPDATE dbo.FlightLogs SET EndedAtUtc=@now,Result='Interrupted' WHERE DroneId=@droneId AND EndedAtUtc IS NULL;
    INSERT dbo.FlightLogs(Id,DroneId,[Trigger],TargetX,TargetY,FollowedMoves,StartedAtUtc)
        VALUES(@flightId,@droneId,@trigger,@x,@y,0,@now);
    IF @alertId IS NOT NULL INSERT dbo.FlightAlerts(FlightLogId,AlertId) VALUES(@flightId,@alertId);
    COMMIT;
END;
GO
CREATE PROCEDURE dbo.RedirectFlight @flightId uniqueidentifier,@alertId uniqueidentifier,@x int,@y int,@countMove bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (
        SELECT 1 FROM dbo.FlightLogs f WITH (UPDLOCK,HOLDLOCK) JOIN dbo.Drones d ON d.Id=f.DroneId
        JOIN dbo.LaserGrids g ON g.Id=d.LaserGridId
        WHERE f.Id=@flightId AND f.EndedAtUtc IS NULL AND @x BETWEEN 0 AND g.Columns AND @y BETWEEN 0 AND g.Rows
    ) THROW 51109, 'The flight has ended or its target is outside the grid.', 1;
    IF @countMove=1 UPDATE dbo.FlightLogs SET FollowedMoves=FollowedMoves+1 WHERE Id=@flightId;
    IF @alertId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.FlightAlerts WHERE FlightLogId=@flightId AND AlertId=@alertId)
        INSERT dbo.FlightAlerts(FlightLogId,AlertId) VALUES(@flightId,@alertId);
    COMMIT;
END;
GO
CREATE TYPE dbo.EnrollmentSamples AS TABLE (
    Id uniqueidentifier NOT NULL, Angle nvarchar(10) NOT NULL PRIMARY KEY, ContentType nvarchar(50) NOT NULL,
    Image varbinary(max) NOT NULL, Embedding varbinary(max) NOT NULL, FaceWidth int NOT NULL
);
GO
CREATE PROCEDURE dbo.EnrollPerson
    @id uniqueidentifier,@propertyId uniqueidentifier,@name nvarchar(100),@category nvarchar(20),
    @phone nvarchar(30),@validUntil date,@note nvarchar(500),@enrolledAtUtc datetime2,@embedding varbinary(max),
    @samples dbo.EnrollmentSamples READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM @samples WHERE Angle LIKE 'Frame%')
    BEGIN
        IF EXISTS (SELECT 1 FROM @samples WHERE Angle NOT LIKE 'Frame%')
            OR (SELECT COUNT(*) FROM @samples)<>30
            OR EXISTS (SELECT 1 FROM @samples WHERE TRY_CONVERT(int,RIGHT(Angle,2)) NOT BETWEEN 1 AND 30)
            THROW 51100, 'Video enrollment requires frames 01 through 30.', 1;
    END
    ELSE IF (SELECT COUNT(*) FROM @samples WHERE Angle IN ('Front','Left','Right'))<>3
        THROW 51100, 'Enrollment requires front, left, and right photos.', 1;

    INSERT dbo.AuthorizedPeople(Id,PropertyId,Name,Category,Phone,ValidUntil,Note,EnrolledAtUtc,MeanEmbedding,AccessDisabled)
        VALUES(@id,@propertyId,@name,@category,@phone,@validUntil,@note,@enrolledAtUtc,@embedding,0);
    INSERT dbo.PersonPhotos(Id,PersonId,Angle,ContentType,Image,Embedding,FaceWidth)
        SELECT Id,@id,Angle,ContentType,Image,Embedding,FaceWidth FROM @samples;
    COMMIT;
END;
