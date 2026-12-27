---
title: "VectorHUD — UI/UX & Engineering Design Guide"
type: guide
description: "Permanent user-approved UI/UX rules, interaction invariants, visual tokens, and module architecture for VectorHUD prototypes and KSP 1.12.5 C# implementation."
status: active
---

# VectorHUD — Design & UX Guide (Permanent Reference)

> **Mandatory Skill:** Every UI prototype, layout change, and Unity uGUI implementation for `VectorHUD` **MUST** follow the `no-ui-bullshit` skill (`C:\Users\VICTUS\.gemini\config\skills\no-ui-bullshit\SKILL.md`) alongside every rule in this guide.

---

## 1. Core Philosophy (`no-ui-bullshit`)

Every visible pixel, label, border, and control must directly help the pilot **understand, decide, act, navigate, or recover**. If an element does not earn its space, delete it.

### Explicitly Banned UI Patterns (Never Use Again)
- **No decorative step numbers** (`01`, `02`, `03`, `04` on lists/checklists).
- **No filler helper copy or subtitles** on self-evident orbital/flight actions (e.g., do not write sentences explaining `ALIGN PLANES` or `MATCH VELOCITY`).
- **No redundant titles or duplicate headers** (e.g., remove `ATTITUDE HOLD` when `LIVE | PLAN` is already clear; remove `FLIGHT PLANNER` when the KSP icon + `ORBIT | RENDEZVOUS` tabs already explain the window).
- **No idle status filler** (`SOLVER READY`, `READY`, etc.) — display status notices **only** for warnings, errors, or active autopilot takeover.
- **No native numeric spin-arrows** (`▲`/`▼` on `<input type="number">`). All numeric fields are **direct keyboard entry only** (`type="text" inputmode="decimal"` + spin-button CSS suppression in HTML prototypes; pure `TMP_InputField` `DecimalNumber` in Unity uGUI).
- **No asymmetric thick accent borders** (e.g., thick left stripe on cards) — all structural borders are uniform **`1 px`**.
- **No layout-shifting OS scrollbars** — always use a **`3 px` overlay scrollbar** floating over the right edge (`0 px` layout width impact, hidden when content does not overflow, highlights cyan on hover).

---

## 2. Layout Stability & Cursor Ergonomics (Non-Negotiable Invariants)

### 2.1 Zero-Cursor-Drift (Anti-Jump Stability)
Clicking any control that changes UI size or contents **must never shift that control or primary navigation away from the cursor (`0 px` drift)**:

- **Horizontal Wings (`ATT`, `TUNE`, `Stage Detail`, `Crew Roster`, etc.):**
  - Always expand **horizontally**, never vertically (preserve vertical viewport height).
  - Anchor outward from the core module edge (`anchorMin=(1,0), anchorMax=(1,1), pivot=(0,0.5)` for right-expand in Unity uGUI) so the core stays **100% stationary (`0 px` shift)**.
  - If a widget sits too close to a screen edge in KSP, **auto-flip** the wing to the opposite edge — never shove the core widget out from under the cursor.
- **Popups & Tabbed Modals (`Flight Planner`, `Staging Manager`, `Settings`, etc.):**
  - Always use a **fixed outer width and height** (never re-center or vertically resize a modal when switching tabs, operations, or adding/removing rows).
  - Pin the header to top, primary selector grid below header, flexible/scrollable content in the middle, and action footer to the bottom.
  - **Header-Draggable (Mandatory):** Every popup window MUST be freely draggable by its top header/title bar (`cursor: grab` / `grabbing`, ignoring interactive buttons/tabs inside the header), clamped cleanly inside screen bounds, and remember its position without snapping back or shifting under the cursor.
- **Dynamic Values & Cycling Buttons:**
  - All numbers use monospace **`tabular-nums`**.
  - Cycling buttons (`OBT/SRF/TGT`, `GUID/OFF/AUTO`, `PLOT/REPLOT`) use fixed `min-width` so neighboring controls never jitter.
- **Context Auto-Hide (Zero Dead Space):**
  - Optional sub-sections (e.g., *Maneuver Node* in *Maneuver & ΔV*) vanish completely when inactive — no empty placeholder box, no shift to the remaining core section.

### 2.2 Zero-Expansion Full-Surface Edit Mode
- **0 px footprint change:** Entering `EDIT` mode never adds exterior drag bars or protruding corner handles (widgets can be positioned flush to screen edges `0,0`).
- **No text or badges in Edit Mode:** Show **only** a crisp `1 px` cyan/blue outline (`#38BDF8`) + subtle translucent shield.
- **Full-surface drag & non-interactive interior:** All buttons, inputs, dials, and scroll wheels inside the widget are blocked in `EDIT` mode; dragging anywhere on the module (core or open wing) moves it.
- **Adaptive outline & in-bounds resize handle:** When a wing is expanded, the `1 px` blue outline wraps continuously around both core and wing, and the in-bounds bottom-right corner resize handle moves automatically to the outermost bottom-right corner (double-click handle resets scale to `100%`).
- **`LOCK` mode:** Zero edit chrome (outline and resize handle vanish completely).

