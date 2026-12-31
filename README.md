<div align="center">

<h1>VectorHUD</h1>

<p>Modular, zero-allocation pure-vector flight and tracking HUD for Kerbal Space Program 1.12.5 with analytical vertex anti-aliasing, NASA FNPEG reentry bank and TAEM/HAC guidance, an EICAS systems monitor, a macro studio, and soft-optional bridges for 11 KSP mods.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-0.1.0-0284c7?style=flat-square" alt="Version 0.1.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/dependencies-none-15803d?style=flat-square" alt="Zero hard dependencies">
  <img src="https://img.shields.io/badge/bridges-11%20optional%20mods-0284c7?style=flat-square" alt="11 soft-optional bridges">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#widget-catalog">Widgets</a> |
  <a href="#dedicated-flight-and-planning-popups">Popups</a> |
  <a href="#reentry-bank-and-taem-hac-guidance">Reentry and TAEM</a> |
  <a href="#integration-bridges">Integrations</a> |
  <a href="#rendering-and-layout-engine">Rendering</a> |
  <a href="#default-hotkeys">Hotkeys</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

</div>

## Overview

VectorHUD replaces KSP's stock flight HUD with eight independent, draggable, resizable uGUI widgets and nine floating modal tools. Every graphic renders through custom C# `MaskableGraphic` meshes with analytical vertex-alpha anti-aliasing (`VectorAA`) and KSP's embedded `TextMeshPro`, requiring zero Unity Editor AssetBundles, zero `GrabPass` shaders, and zero third-party DLL dependencies. The interface stays sharp under Deferred rendering, Scatterer, RSSVE, and TUFX at any panel opacity from `0%` to `100%`.

Two scene-level `KSPAddon` controllers run in Flight and Tracking Station without adding any `PartModule` or `ScenarioModule`, so saves remain unmodified if the mod is removed. `StockHudManager` hides 13 stock and mod HUD elements reversibly through `CanvasGroup` state at `2 Hz`, disables `KerbalPortraitGallery` 3D cameras to reclaim frame time, and restores every hidden element on scene leave or destroy.

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 on Unity 2019.4.18f1 |
| Runtime framework | .NET Framework 4.7.2 |
| Hard dependencies | None. Zero Harmony, ClickThroughBlocker, or ToolbarControl requirements |
| Soft-optional bridges | MechJeb2, MechJebClassicApGuard, KER, FARRedux/FAR, VectorTrajectories/Trajectories, MoarConics, TransferWindowPlanner, SystemHeat, DynamicBatteryStorage, CryoTanks, TAC-LS, FMRS, BetterTimeWarp, StarshipFlaps |
| Scene profiles | Unified Flight and MapView widget geometry with independent per-profile visibility, plus Tracking Station |
| Telemetry allocation | `0 B/frame` via fixed `char[]` buffers committed through `TMP_Text.SetCharArray` |
| Master hotkeys | `Alt+F8` Settings and Layout, `Ctrl+Space` Shortcut and Macro Studio, `Alt+M` Flight Planner, `Alt+T` Reentry Suite |

## Architecture

```mermaid
flowchart TB
    Controller[VectorHudController\nScreenSpaceOverlay RootCanvas sortingOrder 50\nFlight, MapView, TrackingStation profiles]
    StockMgr[StockHudManager\n13 reversible hide flags at 2 Hz]
    DeltaV[VesselDeltaVProvider\n4-tier MJ2, KER, Stock, Tsiolkovsky solver]
    Reentry[ReentryBankController + TaemHacController\nFNPEG Bank S-Turns, 41-site RunwayDetector, ILS]
    Bridges[Cached Reflection Bridges\nMJ2, ApGuard, KER, FARRedux, VectorTrajectories,\nMoarConics, TWP, VesselSystems, FMRS, BetterTimeWarp]
    Widgets[8 Split-Canvas WidgetFrames\n4 layout variants, BoxOpacity, edge-anchored persistence]
    Popups[9 Floating PopupFrames\nFlightPlanner + BurstPane, Reentry, Launch, Palette,\nSettings, AppLauncher, TelemetryConfig, StagingMgr, CrewTransfer]
    Render[VectorAA + MaskableGraphic + ZeroAllocFormatter\n96-seg NavBall, Energy/Bank/Descent/Ascent graphics]

    Controller --> StockMgr
    Controller --> DeltaV
    Controller --> Reentry
    Controller --> Bridges
    DeltaV --> Widgets
    Reentry --> Widgets
    Reentry --> Popups
    Bridges --> Widgets
    Bridges --> Popups
    Render --> Widgets
    Render --> Popups
```

