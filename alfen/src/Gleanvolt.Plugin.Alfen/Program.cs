using Gleanvolt.Chargers;
using Gleanvolt.Plugin.Alfen;

// Alfen's Eve Single Pro-line (NG9xx) as a Gleanvolt charger plugin. See README.md.

var plugin = new PluginInfo("alfen-eve", "Alfen Eve", "Alfen", Port: 8111, DefaultDevicePort: 502);
var builder = PluginHost.CreateBuilder<AlfenCharger>(args, plugin);

// The socket is unit 1 on a single-socket station; the station's own registers are unit 200, asked through the same
// connection. Alfen's guide asks for no pause between requests.
builder.Services.AddSingleton(provider =>
{
    var settings = provider.GetRequiredService<PluginSettings>();
    return new ModbusDevice(
        settings.Address,
        settings.Get("unitId"),
        defaultPort: 502,
        defaultUnitId: AlfenRegisters.SocketUnit,
        TimeSpan.Zero,
        provider.GetRequiredService<DeviceRecorder>(),
        provider.GetRequiredService<ILogger<ModbusDevice>>());
});
builder.Services.AddSingleton<AlfenSearch>();

PluginHost.Build(builder).Run();
