---
title: "VectorHUD — Architecture & Implementation Plan (v2)"
type: plan
description: "Blueprint teknis, arsitektur Fixed 4-Corner Open-Center Flight Deck, hierarki 3-tier Essential/Expand/Popup, integrasi 12 mod, dan performa KSP 1.12.5 untuk VectorHUD."
status: active
---

# VectorHUD v2 — Fixed 4-Corner Open-Center Flight Deck (KSP 1.12.5)

> **Status:** `IMPLEMENTED — RUNTIME VERIFICATION PENDING`  
> **Lokasi Proyek:** `D:\Game\ksp-mod-dev\projects\VectorHUD\`  
> **UI/UX Design Guide (Wajib):** [DESIGN_GUIDE.md](DESIGN_GUIDE.md) (`no-ui-bullshit`, *Fixed 4-Corner Open-Center*, *Borderless Stepped Matte*, *3-Tier Progressive Disclosure*).  
> **Target Runtime:** KSP **1.12.5.3190** (Unity **2019.4.18f1**, Mono `.NET Framework 4.7.2`, kompatibel RSS / RSSVE / Scatterer / TUFX / `zzz_Deferred`).

---

## 1. Visi Arsitektur v2 (Keluar dari Modular Drag → 4-Corner Teroptimasi)

VectorHUD v2 meninggalkan pendekatan 8 kotak mengambang bebas (*drag/resize/4 layout variants*) dan mengoptimalkan seluruh antarmuka secara khusus untuk **4 Sudut Layar Tetap dengan Koridor Tengah 100% Kosong**:

1. **Garis Pandang Tengah Bebas Total:** Tengah atas, tengah layar, dan tengah bawah bebas HUD dari atas sampai bawah (`>70%` lebar layar 1080p terbuka).
2. **Hierarki Informasi 3 Tingkat yang Konsisten di Setiap Sudut:**
   - **Tier 1 — ESSENTIAL (Selalu Terlihat):** Hanya data & tombol inti yang dipakai 90% waktu terbang; elemen kontekstual (`FLIGHT DIRECTOR`, `Maneuver Node`, `Crew Pill` pada probe, `Master Caution`, indikator `PLN`) hilang `0 px` saat tidak relevan.
   - **Tier 2 — EXPAND (Laci Detail Inline, `0 px` Core Shift):** 1 klik chevron vektor standar (`18×18 px`) membuka detail ke arah ruang kosong yang deterministik (sisi kiri `→`/`↓`, sisi kanan `←`).
   - **Tier 3 — POPUP WINDOWS (Advanced):** Jendela melayang borderless matte ukuran tetap & *header-draggable* — dipusatkan pada **`FMC` (Unified Flight Management Computer)**, `Staging Manager`, `Telemetry Customizer`, `Settings & Mod Apps`, dan `Shortcut & Macro Studio`.
3. **First-Class UI Scale (`75%–130%`):** Setiap panel memakai anchor & pivot sudut layar native (`TopLeft`, `TopRight`, `BottomLeft`, `BottomRight`) sehingga mengubah **UI Scale** atau **Corner Margin** (`0 / 6 / 12 / 18 px`) menskalakan keempat sudut & semua popup secara proporsional dengan `0 px` drift tepi.
4. **Zero-Impact Performance:** Budget `< 0,25 ms/frame` CPU, `0 B/frame` steady-state GC allocation via `ZeroAllocFormatter`, Canvas Splitting per sudut, tanpa `OnGUI()` dan tanpa `GrabPass`.

---

## 2. Peta 4 Sudut & Modul Kode

| Sudut | Komponen C# | Fungsi & Alur 3-Tier |
|---|---|---|
| **Top-Left (`280 px`)** | `TimeWarpWidget.cs` + `FlightDirectorPanel.cs` | **Essential:** `MET\|UT`, jam, Pause, **`FMC`**, `⚙`, warp pips + *Contextual Flight Director* (`Ascent` / `Entry` / `Surface`, `0 px` di Orbit). **Expand:** Quick-Warp (`→`), Ascent Quick-Setup (`↓`), atau **Live Entry Monitor** (`↓` — Corridor Chart + Dual Bank/ILS Gauge + FAR Flaps). |
| **Top-Right (`148 px`)** | `AltimetryWidget.cs` + `ResourcesWidget.cs` | **Essential:** `FLIGHT DATA` (`148×192`, `ASL\|AGL`, Hero Altitude `14.5 pt`, `132 px` VSI, **6 slot KER 1-kolom**) + `SHIP & CREW` tepat `6 px` di bawahnya (CommNet, Master Caution adaptif, **Crew Pill `3/3`** auto-hide di probe, Vital Bars gaya *Stacked Bar-Under-Row* `132 px` serasi dengan `MANEUVER & ΔV`). **Expand (`←`, rata `248 px`, `0 px` overlap saat dibuka bersamaan):** `+8` Extended Telemetry (`248×192`) + 1-klik presets; 4-tab `SYS \| LS \| CREW \| RES` (`248×198`, Roster `IVA/EVA/XFR` & Transfer Modal). |
| **Bottom-Left** | `NavControlWidget.cs` (`372×296`) + `StagingWidget.cs` (`SMART PILL`) | **Essential:** Header simetris `[OBT]` — **Vel Hero** — `[PLN*][GUID/SAS]`, pure-vector NavBall + Guidance Rail, `RCS/BRK/GEAR/LGHT` + Slide-to-Abort + `STAGING` (`116×28` Mini-Pill di Orbit; rail aktif dengan ikon part vektor & bar propellant `2 px` saat Launch/EDL). **Expand (`→`):** `ATT` Attitude Computer; Stage Detail grup simetri & panel `FMRS`. |
| **Bottom-Right** | `ManeuverWidget.cs` (`148×112` → `322×112`) | **Essential:** `DYN\|VAC\|ASL` matte pills, 6-spoke `FMC` icon, Stage/Total ΔV, TWR, Burn + Active Node yang melebar ke kiri (`←`) otomatis tanpa menggeser kartu kanan. **Expand (`←`):** Precision Node Editor (`TUNE` + MoarConics Undo/Redo). |
| **Tier-3 Popups** | `FlightComputerPopup.cs` (`FMC`), `LaunchGuidancePopup.cs`, `FlightPlannerPopup.cs`, `TargetRoutePane.cs`, `ExecBurnPane.cs`, `ReentryPopup.cs`, `SettingsAppsWidget.cs`, `CommandPaletteWidget.cs` | **Unified `FMC` (`436 px` lebar tetap, tinggi adaptif top-anchored `254 / 306 / 340 px`, `0 px` ruang mati bawah):** 1 jendela kronologis 6-tab murni `LAUNCH \| ORBIT \| TARGET \| XFER \| REENTRY \| EXEC` (0 istilah nama mod!) dengan `TARGET` berbasis tujuan misi (`ROUTE \| LAMBERT \| PHASING \| CLASSIC`), `EXEC` (`QUEUE \| BURN`), non-destructive emerald Map Preview (`APPLY / CANCEL`), Smart Auto-Tab, dan lompat lintas-tab tanpa popup bertumpuk. **`Settings` (`Alt+F8`):** 2 tab (`DECK` + `STYLE` dengan slider & preset **UI Scale**, **Edge Margin `0/6/12/18 px`**, & kontrol `ORBIT SOLVER`). **`Shortcuts` (``Alt+` ``):** pencarian perintah, rebind hotkey bebas `Ctrl`/`Shift`, & macro builder. |