---

## 3. Input & Precision Control Standards

- **Decade Step Control (`÷10` / `×10`):** For stepped magnitude parameters (ΔV axes, attitude angles), use a compact **power-of-10 slider + `−`/`+` buttons** instead of crowded multi-button step rows or dropdown selectors.
- **Double-Click Inline Exact Input:** Double-clicking any stepped numeric readout (`H/P/R`, `PRO/NML/RAD`) turns that exact dark monospace box into a direct text input (`Enter` or blur commits, `Esc` cancels, `0 px` layout jump).
- **Relative-Delta Drag on Graphical Controls:** All graphical dials/arcs/bars (`HDG` compass, `PIT` arc, `ROL` bar) respond **only to relative dragging** with low sensitivity (`3 px` click deadzone so clicking never jumps values; `Shift` for fine-tune; double-click to reset `0°` where applicable).
- **Two-Tone Drag Cards (Popup Managers):** In card lists like *Staging Manager*, visually separate the lighter **header bar** (the sole drag handle for reordering cards) from the darker **item well** (dedicated to drag & drop of child items/parts) to prevent accidental mis-drags.

---

## 4. Visual System (Stepped Matte Tactical Aerospace)

- **Pure Vector & Resolution-Independent:** Every panel, hairline, dial, NavBall, marker, and icon must scale crisply (`72%–130%`) with zero bitmap blur.
- **Surface Hierarchy:**
  - Panel: `rgba(10, 12, 16, 0.94)` / `#0A0C10`
  - Raised surface / buttons: `#11151C` → hover `#191F29`
  - Recessed well / input: `#06080B`
  - Structural seam: `1 px` `rgba(255, 255, 255, 0.11)` (soft `0.06`, strong `0.24`)
- **Typography:** Clean sans for micro-labels (`8–10 px`, uppercase, tight tracking), crisp monospace `tabular-nums` for all telemetry and inputs.
- **Functional Semantics (Restrained, High-Contrast):**
  - Primary value: `#F4F7FA` | Secondary: `#B8C2D0` | Label: `#6F7B8C`
  - Maneuver / Active Burn / Next Stage: Amber `#F59E0B`
  - Edit Outline / Plan Preview / Tune Active: Cyan `#38BDF8`
  - Prograde / Nominal / Completed: Green `#22C55E`
  - Normal: Purple `#A855F7` | Radial: Teal `#06B6D4` | Target: Pink `#EC4899`
  - Stop / Abort / Danger: Red `#EF4444`
- **Authentic KSP Cues:** Retain full stock information density on the NavBall (all vector markers, pitch/heading rings, throttle & G-meter) and use clean vector versions of iconic KSP glyphs (such as the 6-spoke amber KSP Maneuver Node icon).

---

## 5. Seamless Translation Layer (MechJeb2, Kerbal Engineer Redux & Stock)

- **Zero Raw Mod UI / Terminology Leakage:** Never mirror MechJeb's or KER's IMGUI hierarchy, raw window layouts, or internal class names. Translate everything into unified native flight-deck controls (`GUID`, `HOLD`, `ATT`, `ORBIT`, `RENDEZVOUS`, `EXEC`/`STOP`, and customizable `PRIMARY`/`EXTENDED` telemetry slots).
- **Kerbal Engineer Redux Bridge (`IKerBridge` → `KerbalEngineer.dll` v1.1.9.5):** Soft-optional cached reflection adapter tapping KER's 8 lazy static processors (`AtmosphericProcessor`, `ImpactProcessor`, `SurfaceDistanceProcessor`, `RendezvousProcessor`, `ThermalProcessor`, `AttitudeProcessor`, `SimulationProcessor`, `ManoeuvreProcessor`). Only calls `RequestUpdate()` for processors actively pinned in the user's visible telemetry slots (zero wasted CPU on unpinned readouts); gracefully falls back to Stock KSP APIs when KER is absent.
- **SystemHeat & Nertea Bridge (`ISystemHeatBridge` → `SystemHeat.dll` v0.9.1.0):** Soft-optional cached reflection adapter reading `SystemHeatVessel.Simulator.HeatLoops` (2–5 Hz, `< 0.01 ms`, `0 ms` on chemical vessels with 0 loops). Integrated cleanly into **Resources, Comms & Power** (context auto-hiding loop rows + `RAD` / `RX` quick controls + `HOT`/`BOIL` warning pill only when off-nominal) and exposed as selectable `THM` telemetry slots (`SH MAX`, `SH FLX`, `BOIL`) in **Altimetry & Telemetry**.
- **Graceful Fallback:** Automatically use MechJeb solvers/autopilots when available and cleanly fall back to Stock SAS / manual mode when absent (no hard DLL dependency).
- **Smooth `ATT` Transition State Machine:**
  1. Check `|ω| = vessel.angularVelocity.magnitude` when entering `ATT`.
  2. If calm (`|ω| < 1.5°/s`): capture current `HDG/PIT/ROL` immediately (`0` snap).
  3. If tumbling (`|ω| ≥ 1.5°/s`): engage `KILLROT` (`DAMPING`), live-track orientation in UI until `|ω| < 1.5°/s` for ~0.2 s, then auto-capture & hold.
  4. Instant pilot override: dragging any dial/value during damping immediately respects the pilot's target.
  5. **`LIVE | PLAN` Toggle:** In `PLAN` mode, edits preview via a cyan ghost reticle on the NavBall without moving the vessel until `APPLY`.

