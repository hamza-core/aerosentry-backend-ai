using AeroSentry.Api.Data;
using AeroSentry.Api.Services;
using AeroSentry.Api.Hubs;
using AeroSentry.Api.Helpers;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
var builder = WebApplication.CreateBuilder(args);

// All settings are in appsettings.json. Optional: a file appsettings.Local.json (not in git) can override any of them on
// ONE computer, for example a private database password. Environment variables and command-line values win over both.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

// ---- settings that must exist ----
// Stop at once, with a clear message, when a required setting is missing, instead of crashing deep inside a request.
bool NotSet(string? value)
{
    return string.IsNullOrWhiteSpace(value) || value.StartsWith("CHANGE-ME");
}
var problems = new List<string>();
if (NotSet(builder.Configuration["ConnectionStrings:DefaultConnection"])) problems.Add("ConnectionStrings:DefaultConnection (the SQL Server connection string)");
if (NotSet(builder.Configuration["Jwt:Key"])) problems.Add("Jwt:Key (a long random text used to sign login tokens)");
else if (builder.Configuration["Jwt:Key"]!.Length < 32) problems.Add("Jwt:Key is too short: it must be at least 32 characters");
if (problems.Count > 0)
    throw new InvalidOperationException(
        "Missing or invalid settings:\n  - " + string.Join("\n  - ", problems) +
        "\nFill them in in AeroSentry.Api/appsettings.json.");

// ---- services ----
// "AddScoped" = one new object for each request. A class asks for what it needs in its constructor,
// and .NET creates it. To add a new service: write the class, then add one AddScoped line here.

// ApiExceptionFilter turns "throw new ApiException(...)" into the error reply.
builder.Services.AddControllers(options => options.Filters.Add<ApiExceptionFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();                     // builds the API page at /swagger
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<AccessService>();          // who may see a property
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<GuardService>();
builder.Services.AddScoped<PropertyService>();
builder.Services.AddScoped<CameraService>();
builder.Services.AddScoped<MediaMtxConfigService>();  // the video server's camera list
builder.Services.AddScoped<LaserGridService>();
builder.Services.AddScoped<LaserService>();           // the live laser grid: beam cuts -> position -> apps
builder.Services.AddScoped<DroneService>();           // drones: registry, dispatch to a laser square, live status, flights
builder.Services.AddScoped<WallService>();
builder.Services.AddScoped<WallCellService>();
builder.Services.AddScoped<DetectionService>();
builder.Services.AddScoped<PreviewService>();
builder.Services.AddScoped<AlertService>();
builder.Services.AddScoped<AlertNotifier>();          // pushes alerts to the apps
builder.Services.AddScoped<PersonService>();
builder.Services.AddScoped<FaceEnrollmentService>();
builder.Services.AddScoped<FaceRecognitionService>();
builder.Services.AddScoped<FaceSettings>();

// "AddSingleton" = ONE object for the whole app, because it must remember things between requests.
builder.Services.AddSingleton<DetectionSessions>();   // which ML session belongs to which wall
builder.Services.AddSingleton<PreviewStore>();        // the latest live-preview picture of each wall
builder.Services.AddSingleton<LaserLiveStore>();      // which laser beams are cut right now
builder.Services.AddSingleton<DronePositionTracker>(); // where the drone is, counted from the beams it crosses
builder.Services.AddHostedService<LaserListener>();   // listens for the laser ESP32 on UDP port Laser:UdpPort
builder.Services.AddSingleton<DroneLiveStore>();      // where each drone is right now
builder.Services.AddHostedService<DroneSimulator>();  // moves the simulated drones 5 times a second
builder.Services.AddSingleton<ConnectionTracker>();   // open live connections of each user, so they can be closed
builder.Services.AddSingleton<IUserIdProvider, SubUserIdProvider>();   // SignalR: "send to user X" = the id in the token
builder.Services.AddSignalR();

// ---- the other programs this backend calls ----
// "AddHttpClient" = like AddScoped, for a service that calls another program over HTTP.

// The ML service (the wall model).
builder.Services.AddHttpClient<MlClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration.GetValue<string>("Ml:BaseUrl", "http://localhost:8010")!);
    client.Timeout = TimeSpan.FromSeconds(15);
});

// The face service (finds faces in pictures; people are saved and matched here in the backend).
builder.Services.AddHttpClient<FaceClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration.GetValue<string>("Face:BaseUrl", "http://localhost:8020")!);
    client.Timeout = TimeSpan.FromSeconds(150);   // a video of 10 to 20 seconds takes the face service about 10 s
    client.MaxResponseContentBufferSize = 20 * 1024 * 1024;
});

// Phone cameras (IP Webcam): one still picture, for drawing the wall lines.
builder.Services.AddHttpClient<CameraSnapshotClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(6);
    client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    // Connect with a plain IPv4 socket. Keep this: it is part of talking to the phone reliably.
    ConnectCallback = async (context, cancellationToken) =>
    {
        var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        socket.NoDelay = true;
        try
        {
            await socket.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken);
            return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
});

// CORS: browsers (the ReactJS client) may only call the API from origins listed here.
// Phones and desktop apps ignore CORS. Add the demo machine's address in Cors:Origins when running on a LAN.
string[]? corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>();
if (corsOrigins == null)
{
    corsOrigins = new string[] { "http://localhost:3000", "http://localhost:5173" };
}
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
          // A browser may only read these two response headers (the snapshot's size) if we say so.
          .WithExposedHeaders("X-Frame-Width", "X-Frame-Height")));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            RoleClaimType = "role"
        };

        options.Events = new JwtBearerEvents
        {
            // Browsers cannot put a header on a WebSocket, so for the SignalR hub the token comes
            // in the query string (?access_token=...). Only accepted on /hubs paths.
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    context.Token = token;
                return Task.CompletedTask;
            },

            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                string? sub = null;
                if (context.Principal != null)
                {
                    var subClaim = context.Principal.FindFirst("sub");
                    if (subClaim != null)
                    {
                        sub = subClaim.Value;
                    }
                }

                if (!Guid.TryParse(sub, out var id) ||
                    !await db.Users.AnyAsync(u => u.Id == id && u.IsActive))
                {
                    context.Fail("User is inactive or no longer exists.");
                }
            }
        };
    });


var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<AlertsHub>("/hubs/alerts", options =>
{
    // When the token of an open connection expires, close the connection (the app logs in again).
    options.CloseOnAuthenticationExpiration = true;
});

// Development only: create the database and its tables (or add the ones that are missing) when the backend starts.
// So nobody needs the dotnet-ef tool to get going. A database that is already up to date is not changed.
if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("Database:ApplyMigrationsOnStartup", true))
{
    var migrationConnection = builder.Configuration.GetConnectionString("MigrationConnection");
    if (string.IsNullOrWhiteSpace(migrationConnection))
    {
        migrationConnection = builder.Configuration.GetConnectionString("DefaultConnection");
    }

    using var migrateDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer(migrationConnection).Options);
    migrateDb.Database.Migrate();
}

// Best effort: if MediaMTX auto-config is enabled, regenerate the managed config from DB cameras.
using (var scope = app.Services.CreateScope())
{
    var mtx = scope.ServiceProvider.GetRequiredService<MediaMtxConfigService>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    try
    {
        await mtx.SyncAllAsync();
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Could not sync MediaMTX config on startup");
    }
}

app.Run();
