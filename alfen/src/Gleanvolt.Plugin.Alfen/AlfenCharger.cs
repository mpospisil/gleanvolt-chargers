using System.Globalization;
using System.Net;
using Gleanvolt.Chargers;
using Gleanvolt.Modbus;
using Gleanvolt.Plugin.Alfen.Resources;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Charger;

namespace Gleanvolt.Plugin.Alfen;

/// <summary>What the station's status block said in the newest reading, for the page.</summary>
/// <param name="Mode3State">The IEC 61851 state, e.g. C2.</param>
/// <param name="AppliedMaxAmps">The actual applied maximum current, or null when the station says NaN.</param>
/// <param name="SafeAmps">The safe current it falls back to, or null.</param>
/// <param name="RemainingValidSeconds">The seconds before it falls back.</param>
/// <param name="SetpointAccountedFor">Whether the written setpoint counts towards the applied maximum.</param>
public sealed record AlfenStatus(string Mode3State, double? AppliedMaxAmps, double? SafeAmps, uint RemainingValidSeconds, bool SetpointAccountedFor);

/// <summary>What the station says it is, from unit 200's product identification.</summary>
public sealed record AlfenIdentity(string Manufacturer, string Platform, string Firmware, string Serial);

/// <summary>
/// Alfen's Eve Single Pro-line (the NG9xx platform) behind the plugin, over Modbus TCP as an Energy Management System.
/// Modbus answers only once the owner's installer has unlocked Active Load Balancing (a paid licence) and set its data
/// source to "Energy Management System" in Alfen's ACE Service Installer.
///
/// <para><b>Status.</b> The socket's IEC 61851 Mode 3 state: A no car; B1, C1, D1 a car the station holds (no PWM
/// offered); B2 a car offered current that draws none, its timer or full, which cannot be told apart, so it reads
/// Preparing and never "done"; C2, D2 charging; E, F faulted. An inoperative station reads Unavailable.</para>
///
/// <para><b>Commands.</b> The setpoint is the Modbus maximum current, float32 amps. The station has no pause and no
/// stop of its own, so both are a setpoint of 0 A that the plugin remembers: the reading then says what Gleanvolt set
/// (0 A under a pause, not allowed under a stop), the next setpoint of 6 A or more resumes a pause, and a start under a
/// pause stays paused.</para>
///
/// <para><b>The validity time.</b> The station falls back to its safe current when the setpoint is not rewritten
/// within its validity time (60 s by default). So on each of Gleanvolt's reads, once Gleanvolt has sent a command, the
/// plugin writes its last commanded state again; never in dry run, and never before that first command. When Gleanvolt
/// stops asking, the station falls back on its own.</para>
///
/// <para><b>Expected, not verified.</b> Written from Alfen's guide with no station to run it on: see README.md.</para>
/// </summary>
public sealed class AlfenCharger : PluginCharger
{
    private readonly ModbusDevice _device;
    private readonly SavedSetting _phases;
    private readonly GleanvoltSession _session;
    private readonly TimeProvider _time;
    private readonly ILogger<AlfenCharger> _logger;
    private readonly Lock _gate = new();

    // What Gleanvolt last commanded, since the plugin started or the address changed: nothing is written before the
    // first command. The setpoint in amps (6 A or more), whether it holds a pause, and whether it holds a stop.
    private bool _commanded;
    private int? _amps;
    private bool _paused;
    private bool _stopped;

    public AlfenCharger(ModbusDevice device, PluginSettings settings, GleanvoltSession session, TimeProvider time, ILogger<AlfenCharger> logger)
    {
        _device = device;
        _phases = settings.Get("phases");
        _session = session;
        _time = time;
        _logger = logger;
    }

    /// <summary>The newest status block, or null before the first reading.</summary>
    public AlfenStatus? LastStatus { get; private set; }

    /// <summary>What the station said it is, read once after an address is set; null until then, or when it could not be read.</summary>
    public AlfenIdentity? Identity { get; private set; }

    /// <summary>
    /// 6-32 A, the IEC 61851 range the Eve Single Pro-line's models take; on the phases the page says, three unless the
    /// owner chose one. Paused at 0 A. Nothing switches phases.
    /// </summary>
    public override ChargerCapabilities Capabilities => new(6, 32, Phases);