---

## 6. Standalone Modular Architecture & Prototype Inventory

Each instrument is a compact, independent module (supporting magnetic edge snap in KSP) so layouts adapt cleanly between Flight, Map View, and Tracking Station:

| Module | Prototype | Key Specs |
|---|---|---|
| **Navigation & Vessel Control** | [nav-control.html](prototype/nav-control.html) | Full-info Vector NavBall (`THR`/`G`, `OBT/SRF/TGT`), right-side guidance icon rail (`SAS`+`Smart A.S.S.` translation), bottom utility bar (`RCS`/`BRK`/`GEAR`/`LGHT` + accident-proof **Slide-to-Abort**), right-expand `ATT` wing (`LIVE\|PLAN`, relative-drag dials, decade slider, dbl-click exact input). |
| **Staging** | [staging.html](prototype/staging.html) | Standalone center-locked scroll rail (`UP` / `NEXT` / `✓`) with ΔV per stage, right-expand collapsible Stage Detail, `STAGE` + `MANAGE` buttons, fixed-height 2-tone drag & drop Staging Manager popup. |
| **Maneuver & ΔV + Flight Planner** | [maneuver.html](prototype/maneuver.html) | Ultra-compact 3-section horizontal strip: `ΔV` (`DYN\|VAC\|ASL` + KSP Planner icon) \| auto-hiding `Maneuver Node` (`WARP`/`EXEC`/`TUNE`/`×`) \| collapsible `TUNE` wing (decade slider + dbl-click exact input) + fixed-size `ORBIT \| RENDEZVOUS` popup. |
| **Altimetry & Orbital Telemetry** | [altimetry.html](prototype/altimetry.html) | Ultra-slim 2-section strip (`ASL\|AGL` with selectable `AUTO` `m/km/Mm/Gm` or `KSP` `m/K/M/G` altitude format, full-width altitude row, log center-zero `VSI` bar, config trigger \| 10 dense customizable telemetry slots) + right-expand extended wing (5 customizable slots) + header-draggable KER Translation Layer customizer (6 KER categories, presets, drag-reorder). |
| **Crew Indicator & Roster** | [crew.html](prototype/crew.html) | Zero-3D-camera replacement for stock Kerbal Portraits: compact seat role matrix (`P/E/S`) + control state + right-expand horizontal Roster (`IVA`/`EVA`/`XFR`, `3 px` overlay scroll) + header-draggable pod transfer modal. |
| **Time Warp & Mission Clock** | [timewarp.html](prototype/timewarp.html) | Ultra-slim clock (`MET\|UT` / RSS date, pause) + clickable warp step bar (`RAIL` / `PHYS` / `BetterTimeWarp`) + instant `1×` kill + right-expand horizontal Quick-Warp wing (`AP`/`PE`/`NODE`/`DAWN`). |
| **Resources, Comms & Power** | [resources.html](prototype/resources.html) | Vector CommNet signal bars (`DSN`/`RLY`/`PLASMA`), `STG\|ALL` scope, clickable flow-lock bars (`EC`, Cryo `LH2`/`CH4`/`OX`, `MONO`, `ABL`), context `HOT`/`BOIL` alert pill, + right-expand power & auto-showing **SystemHeat Loop** (`L0`/`L1`, `RAD OPEN/SHUT`, `RX ON/SCRAM`) wing. |
| **Command Palette & Shortcuts** | [command-palette.html](prototype/command-palette.html) | Optional vector Pinned Strip (zero 38×38 bitmaps) + `Ctrl+Space` header-draggable fixed-height Command Palette (fuzzy search, category tabs, pin toggle, live click-to-rebind hotkeys for MechJeb2 & VectorHUD). |
| **Master Settings & App Launcher** | [settings-apps.html](prototype/settings-apps.html) | `Alt+F8` header-draggable fixed-height Control Center (`LAYOUT` + `HIDE STOCK`, `MODULES` per scene, `STYLE` + micro-profiler) with a single **`APPS`** button opening a separate header-draggable **Mod App Launcher** window wrapping `ApplicationLauncher` safely. |

---

## 7. Performance Non-Negotiables (KSP 1.12.5)

- **Budget:** `< 0.25 ms/frame` CPU, **`0 B/frame` steady-state GC allocation**.
- **Unity uGUI Rules:** Dedicated sub-`Canvas` per widget (never attach to `UIMasterController.mainCanvas`), `ZeroAllocFormatter` (`char[]` + `TMP_Text.SetCharArray`), `raycastTarget = false` on non-interactive graphics, no `OnGUI()`, no real-time `GrabPass`/blur shaders, read stock `vessel.VesselDeltaV` instead of building a custom fuel simulator.
