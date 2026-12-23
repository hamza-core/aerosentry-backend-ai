INSERT dbo.AlertActionTypes(Code,ToStatus,AdminOnly) VALUES
    ('Acknowledge','Acknowledged',0),('MarkFalseAlarm','FalseAlarm',0),('Close','Closed',0),
    ('Escalate','Escalated',1),('ConfirmAuthorized','ConfirmedAuthorized',0);
INSERT dbo.AlertTransitions(Action,FromStatus) VALUES
    ('Acknowledge','New'),('MarkFalseAlarm','New'),('MarkFalseAlarm','Acknowledged'),
    ('Close','New'),('Close','Acknowledged'),('Close','Escalated'),
    ('Escalate','New'),('Escalate','Acknowledged'),('ConfirmAuthorized','New'),('ConfirmAuthorized','Acknowledged');

WITH Ordered AS (
    SELECT Id, ROW_NUMBER() OVER(PARTITION BY AlertId ORDER BY AtUtc, Id) AS NextSequence FROM dbo.AlertActions
)
UPDATE a SET Sequence=CONVERT(int,o.NextSequence) FROM dbo.AlertActions a JOIN Ordered o ON o.Id=a.Id;
IF EXISTS (
    SELECT 1 FROM dbo.AlertActions h LEFT JOIN dbo.AlertActionTypes t ON t.Code=h.Action
    LEFT JOIN dbo.AlertActions p ON p.AlertId=h.AlertId AND p.Sequence=h.Sequence-1
    WHERE t.Code IS NULL OR h.ToStatus<>t.ToStatus OR h.FromStatus<>ISNULL(p.ToStatus,'New')
        OR NOT EXISTS(SELECT 1 FROM dbo.AlertTransitions x WHERE x.Action=h.Action AND x.FromStatus=h.FromStatus)
) OR EXISTS (
    SELECT 1 FROM dbo.Alerts a OUTER APPLY (
        SELECT TOP(1) h.ToStatus FROM dbo.AlertActions h WHERE h.AlertId=a.Id ORDER BY h.Sequence DESC
    ) currentStatus WHERE a.Status<>ISNULL(currentStatus.ToStatus,'New')
) THROW 51109, 'Existing alert history does not match its stored status or transition rules.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.Walls w CROSS APPLY(VALUES(w.TopPointsJson),(w.BottomPointsJson)) line(value)
    WHERE ISJSON(line.value,ARRAY)<>1 OR (SELECT COUNT(*) FROM OPENJSON(line.value)) NOT BETWEEN 2 AND 100
) OR EXISTS (
    SELECT 1 FROM dbo.WallCells c WHERE ISJSON(c.CornersJson,ARRAY)<>1
        OR (SELECT COUNT(*) FROM OPENJSON(c.CornersJson))<>4
) THROW 51109, 'Existing wall geometry needs valid point arrays before migration.', 1;

INSERT dbo.WallPoints(WallId,IsTop,Position,X,Y)
    SELECT w.Id,line.IsTop,CONVERT(int,p.[key]),CONVERT(float,JSON_VALUE(p.value,'$[0]')),CONVERT(float,JSON_VALUE(p.value,'$[1]'))
    FROM dbo.Walls w CROSS APPLY(VALUES(1,w.TopPointsJson),(0,w.BottomPointsJson)) line(IsTop,Points)
    CROSS APPLY OPENJSON(line.Points) p;
INSERT dbo.WallCellCorners(WallCellId,Position,X,Y)
    SELECT c.Id,CONVERT(int,p.[key]),CONVERT(float,JSON_VALUE(p.value,'$[0]')),CONVERT(float,JSON_VALUE(p.value,'$[1]'))
    FROM dbo.WallCells c CROSS APPLY OPENJSON(c.CornersJson) p;

IF EXISTS (
    SELECT 1 FROM dbo.WallCellSquares r JOIN dbo.WallCells c ON c.Id=r.WallCellId
    JOIN dbo.Walls w ON w.Id=c.WallId WHERE w.LaserGridId IS NULL OR w.LaserGridId<>r.LaserGridId
) OR EXISTS (
    SELECT 1 FROM dbo.WallCellSquares GROUP BY WallCellId HAVING MIN([Order])<>0 OR MAX([Order])<>COUNT(*)-1
) THROW 51109, 'Existing wall routes must be in order and on the correct grid.', 1;

INSERT dbo.GridSquares(Id,LaserGridId,[Row],Col)
    SELECT NEWID(),LaserGridId,[Row],Col FROM dbo.WallCellSquares;
UPDATE r SET LaserGridId=s.Id FROM dbo.WallCellSquares r
    JOIN dbo.GridSquares s ON s.LaserGridId=r.LaserGridId AND s.[Row]=r.[Row] AND s.Col=r.Col;

IF EXISTS (
    SELECT 1 FROM dbo.LaserCuts c CROSS APPLY(VALUES(c.CutX),(c.CutY)) x(Beams)
    CROSS APPLY STRING_SPLIT(x.Beams,',') b
    WHERE TRIM(b.value)<>'' AND (TRY_CONVERT(int,b.value) IS NULL OR TRY_CONVERT(int,b.value)<0)
) THROW 51109, 'Existing laser beam lists contain an invalid beam.', 1;
INSERT dbo.LaserCutBeams(LaserCutId,IsX,BeamIndex)
    SELECT c.Id,x.IsX,CONVERT(int,b.value) FROM dbo.LaserCuts c
    CROSS APPLY(VALUES(1,c.CutX),(0,c.CutY)) x(IsX,Beams) CROSS APPLY STRING_SPLIT(x.Beams,',') b
    WHERE TRIM(b.value)<>'';
