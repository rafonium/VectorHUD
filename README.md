# VectorHUD

Modular, draggable, resizable, pure-vector flight HUD for **Kerbal Space Program 1.12.5** (RSS / RSSVE / Deferred / TUFX friendly).

## Modules
1. **Navigation & Vessel Control** — Pure-vector NavBall (`SpaceXDark` / `AerospaceMatte` / `AvionicsMono`), `THR`/`G`, unified SAS + MechJeb2 Smart A.S.S. guidance rail, `RCS`/`BRK`/`GEAR`/`LGHT` + Slide-to-Abort, right-expand `ATT` wing (`LIVE | PLAN`, smooth rate-damping capture, decade step slider).
2. **Staging** — Center-locked scroll rail with per-stage ΔV, right-expand Stage Detail, and header-draggable Staging Manager.
3. **Maneuver & ΔV + Flight Planner** — 3-section horizontal strip (`DYN | VAC | ASL`, auto-hiding Maneuver Node, `TUNE` wing) + header-draggable Orbit & Rendezvous Planner.
4. **Altimetry & Customizable Telemetry** — `ASL | AGL` (`AUTO` or Stock `KSP` format), log VSI bar, 10+5 customizable slots with soft-optional **Kerbal Engineer Redux** & **SystemHeat** translation layer (Flight, Map View, Tracking Station).
5. **Crew Indicator & Horizontal Roster** — Zero-3D-camera replacement for stock Kerbal Portraits (`IVA` / `EVA` / pod transfer).
6. **Time Warp & Mission Clock** — `MET | UT`, clickable warp steps (`RAIL` / `PHYS` / `BetterTimeWarp`), right-expand Quick-Warp (`AP` / `PE` / `NODE` / `DAWN`).
7. **Resources, Comms & Power** — Vector CommNet signal, `STG | ALL` clickable flow-lock bars, right-expand Power + auto-showing **SystemHeat** loops & radiator/reactor quick controls.
8. **Command Palette (`Ctrl+Space`) & Master Settings (`Alt+F8`)** — Searchable MechJeb2/HUD launcher, custom hotkeys, optional Pinned Strip, per-scene layouts, and clean **Mod App Launcher** window.

## Compatibility
- **KSP:** 1.12.5 (`.NET Framework 4.7.2`, Unity `2019.4.18f1`)
- **Soft-optional integrations (zero hard DLL dependency):** `MechJeb2`, `KerbalEngineer` (KER), `SystemHeat` / Nertea suite, `BetterTimeWarp`.

## Build
From `D:\Game\ksp-mod-dev`:
```powershell
.\ksp-dev.cmd build VectorHUD -Configuration Release
```
