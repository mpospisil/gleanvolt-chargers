# go-e Charger for Gleanvolt

The go-e Charger (Gemini, Gemini flex, HOMEfix, HOME+; hardware V3 and later), over its local HTTP API v2. A charger plugin for [Gleanvolt](https://github.com/mpospisil/gleanvolt): Gleanvolt decides when
and how fast the car charges, and this plugin reads and commands the charger. MIT.

**Expected, not verified.** Written from go-e's API documentation, as Gleanvolt's built-in driver was. Run it in `ChargeControl:DryRun`, record a session (below) and attach the recording to an issue.

## Before you start

- **The local HTTP API v2 on** in the go-e app (Internet → Advanced settings); it is off by default. Older units speak only API v1, which this does not.
- **The app's own solar charging ("Eco" mode) off**: Gleanvolt does that job now. Phase switching stays the go-e's own.
- A **fixed address** in your router.
- **Gleanvolt 1.4.0 or later**, which pairs with the plugin.

## Run it

### Docker (Linux, a Raspberry Pi, a NAS)

```sh
docker run -d --name gleanvolt-plugin-goe --restart unless-stopped --network host \
  -v gleanvolt-plugin-goe:/data \
  -e Gleanvolt__Endpoint=http://localhost:8090 \
  ghcr.io/mpospisil/gleanvolt-plugin-goe:latest
```

`--network host` lets the page reach the charger on your LAN and puts it on port 8100. Run it on the same machine
as Gleanvolt, or set `Gleanvolt__Endpoint` to Gleanvolt's address and `Gleanvolt__PageUrl` to the page's address as your
browser reaches it (`http://<this machine>:8100/`).

`Gleanvolt__Token` is optional. Without it the plugin asks to be paired, and you accept it in Gleanvolt (see "Set it up"). Set it, or `--Gleanvolt:Token=<token>` for the zip, only to use a token you made on Gleanvolt's Settings → Plugins.

### Debian, Ubuntu, Raspberry Pi OS (.deb)

```sh
curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s goe
```

This installs the newest `gleanvolt-plugin-goe` package and starts its systemd service at once (amd64 and arm64). Run
it again to upgrade. Without the one-liner, download `gleanvolt-plugin-goe_<version>_arm64.deb` (or `amd64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and run `sudo apt install ./gleanvolt-plugin-goe_<version>_arm64.deb`.

The page is on port 8100. The service then waits to be accepted under Gleanvolt's **Settings → Plugins** (see "Set it up").
Settings are in `/etc/gleanvolt-plugin-goe/plugin.env`; the detected page address is in `page-url.env` beside it, and
`plugin.env` overrides it. Data is in `/var/lib/gleanvolt-plugin-goe`. Check it with
`systemctl status gleanvolt-plugin-goe` and `journalctl -u gleanvolt-plugin-goe`. The page's own requests aren't logged; to log them too, add
`Logging__LogLevel__Microsoft=Information` to `plugin.env` and restart the service.

Only one charger plugin is installed at a time: installing another replaces it, and `install.sh` refuses while a Docker
copy of a charger plugin is running.

### Windows (winget)

```sh
winget install MartinPospisil.Gleanvolt.Plugin.GoE
```

Then run `gleanvolt-plugin-goe` in a terminal. It stops when the window closes. It keeps its settings in a `data`
folder beside the program, wherever it is started from, or wherever `--DataDirectory=<path>` points. winget has it once the plugin's first submission is accepted; until then use the zip. Only one
charger plugin runs at a time.

### From the zip (Windows, Linux)

Download `gleanvolt-plugin-goe-<version>-<platform>.zip` (`win-x64`, `linux-x64` or `linux-arm64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and unpack it. It holds one folder named for the
platform, such as `linux-arm64/`; run from inside it:

```sh
./Gleanvolt.Plugin.GoE --Gleanvolt:Endpoint=http://localhost:8090
```

On Windows, `Gleanvolt.Plugin.GoE.exe`. Nothing needs .NET installed. The settings it saves go to `data/` beside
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

- **Two keys written, nothing else:** the force state `frc` and the setpoint `amp`, each only on a change. Both are kept across a restart of the charger.
- **A pause is the force state off**, since the charger takes nothing below 6 A; the next setpoint writes `amp` and turns it back on in one request.
- **Its own ceiling.** `ama`, and 16 A on an 11 kW unit: the plugin tells Gleanvolt, which never sends more.
- **A recording for testers.** **Start recording** on the page records every exchange with the charger, as sent and as
  received, for 15 minutes while Gleanvolt runs as usual. **Download** it and attach it to an
  [issue](https://github.com/mpospisil/gleanvolt-chargers/issues): it is how a charger nobody here has gets verified.

## Configuration

Every setting can be given on the command line (`--Section:Key=value`), in the environment (`Section__Key=value`) or with
`dotnet user-secrets` from the source tree. What is saved on the page wins over it.

| Key | Default | What it is |
|---|---|---|
| `Gleanvolt:Endpoint` | `http://localhost:8090` | Gleanvolt's address |
| `Gleanvolt:Token` | | An optional token; without it the plugin asks to be paired |
| `Gleanvolt:PageUrl` | from `Urls` | The page's address as your browser reaches it |
| `Urls` | `http://localhost:8100` | Where the page listens |
| `DataDirectory` | `data` | Where the saved settings and the page's keys are kept, owner-only |
| `Goe:Host` | | The charger's address, until one is saved on the page |