    /// <summary>The phases: <c>Alfen:Phases</c>, or the page's, 1 or 3; 3 when neither says.</summary>
    public int Phases => _phases.Current == "1" ? 1 : 3;

    /// <summary>Whether the phases were set, by the configuration, the page, or the check.</summary>
    public bool PhasesKnown => _phases.Current is not null;

    /// <summary>The Mode 3 state, and whether the station is operative, as the contract's state.</summary>
    public static ChargerState StateOf(bool operative, string mode3) => !operative ? ChargerState.Unavailable : mode3 switch
    {
        "A" => ChargerState.Available,
        "B1" or "C1" or "D1" => ChargerState.SuspendedEvse,  // a car, and the station offers no current: its hold or ours
        "B2" => ChargerState.Preparing,                      // offered current, draws none: its timer, or full; never "done"
        "C2" or "D2" => ChargerState.Charging,
        "E" or "F" => ChargerState.Faulted,
        _ => ChargerState.Unknown,
    };

    /// <summary>The float32 in two registers, high word first; null for the NaN the station gives for a value it has not.</summary>
    public static double? Float32(ushort[] registers, int offset)
    {
        var value = BitConverter.Int32BitsToSingle((registers[offset] << 16) | registers[offset + 1]);
        return float.IsFinite(value) ? value : null;
    }

    /// <summary>The two registers <paramref name="value"/> is, high word first.</summary>
    public static ushort[] Words32(float value)
    {
        var bits = BitConverter.SingleToInt32Bits(value);
        return [(ushort)(bits >> 16), (ushort)(bits & 0xFFFF)];
    }

    /// <summary>The unsigned 32-bit value in two registers, high word first.</summary>
    public static uint UInt32(ushort[] registers, int offset) => ((uint)registers[offset] << 16) | registers[offset + 1];

    /// <summary>The string in <paramref name="count"/> registers from <paramref name="offset"/>, two characters a register, to its trailing zero.</summary>
    public static string Text(ushort[] registers, int offset, int count)
    {
        var characters = registers.Skip(offset).Take(count).SelectMany(register => new[] { (char)(register >> 8), (char)(register & 0xFF) });
        return new string([.. characters.TakeWhile(character => character != '\0')]).Trim();
    }

    /// <summary>The identity in unit 200's identification block.</summary>
    public static AlfenIdentity IdentityOf(ushort[] block) => new(
        Text(block, AlfenRegisters.Manufacturer - AlfenRegisters.IdentificationStart, 5),
        Text(block, AlfenRegisters.PlatformType - AlfenRegisters.IdentificationStart, 17),
        Text(block, AlfenRegisters.FirmwareVersion - AlfenRegisters.IdentificationStart, 17),
        Text(block, AlfenRegisters.SerialNumber - AlfenRegisters.IdentificationStart, 11));

    /// <summary>Whether <paramref name="identity"/> is an Alfen station.</summary>
    public static bool IsAlfen(AlfenIdentity identity) => identity.Manufacturer.StartsWith("Alfen", StringComparison.OrdinalIgnoreCase);