## Widget catalog

Every widget sits on its own sub-`Canvas` so high-rate NavBall redraws never dirty static panels. Widgets support up to four `WidgetLayoutVariant` shapes named `Default`, `HorizontalSlim`, `Vertical`, and `VerticalSlim`, switchable by right-clicking in Edit Mode or via batch layout presets, edge-anchored screen persistence, `BoxOpacity` transparency from `0%` to `100%`, and auto-flipping horizontal or vertical wings that push overlapping siblings aside without changing home coordinates.

| Widget | Core size | Wings and popups | Primary capabilities |
|---|---|---|---|
| `NavControlWidget` | `380 x 300 px` | `188 px` `ATT` wing | 96-segment `VectorAA` NavBall with 3 themes, `OBT`/`SRF`/`TGT` modes, velocity, `THR` and `0` to `6 G` bars, 11-button SAS and MechJeb Smart A.S.S. rail, `TRJ` guidance arm and S-Turn bank chevron, StarshipFlaps GNC hook, auto-RCS off above `2 kPa`, `RCS`/`BRK`/`GEAR`/`LGHT`, and `92%` slide-to-abort. |
| `StagingWidget` | `88 x 250 px` | `152 px` Detail or `208 px` FMRS wing, `464 x 356 px` `StagingManager` | Center-locked 5-slot scroll rail powered by shared 4-tier `VesselDeltaVProvider`, per-stage delta-V, TWR, burn time, up to 24 parts per stage, native FMRS recovery tab, and drag-and-drop stage and part editing. |
| `ManeuverWidget` | `303 x 118 px` or `136 x 118 px` idle | `172 px` `TUNE` wing, `436 x 336 px` `FlightPlanner` | `DYN`/`VAC`/`ASL` delta-V, multi-node switcher `< #1/N >` and merge `MRG`, MJ2 multi-stage burn time, Trajectories miss error, MoarConics arrival and finite-burn readouts with Undo/Redo, `±1 ORB`, `±dt`, `SNAP` to `AP`/`PE`/`AN`/`DN`, `WARP`, and `EXEC`/`STOP`. |
| `AltimetryWidget` | `352 x 94 px` | `164 px` 5-slot wing, `472 x 296 px` `TelemetryConfig` | `ASL`/`AGL` hero readout in RSS `AUTO` metric or Stock `KSP` units, log VSI bar, `49` selectable telemetry fields across 6 categories, 5 presets `ASCENT`/`ORBIT`/`LAND`/`HEAT`/`RDV`, context auto-hide Reentry Mini-Bar, and mutually exclusive Surface/Recovery Mini-Bar. |
| `ResourcesWidget` | `236 x 110 px` | `224 px` 3-tab EICAS wing | EICAS Systems Monitor with CommNet bars, Master Caution badges `HOT`/`BOIL`/`LS!`/`LOW EC`/`NO COMM`, `PWR`, auto-paired active-stage `PROP`, `RCS`, `LS`, `THM/TPS`, up to 2 user-pinned resources, and 3-tab wing `SYS` (`SOLAR`/`RAD`/`CRYO`/`CELL`/`RX`/`ANT` + SystemHeat loops), `LS` (TAC-LS), and `RES` (pinning and flow locks). |
| `CrewWidget` | `92 x 106 px` | `264 px` Roster wing, `310 x 214 px` `CrewTransfer` | Zero-3D-camera replacement for stock Kerbal portraits showing occupancy, 8 role pips `P`/`E`/`S`/`T`/`K`, control authority badge, and one-click `IVA`, `EVA`, and pod-to-pod crew transfer. |
| `TimeWarpWidget` | `284 x 58 px` | `156 px` or `212 px` Quick-Warp wing | `MET`/`UT` HMS clock, pause, `RAIL`/`PHYS` pill, `1x` kill, up to 12 clickable Stock or BetterTimeWarp pips, and quick warp to `AP`, `PE`, `NODE`, `ENTRY` (`AtmoEntryUT - 60 s`), or `DAWN`. |
| `CommandPaletteWidget` | `240 x 26 px` strip | `512 x 348 px` 3-tab Shortcut and Macro Studio | 3-tab manager across `COMMANDS` (8 category filters `ALL`/`PIN`/`KEY`/`SYS`/`ACT`/`HUD`/`AUTO`/`MAC`), `STRIP` (reorder, custom labels, 5 color tags, RMB-to-edit), and `MACROS` (chain up to 8 commands into one chip or hotkey), synced at `4 Hz`. |

