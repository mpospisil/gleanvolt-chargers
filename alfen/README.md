# Alfen Eve Single Pro-line for Gleanvolt

Alfen's Eve Single Pro-line (the NG9xx platform), over Modbus TCP. A charger plugin for [Gleanvolt](https://github.com/mpospisil/gleanvolt): Gleanvolt decides when
and how fast the car charges, and this plugin reads and commands the charger. MIT.

**Expected, not verified.** Written from Alfen's *Modbus for ACE* configuration guide (version 1.0, May 2025, firmware 4.10
and later) with no station to run it on. Nobody has read or commanded a real one with it yet. Run it in
`ChargeControl:DryRun` first, compare the page with the station's app or the ACE Service Installer, record a session (below) and attach the
recording to an [issue](https://github.com/mpospisil/gleanvolt-chargers/issues).

## Models

| Model | Platform | Status |
|---|---|---|
| Eve Single Pro-line, one or three phases | NG9xx | Expected |

Other single-socket NG9xx stations (Eve Single S-line with the same firmware) take the same registers and may work;
nobody has tried. A double-socket station (Eve Double) is not supported: the plugin drives socket 1 only.

## Before you start

- **The Active Load Balancing licence.** Alfen's Modbus answers only on a station with Active Load Balancing unlocked,
  a paid feature: buy the licence key from Alfen or your installer. Without it the station doesn't answer on port 502.
- **Set up as an Energy Management System**, by your installer in Alfen's **ACE Service Installer** (it needs an
  Alfen service account):
  - **Load Balancing → Active balancing:** tick **Active Load Balancing**, **Data source:** *Energy Management System*,
    **Protocol:** *Modbus TCP/IP*, and a **Safe current** (see "What it does").
  - **Load Balancing → TCP/IP EMS:** **Control mode:** *Socket*, and a **Validity time** well above Gleanvolt's poll:
    the default 60 s is fine.
  - Modbus TCP/IP: **Allow reading** and **Allow writing maximum currents** on (both off by default), and **Enable sockets**.
- **Nothing else controlling it.** The station takes two Modbus clients at a time. Switch off any other energy manager,
  evcc or Home Assistant integration that writes its current: two controllers fight.
- **A wired network connection and a fixed address** in your router. Modbus runs on the station's wired Ethernet address.
- **Gleanvolt 1.4.0 or later**, which pairs with the plugin.

## Run it

### Docker (Linux, a Raspberry Pi, a NAS)

```sh
docker run -d --name gleanvolt-plugin-alfen --restart unless-stopped --network host \
  -v gleanvolt-plugin-alfen:/data \
  -e Gleanvolt__Endpoint=http://localhost:8090 \
  ghcr.io/mpospisil/gleanvolt-plugin-alfen:latest
```

`--network host` lets the page reach the charger on your LAN and puts it on port 8111. Run it on the same machine
as Gleanvolt, or set `Gleanvolt__Endpoint` to Gleanvolt's address and `Gleanvolt__PageUrl` to the page's address as your
browser reaches it (`http://<this machine>:8111/`).

`Gleanvolt__Token` is optional. Without it the plugin asks to be paired, and you accept it in Gleanvolt (see "Set it up"). Set it, or `--Gleanvolt:Token=<token>` for the zip, only to use a token you made on Gleanvolt's Settings → Plugins.

### Debian, Ubuntu, Raspberry Pi OS (.deb)

```sh
curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s alfen
```

