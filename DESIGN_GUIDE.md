---
title: "VectorHUD — UI/UX & Engineering Design Guide"
type: guide
description: "Permanent user-approved UI/UX rules, Fixed 4-Corner Open-Center Flight Deck architecture, 3-Tier progressive disclosure, visual tokens, and KSP 1.12.5 engineering standards."
status: active
---

# VectorHUD — Design & UX Guide (Permanent Reference · v2)

> **Mandatory Skill:** Every UI layout change and Unity uGUI implementation for `VectorHUD` **MUST** follow the `no-ui-bullshit` skill (`C:\Users\VICTUS\.gemini\config\skills\no-ui-bullshit\SKILL.md`) alongside every rule in this guide.

---

## 1. Core Philosophy (`no-ui-bullshit` + Fixed 4-Corner Open-Center Cockpit)

Every visible pixel, label, border, and control must directly help the pilot **understand, decide, act, navigate, or recover**. If an element does not earn its space, delete it.

### Purpose-Built 4-Corner Architecture (No Generic Modular Drag Compromises)
- **100% Open Central Sightline (Top-to-Bottom):** Top-center, center, and bottom-center stay completely unobstructed so the rocket nose, planetary horizon, runway approach, and docking port are never blocked.
- **Cognitive Left/Right Split:**
  - **Left Column = Flight Control & Execution (Pilot):** Top-Left (`TIME & MISSION` + Contextual `FLIGHT DIRECTOR`), Bottom-Left (`NAV & CONTROL` + Adaptive `STAGING`).
  - **Right Column = Data, Systems & Propulsion (Flight Engineer):** Top-Right (`FLIGHT DATA` + `SHIP & CREW`) and Bottom-Right (`MANEUVER & ΔV`) share one slim, pixel-aligned **`148 px`** right column.
- **True Corner Anchors & First-Class UI Scale:** Every corner panel uses native Unity corner anchoring and corner pivot (`(0,1)`, `(1,1)`, `(0,0)`, `(1,0)`). Changing **Master UI Scale (`75%–130%`)**, **Corner Margin (`0 / 6 / 12 / 18 px`)**, or **Module Gap (`0 / 3 / 6 / 12 px`, where `0 px` docks adjacent corner panels flush)** scales all 4 corners and all popups proportionally while keeping every corner locked flush to its screen edge (`0 px` drift).

### Explicitly Banned UI Patterns (Never Use Again)
- **No decorative step numbers** (`01`, `02`, `03`, `04` on lists/checklists).
- **No filler helper copy or subtitles** on self-evident orbital/flight actions.
- **No redundant titles or duplicate headers** (e.g., never duplicate top-level tabs inside embedded `FMC` panes; never duplicate mission buttons across multiple corners).
- **No idle status filler** (`SOLVER READY`, `READY`, etc.) — show caution/status pills only when off-nominal or when an autopilot has control.
- **No glaring solid-white active blocks** (`Fg` fill + black text) — use recessed well (`WellBg`) inactive + stepped matte elevated pill (`Surface2` + `Fg`, or `19%` semantic fill + bright semantic text) active.
- **No native numeric spin-arrows** (`▲`/`▼`) — direct keyboard entry (`TMP_InputField`) only.
- **No decorative or chrome border lines** — separate regions via stepped matte surface contrast, semantic fill tints, and spacing. Reserve `1 px` lines strictly for functional states (see §4).
- **No layout-shifting OS scrollbars** — always use a **`3 px` overlay scrollbar** (`0 px` layout width impact).

---

## 2. 3-Tier Progressive Disclosure & Zero-Cursor-Drift Invariants

Every corner strictly follows the same 3-tier hierarchy:

1. **Tier 1 — ESSENTIAL (Always Visible at Rest):** Compact, scannable essentials anchored in the 4 corners. Context-only elements (`FLIGHT DIRECTOR`, `Maneuver Node`, `Crew Pill` on unmanned probes, `Master Caution`, `Plane Mode` indicator) vanish cleanly (`0 px` dead space) when irrelevant.
2. **Tier 2 — EXPAND (Inline Detail Drawer, `0 px` Core Shift):**
   - Triggered by ONE standardized **`18×18 px` pure-vector chevron toggle** (ghost at rest, `AccentFill` + flipped chevron when open).
   - Fixed, deterministic expand direction directly into open adjacent space — left corners expand **Right (`→`)** or **Down (`↓`)**; right corners expand **Left (`←`)** or **Down (`↓`, `SHIP & CREW` matched `148 px` width)** — zero screen-edge flip gymnastics, zero cursor drift.
