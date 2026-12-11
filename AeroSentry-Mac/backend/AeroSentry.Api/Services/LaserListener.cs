using System.Net.Sockets;
using System.Text;

namespace AeroSentry.Api.Services;

// The bridge between the ESP32 and the backend. It runs in the background for as long as the backend runs,
// listening on UDP port Laser:UdpPort (4210). The ESP32 sends one short text message whenever a beam changes,
// and every 200 ms anyway (a "heartbeat", so we know it is alive):
//
//     AEROLASER,grid-1,1011,1111
//     ^ always  ^ id   ^ X  ^ Y      one character per beam: 1 = laser reaches the receiver, 0 = beam CUT
//
// "-" instead of the beams means "this board does not read that direction" (two ESP32s with the same id).
// UDP = no connection, no reply: if one message is lost, the next one (200 ms later) repairs the state.
public class LaserListener : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LaserListener> _log;
    private readonly int _port;
    private readonly bool _enabled;
    private readonly HashSet<string> _unknownDevices = new HashSet<string>();

    public LaserListener(IServiceScopeFactory scopes, ILogger<LaserListener> log, IConfiguration config)
    {
        _scopes = scopes;
        _log = log;
        _port = config.GetValue<int>("Laser:UdpPort", 4210);
        _enabled = config.GetValue<bool>("Laser:Enabled", true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            _log.LogInformation("Laser listener is switched off (Laser:Enabled = false)");
            return;
        }

        UdpClient udp;
        try
        {
            udp = new UdpClient(_port);       // listens on every network card, also for broadcasts
        }
        catch (SocketException error)
        {
            _log.LogError("Laser listener could not use UDP port {Port}: {Message}. Is another program using it?", _port, error.Message);
            return;
        }

        _log.LogInformation("Laser listener is waiting for the ESP32 on UDP port {Port}", _port);
        var onlineCheck = CheckOnlineEverySecondAsync(stoppingToken);

        using (udp)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                UdpReceiveResult packet;
                try
                {
                    packet = await udp.ReceiveAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    continue;        // a broken packet: wait for the next one
                }

                var text = Encoding.ASCII.GetString(packet.Buffer).Trim();
                await HandleAsync(text, packet.RemoteEndPoint.Address.ToString());
            }
        }

        await onlineCheck;
    }

    private async Task HandleAsync(string text, string sender)
    {
        // AEROLASER,<deviceId>,<xBits>,<yBits>
        var parts = text.Split(',');
        if (parts.Length < 4 || parts[0] != "AEROLASER" || !IsBits(parts[2]) || !IsBits(parts[3]))
        {
            return;          // not ours (other programs on the network may broadcast too)
        }

        var deviceId = parts[1].Trim();
        try
        {
            using (var scope = _scopes.CreateScope())
            {
                var lasers = scope.ServiceProvider.GetRequiredService<LaserService>();
                var known = await lasers.HandleDeviceReportAsync(deviceId, parts[2], parts[3]);
                if (!known && _unknownDevices.Add(deviceId))
                {
                    // Said once per device, not 5 times a second.
                    _log.LogWarning("Laser ESP32 '{Device}' at {Sender} is not linked to a laser grid. " +
                                    "Enter '{Device}' as the Device ID of a grid.", deviceId, sender, deviceId);
                }
                if (known && _unknownDevices.Remove(deviceId))
                {
                    _log.LogInformation("Laser ESP32 '{Device}' is now linked to a grid", deviceId);
                }
            }
        }
        catch (Exception error)
        {
            _log.LogWarning("Laser message from {Sender} failed: {Message}", sender, error.Message);
        }
    }

    // "1011", "1111" or "-"
    private bool IsBits(string value)
    {
        if (value == "-")
        {
            return true;
        }
        if (value.Length == 0 || value.Length > 50)
        {
            return false;
        }
        foreach (var c in value)
        {
            if (c != '0' && c != '1')
            {
                return false;
            }
        }
        return true;
    }

    private async Task CheckOnlineEverySecondAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1000, stoppingToken);
                using (var scope = _scopes.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<LaserService>().CheckOnlineAsync();
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error)
            {
                _log.LogWarning("Laser online check failed: {Message}", error.Message);
            }
        }
    }
}
