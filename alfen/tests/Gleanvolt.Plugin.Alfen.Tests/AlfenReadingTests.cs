using Gleanvolt.Chargers;
using Gleanvolt.Plugin.Alfen;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Charger;
using Gleanvolt.Providers.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gleanvolt.Plugin.Alfen.Tests;

/// <summary>
/// What the plugin reads from an Eve Single Pro-line, in step 7's three states and the others the guide lists.
/// <b>Synthetic</b>: the fake serves values from Alfen's "Modbus for ACE" guide v1.0 (05/2025), appendices B, E and F;
/// no station has been recorded yet (see FakeAlfen).
/// </summary>
public sealed class AlfenReadingTests : IAsyncLifetime
{
    internal static readonly PluginInfo Plugin = new("alfen-eve", "Alfen Eve", "Alfen", 8111, 502);

    private readonly FakeModbusServer _station = new();
    private PluginHarness _harness = null!;
    private AlfenCharger _alfen = null!;

    public Task InitializeAsync()
    {
        _harness = new PluginHarness(Plugin, new Dictionary<string, string?> { ["Alfen:Host"] = $"127.0.0.1:{_station.Port}" });
        _alfen = new AlfenCharger(_harness.Modbus(), _harness.Settings, _harness.Session, TimeProvider.System, NullLogger<AlfenCharger>.Instance);
        _station.Station();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
        await _station.DisposeAsync();
    }

    [Fact]
    public async Task No_car_reads_available_at_0_W()
    {
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        var reading = await hub.ReadAsync();

        Assert.Equal(new ChargerCapabilities(6, 32, 3), hub.Capabilities);
        Assert.Equal(ChargerState.Available, reading.Status);
        Assert.Equal(0, reading.PowerWatts);
        Assert.Equal("A", reading.Mode);
        Assert.True(_alfen.Status!.Healthy);
    }

    [Theory]
    [InlineData("B2", ChargerState.Preparing)]       // offered current, draws none: the car's timer, never "done"
    [InlineData("B1", ChargerState.SuspendedEvse)]   // the station offers no current: its hold, or a pause
    public async Task A_car_plugged_in_and_not_charging_waits_and_is_never_done(string mode3, ChargerState expected)
    {
        _station.State(mode3, watts: 0f);
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        var reading = await hub.ReadAsync();

        Assert.Equal(expected, reading.Status);
        Assert.NotEqual(ChargerState.SuspendedEv, reading.Status);
        Assert.Equal(0, reading.PowerWatts);
    }

    [Fact]
    public async Task A_charging_car_reads_its_power_the_setpoint_and_not_the_applied_maximum_as_a_ceiling()
    {
        // 16 A on three phases at about 230 V: 11.0 kW, as the station's meter would sum it.
        _station.State("C2", watts: 11040.5f);
        _station.Float(AlfenRegisters.ModbusMaxCurrent, 16f);
        _station.Float(AlfenRegisters.ActualAppliedMaxCurrent, 16f);
        _station.SetHolding32(AlfenRegisters.RemainingValidTime, 42);
        _station.Holding[AlfenRegisters.SetpointAccountedFor] = 1;
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        var reading = await hub.ReadAsync();

        Assert.Equal(ChargerState.Charging, reading.Status);
        Assert.Equal(11040.5, reading.PowerWatts, 1);
        Assert.Equal(16, reading.CurrentAmps);
        Assert.True(reading.ChargingAllowed);
        Assert.Null(reading.MaxCurrentAmps);
        Assert.Equal(new AlfenStatus("C2", 16, 6, 42, true), _alfen.LastStatus);
    }

    [Fact]
    public async Task The_station_says_what_it_is_without_its_serial_number_on_the_page()
    {
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        await hub.ReadAsync();

        Assert.Equal(new AlfenIdentity("Alfen B.V.", "NG920", "4.10.0-4069", "ACE0000000"), _alfen.Identity);
        Assert.Equal("Alfen NG920, firmware 4.10.0-4069", AlfenCharger.Describe(_alfen.Identity!));
    }

    [Fact]
    public async Task A_power_the_station_reads_as_NaN_or_just_below_zero_is_0_W()
    {
        _station.NaN(AlfenRegisters.RealPowerSum);
        _station.NaN(AlfenRegisters.ModbusMaxCurrent);
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        var reading = await hub.ReadAsync();
        Assert.Equal(0, reading.PowerWatts);
        Assert.Null(reading.CurrentAmps);

        _station.Float(AlfenRegisters.RealPowerSum, -3.5f);
        Assert.Equal(0, (await hub.ReadAsync()).PowerWatts);
    }

