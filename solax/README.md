# SolaX EV charger for Gleanvolt

SolaX's X1/X3-HAC and X1/X3-EVC chargers, over Modbus TCP. A charger plugin for [Gleanvolt](https://github.com/mpospisil/gleanvolt): Gleanvolt decides when
and how fast the car charges, and this plugin reads and commands the charger. MIT.

**The reference charger.** Gleanvolt's built-in driver has run an X3-HAC since 1.0; this plugin is that driver, ported. Until a site has run it for a while, try it in `ChargeControl:DryRun` first.

## Models

| Model | Status | Notes |
|---|---|---|
| [X1/X3-HAC](https://www.solaxpower.com/our-products/smart-ev-charger-g2.html) | **Verified** | The reference installation |
| X1-HAC, X3-HAC, X1-HAC-S, X3-HAC-S, A1-HAC, J1-HAC, C1-HAC, C3-HAC (4.6, 7.2, 11 and 22 kW) | Expected | The same registers as the reference |
| [X1-EVC 7 kW, X3-EVC 11 and 22 kW](https://www.solaxpower.com/our-products/smart-ev-charger.html) | Expected | Early units were reported with Modbus TCP closed |

## Before you start


- **Modbus TCP on** in the charger's settings, on port 502 (unit 1 by default).
- **Unlinked from the inverter's own "Green"/"ECO" charging**, so only Gleanvolt drives it. Not through a SolaX
  Datahub, and not in parallel mode.
- **Only one program controls it.** The charger drops a second Modbus connection, so a charger that evcc or Home
  Assistant controls has to be handed over to the plugin, not shared.
- A **fixed address** in your router.
- **Gleanvolt 1.4.0 or later**, which pairs with the plugin.

## Run it

### Docker (Linux, a Raspberry Pi, a NAS)

```sh
docker run -d --name gleanvolt-plugin-solax --restart unless-stopped --network host \
  -v gleanvolt-plugin-solax:/data \
  -e Gleanvolt__Endpoint=http://localhost:8090 \
  ghcr.io/mpospisil/gleanvolt-plugin-solax:latest
```

`--network host` lets the page reach the charger on your LAN and puts it on port 8098. Run it on the same machine
as Gleanvolt, or set `Gleanvolt__Endpoint` to Gleanvolt's address and `Gleanvolt__PageUrl` to the page's address as your
browser reaches it (`http://<this machine>:8098/`).

`Gleanvolt__Token` is optional. Without it the plugin asks to be paired, and you accept it in Gleanvolt (see "Set it up"). Set it, or `--Gleanvolt:Token=<token>` for the zip, only to use a token you made on Gleanvolt's Settings → Plugins.

### Debian, Ubuntu, Raspberry Pi OS (.deb)

```sh
curl -fsSL https://github.com/mpospisil/gleanvolt-plugin-release/releases/latest/download/install.sh | sudo sh -s solax
```

This installs the newest `gleanvolt-plugin-solax` package and starts its systemd service at once (amd64 and arm64). Run
it again to upgrade. Without the one-liner, download `gleanvolt-plugin-solax_<version>_arm64.deb` (or `amd64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and run `sudo apt install ./gleanvolt-plugin-solax_<version>_arm64.deb`.

The page is on port 8098. The service then waits to be accepted under Gleanvolt's **Settings → Plugins** (see "Set it up").
Settings are in `/etc/gleanvolt-plugin-solax/plugin.env`; the detected page address is in `page-url.env` beside it, and
`plugin.env` overrides it. Data is in `/var/lib/gleanvolt-plugin-solax`. Check it with
`systemctl status gleanvolt-plugin-solax` and `journalctl -u gleanvolt-plugin-solax`. The page's own requests aren't logged; to log them too, add
`Logging__LogLevel__Microsoft=Information` to `plugin.env` and restart the service.

Only one charger plugin is installed at a time: installing another replaces it, and `install.sh` refuses while a Docker
copy of a charger plugin is running.

### Windows (winget)

```sh
winget install MartinPospisil.Gleanvolt.Plugin.Solax
```

Then run `gleanvolt-plugin-solax` in a terminal. It stops when the window closes. It keeps its settings in a `data`
folder beside the program, wherever it is started from, or wherever `--DataDirectory=<path>` points. winget has it once the plugin's first submission is accepted; until then use the zip. Only one
charger plugin runs at a time.

### From the zip (Windows, Linux)

Download `gleanvolt-plugin-solax-<version>-<platform>.zip` (`win-x64`, `linux-x64` or `linux-arm64`) from the
[releases](https://github.com/mpospisil/gleanvolt-chargers/releases) and unpack it. It holds one folder named for the
platform, such as `linux-arm64/`; run from inside it:

```sh
./Gleanvolt.Plugin.Solax --Gleanvolt:Endpoint=http://localhost:8090
```

On Windows, `Gleanvolt.Plugin.Solax.exe`. Nothing needs .NET installed. The settings it saves go to `data/` beside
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

- **Phases.** An X3 supplies three phases, an X1 one. Choose it on the page (or `Solax:Phases=1`); Gleanvolt checks its charge control against it at the next connection.
- **A flaky link.** The charger's Modbus link drops for a poll or two many times a day, and for a while after it comes back the use-mode register can read values that are no use-mode at all. The plugin reports "allowed" only when it reads *Fast*, and Gleanvolt judges the owner's intent over time, as it did with the built-in driver. A read that fails is a charger Gleanvolt could not read: it decides nothing on it, and suspends a running mode only after 2 minutes.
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
| `Urls` | `http://localhost:8098` | Where the page listens |
| `DataDirectory` | `data` | Where the saved settings and the page's keys are kept, owner-only |
| `Solax:Host` | | The charger's address, until one is saved on the page |
| `Solax:UnitId` | `1` | Its Modbus unit id |
| `Solax:Phases` | `3` | `1` for an X1 |