    public override async Task<ChargerReading> ReadAsync(CancellationToken cancellationToken)
    {
        string? refreshFailure = null;
        try
        {
            var reading = await _device.UseAsync(async client =>
            {
                var block = await client.ReadHoldingRegistersAsync(AlfenRegisters.StatusStart, AlfenRegisters.StatusCount, cancellationToken).ConfigureAwait(false);
                var power = Float32(await client.ReadHoldingRegistersAsync(AlfenRegisters.RealPowerSum, 2, cancellationToken).ConfigureAwait(false), 0);

                Identity ??= await TryIdentifyAsync(client, cancellationToken).ConfigureAwait(false);

                var status = StatusOf(block);
                LastStatus = status;
                var setpoint = Float32(block, AlfenRegisters.ModbusMaxCurrent - AlfenRegisters.StatusStart);
                var read = setpoint is { } amps ? (int?)Math.Clamp(Math.Round(amps), 0, 80) : null;

                // The station falls back to its safe current unless the setpoint is rewritten in time: rewrite what
                // Gleanvolt last commanded, on Gleanvolt's read, and only while it controls the charger.
                refreshFailure = await RefreshAsync(client, cancellationToken).ConfigureAwait(false);

                bool commanded, paused, stopped;
                int? held;
                lock (_gate)
                {
                    (commanded, paused, stopped, held) = (_commanded, _paused, _stopped, _amps);
                }

                return new ChargerReading(
                    _time.GetUtcNow(),
                    StateOf(block[0] == 1, status.Mode3State),
                    // A meter's rounding or a reactive reading can go a little below zero with no car.
                    Math.Max(0, power ?? 0),
                    // What Gleanvolt set: 0 A under a pause, the setpoint under a stop, which never touches it.
                    CurrentAmps: !commanded ? read : paused ? 0 : held ?? read,
                    ChargingAllowed: !stopped,
                    // Not the applied maximum: it follows this plugin's own setpoint, and Gleanvolt would never raise it.
                    MaxCurrentAmps: null,
                    Mode: status.Mode3State.Length > 0 ? status.Mode3State : null);
            }, cancellationToken).ConfigureAwait(false);

            LastReading = reading;
            Healthy(refreshFailure is null ? null : Words.From(PageText.ResourceManager, nameof(PageText.RefreshFailed)).Format(refreshFailure));
            return reading;
        }
        catch (NoAddressException)
        {
            Problem(SharedText.NoAddress, ProviderStatusCodes.NotSetUp, needsOwner: true);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Reading the charger failed: {Reason}", ex.Message);
            Problem(SharedText.Unreachable.Format(ex.Message), ProviderStatusCodes.Unreachable, needsOwner: false);
            throw;
        }
    }

    /// <summary>The setpoint the station should hold now, or null when the plugin holds nothing (no command yet, or a start with no setpoint known).</summary>
    public int? HeldAmps
    {
        get
        {
            lock (_gate)
            {
                return !_commanded ? null : _stopped || _paused ? 0 : _amps;
            }
        }
    }

    public override async Task SetCurrentAsync(int amps, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _commanded = true;

            // Below 6 A is a pause, held as 0 A; never above the station's 32 A. The setpoint is kept for the reading.
            if (amps < Capabilities.MinCurrentAmps)
            {
                _paused = true;
            }
            else
            {
                _paused = false;
                _amps = Math.Min(amps, Capabilities.MaxCurrentAmps);
            }
        }

        await WriteHeldAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task SetChargingAllowedAsync(bool allowed, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _commanded = true;
            _stopped = !allowed;

            // A stop before any setpoint keeps what the station held, so that a start gives it back.
            if (_amps is null && LastReading?.CurrentAmps is { } read && read >= Capabilities.MinCurrentAmps)
            {
                _amps = Math.Min(read, Capabilities.MaxCurrentAmps);
            }
        }

        await WriteHeldAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Reset()
    {
        Identity = null;
        LastStatus = null;

        // Another station: what was commanded for the old one is not written to it.
        lock (_gate)
        {
            (_commanded, _amps, _paused, _stopped) = (false, null, false, false);
        }

        base.Reset();
    }