    [Fact]
    public async Task An_inoperative_station_is_unavailable()
    {
        _station.Holding[AlfenRegisters.Availability] = 0;
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        Assert.Equal(ChargerState.Unavailable, (await hub.ReadAsync()).Status);
    }

    [Theory]
    [InlineData("A", ChargerState.Available)]
    [InlineData("B1", ChargerState.SuspendedEvse)]
    [InlineData("B2", ChargerState.Preparing)]
    [InlineData("C1", ChargerState.SuspendedEvse)]
    [InlineData("C2", ChargerState.Charging)]
    [InlineData("D1", ChargerState.SuspendedEvse)]
    [InlineData("D2", ChargerState.Charging)]
    [InlineData("E", ChargerState.Faulted)]
    [InlineData("F", ChargerState.Faulted)]
    [InlineData("", ChargerState.Unknown)]
    [InlineData("X9", ChargerState.Unknown)]
    public void Each_Mode_3_state_maps_to_a_state_Gleanvolt_reads_the_same_way(string mode3, ChargerState expected)
    {
        Assert.Equal(expected, AlfenCharger.StateOf(true, mode3));
    }

    [Fact]
    public void A_float_is_read_and_written_high_word_first()
    {
        // 16.0f is 0x41800000.
        Assert.Equal([0x4180, 0x0000], AlfenCharger.Words32(16f));
        Assert.Equal(16.0, AlfenCharger.Float32([0x4180, 0x0000], 0));
        Assert.Null(AlfenCharger.Float32([0xFFFF, 0xFFFF], 0));
    }

    [Fact]
    public async Task The_check_names_the_station_sets_the_phases_and_refuses_another_device()
    {
        Assert.False(_alfen.PhasesKnown);
        Assert.Equal("Alfen NG920, firmware 4.10.0-4069, Mode 3 state A", await _alfen.CheckAsync(_station.Address, 1, CancellationToken.None));
        Assert.Equal(3, _alfen.Phases);

        _station.Text(AlfenRegisters.Manufacturer, 5, "SolaX");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _alfen.CheckAsync(_station.Address, 1, CancellationToken.None));
        Assert.Contains("not Alfen", error.Message);
    }

    [Fact]
    public async Task A_single_phase_station_is_found_so_by_the_check()
    {
        _station.Float(AlfenRegisters.VoltageL1 + 2, 0f);
        _station.Float(AlfenRegisters.VoltageL1 + 4, 0f);

        await _alfen.CheckAsync(_station.Address, 1, CancellationToken.None);

        Assert.Equal(1, _alfen.Phases);
        Assert.Equal(new ChargerCapabilities(6, 32, 1), _alfen.Capabilities);
    }

    [Fact]
    public async Task The_search_finds_an_Alfen()
    {
        Assert.Equal("Alfen NG920, firmware 4.10.0-4069", await new AlfenSearch(_harness.Modbus()).ProbeAsync(_station.Address, CancellationToken.None));
    }

    [Fact]
    public async Task Without_an_address_the_read_fails_and_the_owner_is_asked_for_one()
    {
        var harness = new PluginHarness(Plugin);
        await using var _ = harness;
        var alfen = new AlfenCharger(harness.Modbus(), harness.Settings, harness.Session, TimeProvider.System, NullLogger<AlfenCharger>.Instance);
        var hub = await harness.ConnectAsync(alfen, new ChargerLimits(6, 16, 3, 230));

        await Assert.ThrowsAnyAsync<Exception>(() => hub.ReadAsync());

        var status = await hub.WaitForStatusAsync(s => !s.Healthy);
        Assert.True(status.NeedsOwner);
        Assert.Equal(ProviderStatusCodes.NotSetUp, status.Code);
    }

    [Fact]
    public async Task A_recording_holds_the_station_registers_on_unit_200()
    {
        _harness.Recorder.Start();
        var hub = await _harness.ConnectAsync(_alfen, new ChargerLimits(6, 16, 3, 230));

        await hub.ReadAsync();

        var json = _harness.Recorder.ToJson(Plugin.ProviderId, "test", null);
        Assert.Contains("read holding 0x04B0 x16", json);
        Assert.Contains("unit 200 ", json);
    }
}