## Dedicated flight and planning popups

- **Flight Planner and Burst Maneuver Suite.** `FlightPlannerPopup` at `436 x 336 px` ships four tabs plus a fifth `BURST` tab when `MoarConics` is present. `ORBIT` covers `10` MechJeb2 orbital planners and `14` `TimeReference` modes with node chaining; `TARGET` covers `5` rendezvous and intercept planners; `TRANSFER` runs a background `140 x 96` TransferWindowPlanner Porkchop heatmap with 3D Map View phase and ejection overlays, stock `AlarmClockScenario` alarms, and one-click `-> LAUNCH LAN` handoff to Launch Guidance; `EXEC` manages Node Executor and conic patch modes `0` to `4`; `BURST` via `BurstManeuverPane` at `420 x 268 px` adds `OPT` Nelder-Mead Fine-Tune, Free-Return, and Assist Chain, `SCAN` 10/25/50-orbit encounter search, `LAMB` 60 FPS Gooding Lambert, `FINITE` RK4 finite-burn ghost and `2` to `5` periapsis-kick splitter, and `CFG` Burst and Stock benchmark toggles. It also opens in Tracking Station defaulting to `TRANSFER`.
- **Reentry and Trajectories Suite.** `ReentryPopup` at `428 x 276 px` organizes reentry planning across five tabs. `PLAN` selects map targets or 41-site KSCSwitcher runways, `Spaceplane`, `Starship`, or `Capsule` vehicle classes, `CorridorOptimal` or `ExactBudget` delta-V, `Cheapest` or `Earliest` search, and 1-node or 2-node deorbit plots; `ENERGY` renders live `VectorEnergyCorridorGraphic` altitude-velocity envelopes and `VectorBankCorridorGraphic` bank and azimuth lanes with `Direct` or `BankSTurn` mode, manual `FLIP`, online aero bias, AoA modulation, and TAEM/HAC controls; `IMP` displays impact coordinates, peak G, miss distance, and FAR flaps and spoilers; `DSC` provides the interactive 4-band `VectorDescentCurveGraphic` across `ENTRY 94%`, `HIGH 50%`, `LOW 25%`, and `FINAL 6%`; `ADV` sets manual latitude/longitude and solver `dt` from `0.5 s` to `4.0 s`.
- **Launch Guidance.** `LaunchGuidancePopup` at `388 x 224 px` provides a four-tab MechJeb2 `CLSC` and `PVG` ascent controller with an equal-scale ascent curve, timed launch to plane/LAN/rendezvous, soft-optional `MechJebClassicApGuard` controls, TWP transfer-window LAN handoff, and `FMRS ARM`.
- **Settings and Mod App Launcher.** `SettingsAppsWidget` at `424 x 316 px` and `AppLauncher` at `278 x 286 px` configure layout variants, batch presets, independent MapView visibility, `BoxOpacity`, `MasterScale` from `75%` to `130%`, `UseStockSasForGuidance`, all `13` hide flags, and a frame-time and GC micro-profiler alongside a searchable 3-column matte Mod App Launcher.

## Reentry bank and TAEM-HAC guidance

```mermaid
flowchart LR
    Plan[Deorbit Plan\n1 or 2 nodes, 41 KSCSwitcher sites] --> Bank[ReentryBankController\nNASA FNPEG bank magnitude + S-Turn reversals]
    Bank --> Gate{Distance <= TAEM gate\nSpaceplane 3.2-48 km}
    Gate -->|Yes| TAEM[TaemHacController\nDynamic HAC + up to 2 bleed orbits + auto-speedbrake]
    TAEM --> ILS[Final Approach ILS\n3-22 deg glideslope, 98 m/s target]
    ILS --> Handoff[Pilot Handoff\nStick override or 150 m AGL / 850 m minima]
```

