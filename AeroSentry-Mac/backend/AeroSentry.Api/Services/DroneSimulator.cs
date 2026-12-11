namespace AeroSentry.Api.Services;

// Runs in the background for as long as the backend runs: 5 times a second it lets DroneService move every
// simulated drone one small step (and push its new position to the apps).
public class DroneSimulator : BackgroundService
{
    private const int StepMilliseconds = 200;

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DroneSimulator> _log;

    public DroneSimulator(IServiceScopeFactory scopes, ILogger<DroneSimulator> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(StepMilliseconds, stoppingToken);
                using (var scope = _scopes.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<DroneService>().TickAsync(StepMilliseconds / 1000.0);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error)
            {
                _log.LogWarning("Drone simulator step failed: {Message}", error.Message);
            }
        }
    }
}
