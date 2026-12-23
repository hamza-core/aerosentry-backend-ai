using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<PropertyGuard> PropertyGuards => Set<PropertyGuard>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<LaserGrid> LaserGrids => Set<LaserGrid>();
    public DbSet<LaserCut> LaserCuts => Set<LaserCut>();
    public DbSet<Drone> Drones => Set<Drone>();
    public DbSet<FlightLog> FlightLogs => Set<FlightLog>();
    public DbSet<Wall> Walls => Set<Wall>();
    public DbSet<WallCell> WallCells => Set<WallCell>();
    public DbSet<GridSquare> GridSquares => Set<GridSquare>();
    public DbSet<WallCellSquare> WallCellSquares => Set<WallCellSquare>();
    public DbSet<DetectionEvent> DetectionEvents => Set<DetectionEvent>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<AlertAction> AlertActions => Set<AlertAction>();
    public DbSet<AuthorizedPerson> AuthorizedPeople => Set<AuthorizedPerson>();
    public DbSet<PersonPhoto> PersonPhotos => Set<PersonPhoto>();

    // Applies to every DateTime and DateTime? property of every table (DateOnly is not affected).
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    // Text for a CHECK: [Status] IN ('New','Closed',...). The allowed words come from the same lists the
    // application uses, so the database and the code can not drift apart.
    private static string InList(string column, IEnumerable<string> allowed)
    {
        return "[" + column + "] IN ('" + string.Join("','", allowed) + "')";
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.FullName).HasMaxLength(100);
            entity.Property(u => u.Email).HasMaxLength(256);
            entity.Property(u => u.PhoneNumber).HasMaxLength(50);
            entity.Property(u => u.PasswordHash).HasMaxLength(256);
            entity.Property(u => u.Role).HasMaxLength(20);
            entity.HasIndex(u => u.Email).IsUnique();

            entity.ToTable(t => t.HasCheckConstraint("CK_Users_Role",
                "([Role] = 'Admin' AND [OwnerAdminId] IS NULL) OR ([Role] = 'Guard' AND [OwnerAdminId] IS NOT NULL AND [OwnerAdminId] <> [Id])"));

            // Guard -> owner Admin (self-reference). Restrict: deleting a user never
            // silently deletes the users they own.
            entity.HasOne<User>()
                  .WithMany()
                  .HasForeignKey(u => u.OwnerAdminId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Property>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(200);
            entity.Property(p => p.Address).HasMaxLength(300);
            entity.Property(p=>p.Note).HasMaxLength(500).IsRequired(false);

            // Latitude and longitude come as a pair, and must be real map coordinates.
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Properties_Latitude", "[Latitude] IS NULL OR ([Latitude] >= -90 AND [Latitude] <= 90)");
                t.HasCheckConstraint("CK_Properties_Longitude", "[Longitude] IS NULL OR ([Longitude] >= -180 AND [Longitude] <= 180)");
                t.HasCheckConstraint("CK_Properties_CoordinatePair", "([Latitude] IS NULL AND [Longitude] IS NULL) OR ([Latitude] IS NOT NULL AND [Longitude] IS NOT NULL)");
            });

            entity.HasOne(p => p.OwnerAdmin)
                  .WithMany()
                  .HasForeignKey(p => p.OwnerAdminId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Camera>(entity =>
        {
            entity.Property(c => c.Name).HasMaxLength(200);
            entity.Property(c => c.SourceType).HasMaxLength(20);
            entity.Property(c => c.Host).HasMaxLength(255);
            entity.Property(c => c.StreamPath).HasMaxLength(300);
            entity.Property(c => c.Username).HasMaxLength(100);
            entity.Property(c => c.Password).HasMaxLength(200);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Cameras_Port", "[Port] >= 1 AND [Port] <= 65535");
                t.HasCheckConstraint("CK_Cameras_SourceType", InList("SourceType", new[] { "MobileApp", "Onvif", "Rtsp" }));
            });

            // No two cameras in the same property may share a name.
            entity.HasIndex(c => new { c.PropertyId, c.Name }).IsUnique();

            entity.HasOne(c => c.Property)
                  .WithMany()
                  .HasForeignKey(c => c.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LaserGrid>(entity =>
        {
            entity.Property(g => g.Name).HasMaxLength(200);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_LaserGrids_Rows", "[Rows] >= 1");
                t.HasCheckConstraint("CK_LaserGrids_Columns", "[Columns] >= 1");
                t.HasCheckConstraint("CK_LaserGrids_SquareSize", "[SquareSizeMeters] > 0");
                t.HasCheckConstraint("CK_LaserGrids_OriginCorner", InList("OriginCorner", LaserCorners.All));
            });

            entity.Property(g => g.DeviceId).HasMaxLength(50);
            entity.Property(g => g.OriginCorner).HasMaxLength(20).HasDefaultValue(LaserCorners.TopLeft);

            // No two laser grids in the same property may share a name.
            entity.HasIndex(g => new { g.PropertyId, g.Name }).IsUnique();

            // One ESP32 belongs to one grid (grids without lasers have no DeviceId, so they do not clash).
            entity.HasIndex(g => g.DeviceId).IsUnique().HasFilter("[DeviceId] IS NOT NULL");

            entity.HasOne(g => g.Property)
                  .WithMany()
                  .HasForeignKey(g => g.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LaserCut>(entity =>
        {

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_LaserCuts_X", "[X] IS NULL OR [X] >= 0");
                t.HasCheckConstraint("CK_LaserCuts_Y", "[Y] IS NULL OR [Y] >= 0");
            });

            // The newest cuts of a grid are read first.
            entity.HasIndex(c => new { c.LaserGridId, c.AtUtc });

            // Deleting a grid deletes its log.
            entity.HasOne(c => c.LaserGrid)
                  .WithMany()
                  .HasForeignKey(c => c.LaserGridId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Drone>(entity =>
        {
            entity.Property(d => d.Name).HasMaxLength(100);

            // Restrict (NO ACTION): a grid is already deleted with its property, so a second cascade path to Drones
            // is not allowed by SQL Server. LaserGridService refuses to delete a grid that a drone uses.
            entity.HasOne(d => d.LaserGrid)
                  .WithMany()
                  .HasForeignKey(d => d.LaserGridId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FlightLog>(entity =>
        {
            entity.Property(f => f.Trigger).HasMaxLength(20);
            entity.Property(f => f.Result).HasMaxLength(20);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_FlightLogs_Trigger", InList("Trigger", new[] { DroneTriggers.Laser, DroneTriggers.Manual, DroneTriggers.Alert }));
                t.HasCheckConstraint("CK_FlightLogs_Result", "[Result] IS NULL OR " + InList("Result", new[] { "Completed", "Recalled", "Interrupted" }));
                t.HasCheckConstraint("CK_FlightLogs_Target", "[TargetX] >= 0 AND [TargetY] >= 0");
                t.HasCheckConstraint("CK_FlightLogs_Lifecycle", "[FollowedMoves] >= 0 AND "
                    + "([ArrivedAtUtc] IS NULL OR [ArrivedAtUtc] >= [StartedAtUtc]) AND "
                    + "(([EndedAtUtc] IS NULL AND [Result] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [Result] IS NOT NULL "
                    + "AND [EndedAtUtc] >= [StartedAtUtc] AND ([ArrivedAtUtc] IS NULL OR [EndedAtUtc] >= [ArrivedAtUtc])))");
            });

            // The newest flights of a drone are read first.
            entity.HasIndex(f => new { f.DroneId, f.StartedAtUtc });
            entity.HasIndex(f => f.DroneId).IsUnique().HasFilter("[EndedAtUtc] IS NULL");

            // Deleting a drone deletes its flights.
            entity.HasOne(f => f.Drone)
                  .WithMany()
                  .HasForeignKey(f => f.DroneId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Wall>(entity =>
        {
            entity.Property(w => w.Name).HasMaxLength(200);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Walls_FrameSize", "[FrameWidth] > 0 AND [FrameHeight] > 0");
                t.HasCheckConstraint("CK_Walls_CameraGridPosition", "([CameraGridRow] IS NULL AND [CameraGridCol] IS NULL) OR "
                    + "([LaserGridId] IS NOT NULL AND [CameraGridRow] IS NOT NULL AND [CameraGridCol] IS NOT NULL AND [CameraGridRow] >= 0 AND [CameraGridCol] >= 0)");
                t.HasCheckConstraint("CK_Walls_DetectionThreshold", "[DetectionThreshold] IS NULL OR ([DetectionThreshold] >= 0 AND [DetectionThreshold] <= 1)");
            });

            // Restrict: a camera or laser grid that a wall uses cannot be deleted by accident.
            // (The services check this first and answer 409.)
            entity.HasOne(w => w.Camera)
                  .WithMany()
                  .HasForeignKey(w => w.CameraId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(w => w.LaserGrid)
                  .WithMany()
                  .HasForeignKey(w => w.LaserGridId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WallCell>(entity =>
        {
            entity.Property(c => c.Label).HasMaxLength(50);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_WallCells_Length", "[LengthMeters] > 0");
                t.HasCheckConstraint("CK_WallCells_Position", "[Position] >= 0");
            });
            entity.HasIndex(c => new { c.WallId, c.Position }).IsUnique();

            // No two cells on the same wall may share a label.
            entity.HasIndex(c => new { c.WallId, c.Label }).IsUnique();

            entity.HasOne(c => c.Wall)
                  .WithMany(w => w.Cells)
                  .HasForeignKey(c => c.WallId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WallCellSquare>(entity =>
        {
            entity.HasKey(s => new { s.WallCellId, s.Order });
            entity.HasIndex(s => s.GridSquareId).IsUnique();
            entity.ToTable(t => t.HasCheckConstraint("CK_WallCellSquares_Order", "[Order] >= 0"));

            entity.HasOne(s => s.WallCell)
                  .WithMany(c => c.Squares)
                  .HasForeignKey(s => s.WallCellId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Restrict: deleting a grid never silently deletes routes (the service answers 409 first).
            entity.HasOne(s => s.GridSquare)
                  .WithMany()
                  .HasForeignKey(s => s.GridSquareId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DetectionEvent>(entity =>
        {
            entity.Property(e => e.CellLabel).HasMaxLength(50);
            entity.Property(e => e.MlSessionId).HasMaxLength(50);

            // The model's score and the threshold it was compared with are both between 0 and 1.
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_DetectionEvents_Probability", "[Probability] >= 0 AND [Probability] <= 1");
                t.HasCheckConstraint("CK_DetectionEvents_Threshold", "[Threshold] >= 0 AND [Threshold] <= 1");
                t.HasCheckConstraint("CK_DetectionEvents_Frame", "[FrameNumber] >= 0 AND [TimestampSeconds] >= 0");
            });

            // A cell must belong to the event's wall. WallCellService clears CellId before removing a cell.
            entity.HasOne<WallCell>()
                  .WithMany()
                  .HasForeignKey(e => new { e.CellId, e.WallId })
                  .HasPrincipalKey(c => new { c.Id, c.WallId })
                  .OnDelete(DeleteBehavior.Restrict);

            // Events are listed newest first per wall.
            entity.HasIndex(e => new { e.WallId, e.DetectedAtUtc });

            entity.HasOne(e => e.Wall)
                  .WithMany()
                  .HasForeignKey(e => e.WallId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Alert>(entity =>
        {
            // INC-0001, INC-0002, ...: the database numbers alerts itself (IDENTITY), so two
            // alarms at the same moment can never get the same number.
            entity.Property(a => a.Number).ValueGeneratedOnAdd();
            entity.HasIndex(a => a.Number).IsUnique();

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Alerts_RecognitionScore", "[RecognitionScore] IS NULL OR ([RecognitionScore] >= 0 AND [RecognitionScore] <= 1)");
                t.HasCheckConstraint("CK_Alerts_RecognitionFields",
                    "[RecognitionScore] IS NOT NULL OR ([RecognizedPersonId] IS NULL AND [AutoResponseSkipped] = 0)");
            });

            // PersonService clears the reference before deleting an enrollment.
            entity.HasOne(a => a.RecognizedPerson)
                  .WithMany()
                  .HasForeignKey(a => a.RecognizedPersonId)
                  .OnDelete(DeleteBehavior.Restrict);

            // One alert per detection event.
            entity.HasIndex(a => a.DetectionEventId).IsUnique();

            // The alerts log is read newest first.
            entity.HasIndex(a => a.CreatedAtUtc);

            // Restrict: a detection event that has an alert can not be deleted. So a wall (or property) with alerts can
            // not be deleted either, and the incident history is never lost by accident.
            entity.HasOne(a => a.DetectionEvent)
                  .WithMany()
                  .HasForeignKey(a => a.DetectionEventId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertAction>(entity =>
        {
            entity.Property(a => a.Action).HasMaxLength(30);
            entity.Property(a => a.Note).HasMaxLength(500);

            entity.ToTable(t => t.HasCheckConstraint("CK_AlertActions_Sequence", "[Sequence] >= 1"));
            entity.HasIndex(a => new { a.AlertId, a.Sequence }).IsUnique();
            entity.HasOne(a => a.Type).WithMany().HasForeignKey(a => a.Action).OnDelete(DeleteBehavior.Restrict);

            // Who did it must be a real user. Restrict: a user who has handled alerts can not be deleted
            // (GuardService says so with a clear message; suspend the guard instead).
            entity.HasOne(a => a.ByUser)
                  .WithMany()
                  .HasForeignKey(a => a.ByUserId)
                  .OnDelete(DeleteBehavior.Restrict);

            // An alert's history is read oldest first.
            entity.HasIndex(a => new { a.AlertId, a.AtUtc });

            entity.HasOne(a => a.Alert)
                  .WithMany(a => a.Actions)
                  .HasForeignKey(a => a.AlertId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthorizedPerson>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(100);
            entity.Property(p => p.Phone).HasMaxLength(30);
            entity.Property(p => p.Category).HasMaxLength(20);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_AuthorizedPeople_Category", InList("Category", PersonCategory.All));
                t.HasCheckConstraint("CK_AuthorizedPeople_Embedding", "DATALENGTH([MeanEmbedding]) = 2048");
            });
            entity.Property(p => p.Note).HasMaxLength(500);

            entity.HasIndex(p => p.PropertyId);

            entity.HasOne(p => p.Property)
                  .WithMany()
                  .HasForeignKey(p => p.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PersonPhoto>(entity =>
        {
            entity.Property(p => p.Angle).HasMaxLength(10);
            entity.Property(p => p.ContentType).HasMaxLength(50);

            entity.ToTable(t => t.HasCheckConstraint("CK_PersonPhotos_Sample", "[FaceWidth] > 0 AND DATALENGTH([Image]) > 0 "
                + "AND DATALENGTH([Embedding]) = 2048 AND ([Angle] IN ('Front','Left','Right','Up','Down') "
                + "OR ([Angle] LIKE 'Frame[0-9][0-9]' AND LEN([Angle]) = 7 AND RIGHT([Angle], 2) <> '00'))"));

            // One photo per angle and person.
            entity.HasIndex(p => new { p.PersonId, p.Angle }).IsUnique();

            // Removing a person removes the photos and the face numbers with it.
            entity.HasOne(p => p.Person)
                  .WithMany(p => p.Photos)
                  .HasForeignKey(p => p.PersonId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WallPoint>(entity =>
        {
            entity.ToTable("WallPoints", t => t.HasCheckConstraint("CK_WallPoints_Point",
                "[Position] BETWEEN 0 AND 99 AND [X] BETWEEN 0 AND 1 AND [Y] BETWEEN 0 AND 1"));
            entity.HasKey(p => new { p.WallId, p.IsTop, p.Position });
            entity.HasOne<Wall>().WithMany(w => w.Points).HasForeignKey(p => p.WallId);
        });

        modelBuilder.Entity<WallCellCorner>(entity =>
        {
            entity.ToTable("WallCellCorners", t => t.HasCheckConstraint("CK_WallCellCorners_Point",
                "[Position] BETWEEN 0 AND 3 AND [X] BETWEEN 0 AND 1 AND [Y] BETWEEN 0 AND 1"));
            entity.HasKey(p => new { p.WallCellId, p.Position });
            entity.HasOne<WallCell>().WithMany(c => c.Corners).HasForeignKey(p => p.WallCellId);
        });

        modelBuilder.Entity<GridSquare>(entity =>
        {
            entity.ToTable(t => t.HasCheckConstraint("CK_GridSquares_Position", "[Row] >= 0 AND [Col] >= 0"));
            entity.HasIndex(s => new { s.LaserGridId, s.Row, s.Col }).IsUnique();
            entity.HasOne<LaserGrid>().WithMany().HasForeignKey(s => s.LaserGridId);
        });

        modelBuilder.Entity<LaserCutBeam>(entity =>
        {
            entity.ToTable("LaserCutBeams", t => t.HasCheckConstraint("CK_LaserCutBeams_Index", "[BeamIndex] >= 0"));
            entity.HasKey(b => new { b.LaserCutId, b.IsX, b.BeamIndex });
            entity.HasOne<LaserCut>().WithMany(c => c.Beams).HasForeignKey(b => b.LaserCutId);
        });

        modelBuilder.Entity<AlertActionType>(entity =>
        {
            entity.ToTable("AlertActionTypes");
            entity.HasKey(t => t.Code);
            entity.Property(t => t.Code).HasMaxLength(30);
            entity.Property(t => t.ToStatus).HasMaxLength(20);
            entity.ToTable(t => t.HasCheckConstraint("CK_AlertActionTypes_Status", InList("ToStatus", AlertStatus.All)));
        });

        modelBuilder.Entity<AlertTransition>(entity =>
        {
            entity.ToTable("AlertTransitions");
            entity.HasKey(t => new { t.Action, t.FromStatus });
            entity.Property(t => t.Action).HasMaxLength(30);
            entity.Property(t => t.FromStatus).HasMaxLength(20);
            entity.HasOne<AlertActionType>().WithMany().HasForeignKey(t => t.Action);
            entity.ToTable(t => t.HasCheckConstraint("CK_AlertTransitions_Status", InList("FromStatus", AlertStatus.All)));
        });

        modelBuilder.Entity<FlightAlert>(entity =>
        {
            entity.ToTable("FlightAlerts");
            entity.HasKey(f => new { f.FlightLogId, f.AlertId });
            entity.HasOne<FlightLog>().WithMany(f => f.Alerts).HasForeignKey(f => f.FlightLogId);
            entity.HasOne<Alert>().WithMany().HasForeignKey(f => f.AlertId).OnDelete(DeleteBehavior.Restrict);
        });

        // These tables have schema triggers. SQL Server requires EF's non-OUTPUT write path for them.
        modelBuilder.Entity<User>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<Property>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<PropertyGuard>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<Camera>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<LaserGrid>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<Drone>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<Wall>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<WallCell>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<WallCellSquare>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<GridSquare>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<Alert>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<AlertAction>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<AuthorizedPerson>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<FlightLog>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<FlightAlert>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<LaserCut>().ToTable(t => t.UseSqlOutputClause(false));
        modelBuilder.Entity<LaserCutBeam>().ToTable(t => t.UseSqlOutputClause(false));

        modelBuilder.Entity<PropertyGuard>(entity =>
        {
            // Composite primary key: the same guard cannot be assigned to the same property twice.
            entity.HasKey(pg => new { pg.PropertyId, pg.GuardId });

            entity.HasOne(pg => pg.Property)
                  .WithMany(p => p.PropertyGuards)
                  .HasForeignKey(pg => pg.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(pg => pg.Guard)
                  .WithMany()
                  .HasForeignKey(pg => pg.GuardId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
