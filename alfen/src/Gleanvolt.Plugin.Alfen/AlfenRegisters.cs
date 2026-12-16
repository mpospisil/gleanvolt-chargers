namespace Gleanvolt.Plugin.Alfen;

/// <summary>
/// The NG9xx platform's holding registers (Eve Single Pro-line), from Alfen's "Modbus for ACE" configuration guide,
/// version 1.0 (05/2025, firmware 4.10 and later), appendices B, E and F; cross-checked with evcc's Alfen charger.
///
/// <para><b>Addresses and word order.</b> The guide contradicts itself on both: it says reads and writes are in
/// network byte order, then that 32-bit values are "low word first", and that a register's Modbus address is one less
/// than its number. evcc and the Home Assistant community, on real stations, use the numbers as they are and the high
/// word first, and so does this plugin. Without a charger to decide, this is a decision for the maintainer.</para>
/// </summary>
public static class AlfenRegisters
{
    /// <summary>The unit id of the station's own registers (product identification, station status).</summary>
    public const byte StationUnit = 200;

    /// <summary>The unit id of the socket on a single-socket station.</summary>
    public const byte SocketUnit = 1;

    // Unit 200: product identification (appendix B). Strings, two ASCII characters a register, with a trailing zero.

    /// <summary>The manufacturer, "Alfen B.V.", 5 registers; the name (100) comes before it.</summary>
    public const ushort Manufacturer = 117;

    /// <summary>The firmware version, 17 registers.</summary>
    public const ushort FirmwareVersion = 123;

    /// <summary>The platform type, e.g. NG910, 17 registers.</summary>
    public const ushort PlatformType = 140;

    /// <summary>The station's serial number, 11 registers.</summary>
    public const ushort SerialNumber = 157;

    /// <summary>The identification block read at once: manufacturer to serial number.</summary>
    public const ushort IdentificationStart = Manufacturer;

    /// <summary>How many registers the identification block takes: 117 to 167.</summary>
    public const ushort IdentificationCount = 51;

    // Unit 1: the socket's measurements (appendix E).

    /// <summary>The voltage of phase L1 to neutral, float32, volts; L2 at 308, L3 at 310.</summary>
    public const ushort VoltageL1 = 306;

    /// <summary>The real power of all phases together, float32, watts.</summary>
    public const ushort RealPowerSum = 344;

    // Unit 1: status and transaction registers (appendix E), read as one block from Availability to the phases.

    /// <summary>1 operative, 0 inoperative.</summary>
    public const ushort Availability = 1200;

    /// <summary>The IEC 61851 Mode 3 state, a string of 5 registers: A, B1, B2, C1, C2, D1, D2, E or F.</summary>
    public const ushort Mode3State = 1201;

    /// <summary>The actual applied maximum current, float32, amps: the lowest of every limit the station applies.</summary>
    public const ushort ActualAppliedMaxCurrent = 1206;

    /// <summary>The seconds left before the station falls back to its safe current, unsigned 32-bit.</summary>
    public const ushort RemainingValidTime = 1208;

    /// <summary>The Modbus maximum current: the setpoint, float32, amps, read and written.</summary>
    public const ushort ModbusMaxCurrent = 1210;

    /// <summary>The Active Load Balancing safe current, float32, amps: what the station falls back to.</summary>
    public const ushort SafeCurrent = 1212;

    /// <summary>1 when the written setpoint is taken into account for the applied maximum, 0 when not.</summary>
    public const ushort SetpointAccountedFor = 1214;

    /// <summary>Charging on 1 or 3 phases. Read only by this plugin.</summary>
    public const ushort ChargePhases = 1215;

    /// <summary>The status block: 1200 to 1215.</summary>
    public const ushort StatusStart = Availability;

    /// <summary>How many registers the status block takes.</summary>
    public const ushort StatusCount = 16;
}
