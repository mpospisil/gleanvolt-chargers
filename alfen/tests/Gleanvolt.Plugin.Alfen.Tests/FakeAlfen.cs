using Gleanvolt.Plugin.Alfen;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Plugin.Alfen.Tests;

/// <summary>
/// An Eve Single Pro-line as the fake Modbus server serves it. <b>Synthetic</b>: every value comes from Alfen's "Modbus
/// for ACE" configuration guide v1.0 (05/2025), appendices B, E and F, not from a station; nobody has recorded one yet.
/// The fake answers every unit id from one map, which holds because unit 200's registers (100-178) and the socket's
/// (300-425, 1200-1215) do not overlap.
/// </summary>
internal static class FakeAlfen
{
    /// <summary>A three-phase station with no car: Mode 3 state A, 0 W, safe current 6 A, the guide's identity.</summary>
    public static void Station(this FakeModbusServer server)
    {
        // Appendix B's examples, with a made-up serial number.
        server.Text(AlfenRegisters.Manufacturer, 5, "Alfen B.V.");
        server.Text(AlfenRegisters.FirmwareVersion, 17, "4.10.0-4069");
        server.Text(AlfenRegisters.PlatformType, 17, "NG920");
        server.Text(AlfenRegisters.SerialNumber, 11, "ACE0000000");
        // The rest of the identification block: Modbus table version 1, and the date between the strings.
        server.Holding[122] = 1;

        server.Float(AlfenRegisters.VoltageL1, 230.1f);
        server.Float(AlfenRegisters.VoltageL1 + 2, 229.8f);
        server.Float(AlfenRegisters.VoltageL1 + 4, 231.0f);

        server.Holding[AlfenRegisters.Availability] = 1;
        server.Float(AlfenRegisters.ActualAppliedMaxCurrent, 6f);
        server.SetHolding32(AlfenRegisters.RemainingValidTime, 0);
        server.Float(AlfenRegisters.ModbusMaxCurrent, 0f);
        server.Float(AlfenRegisters.SafeCurrent, 6f);
        server.Holding[AlfenRegisters.SetpointAccountedFor] = 0;
        server.Holding[AlfenRegisters.ChargePhases] = 3;
        server.State("A", watts: 0f);
    }

    /// <summary>The Mode 3 state (appendix F) and the real power sum.</summary>
    public static void State(this FakeModbusServer server, string mode3, float watts)
    {
        server.Text(AlfenRegisters.Mode3State, 5, mode3);
        server.Float(AlfenRegisters.RealPowerSum, watts);
    }

    /// <summary>A float32 in two holding registers, high word first.</summary>
    public static void Float(this FakeModbusServer server, int address, float value)
    {
        var words = AlfenCharger.Words32(value);
        server.Holding[(ushort)address] = words[0];
        server.Holding[(ushort)(address + 1)] = words[1];
    }

    /// <summary>A float32 the station reads as NaN, as it does for a value it has not.</summary>
    public static void NaN(this FakeModbusServer server, int address)
    {
        server.Holding[(ushort)address] = 0xFFFF;
        server.Holding[(ushort)(address + 1)] = 0xFFFF;
    }

    /// <summary>The float32 last written at <paramref name="address"/>, from a write's <c>0xADDR=HIGH,LOW</c>.</summary>
    public static float WrittenFloat(string write)
    {
        var words = write[(write.IndexOf('=', StringComparison.Ordinal) + 1)..].Split(',').Select(ushort.Parse).ToArray();
        return (float)AlfenCharger.Float32(words, 0)!.Value;
    }

    /// <summary>A string in <paramref name="count"/> registers, two ASCII characters a register, zero-padded.</summary>
    public static void Text(this FakeModbusServer server, int address, int count, string text)
    {
        for (var i = 0; i < count; i++)
        {
            var a = i * 2 < text.Length ? text[i * 2] : '\0';
            var b = i * 2 + 1 < text.Length ? text[i * 2 + 1] : '\0';
            server.Holding[(ushort)(address + i)] = (ushort)(a << 8 | b);
        }
    }
}
