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

            entity.ToTable(t => t.HasCheckConstraint("CK_Users_Role", InList("Role", new[] { "Admin", "Guard" })));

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
            entity.Property(c => c.CutX).HasMaxLength(200);
            entity.Property(c => c.CutY).HasMaxLength(200);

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

            // No two drones in the same property may share a name.
            entity.HasIndex(d => new { d.PropertyId, d.Name }).IsUnique();

            entity.HasOne(d => d.Property)
                  .WithMany()
                  .HasForeignKey(d => d.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);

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
                t.HasCheckConstraint("CK_FlightLogs_Result", "[Result] IS NULL OR " + InList("Result", new[] { "Completed", "Recalled" }));
                t.HasCheckConstraint("CK_FlightLogs_Target", "[TargetX] >= 0 AND [TargetY] >= 0");
            });

            // The newest flights of a drone are read first.
            entity.HasIndex(f => new { f.DroneId, f.StartedAtUtc });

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
                t.HasCheckConstraint("CK_Walls_DetectionThreshold", "[DetectionThreshold] IS NULL OR ([DetectionThreshold] >= 0 AND [DetectionThreshold] <= 1)");
            });

            // No two walls in the same property may share a name.
            entity.HasIndex(w => new { w.PropertyId, w.Name }).IsUnique();

            entity.HasOne(w => w.Property)
                  .WithMany()
                  .HasForeignKey(w => w.PropertyId)
                  .OnDelete(DeleteBehavior.Cascade);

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

            entity.ToTable(t => t.HasCheckConstraint("CK_WallCells_Length", "[LengthMeters] > 0"));

            // No two cells on the same wall may share a label.
            entity.HasIndex(c => new { c.WallId, c.Label }).IsUnique();

            entity.HasOne(c => c.Wall)
                  .WithMany(w => w.Cells)
                  .HasForeignKey(c => c.WallId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WallCellSquare>(entity =>
        {
            // A laser square belongs to at most one cell, across all walls of the grid.
            entity.HasIndex(s => new { s.LaserGridId, s.Row, s.Col }).IsUnique();

            // Each position in one cell's route is used once.
            entity.HasIndex(s => new { s.WallCellId, s.Order }).IsUnique();

            entity.HasOne(s => s.WallCell)
                  .WithMany(c => c.Squares)
                  .HasForeignKey(s => s.WallCellId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Restrict: deleting a grid never silently deletes routes (the service answers 409 first).
            entity.HasOne(s => s.LaserGrid)
                  .WithMany()
                  .HasForeignKey(s => s.LaserGridId)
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
            });

            // The cell must exist. Restrict (no automatic delete or set-null): SQL Server allows only one
            // cascade path to a table. WallCellService clears this column before it deletes a cell.
            entity.HasOne<WallCell>()
                  .WithMany()
                  .HasForeignKey(e => e.CellId)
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

            entity.Property(a => a.CellLabel).HasMaxLength(50);
            entity.Property(a => a.Status).HasMaxLength(20);
            entity.Property(a => a.RecognizedPersonName).HasMaxLength(100);
            entity.Property(a => a.RecognizedPersonCategory).HasMaxLength(20);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Alerts_Probability", "[Probability] >= 0 AND [Probability] <= 1");
                t.HasCheckConstraint("CK_Alerts_RecognitionScore", "[RecognitionScore] IS NULL OR ([RecognitionScore] >= 0 AND [RecognitionScore] <= 1)");
                t.HasCheckConstraint("CK_Alerts_Status", InList("Status", AlertStatus.All));
            });

            // The cell and the recognised person must exist when they are given. Restrict, like the
            // detection event's cell: WallCellService and PersonService clear these columns before deleting
            // (the alert keeps the label and the name as text, so the history is not lost).
            entity.HasOne<WallCell>()
                  .WithMany()
                  .HasForeignKey(a => a.CellId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<AuthorizedPerson>()
                  .WithMany()
                  .HasForeignKey(a => a.RecognizedPersonId)
                  .OnDelete(DeleteBehavior.Restrict);

            // One alert per detection event.
            entity.HasIndex(a => a.DetectionEventId).IsUnique();

            // The alerts log is read newest first, per property.
            entity.HasIndex(a => new { a.PropertyId, a.CreatedAtUtc });

            // An alert goes when its detection event goes (which goes with its wall and property).
            entity.HasOne(a => a.DetectionEvent)
                  .WithMany()
                  .HasForeignKey(a => a.DetectionEventId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Restrict on the other two: SQL Server allows only one cascade path to a table.
            entity.HasOne(a => a.Property)
                  .WithMany()
                  .HasForeignKey(a => a.PropertyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Wall)
                  .WithMany()
                  .HasForeignKey(a => a.WallId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertAction>(entity =>
        {
            entity.Property(a => a.Action).HasMaxLength(30);
            entity.Property(a => a.FromStatus).HasMaxLength(20);
            entity.Property(a => a.ToStatus).HasMaxLength(20);
            entity.Property(a => a.ByName).HasMaxLength(100);
            entity.Property(a => a.ByRole).HasMaxLength(20);
            entity.Property(a => a.Note).HasMaxLength(500);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_AlertActions_FromStatus", InList("FromStatus", AlertStatus.All));
                t.HasCheckConstraint("CK_AlertActions_ToStatus", InList("ToStatus", AlertStatus.All));
            });

            // Who did it must be a real user. Restrict: a user who has handled alerts can not be deleted
            // (GuardService says so with a clear message; suspend the guard instead).
            entity.HasOne<User>()
                  .WithMany()
                  .HasForeignKey(a => a.ByUserId)
                  .OnDelete(DeleteBehavior.Restrict);

            // An alert's history is read oldest first.
            entity.HasIndex(a => new { a.AlertId, a.AtUtc });

            entity.HasOne(a => a.Alert)
                  .WithMany()
                  .HasForeignKey(a => a.AlertId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthorizedPerson>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(100);
            entity.Property(p => p.Phone).HasMaxLength(30);
            entity.Property(p => p.Category).HasMaxLength(20);

            entity.ToTable(t => t.HasCheckConstraint("CK_AuthorizedPeople_Category", InList("Category", PersonCategory.All)));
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

            // One photo per angle and person.
            entity.HasIndex(p => new { p.PersonId, p.Angle }).IsUnique();

            // Removing a person removes the photos and the face numbers with it.
            entity.HasOne(p => p.Person)
                  .WithMany(p => p.Photos)
                  .HasForeignKey(p => p.PersonId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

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