---

## 3. Fondasi Teknis & Integrasi (100% Terjaga)

- **Core Windowing & Rendering:** `WidgetFrame` (native 4-corner dock + deterministic drawer), `PopupFrame` (floating + embedded host + global UI Scale), `VectorRectGraphic` (34 pure-vector AA glyphs), `VectorResources` (Borderless Stepped Matte tokens & shared segmented/expand helpers), `VectorNavBallGraphic`, `VectorAttitudeDialGraphic`, `VectorAscentCurveGraphic`, `VectorEnergyCorridorGraphic`, `VectorBankCorridorGraphic`, `VectorDescentCurveGraphic`.
- **Autopilot & Flight Controllers (Nol Regresi):** `ReentryBankController`, `TaemHacController`, `StarshipLandingController`, `ReentryRcsSupervisor`, `PlaneModeController`, `RunwayDetector`, `VesselDeltaVProvider`, `StockHudManager`, `ZeroAllocFormatter`.
- **12 Soft-Optional Bridges:** `MechJebBridge`, `MechJebAscentBridge`, `MechJebManeuverBridge`, `KerBridge`, `TwpBridge`, `MoarConicsBridge`, `TrajectoriesBridge`, `FarBridge`, `SystemHeatBridge`, `FmrsBridge`, `VesselSystemsBridge`, `AppLauncherBridge`.
