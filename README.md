<div align="center">

<h1>VectorHUD</h1>

<p>Modular, zero-allocation pure-vector flight and tracking HUD for Kerbal Space Program 1.12.5 with soft-optional bridges for MechJeb2, Kerbal Engineer Redux, SystemHeat, FMRS, and BetterTimeWarp.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-0.1.0-0284c7?style=flat-square" alt="Version 0.1.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/dependencies-none-15803d?style=flat-square" alt="Zero hard dependencies">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#widget-catalog">Widgets</a> |
  <a href="#integration-bridges">Integrations</a> |
  <a href="#rendering-and-layout-engine">Rendering</a> |
  <a href="#default-hotkeys">Hotkeys</a> |
  <a href="#configuration-and-persistence">Configuration</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

</div>

## Overview

VectorHUD replaces KSP's stock flight HUD with eight independent, draggable, resizable uGUI widgets plus five floating modal tools. Every graphic draws through custom C# `MaskableGraphic` meshes and KSP's embedded `TextMeshPro` without Unity Editor AssetBundles, `GrabPass` shaders, or third-party DLL dependencies. That keeps the interface crisp under Deferred rendering, Scatterer, RSSVE, and TUFX.

The plugin runs purely as scene-level `KSPAddon` controllers in Flight and Tracking Station. It adds no `PartModule` and no `ScenarioModule`, so saves remain unmodified if you remove the mod. `StockHudManager` hides ten stock and mod HUD elements reversibly through `CanvasGroup` state and disables `KerbalPortraitGallery` 3D cameras to reclaim frame time, then restores every element on scene leave or destroy.

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 on Unity 2019.4.18f1 |
| Runtime framework | .NET Framework 4.7.2 |
| Hard dependencies | None. Zero Harmony, ClickThroughBlocker, or ToolbarControl requirements |
| Soft-optional bridges | MechJeb2, Kerbal Engineer Redux, SystemHeat, FMRS, BetterTimeWarp, Stock ApplicationLauncher |
| Scene profiles | Three persisted layouts for `Flight`, `MapView`, and `TrackingStation` |
| Telemetry allocation | `0 B/frame` via fixed `char[]` buffers committed through `TMP_Text.SetCharArray` |
| Master settings hotkey | `Alt+F8` for Settings and Layout, `Ctrl+Space` for Command Palette |

## Architecture

```mermaid
flowchart TB
    Controller[VectorHudController\nIsolated RootCanvas sortingOrder 50\nFlight / MapView / TrackingStation profiles]
    StockMgr[StockHudManager\n10 reversible hide flags at 2 Hz\nRestores on scene leave]
    Bridges[Cached Reflection Bridges\nMechJeb2, Ascent, KER, SystemHeat, FMRS, AppLauncher]
    Widgets[8 Split-Canvas WidgetFrames\nNav, Staging, Maneuver, Altimetry, Crew, TimeWarp, Resources, Pinned]
    Popups[5 Header-Draggable Popups\nLaunch Guidance, Staging Manager, Flight Planner, Telemetry Config, Settings and Apps]
    Formatter[ZeroAllocFormatter and MaskableGraphic\nSetCharArray plus pure-C# NavBall, dials, and ascent curves]

    Controller --> StockMgr
    Controller --> Bridges
    Controller --> Widgets
    Controller --> Popups
    Bridges --> Widgets
    Bridges --> Popups
    Formatter --> Widgets
    Formatter --> Popups
```

## Widget catalog

Every widget lives on its own sub-`Canvas` so high-rate NavBall redraws do not dirty static panels. Wings expand horizontally without shifting the core frame under the cursor, flip sides automatically near screen edges, and push overlapping siblings aside at `18/s` without altering persisted home coordinates.

