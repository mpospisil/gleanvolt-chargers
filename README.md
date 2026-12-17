# Gleanvolt charger plugins

[Gleanvolt](https://github.com/mpospisil/gleanvolt) charges an electric car from your own solar power. It drives your
EV charger through a **plugin**: a small program for one charger family. The plugin reads the charger and sets its
current when Gleanvolt asks; Gleanvolt decides how fast the car charges. This repository holds the charger plugins,
and a charger fix ships here without a Gleanvolt release.

## The plugins

Each plugin's README is its setup page: the models, what to turn on in the charger, and how to start the plugin.

| Plugin | Chargers | Status |
|---|---|---|
| [Alfen](alfen/README.md) | Eve Single Pro-line (NG9xx), with the Active Load Balancing licence | Expected |
| [go-e](goe/README.md) | go-e Charger Gemini, Gemini flex, HOMEfix, HOME+ (hardware V3 or later) | Expected |
| [Huawei](huawei/README.md) | SCharger-7KS-S0, SCharger-22KT-S0 | Expected |
| [Shelly](shelly/README.md) | Shelly TopAC Portable EV Charger (EVE01-11R) | Expected |
| [SolaX](solax/README.md) | X1/X3-HAC, X1/X3-EVC | **Verified** on the X1/X3-HAC; the others expected |

**Verified** means run on a real installation; **expected** means built from the manufacturer's documentation and
not yet run on one. One charger per installation.

## Plugins by other authors

| Plugin | Chargers | Repository |
|---|---|---|

None yet. Wrote one in your own repository? [Open an issue](https://github.com/mpospisil/gleanvolt-chargers/issues)
to have it listed here.

## Your charger isn't here?

You can add it. In .NET, start from the plugin here that is closest to yours (Modbus, HTTP or RPC). An AI agent such
as Claude Code can do that work with you; a skill for chargers is coming, like the one for inverters.
[Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/) in Gleanvolt's manual has
the steps. Then hand it in as a pull request here: it is reviewed and released with the others.

## Images and pages

| Plugin | Over | Image | Page |
|---|---|---|---|
| alfen | Modbus TCP | `ghcr.io/mpospisil/gleanvolt-plugin-alfen` | 8111 |
| goe | HTTP API v2 | `ghcr.io/mpospisil/gleanvolt-plugin-goe` | 8100 |
| huawei | Modbus TCP | `ghcr.io/mpospisil/gleanvolt-plugin-huawei` | 8099 |
| shelly | Gen2 RPC | `ghcr.io/mpospisil/gleanvolt-plugin-shelly` | 8097 |
| solax | Modbus TCP | `ghcr.io/mpospisil/gleanvolt-plugin-solax` | 8098 |

The plugin's name is also its compose profile and its name in Gleanvolt's `GLEANVOLT_PLUGINS`.

Each is released on its own, by a tag `<name>-v<version>` such as `solax-v1.0.0`, through
[gleanvolt-plugin-release](https://github.com/mpospisil/gleanvolt-plugin-release), as an image (`linux/amd64`,
`linux/arm64`), a `.deb` (amd64, arm64), a winget package and a self-contained zip (`win-x64`, `linux-x64`,
`linux-arm64`). Each folder's README says how to run it. Gleanvolt 1.4.0 or later for pairing
(charger contract 1.1).

## Layout: a solution per charger

Each charger is a folder of its own, laid out as a plugin in its own repository is:

```
solax/
  Gleanvolt.Plugin.Solax.slnx
  README.md
  src/Gleanvolt.Plugin.Solax/      the plugin: Program.cs, its charger, Pages/Home.razor
  tests/Gleanvolt.Plugin.Solax.Tests/
```

A charger references only packages from nuget.org: `Gleanvolt.Chargers.Hosting` (the host, the page, the settings, the
search, the recording) and, for its tests, `Gleanvolt.Providers.Testing` (`PluginHarness`, `FakeModbusServer`). Nothing
is shared between the folders but `Directory.Build.props` and `NuGet.config`, so any one of them can be lifted into a
repository of its own unchanged, with those two files beside it.

A plugin's page and status texts live in `Resources/PageText.resx` (English, the neutral file) and
`Resources/PageText.cs.resx` (Czech) under its `src` folder. The root `Directory.Build.targets` generates an internal
`PageText` class from the neutral file, so a missing key is a compile error. A language the plugin lacks falls back to
English. Statuses use `Words.From(PageText.ResourceManager, nameof(PageText.Key))`.

## Your own charger, in your own repository

You don't need this repository to support another charger. Start a repository with a folder like the ones here, or copy
one, and follow the
[Gleanvolt.Chargers.Hosting README](https://github.com/mpospisil/gleanvolt/blob/main/src/Gleanvolt.Chargers.Hosting/README.md):
a plugin is a `PluginCharger` (its capabilities, a read, the two commands), a page in the shared `PluginFrame`, and a
`Program.cs` that names it. Gleanvolt takes any charger plugin the owner accepts, or one given its token by hand; the owner runs it. The contract
is in Gleanvolt's [Writing a plugin](https://github.com/mpospisil/gleanvolt/blob/main/docs/WRITING_A_PLUGIN.md#the-charger-kind).
A charger worth having here is welcome as a pull request.

## Building

```sh
dotnet test solax/Gleanvolt.Plugin.Solax.slnx      # one charger
dotnet test Gleanvolt.Chargers.slnx                # every charger
```

The tests run each plugin against the SDK's `ChargerTestHub` over a real socket, with a fake charger on Modbus TCP or
HTTP.

The packages come from nuget.org (`GleanvoltSdkVersion` in `Directory.Build.props`). To build against ones not released
yet, pack them from Gleanvolt's source into `artifacts/feed/`, which `NuGet.config` also reads:

```sh
cd ../gleanvolt
for p in Gleanvolt.Providers.Contracts Gleanvolt.Providers.Client Gleanvolt.Providers.Testing Gleanvolt.Chargers.Hosting Gleanvolt.Modbus; do
  dotnet pack src/$p -c Release -p:BuildNumber=1 -o ../gleanvolt-chargers/artifacts/feed
done
```

An image, from the repository root: `docker build -f docker/Dockerfile --build-arg PLUGIN=Solax --build-arg PORT=8098 .`

## Releasing

Push a tag `<name>-v<version>`, such as `solax-v1.0.1`. To try everything without publishing:

```sh
gh workflow run release.yml -f tag=<name>-v<version> -f dry-run=true
```

A dry run builds the branch it is dispatched on; the tag only names the plugin and version, so it need not exist yet.
A dispatch without `dry-run` rebuilds the tag only when its run failed before the Release existed; otherwise delete
the Release (not the tag) first, then re-run.

The secrets are `RELEASE_TAG_TOKEN` and `WINGET_TOKEN`. A plugin goes on winget once its first manual submission is
merged and `"winget": true` is set in its row of `plugins.json`.

## Licence

MIT (`LICENSE`). Third-party components and the SolaX register map's attribution: `THIRD-PARTY-NOTICES.md`.