    private async Task WriteHeldAsync(CancellationToken cancellationToken)
    {
        if (HeldAmps is { } amps)
        {
            _logger.LogInformation("Maximum current {Amps} A{Hold}.", amps, _stopped ? " (stopped)" : _paused ? " (paused)" : "");
            await _device.UseAsync(async client =>
            {
                await WriteSetpointAsync(client, amps, cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }

        RaiseChanged();
    }

    // The refresh: null when it wrote, or had nothing to write; why not, when the station refused.
    private async Task<string?> RefreshAsync(IModbusClient client, CancellationToken cancellationToken)
    {
        if (HeldAmps is not { } amps || _session.Welcome is not { DryRun: false })
        {
            return null;
        }

        try
        {
            await WriteSetpointAsync(client, amps, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Rewriting the setpoint of {Amps} A failed: {Reason}", amps, ex.Message);
            return ex.Message;
        }
    }

    private static Task WriteSetpointAsync(IModbusClient client, int amps, CancellationToken cancellationToken) =>
        client.WriteMultipleRegistersAsync(AlfenRegisters.ModbusMaxCurrent, Words32(amps), cancellationToken);

    /// <summary>
    /// What the station at <paramref name="address"/> is, read once: it must name Alfen as its manufacturer on unit
    /// 200. When no phases were set, phase L2's voltage on the socket sets them: a mains voltage there is three.
    /// The address in use is read through the plugin's own connection.
    /// </summary>
    public async Task<string> CheckAsync(DeviceAddress address, byte unitId, CancellationToken cancellationToken)
    {
        var (identity, mode3, l2, l3) = await _device.AtAsync(address, unitId, async client =>
        {
            var identity = IdentityOf(await client.ForUnit(AlfenRegisters.StationUnit)
                .ReadHoldingRegistersAsync(AlfenRegisters.IdentificationStart, AlfenRegisters.IdentificationCount, cancellationToken).ConfigureAwait(false));
            if (!IsAlfen(identity))
            {
                return (identity, string.Empty, (double?)null, (double?)null);
            }

            var block = await client.ReadHoldingRegistersAsync(AlfenRegisters.StatusStart, AlfenRegisters.StatusCount, cancellationToken).ConfigureAwait(false);
            var voltages = await client.ReadHoldingRegistersAsync(AlfenRegisters.VoltageL1, 6, cancellationToken).ConfigureAwait(false);
            return (identity, StatusOf(block).Mode3State, Float32(voltages, 2), Float32(voltages, 4));
        }, cancellationToken).ConfigureAwait(false);

        if (!IsAlfen(identity))
        {
            throw new InvalidOperationException(
                $"it answers, but names \"{identity.Manufacturer}\" as its manufacturer, not Alfen: is this the charger's address?");
        }

        if (!PhasesKnown)
        {
            _phases.Save(l2 is > 180 && l3 is > 180 ? "3" : "1");
        }

        Identity = identity;
        return $"{Describe(identity)}, Mode 3 state {(mode3.Length > 0 ? mode3 : "?")}";
    }

    /// <summary>Sets the phases on the page: sent in the next hello.</summary>
    public void SetPhases(string phases)
    {
        _phases.Save(phases == "1" ? "1" : "3");
        RaiseChanged();
    }

    /// <summary>The station as the page and the search name it: its platform and firmware, never its serial number.</summary>
    public static string Describe(AlfenIdentity identity) =>
        $"Alfen {(identity.Platform.Length > 0 ? identity.Platform : "NG9xx")}{(identity.Firmware.Length > 0 ? $", firmware {identity.Firmware}" : "")}";

    private static AlfenStatus StatusOf(ushort[] block)
    {
        int At(ushort register) => register - AlfenRegisters.StatusStart;
        return new AlfenStatus(
            Text(block, At(AlfenRegisters.Mode3State), 5),
            Float32(block, At(AlfenRegisters.ActualAppliedMaxCurrent)),
            Float32(block, At(AlfenRegisters.SafeCurrent)),
            UInt32(block, At(AlfenRegisters.RemainingValidTime)),
            block[At(AlfenRegisters.SetpointAccountedFor)] == 1);
    }

    // Best-effort, for the page: the station's identity must not fail a reading.
    private static async Task<AlfenIdentity?> TryIdentifyAsync(IModbusClient client, CancellationToken cancellationToken)
    {
        try
        {
            return IdentityOf(await client.ForUnit(AlfenRegisters.StationUnit)
                .ReadHoldingRegistersAsync(AlfenRegisters.IdentificationStart, AlfenRegisters.IdentificationCount, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>
/// How the plugin finds its charger: every host that accepts a connection on Modbus's port, 502, and names Alfen as
/// its manufacturer on unit 200. The host in use is asked through the plugin's own connection. Reads only.
/// </summary>
public sealed class AlfenSearch(ModbusDevice device)
{
    public const int Port = 502;

    public Task<IReadOnlyList<FoundCharger>> FindAsync(IReadOnlyList<IPAddress> hosts, CancellationToken cancellationToken) =>
        device.FindAsync(hosts, Port, DescribeAsync, cancellationToken);

    public Task<string?> ProbeAsync(DeviceAddress address, CancellationToken cancellationToken) =>
        device.AtAsync(address, AlfenRegisters.SocketUnit, client => DescribeAsync(client, cancellationToken), cancellationToken);

    private static async Task<string?> DescribeAsync(IModbusClient client, CancellationToken cancellationToken)
    {
        var identity = AlfenCharger.IdentityOf(await client.ForUnit(AlfenRegisters.StationUnit)
            .ReadHoldingRegistersAsync(AlfenRegisters.IdentificationStart, AlfenRegisters.IdentificationCount, cancellationToken).ConfigureAwait(false));
        return AlfenCharger.IsAlfen(identity) ? AlfenCharger.Describe(identity) : null;
    }
}