| Widget | Core size | Expandable wing or popups | Refresh rate | Primary capabilities |
|---|---|---|---|---|
| `NavControlWidget` | `380 x 300 px` | `188 px` `ATT` wing | NavBall every frame, readouts `15 Hz` | Pure-vector NavBall with three themes, `OBT`, `SRF`, and `TGT` modes, velocity, `THR` and `0` to `6 G` bars, `HDG`, `PIT`, and `ROL`, 11-button unified SAS and MechJeb Smart A.S.S. rail, `RCS`, `BRK`, `GEAR`, `LGHT`, and a slide-to-abort control triggering at `92%` drag. |
| `StagingWidget` | `88 x 250 px` | `152 px` Detail wing or `208 px` with FMRS, plus `464 x 356 px` `StagingManager` popup | `5 Hz` | Center-locked 5-slot mousewheel scroll rail with `NEXT`, `CUR`, and `DONE` highlights, per-stage delta-V, TWR, burn time, up to 24 parts per stage, native FMRS control tab, and drag-and-drop stage and part-chip reorganization. |
| `ManeuverWidget` | `303 x 118 px` or `136 x 118 px` with no node | `148 px` `TUNE` wing and `404 x 266 px` `FlightPlanner` popup | `10 Hz` | `DYN`, `VAC`, and `ASL` delta-V from `VesselDeltaV`, auto-hiding Maneuver Node section with burn time and start countdown, `WARP` to `UT - 60 s`, MechJeb `EXEC` and `STOP`, decade-step node tuning from `0.01 m/s` to `1,000 m/s`, and a pure analytical Keplerian Orbit and Rendezvous Planner. |
| `AltimetryWidget` | `352 x 94 px` | `164 px` 5-slot wing and `472 x 296 px` `TelemetryConfig` popup | `12.5 Hz` | `ASL` and `AGL` hero readout in RSS `AUTO` metric or Stock `KSP` format, logarithmic center-zero VSI bar, 10 primary and 5 extended customizable slots, 5 built-in presets `ASCENT`, `ORBIT`, `LAND`, `HEAT`, and `RDV`, and Tracking Station support. |
| `CrewWidget` | `92 x 106 px` | `264 px` Roster wing and `310 x 214 px` `CrewTransfer` popup | `2 Hz` | Zero-3D-camera replacement for stock Kerbal portraits showing occupancy, 8 seat role pips `P`, `E`, `S`, `T`, and `K`, control authority badge, and one-click `IVA`, `EVA`, and pod-to-pod crew transfer. |
| `TimeWarpWidget` | `284 x 58 px` | `156 px` Quick-Warp wing | `10 Hz` | `MET` and `UT` toggle, zero-allocation HMS mission clock, pause button, `RAIL` or `PHYS` pill, `1x` kill button, up to 12 dynamic clickable warp pips matching Stock or BetterTimeWarp arrays, and quick warp to `AP`, `PE`, `NODE`, or local `DAWN`. |
| `ResourcesWidget` | `232 x 104 px` | `204 px` SystemHeat or chemical wing | `4 Hz` | 4-bar CommNet signal meter with link type, `HOT` and `LOW EC` below `12%` alerts, `STG` and `ALL` clickable flow-lock bars with live EC charge rate, and an adaptive wing showing sorted SystemHeat loops plus radiator and reactor controls when present. |
| `CommandPaletteWidget` | `240 x 26 px` dynamic strip | `420 x 282 px` `CommandPalette` popup | Event driven | Searchable launcher across built-in HUD actions and discovered MechJeb2 `DisplayModule` windows, category filters `ALL`, `AUTO`, `HUD`, and `ACT`, star-pinned quick strip, and live click-to-rebind shortcut editor. |

### Dedicated modal tools

- **Launch Guidance popup.** A `388 x 224 px` four-tab MechJeb2 ascent controller with `TARGET`, `PATH`, `LIMITS`, and `AUTO` tabs updated at `5 Hz`. Switches between `CLSC` and `PVG` ascent types, renders a live equal-scale tangent-integrated Classic ascent path with RSS-aware atmospheric bands, exposes timed launch to plane, LAN, or rendezvous, configures PVG solver limits, automatic staging, overheat and dynamic pressure limits, and synchronizes pre-launch `FMRS ARM`.
- **Attitude control wing.** Opens from `NavControlWidget` with `LIVE` and `PLAN` modes, interactive relative-delta `HDG`, `PIT`, and `ROL` vector dials at `0.35 deg/px` standard or `0.12 deg/px` while holding `Shift` with a `3 px` click deadzone, a decade step slider covering `0.1`, `1`, `10`, and `100 deg`, direct numeric fields, `LOCK ROL`, and `LEVEL 0`. A rate-damping state machine enters `KILLROT` when angular rate reaches `6.0 deg/s` and captures the target attitude once rate drops below `2.5 deg/s` for `0.15 s` or after a `2.5 s` timeout.
- **Settings and Mod App Launcher.** `SettingsAppsWidget` provides a `388 x 286 px` three-tab settings dialog across `LAYOUT`, `MODULES`, and `STYLE` for edit mode, `8 px` edge snapping, 10 stock and mod HUD hide flags, per-profile module toggles, NavBall theme selection, altitude format, master scale from `85%` to `120%`, and a built-in frame-time and GC micro-profiler. Its companion `278 x 286 px` `AppLauncher` popup renders a three-column matte grid of stock and mod toolbar buttons with search, unread message count, and `ToolbarControl` unwrapping.

