using Gleanvolt.Chargers;
using Gleanvolt.Plugin.Alfen;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Charger;
using Gleanvolt.Providers.Contracts.Charger;
using Gleanvolt.Providers.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Plugin.Alfen.Tests;

/// <summary>
/// What the plugin writes to an Eve Single Pro-line: the setpoint at 1210 as float32 amps, a pause and a stop as a
/// held 0 A, and the refresh that keeps the station from falling back to its safe current, only while Gleanvolt
/// controls it. <b>Synthetic</b>: against the fake station of FakeAlfen, from Alfen's guide; not tried on a station.
/// </summary>
public sealed class AlfenCommandTests : IAsyncLifetime
{
    private static readonly ChargerLimits Limits = new(6, 16, 3, 230);

    private readonly FakeModbusServer _station = new();
    private PluginHarness _harness = null!;
    private AlfenCharger _alfen = null!;

    public Task InitializeAsync()
    {
        _harness = new PluginHarness(AlfenReadingTests.Plugin, new Dictionary<string, string?> { ["Alfen:Host"] = $"127.0.0.1:{_station.Port}" });
        _alfen = new AlfenCharger(_harness.Modbus(), _harness.Settings, _harness.Session, TimeProvider.System, NullLogger<AlfenCharger>.Instance);
        _station.Station();
        _station.State("C2", watts: 7000f);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
        await _station.DisposeAsync();
    }

    private float[] Setpoints() => [.. _station.Writes.Select(write =>
    {
        Assert.StartsWith("0x04BA=", write); // 1210, and nothing else is ever written
        return FakeAlfen.WrittenFloat(write);
    })];

    [Fact]
    public async Task The_setpoint_is_written_as_float32_amps_at_1210()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        Assert.True((await hub.SetCurrentAsync(10)).Succeeded);

        Assert.Equal(["0x04BA=16672,0"], _station.Writes); // 10.0f is 0x41200000
    }

    [Fact]
    public async Task Never_above_the_stations_32_A()
    {
        await _alfen.SetCurrentAsync(40, CancellationToken.None);

        Assert.Equal([32f], Setpoints());
    }

    [Fact]
    public async Task Below_6_A_is_a_pause_held_as_0_A_and_the_next_setpoint_resumes()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        await hub.SetCurrentAsync(10);
        await hub.SetCurrentAsync(0, "a cloud");
        _station.State("C1", watts: 0f);
        var paused = await hub.ReadAsync();
        await hub.SetCurrentAsync(8);

        Assert.Equal(0, paused.CurrentAmps);
        Assert.True(paused.ChargingAllowed);
        Assert.Equal(ChargerState.SuspendedEvse, paused.Status);
        Assert.Equal([10f, 0f, 0f, 8f], Setpoints()); // the read rewrote the pause
    }

    [Fact]
    public async Task A_start_while_paused_stays_paused()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        await hub.SetCurrentAsync(0);
        await hub.SetChargingAllowedAsync(true);
        var reading = await hub.ReadAsync();

        Assert.Equal(0, reading.CurrentAmps);
        Assert.True(reading.ChargingAllowed);
        Assert.All(Setpoints(), amps => Assert.Equal(0f, amps));
    }

    [Fact]
    public async Task A_stop_is_held_across_reads_keeps_the_setpoint_and_a_start_gives_it_back()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        await hub.SetCurrentAsync(10);
        await hub.SetChargingAllowedAsync(false);
        var first = await hub.ReadAsync();
        var second = await hub.ReadAsync();
        await hub.SetCurrentAsync(12);   // under the stop: remembered, still 0 A
        await hub.SetChargingAllowedAsync(true);

        Assert.False(first.ChargingAllowed);
        Assert.Equal(10, first.CurrentAmps);
        Assert.False(second.ChargingAllowed);
        Assert.Equal([10f, 0f, 0f, 0f, 0f, 12f], Setpoints());
    }

    [Fact]
    public async Task A_stop_before_any_setpoint_gives_back_what_the_station_held()
    {
        _station.Float(AlfenRegisters.ModbusMaxCurrent, 16f);
        var hub = await _harness.ConnectAsync(_alfen, Limits);
        await hub.ReadAsync();

        await hub.SetChargingAllowedAsync(false);
        await hub.SetChargingAllowedAsync(true);

        Assert.Equal([0f, 16f], Setpoints());
    }

    [Fact]
    public async Task Nothing_is_written_before_Gleanvolts_first_command()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        await hub.ReadAsync();
        await hub.ReadAsync();
        await hub.ReadAsync();

        Assert.Empty(_station.Writes);
        Assert.Null(_alfen.HeldAmps);
    }

    [Fact]
    public async Task Each_read_rewrites_the_setpoint_so_the_station_does_not_fall_back()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);

        await hub.SetCurrentAsync(14);
        await hub.ReadAsync();
        await hub.ReadAsync();

        Assert.Equal([14f, 14f, 14f], Setpoints());
    }

    [Fact]
    public async Task Another_address_forgets_what_was_commanded_for_the_old_one()
    {
        var hub = await _harness.ConnectAsync(_alfen, Limits);
        await hub.SetChargingAllowedAsync(false);

        _alfen.Reset();
        _station.Writes.Clear();
        await hub.ReadAsync();

        Assert.Empty(_station.Writes);
    }

    [Fact]
    public async Task In_dry_run_nothing_is_written_the_refresh_included()
    {
        // A setpoint held from an earlier session, when Gleanvolt was not in dry run.
        await _alfen.SetCurrentAsync(10, CancellationToken.None);
        _station.Writes.Clear();

        // PluginHarness has no dry-run switch: the hub is started here, and the plugin connected as ConnectAsync does.
        await using var hub = await ChargerTestHub.StartAsync(new ChargerTestHubOptions { DryRun = true, Limits = Limits, Timeout = TimeSpan.FromSeconds(5) });
        var options = new ProviderOptions();
        hub.Configure(options);
        options.ProviderId = AlfenReadingTests.Plugin.ProviderId;
        options.Name = AlfenReadingTests.Plugin.Name;
        options.InitialRetryDelay = TimeSpan.FromMilliseconds(100);
        var credentials = new ProviderCredentials(Options.Create(options), _harness.Files);
        using var connection = new ChargerProviderConnection(Options.Create(options), _alfen, NullLogger<ChargerProviderConnection>.Instance, credentials);
        _ = new StatusReporter(connection, _alfen, _harness.Session, NullLogger<StatusReporter>.Instance);
        await connection.StartAsync(CancellationToken.None);
        await hub.WaitForHelloAsync();
        await PluginHarness.Eventually(() => connection.IsAttached && _harness.Session.Welcome is not null, "the plugin should have its welcome");

        try
        {
            Assert.True(_harness.Session.Welcome!.DryRun);
            await hub.ReadAsync();
            await hub.ReadAsync();

            Assert.Empty(_station.Writes);
        }
        finally
        {
            await connection.StopAsync(CancellationToken.None);
        }
    }
}