3. **Tier 3 — POPUP WINDOWS (Advanced Planning & Management):**
   - Fixed outer size, header-draggable, screen-clamped, and scaled seamlessly with global **UI Scale**:
     - **`FMC` (Unified Flight Management Computer, `436 px` fixed width, top-anchored adaptive height `254 / 306 / 340 px`):** Single chronological 6-tab computer (`LAUNCH | ORBIT | TARGET | XFER | REENTRY | EXEC` — zero raw mod tab names!) with goal-driven `TARGET` (`ROUTE | LAMBERT | PHASING | CLASSIC`) and `EXEC` (`QUEUE | BURN`) sub-views, Smart Auto-Tab on open, non-destructive emerald Map Preview (`APPLY / CANCEL`), `0 px` tab-bar cursor drift, and `0 px` dead bottom void.
     - **Staging Manager (`464×356`):** 2-tone drag cards, symmetry-group drag (`Shift+drag` splits `×1`), inline `+` stage insert, `LOCK`.
     - **Telemetry Customizer (`472×296`):** 6-category KER/SystemHeat/FAR slot picker (6 Essential + 8 Extended) + Altitude Format (`AUTO | KSP`).
     - **Settings & Mod Apps (`Alt+F8`):** 2-tab Control Center (`DECK` per-scene corner visibility + 13 Hide Stock/Mod toggles | `STYLE` live UI Scale slider + presets, Box Opacity, Corner Margin, Module Gap, NavBall Theme, Altitude Format, Guidance Backend, Staging Mode, Profiler) + separate Mod App Launcher.
     - **Shortcut & Macro Studio (``Alt+` ``):** Command search, live click-to-rebind hotkeys with KSP flight-control safety warnings (`Ctrl`/`Shift` throttle, `Space` staging, `Alt+WASDQEX` trim, `Alt+L` stage lock), conflict resolution, and multi-step macro builder. All default hotkeys strictly avoid `Ctrl`/`Shift`/`Space`/trim keys.

---

## 3. Input & Precision Control Standards

- **Decade Step Control (`÷10` / `×10`):** Power-of-10 slider + `−`/`+` buttons for ΔV axes and attitude angles.
- **Direct Exact Input:** Recessed `WellBg` monospace `TMP_InputField` (`Enter`/blur commits, bottom `1 px` cyan underline only while focused or holding dirty `PLAN` edits).
- **Relative-Delta Drag on Graphical Dials:** `HDG` compass, `PIT` arc, `ROL` bar respond strictly to relative drag (`3 px` click deadzone, `Shift` fine-tune, double-click resets `ROL 0°`).
- **Two-Tone Drag Cards (Staging Manager):** Distinct lighter header bar (stage reorder drag handle) vs darker part well (symmetry-grouped part drag & drop).

---

## 4. Visual System (Borderless Stepped Matte Tactical Aerospace)

Applies uniformly to `VectorHUD` and sibling UI mods in `D:\Game\ksp-mod-dev\projects\` (`VectorAeroLab`, `BestPartIsNoPart`, `SmartBlocks`, `MoarConics`, `MoarPlumes`, `OPTAeroProfile`, `UmbilicalArm`, `WaterfallTaaFix`).

- **Pure Vector & Resolution-Independent:** Crisp AA geometry + TMPro SDF across `75%–130%` UI Scale with zero bitmap blur.
- **Unified Spatial Rhythm:** Corner margin `12 px` (configurable `0 / 6 / 12 / 18 px`), stacked corner gap `6 px` (configurable `0 / 3 / 6 / 12 px`, `0 px` flush docking), internal padding `8 px`, standard header controls `18–20 px`, progress/VSI/margin bars `3 px` (`2 px` burn bar on active stage).
- **3-Tier Typography Scale:** Hero (`14.5–17.5 pt` bold tabular: Altitude, Velocity, Stage/Node ΔV) · Value (`8.5–9.5 pt` bold tabular) · Micro-Label (`7.5 pt` uppercase bold `FgMuted`).
- **Borderless Stepped Matte Surface Hierarchy:**
  - Corner Core (`PanelBg`): `#0A0C10` @ `94%`
  - Floating Popup (`PopupBg`): `#0E1218` @ `98%`
  - Attached Expand Drawer (`WingBg`): `#07090D` @ `96%`
  - Interactive Button / Header / Footer (`Surface1`): `#131822` → Hover / Active Segmented (`Surface2`): `#1C2432`
  - Recessed Well / Input / Inactive Segmented (`WellBg`): `#05070A`
- **Strict Border Policy (Functional Exceptions Only):**
  1. Floating popup active-drag cyan outline (`#38BDF8` only while dragging; `Color.clear` at rest).
  2. Focused or dirty `TMP_InputField` (`1 px` bottom cyan underline only while actively focused or holding pending `PLAN` edits).
  3. Active drag-and-drop highlight in Staging Manager.
  4. Safety-critical & active hazard cues (`Slide-to-Abort` restrained danger hairline; path-constrained reentry energy corridor alert).
  5. Instrument data graphics (NavBall rings/markers, attitude dials, ascent/reentry/corridor curves & ticks, VSI zero tick, G-meter peak tick).
- **Functional Semantics:** Primary `#F4F7FA` · Secondary `#B8C2D0` · Muted `#6F7B8C` · Amber `#F59E0B` (`19%` fill) · Cyan `#38BDF8` (`19%` fill) · Green `#22C55E` (`19%` fill) · Purple `#A855F7` · Teal `#06B6D4` · Pink `#EC4899` · Danger `#EF4444` (`20%` fill).

---

## 5. Seamless Translation Layer (Zero Raw Mod Leakage)

All 12 soft-optional bridges (`MechJeb2`, `KER`, `TWP`, `MoarConics`, `Trajectories`, `FAR`, `SystemHeat`, `FMRS`, `TAC-LS`, `CryoTanks`, `AppLauncher`, `VesselSystems`) remain cached-reflection, zero-hard-dependency adapters translated into unified native flight-deck controls.

---

## 6. 4-Corner Flight Deck Inventory

| Corner | Panels & Dimensions | Tier 1 (Essential) | Tier 2 (Expand Drawer) | Tier 3 (Popup) |
|---|---|---|---|---|
| **Top-Left** | `TIME & MISSION` (`280×54`) + `FLIGHT DIRECTOR` (`280 px`, `0 px` in Orbit) | `MET\|UT`, clock, Pause, **`FMC`**, `⚙`, warp pips + contextual **Ascent / Entry / Surface** director strip | Right (`→`): Quick-Warp (`AP/PE/NODE/DAWN/ENTRY`). Down (`↓`): Inline Ascent Quick-Setup OR clean **Live Entry Monitor** (Corridor + Bank/ILS Gauge + FAR Flaps) | **`FMC`** (`436×254..340`, Smart Auto-Tab: `LAUNCH\|ORBIT\|TARGET\|XFER\|REENTRY\|EXEC`) |
| **Top-Right** | `FLIGHT DATA` (`148×192`) + `SHIP & CREW` (`148×32..182`) | `ASL\|AGL`, Hero Altitude (`14.5 pt`), `132 px` VSI, **6 single-column KER slots** + CommNet, smart Master Caution (inline on probes, `16 px` sub-banner on crewed), clickable **Crew Pill (`3/3`, hidden on probes)**, Stacked Bar-Under-Row Vitals (`132 px` bars) | `FLIGHT DATA` Left (`←`, `248×192`, `0 px` overhang): `+8` Extended Telemetry + 1-click presets (`ASC\|ORB\|LND\|THM\|RDV`). `SHIP & CREW` Down (`↓`, matched `148×224` width): 4-tab Ship Drawer (`SYS\|LS\|CREW\|RES`) | Telemetry Customizer (`472×296`), Crew Pod Transfer (`310×214`) |
| **Bottom-Left** | `NAV & CONTROL` (`372×296`) + `STAGING` (`SMART PILL`, `6 px` above) | Symmetric `[OBT]` — **Vel Hero** — `[PLN*][GUID/SAS]`, pure-vector NavBall + Guidance Rail, `RCS/BRK/GEAR/LGHT` + Slide-to-Abort + adaptive Staging (`116×28` Mini-Pill in Orbit / active rail with part glyphs & `2 px` fuel bar on Launch/EDL) | Right (`→`): `ATT` Attitude Computer (`LIVE\|PLAN`, relative-drag dials, decade slider) + Symmetry-grouped Stage Detail & native `FMRS` panel | Staging Manager (`464×356`) |
| **Bottom-Right** | `MANEUVER & ΔV` (`148×112` → `322×112`) | `DYN\|VAC\|ASL` matte pills, 6-spoke `FMC` icon, Stage/Total ΔV, TWR, Burn + leftward auto-appearing Active Node (`WARP/EXEC/TUNE/×`, clickable `IMPACT`/`FUEL SHORT`/`ENCOUNTER`/`LONG BURN` strip + Map micro-tags) | Left (`←`): Precision Node Editor (`TUNE`: decade slider, `PRO/NML/RAD`, `< #1/N >`, `MRG`, `±o/±t`, `SNAP`, Undo/Redo) | `FMC:ORBIT` / `FMC:TARGET` / `FMC:EXEC` |

---

## 7. Performance Non-Negotiables (KSP 1.12.5)

- **Budget:** `< 0.25 ms/frame` CPU, **`0 B/frame` steady-state GC allocation**.
- **Unity uGUI Rules:** Dedicated sub-`Canvas` per corner panel (never attach to `UIMasterController.mainCanvas`), `ZeroAllocFormatter` (`char[]` + `TMP_Text.SetCharArray`), `raycastTarget = false` on non-interactive graphics, no `OnGUI()`, no real-time `GrabPass`/blur shaders, hover-only `InputLockManager` (`ControlTypes.MAP_UI` only — never lock `CAMERACONTROLS`).