## Integration bridges

All third-party integrations resolve once at startup through cached reflection in `src/Integrations/`. VectorHUD compiles and runs with none of them installed.

| Mod | Integration scope | Fallback when absent |
|---|---|---|
| `MechJeb2` | Smart A.S.S. surface and orbital targets, automatic SAS interlock, Node Executor `EXEC` and `STOP`, Ascent Guidance `CLSC` and `PVG` with timed launch math via `MechJebLib.Functions.Astro`, `DisplayModule` discovery in Command Palette, and optional hiding of the stock MechJeb sidebar. | Guidance rail drives stock KSP `VesselAutopilot` SAS modes directly. Analytical `FlightPlanner` still creates maneuver nodes without auto-execution. |
| `KerbalEngineer` | Maps 34 telemetry fields across 6 categories `orb`, `srf`, `vsl`, `thm`, `rdv`, and `bdy`. Calls `RequestUpdate` strictly on static KER processors whose fields are actively visible in primary or open extended slots. Optionally disables KER `DisplayStack` and `SectionWindow` in flight without editing `DisplayStack.xml`. | Built-in stock telemetry providers supply standard orbital, surface, vessel, and thermal values. |
| `SystemHeat` | Reads `SystemHeatVessel.Simulator.HeatLoops` sorted by severity from `NetFlux > 1` to `Temperature > NominalTemperature + 5` to nominal, renders loop colors via `SystemHeatSettings.GetLoopColor`, and adds one-click `RAD` and `RX` controls across `ModuleSystemHeatRadiator`, `ModuleActiveRadiator`, `ModuleDeployableRadiator`, and fission or fusion reactors. | `ResourcesWidget` wing displays chemical and electrical readouts `EC NET`, `SOLAR`, `COMM`, and `MAX TEMP`. |
| `FMRS` | Native `FMRS` tab inside `StagingWidget` that arms recovery, lists mission elapsed time and dropped stage cards `FLY`, `ACTIVE`, `LANDED`, `RECOV`, and `LOST`, switches between stages or returns to the main vessel, adjusts `0.2 s` to `5.0 s` stage delay, and requires two-click confirmation for revert or session close. | `StagingWidget` shows only the `DETAIL` wing and `MANAGE` button. |
| `BetterTimeWarp` | Adapts `TimeWarpWidget` pips up to 12 slots to custom rail and physics warp arrays and hides the stock BetterTimeWarp flight dropdown when `HideBetterTimeWarp` is enabled. | Uses stock KSP rail and physics warp rate arrays. |
| `ApplicationLauncher` | Mirrors stock, mod, and `ToolbarControl` buttons with real textures and sprites into the matte `AppLauncher` popup while `HideStockAppLauncher` hides the stock bar in Flight only and restores it on every scene leave. | Stock KSP toolbar stays visible if `HideStockAppLauncher` is turned off. |

## Rendering and layout engine

- **Pure-C# spherical NavBall.** `VectorNavBallGraphic` projects 72-segment disks and 48-step horizons directly into a pre-allocated 160-vertex scratch buffer. It paints the full disk in the minority hemisphere color and fans the strictly convex majority hemisphere from an interior pivot at `0.35r`. That prevents concave crescent glitches at every pitch and roll angle. Pitch rings draw at `+-15`, `+-30`, `+-45`, and `+-60 deg`, meridians draw every `45 deg` with red `0 deg` North, and off-hemisphere maneuver or `PLAN` ghost markers clamp to the bezel rim.
- **Three NavBall themes.** `SpaceXDark` uses dark slate sky and charcoal-umber ground by default, `AerospaceMatte` uses classic slate blue and umber, and `AvionicsMono` draws dark green monochrome wireframes.
- **Zero-expansion edit mode.** Toggling Edit Mode wraps every widget and open wing in a `1 px` `#38BDF8` border with a translucent drag shield so dragging anywhere repositions the widget without altering dimensions. A `16 x 16 px` corner grip scales each widget from `0.72x` to `1.30x`, double-clicking resets to `1.0x`, and optional `8 px` magnetic edge snapping suspends while holding `Shift`.
- **Zero-allocation text formatting.** `ZeroAllocFormatter` writes integers, fixed decimals, RSS `AUTO` metric distances in `m`, `km`, `Mm`, and `Gm`, Stock `KSP` units, compact durations, and HMS clocks into a 64-character buffer and commits directly to `TMP_Text.SetCharArray`.