- **`ReentryBankController`.** Consumes `VectorTrajectories` 3-DOF FNPEG solved bank angles, automatic lift polarity, and online aerodynamic bias to fly stability-axis bank S-turns above `0.12 kPa` dynamic pressure with phugoid `hDot` damping, thermal and peak-G corridor guards, `14.0 s` reversal cooldown, adaptive crossrange deadband, and body-scaled TAEM handover gates.
- **`RunwayDetector`.** Resolves live 3D KSC runway thresholds, elevation, `2,500 m` length, and heading directly from `PSystemSetup` and `PQSCity`, re-sampling inside `35 km` to remove RSS float jitter, and falls back to `41` parsed `KSCSWITCHER` sites, stock LaunchSites, or terrain-locked virtual runways.
- **`TaemHacController`.** Flies Space Shuttle-style TAEM acquisition into a planet-scaled Heading Alignment Cylinder spanning `1.55` to `3.6 km` radius and `4.2` to `9.5 km` FAF, modulates radius and up to `2` 360-degree bleed orbits from specific energy `h + V^2/(2g)`, drives proportional `ModuleAeroSurface` speedbrakes at `0 B/frame`, pushes 3D Runway/HAC/FAF overlays to `VectorTrajectories` at `2 Hz`, and enforces configurable stick override or `150 m` AGL / `850 m` final safety handoff minima.

## Integration bridges

All third-party integrations resolve once at startup through cached reflection and compiled delegates in `src/Integrations/`. VectorHUD compiles and runs with none of them installed.

| Mod | Integration scope | Fallback when absent |
|---|---|---|
| `MechJeb2` | Smart A.S.S., 18 Maneuver Planner operations, 14 `TimeReference` modes, Node Executor, StageStats Tier-1 delta-V, `CLSC`/`PVG` Ascent, `DisplayModule` discovery. | Stock `VesselAutopilot` SAS and analytical orbit planner. |
| `MechJebClassicApGuard` | Reads and writes `ApGuardApi` toggle, auto/manual target, max pitch, and live pitch-lift telemetry inside `LaunchGuidancePopup`. | Standard MechJeb Classic Path settings. |
| `FARRedux` / `FAR` | Prefers FARRedux zero-alloc `TryGetVesselFlightTelemetry`, falls back to vanilla FAR `FARAPI` for `IAS`, `EAS`, `Cl`, `Cd`, `L/D`, stall status, flaps, spoilers, and FlightGUI toggle. | Stock aerodynamic and velocity readouts. |
| `VectorTrajectories` / `Trajectories` | Prefers `VectorTrajectories` compiled delegates for 3-DOF FNPEG corridors, 1/2-node deorbit planner, online aero bias, and 3D TAEM/HAC overlay; falls back to legacy `Trajectories` 2.4.x. | Reentry guidance controls hide automatically. |
| `MoarConics` | Exposes `MoarConicsAPI` arrival/finite-burn readouts, Undo/Redo, and the 5-tab `BurstManeuverPane` inside `FlightPlannerPopup`. | Standard 4-tab `FlightPlannerPopup`. |
| `TransferWindowPlanner` | Runs `140 x 96` background Porkchop heatmaps, 3D Map View phase/ejection overlays, stock alarms, and Launch Guidance LAN handoff. | MechJeb2 transfer calculators remain available. |
| `KerbalEngineer` | Maps `49` telemetry fields across 6 categories, calling `RequestUpdate` only on processors visible in active slots, plus Tier-2 delta-V fallback. | Live stock, FAR, Trajectories, and MoarConics providers fill telemetry slots directly. |
| `DynamicBatteryStorage`, `CryoTanks`, `SystemHeat`, `TAC-LS` | Powers EICAS `ResourcesWidget` with live electrical prod/cons/net, boiloff detection and cryo cooling toggles, severity-sorted SystemHeat loops with `RAD`/`RX` toggles, and TAC-LS food/water/O2 timers. | Delta-EC fallback and chemical resource readouts. |
| `FMRS` | Native recovery tab in `StagingWidget` for arming, stage cards `FLY`/`ACTIVE`/`LANDED`/`RECOV`/`LOST`, jumping, delay, and two-click revert. | Standard `DETAIL` and `MANAGE` staging controls. |
| `BetterTimeWarp` | Adapts `TimeWarpWidget` pips up to 12 custom rail and physics warp steps and hides the stock dropdown. | Stock KSP warp rate arrays. |
| `StarshipFlaps` | Feeds reentry target directions directly into `StarshipFlapGuidanceAPI` for atmospheric belly-flop steering without MechJeb2. | Standard SAS or MechJeb attitude steering. |