This installs the newest `gleanvolt-plugin-alfen` package and starts its systemd service at once (amd64 and arm64). Run
it again to upgrade. Without the one-liner, download `gleanvolt-plugin-alfen_<version>_arm64.deb` (or `amd64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and run `sudo apt install ./gleanvolt-plugin-alfen_<version>_arm64.deb`.

The page is on port 8111. The service then waits to be accepted under Gleanvolt's **Settings → Plugins** (see "Set it up").
Settings are in `/etc/gleanvolt-plugin-alfen/plugin.env`; the detected page address is in `page-url.env` beside it, and
`plugin.env` overrides it. Data is in `/var/lib/gleanvolt-plugin-alfen`. Check it with
`systemctl status gleanvolt-plugin-alfen` and `journalctl -u gleanvolt-plugin-alfen`. The page's own requests aren't logged; to log them too, add
`Logging__LogLevel__Microsoft=Information` to `plugin.env` and restart the service.

Only one charger plugin is installed at a time: installing another replaces it, and `install.sh` refuses while a Docker
copy of a charger plugin is running.

### Windows (winget)

```sh
winget install MartinPospisil.Gleanvolt.Plugin.Alfen
```

Then run `gleanvolt-plugin-alfen` in a terminal. It stops when the window closes. It keeps its settings in a `data`
folder beside the program, wherever it is started from, or wherever `--DataDirectory=<path>` points. winget has it once the plugin's first submission is accepted; until then use the zip. Only one
charger plugin runs at a time.

### From the zip (Windows, Linux)

Download `gleanvolt-plugin-alfen-<version>-<platform>.zip` (`win-x64`, `linux-x64` or `linux-arm64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and unpack it. It holds one folder named for the
platform, such as `linux-arm64/`; run from inside it:

```sh
./Gleanvolt.Plugin.Alfen --Gleanvolt:Endpoint=http://localhost:8090
```

On Windows, `Gleanvolt.Plugin.Alfen.exe`. Nothing needs .NET installed. The settings it saves go to `data/` beside
it; `--DataDirectory=<path>` puts them elsewhere.

## Set it up

1. Start the plugin, then accept it in Gleanvolt: **Settings → Plugins** (or the setup Wizard) lists it
   as asking to be paired. Press **Accept**. The **Charger** row then shows connected, with an **Open** link to this
   plugin's page.
2. On the page, **Find the charger** searches your network, or type its address and port, then **Save and check**.
3. The page shows the charger's state, and Gleanvolt's Overview the car's. Start a charging mode on Gleanvolt's
   **Charging plan**.

Gleanvolt remembers the first charger plugin it accepts and lets in no other; to switch, stop the old one and press
**Forget** beside it under **Settings → Plugins**. If Gleanvolt turns the plugin away because its charge
control asks more than the charger can do, the same page says which setting to lower.

## What it does

- **The status** is the socket's IEC 61851 Mode 3 state: *A* no car; *B2* a car offered current that draws none (its
  timer, or full: the station can't tell them apart, so the plugin says *Preparing* and never "done"); *B1*, *C1*, *D1* a
  car the station holds (*SuspendedEvse*); *C2*, *D2* charging; *E*, *F* a fault. An inoperative station reads *Unavailable*.
- **The setpoint** is the station's Modbus maximum current, in amps, 6 to 32 A. The page shows what the station applies,
  which is never more than its own installer's limit.
- **Pause and stop are 0 A.** The station has no pause or stop of its own: the plugin writes 0 A and remembers it. The
  next setpoint of 6 A or more ends a pause; a stop holds until Gleanvolt starts again.
- **The validity time and the safe current.** The station keeps a setpoint only for its validity time (60 s by default),
  then falls back to its safe current. So once Gleanvolt has sent its first command, the plugin writes its last command
  again on each of Gleanvolt's reads (every few seconds), never in dry run. Nothing is written before Gleanvolt's first
  command.
- **Off keeps the car stopped.** While Gleanvolt runs, **Off** holds the station at 0 A: plugging in doesn't start a
  charge by itself. Pick a mode on **Charging plan** to charge, or stop Gleanvolt or this plugin.
- **When Gleanvolt goes away** (stopped, restarted, or this plugin stopped), nobody rewrites the setpoint, and within the
  validity time the station charges at its **safe current**. Set the safe current in the ACE Service Installer to what
  you want then: the full current of your connection to charge as before, or the lowest (6 A) to charge slowly. The
  station also starts at its safe current after a reboot until Gleanvolt writes again.
- **The phases.** Saving the address reads phase L2's and L3's voltage and saves three phases, or one; you can also
  choose them on the page or set `Alfen:Phases`. The plugin never switches phases.
- **A recording for testers.** **Start recording** on the page records every exchange with the charger, as sent and as
  received, for 15 minutes while Gleanvolt runs as usual. **Download** it and attach it to an
  [issue](https://github.com/mpospisil/gleanvolt-chargers/issues): it is how a charger nobody here has gets verified.
  It holds the station's serial number (unit 200, registers 157-167): remove it before you share it if you'd rather.

## Configuration

Every setting can be given on the command line (`--Section:Key=value`), in the environment (`Section__Key=value`) or with
`dotnet user-secrets` from the source tree. What is saved on the page wins over it.

| Key | Default | What it is |
|---|---|---|
| `Gleanvolt:Endpoint` | `http://localhost:8090` | Gleanvolt's address |
| `Gleanvolt:Token` | | An optional token; without it the plugin asks to be paired |
| `Gleanvolt:PageUrl` | from `Urls` | The page's address as your browser reaches it |
| `Urls` | `http://localhost:8111` | Where the page listens |
| `DataDirectory` | `data` | Where the saved settings and the page's keys are kept, owner-only |
| `Alfen:Host` | | The station's address, until one is saved on the page |
| `Alfen:UnitId` | `1` | The socket's Modbus unit id: 1 on a single-socket station |
| `Alfen:Phases` | `3` | `1` or `3`; the check sets it |

## The map

From Alfen's [*Modbus for ACE* configuration guide](https://alfen.com/media/1047/download), version 1.0 (05/2025),
appendices B, E and F. Unit 200 is the station, unit 1 the socket.

| Value | Register | Type | Unit |
|---|---|---|---|
| Manufacturer, firmware, platform, serial (unit 200) | 117-167 | strings | |
| Voltage L1-N, L2-N, L3-N | 306-311 | float32 | V |
| Real power, all phases | 344-345 | float32 | W |
| Availability | 1200 | unsigned 16 | 1 operative |
| Mode 3 state | 1201-1205 | string | A ... F |
| Actual applied maximum current | 1206-1207 | float32 | A |
| Remaining valid time | 1208-1209 | unsigned 32 | s |
| Modbus maximum current (the setpoint, written) | 1210-1211 | float32 | A |
| Safe current | 1212-1213 | float32 | A |
| Setpoint accounted for | 1214 | unsigned 16 | 1 yes |

The guide contradicts itself on two things, and the plugin follows what evcc's Alfen charger and Home Assistant
owners use on real stations: the register numbers as they are (the guide also says to subtract 1), and 32-bit values
**high word first** (the guide also says "low word first"). If a real station reads nonsense, these are the first
suspects. The guide says nothing about what 0 A does; evcc pauses an Alfen with 0 A too.