## Default hotkeys

Global hotkeys ignore keypresses while any `TMP_InputField` or Unity `InputField` has focus. All bindings and pins can be edited inside `CommandPalette` via `Ctrl+Space`.

| Hotkey | Command ID | Action | Pinned by default |
|---|---|---|---|
| `Alt+F8` | `hud.edit` | Open Settings and Layout dialog | No |
| `Ctrl+Space` | `hud.palette` | Open Command Palette | No |
| `Alt+M` | `hud.planner` | Open Orbit and Rendezvous Flight Planner | Yes |
| `Alt+A` | `hud.launch` | Open Launch Guidance popup | Yes |
| `Alt+X` | `act.execnode` | Execute next maneuver node via MechJeb2 | Yes |
| `Alt+K` | `act.killrot` | Engage Kill Rotation or Hold | No |
| `Alt+L` | `mj.landing` | Toggle MechJeb Landing Guidance | Yes |
| `Alt+D` | `mj.docking` | Toggle MechJeb Docking Autopilot | Yes |
| `Alt+R` | `mj.rendezvous` | Toggle MechJeb Rendezvous Planner | No |

Additional unbound commands appear in the Command Palette, including `hud.apps`, `act.launch.engage`, and when FMRS is installed, `fmrs.panel`, `fmrs.arm`, and `fmrs.main`.

## Configuration and persistence

Runtime configuration saves automatically under `GameData/VectorHUD/PluginData/`, outside `GameDatabase` so ModuleManager cache hashes stay intact.

<details>
<summary>ConfigNode files and stock HUD hide flags</summary>

| File | Root node | Contents |
|---|---|---|
| `PluginData/settings.cfg` | `VECTORHUD_SETTINGS` | `NavTheme`, `AltitudeFormat`, `MasterScale`, `ShowProfiler`, `SnapToEdges`, 10 `Hide*` booleans, `PrimaryTelemetry` default `ap,tap,pe,tpe,dynq,mach,aoa,inc,ecc,per`, and `ExtendedTelemetry` default `sma,lan,critpct,hotskin,shmaxk`. |
| `PluginData/layouts.cfg` | `VECTORHUD_LAYOUTS` | Per-scene blocks for `Flight`, `MapView`, and `TrackingStation`, each containing `WIDGET` entries with `id`, `x`, `y`, `scale`, `visible`, and `wingOpen`. |
| `PluginData/shortcuts.cfg` | `VECTORHUD_SHORTCUTS` | `BIND` entries storing `id`, `ctrl`, `alt`, `shift`, `key`, and `pinned`. |

**Independent `StockHudManager` hide flags.** All ten flags default to `true`. They are `HideStockNavBall`, `HideStockAltimeter`, `HideStockStaging`, `HideStockTimeWarp`, `HideStockCrewPortraits`, `HideStockAppLauncher`, `HideMechJebMenu`, `HideKerHud`, `HideBetterTimeWarp`, and `HideFmrsUi`. `HideStockAppLauncher` applies in Flight only through `CanvasGroup` state so the `DontDestroyOnLoad` toolbar always returns outside Flight.

</details>

## Known limitations

- `FlightPlanner` `MATCH PLANE` calculates the analytical delta-V magnitude at the selected timing `NEXT AP`, `NEXT PE`, or `NOW` rather than solving for ascending or descending node UT, and `MATCH VELOCITY` plots its node at `UT + 60 s`.
- `StagingWidget` Detail wing displays up to `24` parts per stage.
- `TimeWarpWidget` displays up to `12` clickable warp pips.

## Installation

1. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/VectorHUD/releases).
2. Extract `VectorHUD` into your KSP `GameData` folder.
3. Launch into Flight or Tracking Station and press `Alt+F8` to customize layout, scale, and hidden stock HUD modules.

```text
GameData/
└── VectorHUD/
    ├── PluginData/           # Created automatically on first run
    │   ├── layouts.cfg
    │   ├── settings.cfg
    │   └── shortcuts.cfg
    ├── VectorHUD.dll
    └── VectorHUD.version
```

## Building from source

VectorHUD compiles against KSP 1.12.5 core assemblies on `.NET Framework 4.7.2` with zero external mod libraries required.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build VectorHUD -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