## Rendering and layout engine

- **`VectorAA` analytical anti-aliasing.** Computes scale-aware `1.15 px` vertex-alpha feathers, subpixel tent optical-weight lines, miter-joined polylines, 3-band AA rings and arcs, and AA disks in `ScreenSpaceOverlay` without opaque backing collars.
- **96-segment spherical NavBall.** `VectorNavBallGraphic` draws 96-segment disks, 64-step horizons, 48-step rims, 3 themes `SpaceXDark`, `AerospaceMatte`, and `AvionicsMono`, Trajectories planned and corrected markers with steering leash, and an S-Turn bezel bank-target chevron.
- **4-tier zero-GC `VesselDeltaVProvider`.** Cascades from MechJeb2 `StageStats` to KER `SimulationProcessor` to gated Stock `VesselDeltaV` to an analytical Tsiolkovsky fallback at `5 Hz` under thrust and `0.5 Hz` in vacuum coast with a `1.8 s` zero-drop hold.

## Default hotkeys

Global hotkeys ignore input while any text field has focus and can be rebound or chained into macros inside `Ctrl+Space`.

| Hotkey | Command ID | Action | Default strip chip |
|---|---|---|---|
| `Alt+F8` | `hud.edit` | Settings and Layout | Unpinned |
| `Ctrl+Space` | `hud.palette` | Shortcut and Macro Studio | Unpinned |
| `Alt+M` | `hud.planner` | Flight Planner | `PLAN` |
| `Alt+Shift+M` | `mc.burst` | Burst Maneuver Suite | Unpinned |
| `Alt+Shift+C` | `mc.perf` | Burst Engine and A/B Telemetry | Unpinned |
| `Alt+A` | `hud.launch` | Launch Guidance | `ASCENT` |
| `Alt+T` | `hud.reentry` | Reentry and Trajectories | `REENTRY` |
| `Alt+X` | `act.execnode` | Execute Next Node | `EXEC` |
| `Alt+K` | `act.killrot` | Kill Rotation or Hold | Unpinned |
| `Alt+L` | `mj.landing` | MechJeb Landing Guidance | `LAND` |
| `Alt+D` | `mj.docking` | MechJeb Docking Autopilot | `DOCK` |
| `Alt+R` | `mj.rendezvous` | MechJeb Rendezvous Planner | Unpinned |

<details>
<summary>Persisted PluginData files and 13 reversible StockHudManager hide flags</summary>

Runtime config saves under `GameData/VectorHUD/PluginData/` outside `GameDatabase`:
- **`settings.cfg` under `VECTORHUD_SETTINGS`.** Stores theme, altitude format, `MasterScale`, `BoxOpacity`, `ShowProfiler`, `SnapToEdges`, `UseStockSasForGuidance`, strip options, `27` `Reentry*` guidance parameters, `13` `Hide*` booleans, `PrimaryTelemetry`, `ExtendedTelemetry`, and `PinnedResources`.
- **`layouts.cfg` under `VECTORHUD_LAYOUTS`.** Stores per-scene widget position, `scale`, `visible`, `wingOpen`, `variant`, and edge anchor offsets.
- **`shortcuts.cfg` under `VECTORHUD_SHORTCUTS`.** Stores `BIND` entries with order, color tag, and custom label, plus `MACRO` sequences up to 8 steps.

All `13` `StockHudManager` hide flags default to `true`. They are `HideStockNavBall`, `HideStockAltimeter`, `HideStockStaging`, `HideStockTimeWarp`, `HideStockCrewPortraits`, `HideStockAppLauncher`, `HideMechJebMenu`, `HideKerHud`, `HideBetterTimeWarp`, `HideFmrsUi`, `HideTrajectoriesUi`, `HideTwpUi`, and `HideMoarConicsUi`.

</details>

## Installation

1. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/VectorHUD/releases).
2. Extract `VectorHUD` into your KSP `GameData` folder.
3. Launch into Flight or Tracking Station and press `Alt+F8` to configure layouts, variants, opacity, and hidden stock HUD panels.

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

Compiles against KSP 1.12.5 core assemblies on `.NET Framework 4.7.2` with zero external mod libraries required.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build VectorHUD -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
