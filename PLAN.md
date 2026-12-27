---
title: "VectorHUD — Architecture & Implementation Plan"
type: plan
description: "Blueprint teknis, desain visual, target performa, integrasi MechJeb2, dan roadmap implementasi mod VectorHUD untuk KSP 1.12.5."
status: planned
---

# VectorHUD — Perencanaan Mod HUD Modular & Vektor (KSP 1.12.5)

> **Status:** `PLANNED` (Tahap Perencanaan — belum di-scaffold ke C# / belum di-build).  
> **Lokasi Proyek:** `D:\Game\ksp-mod-dev\projects\VectorHUD\`  
> **UI/UX Design Guide (Wajib):** [DESIGN_GUIDE.md](DESIGN_GUIDE.md) (`no-ui-bullshit`, *Zero-Cursor-Drift*, *Zero-Expansion Edit Mode*, *Translation Layer*).  
> **Target Runtime:** KSP **1.12.5.3190** (Unity **2019.4.18f1**, Mono `.NET Framework 4.7.2`, kompatibel RSS / RSSVE / Scatterer / TUFX / `zzz_Deferred`).

---

## 1. Visi & Tujuan Mod

Membangun pengganti HUD penerbangan **modular bergaya Kitten Space Agency (KSA)** untuk KSP 1.12.5 yang:

1. **Serba Draggable & Resizable** — setiap instrumen adalah widget mandiri yang bebas digeser, diubah ukurannya, di-snap, dikunci (*Lock Mode*), dan disimpan tata letaknya per konteks (*Flight*, *Map View*, *Tracking Station*).
2. **100% Tajam / Bebas Pecah (Resolution-Independent)** — seluruh panel, border 1 px, garis, gauge, marker sikap (*attitude markers*), teks, dan **NavBall** dirender sebagai **geometri vektor anti-aliased + TextMeshPro SDF**, tanpa bergantung pada tekstur bitmap yang pecah saat diperbesar.
3. **Zero-Impact Performance** — dirancang khusus agar beban CPU **< 0,25 ms/frame** dan **0 byte/frame GC allocation** di *steady-state flight*, tanpa `OnGUI()` pada HUD utama, tanpa real-time `GrabPass` blur, dan tanpa kamera 3D ekstra.
4. **Native Attitude & MechJeb2 Integration** — menyatukan kontrol **Stock SAS** dan **MechJeb2 Smart A.S.S.** (+ *Node Executor* cepat) dalam satu panel native uGUI, serta menyediakan **custom keyboard shortcuts & Command Palette** dinamis untuk membuka/menutup setiap modul `MechJeb2` tanpa perlu meng-include Toolbar KSP.

---

## 2. Ruang Lingkup (Scope vs Non-Goals)

### Termasuk Dalam Scope (8 Modul Standalone + Translation Layers)
- **Window Manager Modular (`WidgetFrame`):** Drag, resize (dengan *min/max clamp*), magnetic edge/widget snap, **Zero-Expansion Edit Mode** (outline biru `1 px` tanpa teks, seluruh permukaan = drag handle, resize handle sudut kanan-bawah adaptif saat expand), **Zero-Cursor-Drift** (ekspansi horizontal *zero-shift* + *auto-flip* tepi layar, popup tinggi tetap & *header-draggable*), penyimpanan layout per konteks (`Flight`, `MapView`, `TrackingStation`).
- **Navigation & Vessel Control (`NavControlWidget`):** Full-info Vector NavBall (`THR`/`G`, `OBT/SRF/TGT`, `HDG/PIT/ROL`), rail ikon panduan sikap terpadu (*Translation Layer* atas Stock SAS + MechJeb2 Smart A.S.S.), sayap horizontal `ATT` (*Auto Rate-Damping → Live Track → Auto Capture*, `LIVE | PLAN` dengan ghost reticle cyan, dial grafis *relative-delta drag*, decade slider `÷10`/`×10`, double-click exact input).
- **Staging (`StagingWidget` + `StagingManagerModal`):** Standalone center-locked scroll rail (`UP` / `NEXT` / `✓`) dengan `ΔV` per stage, sayap horizontal *Stage Detail*, tombol `STAGE` + `MANAGE`, dan popup 2-warna (*header-only drag* urutan stage + full part drag & drop).
- **Maneuver & ΔV + Flight Planner (`ManeuverWidget` + `FlightPlannerModal`):** Strip horizontal 3-section (`ΔV` `DYN|VAC|ASL` + ikon 6-spoke KSP Planner | *auto-hiding* Maneuver Node `WARP`/`EXEC`/`TUNE`/`×` | sayap `TUNE` decade slider + exact input) + popup reskin *Flight Planner* (`ORBIT` & `RENDEZVOUS` translation layer atas MechJeb2).
- **Altimetry & Customizable Telemetry (`AltimetryWidget` + `IKerBridge`):** Strip 2-section (`ASL|AGL` dengan opsi format `AUTO` `m/km/Mm/Gm` atau `KSP` `m/K/M/G`, full-width altitude, log center-zero `VSI` bar | 10 slot utama + 5 slot sayap kanan kustomisasi penuh via *lazy-processor* **Kerbal Engineer Redux Translation Layer** `ORB/SRF/VSL/THM/RDV/BDY`), termasuk mode **Map View** & **Tracking Station**.
- **Crew Indicator & Horizontal Roster (`CrewWidget`):** Pengganti Kerbal Portraits 3D stock (0 kamera ekstra / hemat FPS): matriks kursi peran (`P/E/S`), status kendali, sayap horizontal Roster (`IVA`/`EVA`/`XFR`), dan popup transfer pod.
- **Time Warp & Mission Clock (`TimeWarpWidget`):** Strip jam (`MET|UT` / RSS date, pause), bar warp klik langsung (`RAIL` / `PHYS` / `BetterTimeWarp`), tombol kill `1×`, dan sayap horizontal *Quick-Warp* (`AP`/`PE`/`NODE`/`DAWN`).
- **Resources, Comms & Power (`ResourcesWidget` + `ISystemHeatBridge`):** Sinyal CommNet vektor (`DSN`/`RLY`/`PLASMA`), toggle `STG|ALL`, bar propelan/EC dengan *click-to-lock flow* (mendukung CryoEngines `LH2`/`CH4`/`OX`, `MONO`, `ABL`), pill peringatan `HOT`/`BOIL` *off-nominal*, serta sayap horizontal daya/boiloff & **SystemHeat Loops** (*auto-show* hanya pada vessel ber-loop/reaktor via `SystemHeat.dll` v0.9.1 `SystemHeatVessel.Simulator.HeatLoops`, lengkap dengan tombol cepat `RAD` & `RX`/SCRAM).
- **Command Palette & Custom Shortcuts (`CommandPaletteWidget` + `ShortcutStripWidget`):** Penemuan otomatis seluruh `DisplayModule` MechJeb2 + aksi VectorHUD, pencarian cepat `Ctrl+Space`, *click-to-rebind* hotkey live, serta *Pinned Vector Strip* opsional tanpa Toolbar KSP.
- **Stock HUD Visibility Manager & App Launcher (`StockHudManager` + `SettingsModalWidget` + `AppLauncherModal`):** Menyembunyikan elemen stock secara selektif (termasuk *ApplicationLauncher* kanan), dikelola lewat jendela pengaturan **`Alt+F8`** (*header-draggable*, tab `LAYOUT` / `MODULES` / `STYLE` + micro-profiler) dengan satu tombol **`APPS`** yang membuka jendela **App Launcher** bersih (*header-draggable*, filter `ALL/MODS/STOCK`, pencarian, klik aman memicu `ApplicationLauncherButton` asli tanpa konflik).

### Di Luar Scope (Non-Goals — Demi Performa & Fokus)
- **Tidak mengganti / membungkus KSP Toolbar (`ApplicationLauncher`)** — mencegah konflik mod toolbar dan menjaga UI 100% bebas ikon bitmap 38×38 px.
- **Tidak membuat simulasi Delta-V / Stage solver sendiri** — menghindari iterasi `vessel.Parts` / `PartResourceList` tiap frame (sumber beban terbesar di mod telemetry klasik).
- **Tidak memakai Real-time Frosted Glass Blur (`GrabPass` / Kawase) atau kamera `RenderTexture` tambahan** — menjamin kompatibilitas 100% dan nol beban tambahan terhadap pipeline `zzz_Deferred` + `Scatterer` + `RSSVE` + `TUFX`.
- **Tidak menulis ulang 25+ jendela perencanaan MechJeb2 ke uGUI** — kontrol harian (*Smart A.S.S.*, *Node Executor*) dibuat native uGUI; jendela kompleks (*Maneuver Planner*, *Ascent*, *Landing*, *Docking*, *Rendezvous*) dipanggil instan via shortcut / Command Palette (dengan opsi sinkronisasi warna `GUISkin` agar seragam).

---

## 3. Arsitektur Teknis & Strategi Rendering Vektor Tanpa Unity Editor

> **Temuan Lingkungan Kerja:** Mesin pengembangan ini menjalankan portable `.NET 8 SDK` (`ksp-dev.cmd`) tanpa instalasi Unity Editor (`Unity 2019.4.18f1`). Oleh karena itu, arsitektur `VectorHUD` dirancang **100% Pure C#** agar dapat di-compile langsung via `.\ksp-dev.cmd build VectorHUD` tanpa ketergantungan AssetBundle eksternal, sambil tetap membuka jalur opsional untuk shader HLSL di masa depan.

### 3.1 Mesin Vektor Pure-C# (`VectorHUD.Rendering`)
Setiap elemen visual dibangun di atas **`UnityEngine.UI.MaskableGraphic`** (`OnPopulateMesh(VertexHelper vh)`) memakai shader bawaan Unity **`UI/Default`** + tekstur 1D *alpha-feather* prosedural `4×1 px` yang digenerasi di RAM saat startup:

| Elemen UI | Teknik Rendering | Alasan Bebas Pecah & Ringan |
|---|---|---|
| **Teks & Angka** | `TMPro.TextMeshProUGUI` (tertanam di `Assembly-CSharp.dll`) memakai font SDF bawaan KSP (`UISkinManager.TMPFont`) | SDF tetap tajam di semua skala; update pakai `char[]` buffer (`SetCharArray`) → **0 byte GC**. |
| **Panel, Border 1 px, Sudut, Divider, Bar** | `VectorRectGraphic` (`MaskableGraphic` custom) | Menghasilkan geometri poligon dengan pinggiran *anti-aliased* 1 px di ukuran panel berapa pun. |
| **NavBall (Bola, Horizon, Pitch/Heading Grid)** | `VectorNavBallGraphic` (`MaskableGraphic` custom di balik interface `INavBallRenderer`) | Memproyeksikan belahan langit/tanah, garis horizon, ring pitch (±15°/30°/45°/60°/75°), meridian 45°, dan tick 15° langsung ke mesh segitiga dengan rotasi quaternion persis stock `KSP.UI.Screens.Flight.NavBall` (`~400–650 quad`, pre-allocated buffer, **0 GC**, **< 0,12 ms CPU**). |
| **Marker Sikap & Reticle** | `VectorMarkerGraphic` (poligon vektor murni: lingkaran Prograde, silang Retrograde, segitiga Normal, garis Radial, bracket Target, bintang Maneuver) | Diproyeksikan dari vektor 3D ke koordinat 2D NavBall + *edge clamping* & *alpha fade* saat berada di belahan belakang bola. |
| **Opsi Masa Depan (Opsional)** | `ShaderNavBallRenderer : INavBallRenderer` | Jika suatu saat AssetBundle HLSL dikompilasi via Unity 2019.4, renderer bisa ditukar tanpa mengubah logika widget. |

### 3.2 Arsitektur Performa (Budget < 0,25 ms/frame & 0 B/frame GC)

```
VectorHUDRootCanvas (Canvas: ScreenSpaceOverlay, terpisah dari UIMasterController.mainCanvas)
 ├── EditModeOverlayCanvas (Canvas — aktif HANYA saat Edit Mode: garis snap & banner lock)
 ├── NavBallWidget (Sub-Canvas tersendiri)
 │    ├── ChromeLayer (Statis — background, 1px border, header; rebuild hanya saat resize/mode)
 │    ├── SphereLayer (Dinamis 60+ Hz — VectorNavBallGraphic; dirty hanya jika rotasi > 0.02° atau resize)
 │    └── ReadoutLayer (Throttled 15 Hz — HDG/PIT/ROL & speed mode via char[] buffer)
 ├── AltimetryWidget (Sub-Canvas tersendiri)
 │    ├── ChromeLayer (Statis)
 │    ├── BarLayer (Dinamis 60 Hz — VSI bar via RectTransform/UV)
 │    └── TelemetryTextLayer (Throttled: Altitude/VSI/Speed 15 Hz, Orbit Ap/Pe/Inc/Ecc 5 Hz)
 ├── AttitudeControlWidget (Sub-Canvas tersendiri)
 │    └── Event-driven (rebuild/highlight hanya saat tombol diklik atau mode SAS/A.S.S. berubah)
 ├── ShortcutStripWidget (Sub-Canvas tersendiri, opsional — event-driven)
 └── CommandPaletteOverlay (Sub-Canvas tersendiri — aktif HANYA saat dipanggil via Ctrl+Space)
```

**Aturan Wajib Anti-Stutter & Anti-Leak:**
1. **Canvas Splitting:** Jangan pernah menaruh elemen HUD ke `UIMasterController.Instance.mainCanvas`. Setiap widget memiliki sub-`Canvas` sendiri sehingga *resize* atau *update* di satu widget tidak memicu rebuild widget lain atau UI stock.
2. **Zero-Alloc Hot Path:**
   - Gunakan `ZeroAllocFormatter` berbasis buffer tetap `char[64]` untuk menulis angka desimal/unit/waktu (`T-00:04:12`, `142.85 km`, `+12.4 m/s`) langsung ke `TMP_Text.SetCharArray(buf, 0, len)`.
   - Dilarang memakai `$"..."`, `string.Format`, `ToString(...)`, LINQ, atau `new` di dalam `Update()` / `LateUpdate()` / `OnPopulateMesh()`.
   - Dirty-check nilai numerik terkuantisasi (misal hanya tulis ulang `TMP_Text` jika nilai berubah melewati resolusi tampilan).
3. **Raycast Hygiene:** Matikan `raycastTarget = false` pada seluruh teks, label, garis, dan grafik NavBall non-interaktif. Saat **Lock Mode** aktif, matikan `GraphicRaycaster` pada widget murni display (seperti *Altimetry* non-tombol) dan sembunyikan *resize handle*.
4. **Click-Through Protection:** Terapkan `InputLockManager.SetControlLock` (atau `ClickThroughBlocker` via `KspUseClickThroughBlocker`) **hanya** saat pointer berada di atas area interaktif widget (`IPointerEnterHandler` / `IPointerExitHandler`), dan selalu bersihkan lock di `OnDisable()` / `OnDestroy()`.
5. **Respect `F2` Hide UI & Scene Lifecycle:** Berlangganan `GameEvents.onHideUI`, `GameEvents.onShowUI`, `GameEvents.OnMapEntered`, `GameEvents.OnMapExited`, `GameEvents.onVesselChange`, dan selalu *unsubscribe* di `OnDestroy()`.

---

## 4. Desain Visual (Matte Tactile Aerospace)

Mengikuti prinsip kerja-utamakan-viewport (*work-first*, tenang, kontras tinggi, nol ornamen dekoratif berlebih):

### 4.1 Palet Permukaan & Aksen (Stepped Matte Charcoal)
- **Panel Surface:** `#14181F` (alpha `0.86`) — cukup gelap agar angka mudah dibaca di atas awan/atmosfer terang RSSVE, tanpa memakai hitam pekat mati.
- **Header / Secondary Bar:** `#1C222C` (alpha `0.92`) — hanya tampil penuh saat *Edit Mode* atau pada widget yang butuh tab kontrol.
- **Recessed Input Well:** `#0E1117` (alpha `0.95`) — untuk kotak angka `HDG/PIT/ROL` dan kolom pencarian *Command Palette*.
- **1 px Structural Seam:** `#2E3746` (normal), `#4E8DF5` (hover/selected di *Edit Mode*).
- **Tipografi:** Tabular numerals (angka tidak bergoyang ke kiri/kanan saat berubah), kontras ≥ 4.5:1:
  - Nilai utama: `#EEF2F7`
  - Label & satuan (`ASL`, `AGL`, `m/s`, `km`, `AP`, `PE`): `#8B98AB`
- **Warna Semantik Fungsional (tanpa glow berlebih):**
  - Stock SAS aktif: `#3B82F6` (Biru)
  - MechJeb Smart A.S.S. / Maneuver: `#F59E0B` (Amber)
  - Prograde / Nominal / Target Lock: `#10B981` (Hijau)
  - Retrograde / Autopilot Takeover (`AUTO`) / Peringatan: `#EF4444` (Merah)
  - Normal / Anti-Normal: `#A855F7` (Ungu)
  - Radial In / Out: `#06B6D4` (Cyan)

### 4.2 Preset Tema NavBall (Live-Switchable via Config)
1. **`AerospaceMatte` (Default):** Langit biru slate matte (`#235A8C`), tanah umber gelap (`#5E3A24`), garis horizon `#EEF2F7`.
2. **`KsaDarkTactical`:** Langit steel-blue tenang (`#1E3A54`), tanah charcoal (`#282423`), horizon amber-putih tipis.
3. **`AvionicsMono`:** Transparan gelap dengan wireframe hijau avionik (`#22C55E`) ala HUD pesawat tempur.

### 4.3 Aturan Wajib UX Global (Berlaku di Semua Prototipe, Modul Mendatang & Implementasi C# KSP)
1. **Zero-Cursor-Drift / Anti-Jump Layout Stability (Wajib):**
   - Setiap kali user mengklik kontrol yang mengubah ukuran/konten UI (buka/tutup sayap expand, ganti tab popup, ganti operasi planner, tambah/hapus stage, auto-hide section), **kontrol yang baru diklik dan seluruh navigasi utama tidak boleh bergeser 1 px pun dari posisi kursor**.
   - **Enforce di Unity uGUI (`RectTransform`):**
     - **Horizontal Wings (`ATT`, `TUNE`, `Stage Detail`, `Crew Roster`):** Selalu di-anchor ke tepi modul inti (`anchorMin=(1,0), anchorMax=(1,1), pivot=(0,0.5)` untuk expand kanan) sehingga inti modul diam `0 px`. Jika modul ditaruh terlalu dekat tepi kanan layar, sayap otomatis *flip* ke sisi kiri — **jangan pernah menggeser inti modul di bawah kursor**.
     - **Popup & Tabbed Modals (`FlightPlannerModal`, `StagingManagerModal`, `SettingsModal`):** Wajib memakai **tinggi outer tetap (*fixed height*)** dengan header terikat atas, kontrol utama tetap di tempat, area isi fleksibel/scroll di tengah (`ScrollRect` + overlay scrollbar `3 px` 0-footprint), dan footer terikat bawah — dilarang me-resize modal terpusat (*centered*) saat ganti tab atau operasi. **Semua popup window wajib draggable lewat area header/judul** (mengabaikan tombol/tab di dalam header, *clamped* di dalam layar, tidak loncat balik saat ganti tab).
     - **Readout & Tombol Dinamis:** Semua angka memakai `tabular-nums` dan tombol siklus (`OBT/SRF/TGT`, `GUID/OFF/AUTO`) memakai `min-width` tetap agar label tetangga tidak pernah bergetar.
   - **Clean Numeric Inputs (No Spin Arrows):** Input angka selalu bebas panah atas-bawah (*spin buttons*) — murni ketik langsung (`type="text" inputmode="decimal"` di prototipe; `TMP_InputField` `DecimalNumber` di Unity uGUI). Tanpa nomor langkah dekoratif atau subteks filler (*no-ui-bullshit*).
2. **Zero-Expansion Full-Surface Edit Mode:**
   - Masuk ke Edit Mode menambah **0 px** di luar batas modul, tanpa teks/badge tambahan: hanya **outline biru 1 px** kontinyu + *edit shield* transparan yang memblokir seluruh klik/scroll internal sehingga **seluruh area modul menjadi drag handle**, ditambah **resize handle in-bounds** di sudut kanan bawah.
   - Saat sayap ekspansi terbuka di Edit Mode, outline biru menyambung mengelilingi area ekspansi dan **resize handle otomatis berpindah ke sudut kanan bawah terluar**.
3. **Context Auto-Hide & Translation Layer:**
   - Section opsional (seperti *Maneuver Node* pada modul *Maneuver & ΔV*) menghilang total tanpa menyisakan ruang kosong saat tidak ada node aktif (inti `ΔV` tetap diam di tempat).
   - Kontrol MechJeb (`Smart A.S.S.`, `NodeExecutor`, `ManeuverPlanner`, `RendezvousPlanner`) dibungkus **Translation Layer** murni berbahasa penerbangan tanpa hirarki/istilah mentah MechJeb (termasuk *Auto Rate-Damping → Live Track → Auto Capture* saat transisi ke `ATT`, mode `LIVE | PLAN`, **decade step slider `÷10`/`×10`**, **double-click inline exact input**, dan **relative-delta drag** tanpa loncat saat klik pada dial grafis).

---

## 5. Spesifikasi Detail Tiap Widget & Subsistem

### 5.1 Window Manager & Layout Persistence (`WidgetFrame`)
- **Interaksi di Edit Mode (default toggle `Alt+F8`):**
  - Drag dari seluruh area panel (atau header).
  - Resize dari handle pojok kanan-bawah (dan tepi untuk panel persegi panjang); NavBall memakai *aspect-ratio lock 1:1* secara default.
  - **Magnetic Snapping:** Otomatis snap ke tepi layar (margin 8 px) dan ke tepi widget lain dalam jarak 8 px; tahan `Shift` saat drag untuk bypass snap sementara.
  - Indikator ukuran singkat (`240 × 240`) muncul *hanya saat sedang di-resize*.
  - Toggle visibilitas per widget + tombol **Reset Layout**.
- **Perilaku di Lock Mode (default saat terbang):**
  - Chrome edit & resize handle tersembunyi total → hanya tampilan instrumen bersih.
  - Tombol fungsional (toggle `ASL/AGL`, `OBT/SRF/TGT`, `SAS/A.S.S.`, `EXEC NODE`) tetap responsif.
- **Konfigurasi Tersimpan di `GameData/VectorHUD/PluginData/`** (aman dari invalidasi cache ModuleManager):
  - `settings.cfg`: tema, preset NavBall, refresh rate, daftar elemen stock yang disembunyikan, opsi skin MechJeb.
  - `layouts.cfg`: blok terpisah `FLIGHT`, `MAP_VIEW`, dan `TRACKING_STATION` berisi `x`, `y`, `width`, `height`, `visible`, `collapsed` untuk setiap widget (disimpan dalam koordinat *normalized/anchored* terhadap resolusi layar agar aman saat ganti resolusi).
  - `shortcuts.cfg`: daftar keybind modul MechJeb & aksi cepat + daftar modul yang di-pin.

### 5.2 `NavBallWidget`
- **Sumber Data (Verified API KSP 1.12.5):**
  - `FlightGlobals.ActiveVessel.ReferenceTransform`, `FlightGlobals.currentMainBody`, `FlightCamera.fetch` (untuk orientasi EVA), mengikuti rumus `attitudeGymbal` & `relativeGymbal` milik `KSP.UI.Screens.Flight.NavBall`.
  - Mode kecepatan: `FlightGlobals.speedDisplayMode` (`Orbit`, `Surface`, `Target`), bisa diklik untuk switch mode (memicu `FlightGlobals.CycleSpeedModes()`).
  - Vektor marker: `vessel.obt_velocity` / `vessel.srf_velocity` / relative target velocity, `orbit.GetOrbitNormal()`, radial vector, `FlightGlobals.fetch.VesselTarget`, dan `vessel.patchedConicSolver.maneuverNodes[0].GetBurnVector(vessel.orbit)`.
- **Konten Widget:**
  - Bola vektor NavBall anti-aliased + reticle tengah tetap.
  - Strip atas ringkas: tombol mode (`SRF` / `OBT` / `TGT`) + angka kecepatan utama.
  - Strip bawah ringkas: `HDG 090.0°` | `PIT +12.4°` | `ROL 000.0°`.
  - Bar vertikal tipis opsional di sisi kiri (Throttle `0–100%`) dan sisi kanan (G-Force).
- **Perilaku per Scene:**
  - *Flight:* Tampil penuh.
  - *Map View:* Mengikuti layout `MAP_VIEW` (bisa diperkecil/dipindah atau disembunyikan).
  - *Tracking Station:* Tidak aktif.

### 5.3 `AltimetryWidget`
- **Sumber Data (Verified API KSP 1.12.5 — Tanpa Simulasi Berat):**
  - `vessel.altitude` (ASL), `vessel.radarAltitude` (AGL), `vessel.altimeterDisplayState` (sinkron dua arah dengan `GameEvents.OnAltimeterDisplayModeToggle`).
  - `vessel.verticalSpeed`, `vessel.srfSpeed`, `vessel.obt_speed`, `vessel.mach`, `vessel.dynamicPressurekPa`.
  - `vessel.orbit.ApA`, `vessel.orbit.timeToAp`, `vessel.orbit.PeA`, `vessel.orbit.timeToPe`, `vessel.orbit.inclination`, `vessel.orbit.eccentricity`, `vessel.orbit.period`.
  - Maneuver node pertama (bila ada): `node.UT - Planetarium.GetUniversalTime()`, `node.GetBurnVector(vessel.orbit).magnitude`.
- **Format Angka Ramah RSS (Real Solar System):**
  - Otomatis memilih satuan rapi tanpa membanjiri digit: `m` (< 10 km), `km` (< 10.000 km), `Mm` (< 10.000 Mm), `Gm` (antarplanet).
  - Format waktu ringkas: `T-04m 18s`, `T-02h 14m`, `T-12d 05h`.
- **Perilaku per Scene:**
  - *Flight:* Altimetry (`ASL/AGL` klik untuk tukar), `VSI` + bar vektor, kecepatan + `Mach`/`Q` (saat di atmosfer), blok orbit ringkas (`AP`, `PE`, `T-AP`, `T-PE`, `INC`), dan baris node saat ada maneuver node.
  - *Map View:* Layout terpisah (default: fokus parameter orbit + maneuver node).
  - *Tracking Station:* Membaca `PlanetariumCamera.fetch.target` / vessel terpilih di Tracking Station (`Vessel.orbit`) → menampilkan kartu telemetri orbit bersih (Nama, Body, `AP`, `PE`, `PER`, `INC`, `ECC`, Status).

### 5.4 `AttitudeControlWidget` (Unified Stock SAS + MechJeb2 Smart A.S.S.)
- **Integrasi Soft-Optional dengan `MechJeb2` (`MechJeb2.dll` v2.15.3 — Verified):**
  - Menggunakan adapter **`IMechJebBridge`** berbasis *cached reflection / compiled delegates* (diresolusi sekali di startup, **0 overhead reflection per frame**).
  - Keuntungan: `VectorHUD.dll` tunggal tetap berjalan normal 100% walau `MechJeb2` tidak terpasang atau vessel tidak memiliki part `MechJebCore`.
- **Struktur Kontrol:**
  - **Header Switch:** `OFF` | `SAS` | `A.S.S.` (tombol `A.S.S.` otomatis redup/nonaktif jika vessel tidak punya `MechJebCore`).
  - **Interlock Otomatis:**
    - Mengaktifkan target `A.S.S.` → mematikan `vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false)` lalu memanggil `smartASS.Engage()`.
    - Mengaktifkan mode `SAS` → menyetel `smartASS.target = OFF` + `smartASS.Engage()` lalu mengaktifkan `KSPActionGroup.SAS` + `vessel.Autopilot.SetMode(...)`.
  - **Saat `SAS` dipilih:** Grid ringkas `STAB`, `PRO`, `RET`, `NML+`, `NML-`, `RAD+`, `RAD-`, `TGT+`, `TGT-`, `NODE` (hanya mengaktifkan tombol yang lolos `vessel.Autopilot.CanSetMode(...)`).
  - **Saat `A.S.S.` dipilih (memetakan langsung enum `MuMech.MechJebModuleSmartASS.Mode` & `.Target`):**
    - Bar atas: `OFF`, `KILLROT`, `NODE`
    - Tab **`OBT`**: `PRO`, `RET`, `NML+`, `NML-`, `RAD+`, `RAD-` + toggle `Force Roll` (`forceRol`, `rol`).
    - Tab **`SRF`**: `S-PRO`, `S-RET`, `H+`, `H-`, `UP`, `SURF` + kontrol **`HDG` / `PIT` / `ROL`** (`srfHdg`, `srfPit`, `srfRol`) lengkap dengan tombol `-5 / -1 / +1 / +5`, preset cepat (`0` / `90` / `180`), dan checkbox `forceYaw`/`forcePitch`/`forceRol`.
    - Tab **`TGT`**: `TGT+`, `TGT-`, `RVEL+`, `RVEL-`, `PAR+`, `PAR-` (aktif saat `Core.Target.NormalTargetExists`).
    - **Autopilot Takeover Indicator:** Jika `Core.Attitude.Enabled` dan ada pengguna selain `SmartASS` (misal *Ascent Guidance* / *Node Executor*), tampilkan badge status `AUTO` (merah/amber) agar pilot tahu autopilot lain sedang memegang kontrol.
  - **Node Executor Quick Strip (muncul otomatis saat ada Maneuver Node & MechJeb tersedia):**
    - Memanfaatkan `MuMech.MechJebModuleNodeExecutor` → tombol `EXEC NEXT` / `ABORT` + status fase (`LEAD` / `TURN` / `BURN`) + sisa `dV`.

### 5.5 `MechJebShortcutSystem` (Custom Shortcuts + Command Palette)
- **Penemuan Modul Dinamis:** Membaca `MechJebCore.GetDisplayModules(...)` saat `onVesselChange` (di-cache per vessel). Setiap `DisplayModule` diidentifikasi lewat nama tipe kelasnya (mis. `MechJebModuleManeuverPlanner`, `MechJebModuleAscentGuidance`, `MechJebModuleLandingGuidance`, `MechJebModuleDockingGuidance`, `MechJebModuleRendezvousGuidance`, `MechJebModuleWarpHelper`, dll).
- **1. Custom Keyboard Shortcuts (`shortcuts.cfg`):**
  - Mendukung kombinasi modifier (`Alt`, `Ctrl`, `Shift`) + `KeyCode`.
  - Dapat diikat ke:
    - **Toggle DisplayModule** (`module.enabled = !module.enabled`),
    - **Aksi Langsung:** *Execute Next Node*, *Abort Node Execution*, *Smart A.S.S. KillRot*, *Smart A.S.S. Off*, *Toggle VectorHUD Edit Mode*, *Open Command Palette*.
  - **Default awal yang direkomendasikan (sepenuhnya dapat diubah):**
    - `Alt + F8`: Toggle VectorHUD Edit/Lock Mode
    - `Ctrl + Space`: Buka Command Palette MechJeb
    - `Alt + M`: Maneuver Planner
    - `Alt + A`: Ascent Guidance
    - `Alt + L`: Landing Guidance
    - `Alt + D`: Docking Autopilot
    - `Alt + R`: Rendezvous Planner
    - `Alt + X`: Execute / Abort Next Node
  - **Input Safety Guard:** Shortcut diblokir otomatis bila `EventSystem.current?.currentSelectedGameObject` adalah `TMP_InputField`/`InputField`, `GUIUtility.keyboardControl != 0`, atau `InputLockManager` mengunci input teks.
- **2. Command Palette (`Ctrl + Space`):**
  - Overlay matte kecil di tengah-atas layar: 1 kolom pencarian + daftar modul MechJeb terfilter (menampilkan nama modul, indikator aktif `ON/OFF`, dan shortcut yang terpasang).
  - Navigasi cepat `Up/Down` + `Enter` untuk toggle modul + `Esc` untuk tutup.
- **3. Pinned Shortcut Strip (Opsional, Toggleable):**
  - Widget kecil *draggable* tempat pengguna bisa menyematkan 3–6 tombol teks/vektor modul MechJeb favorit (100% tajam tanpa ikon bitmap).

### 5.6 `StockHudManager` (Hide/Restore Aman)
- Menyembunyikan elemen stock secara selektif berdasarkan konfigurasi user (di `Flight` & `MapView`):
  - `HideStockNavBall` (default: `true`)
  - `HideStockAltimeter` (default: `true`)
  - `HideStockSasCluster` (default: `true` — biasanya ikut grup NavBall)
  - `HideStockCrewPortraits` (default: `false` — opsi penghemat FPS tambahan!)
  - `HideStockMechJebMenuTab` (default: `false` — opsi menyembunyikan tab pinggir kanan MechJeb jika user penuh memakai Shortcut + Command Palette)
- **Keamanan:** Tidak pernah memanggil `Destroy()` pada objek UI stock; cukup simpan referensi state asli dan nonaktifkan tampilan/interaksinya, lalu pulihkan sempurna saat mod dimatikan atau berpindah scene.

---

## 6. Struktur Folder Proyek (Saat Implementasi)

```text
D:\Game\ksp-mod-dev\projects\VectorHUD\
├── CONTEXT.md                              # Kontrak ICM L2 (aktif)
├── PLAN.md                                 # Dokumen perencanaan ini
├── README.md                               # Dokumentasi user & instalasi (Phase 0)
├── LICENSE                                 # MIT License (Phase 0)
├── .gitignore                              # Dari _templates/mod-gitignore (Phase 0)
├── GameData\
│   └── VectorHUD\
│       ├── VectorHUD.version               # KSP-AVC metadata (rafonium/VectorHUD)
│       └── PluginData\
│           ├── settings.cfg                # Tema, refresh rate, stock-hide toggles
│           ├── layouts.cfg                 # Posisi & ukuran widget (FLIGHT/MAP/TRACKSTATION)
│           └── shortcuts.cfg               # Custom keybinds & pinned modules
└── src\
    ├── VectorHUD.csproj                    # net472, Private=false, KspDevVerifyOutput=true
    ├── AssemblyInfo.cs                     # [KSPAssembly("VectorHUD", 0, 1, 0)]
    ├── Core\
    │   ├── VectorHudController.cs          # [KSPAddon] lifecycle Flight & TrackingStation
    │   ├── VectorHudSettings.cs            # Load/save PluginData/*.cfg
    │   ├── StockHudManager.cs              # Safe hide/restore HUD stock
    │   └── ZeroAllocFormatter.cs           # char[] numeric/unit/time formatter (0 B GC)
    ├── Rendering\
    │   ├── VectorResources.cs              # Procedural 4px AA texture + KSP TMP_FontAsset cache
    │   ├── VectorRectGraphic.cs            # Anti-aliased panel, 1px seam border, progress bar
    │   ├── INavBallRenderer.cs             # Abstraksi renderer NavBall (Pure-C# / future shader)
    │   ├── VectorNavBallGraphic.cs         # Pure-C# spherical vector NavBall mesh
    │   └── VectorMarkerGraphic.cs          # Vector Prograde/Retro/Normal/Radial/Target/Node icons
    ├── Windowing\
    │   ├── WidgetFrame.cs                  # Draggable, resizable, magnetic snap, Lock/Edit mode
    │   ├── LayoutManager.cs                # Multi-context layout persistence & screen clamping
    │   └── InputLockBridge.cs              # ClickThroughBlocker / InputLockManager hover guard
    ├── Widgets\
    │   ├── NavBallWidget.cs                # Vector NavBall + HDG/PIT/ROL + Speed/Throttle/G
    │   ├── AltimetryWidget.cs              # Flight/Map/TrackingStation Altimetry & Orbit readout
    │   ├── AttitudeControlWidget.cs        # Unified SAS + Smart A.S.S. + Node Executor strip
    │   ├── ShortcutStripWidget.cs          # Optional pinned vector shortcut buttons
    │   ├── CommandPaletteWidget.cs         # Ctrl+Space searchable MechJeb module launcher
    │   └── SettingsModalWidget.cs          # In-game keybind editor, theme switcher, profiler toggle
    └── Integrations\
        ├── IMechJebBridge.cs               # Interface netral (aman tanpa MechJeb2)
        ├── MechJebReflectionBridge.cs      # Cached-delegate adapter untuk MechJeb2 v2.15+
        └── MechJebShortcutService.cs       # Global keybind dispatcher + input-safety guard
```

---

## 7. Roadmap Implementasi Bertahap

| Fase | Fokus Utama | Deliverable | Kriteria Selesai (Gate) |
|---|---|---|---|
| **Phase 0** | Scaffolding & Repo Hygiene | `.\ksp-dev.cmd new VectorHUD -Template addon`, `README.md`, `LICENSE`, `.gitignore`, `.version`, git init (`rafonium`) | `.\ksp-dev.cmd build VectorHUD` lulus `Mono.Cecil` `[VERIFIED]` & `.\_tools\icm-check.cmd` `0 broken`. |
| **Phase 1** | Core Windowing & Vector Primitives | `WidgetFrame` (drag/resize/snap/Lock-Edit), `VectorRectGraphic`, `ZeroAllocFormatter`, `LayoutManager` (`PluginData/layouts.cfg`), `StockHudManager` | Panel kosong tampil di Flight & Tracking Station, bebas drag/resize, posisi tersimpan antar-scene, tidak tembus klik, `F2` bekerja, nol exception di `KSP.log`. |
| **Phase 2** | Vector NavBall + Altimetry/Orbit | `VectorNavBallGraphic`, `VectorMarkerGraphic`, `NavBallWidget`, `AltimetryWidget` (Flight + Map View + Tracking Station) | NavBall akurat mengikuti stock (termasuk EVA & RSS), tetap tajam saat di-resize 140 px → 500 px, angka ASL/AGL/VSI/Orbit akurat. |
| **Phase 3** | Unified SAS + Smart A.S.S. + Node | `MechJebReflectionBridge`, `AttitudeControlWidget` (`OFF/SAS/A.S.S.`, tab `OBT/SRF/TGT`, `HDG/PIT/ROL`, `NodeExecutor` strip) | Interlock SAS ↔ Smart A.S.S. bekerja mulus, `SURF` HDG/PIT/ROL merespons, fallback bersih pada vessel tanpa MechJeb. |
| **Phase 4** | Custom MechJeb Shortcuts & Palette | `MechJebShortcutService`, `CommandPaletteWidget` (`Ctrl+Space`), `ShortcutStripWidget`, `SettingsModalWidget` (keybind editor) | Setiap `DisplayModule` MechJeb bisa di-toggle lewat keybind & Command Palette; aman saat mengetik di `InputField`. |
| **Phase 5** | Polish, Tema & Audit Performa | 3 preset tema NavBall, opsi `GUISkin` sync MechJeb, built-in debug micro-profiler (frametime ms + GC alloc counter) | Verifikasi runtime live oleh user di Flight, Map View, dan Tracking Station: **< 0,25 ms/frame**, **0 B/frame steady-state GC**, nol error di `.\ksp-dev.cmd log -Filter VectorHUD -ErrorsOnly`. |

---

## 8. Rencana Verifikasi & Pengujian

1. **Static & Build Gate (setiap fase):**
   - `.\ksp-dev.cmd build VectorHUD -Configuration Release` → wajib lulus pemeriksaan `Mono.Cecil` (`Net_4_0`, `net472`, tidak ada DLL KSP/Unity/MechJeb bocor).
   - Stage pengujian hanya ke `agent-plugins` (`.\ksp-dev.cmd stage VectorHUD -Target agent-plugins`), tidak menyentuh `GameData\` pihak ketiga.
2. **Runtime Verification Checklist (saat user menjalankan KSP):**
   - **Flight (Launchpad, Ascent RSS, Orbit, EVA):** Cek akurasi rotasi NavBall & seluruh marker (Prograde/Retrograde/Normal/Radial/Target/Maneuver), transisi `ASL↔AGL`, *resize* NavBall ekstrem (140 px ↔ 500 px) tanpa pecah, *Edit Mode* ↔ *Lock Mode*, dan `F2` hide UI.
   - **Map View:** Cek perpindahan otomatis ke profil `MAP_VIEW`, akurasi `AP/PE/T-AP/T-PE/Node`, tidak ada klik tembus ke orbit/map object.
   - **Tracking Station:** Cek panel telemetri orbit vessel terpilih tampil rapi, tidak ada error null-vessel saat belum ada vessel terpilih.
   - **MechJeb2 Integration:** Cek interlock `SAS ↔ Smart A.S.S.`, preset `SURF HDG/PIT/ROL`, `EXEC NEXT NODE`, custom keybinds, Command Palette (`Ctrl+Space`), serta pengujian mengetik di `InputField` (shortcut tidak bocor).
   - **Performance Audit:** Aktifkan micro-profiler internal selama 30 detik di orbit & di launchpad RSSVE → konfirmasi waktu CPU widget **< 0,25 ms/frame** dan **0 B/frame GC** pada steady state; jalankan `.\ksp-dev.cmd log -Filter VectorHUD -ErrorsOnly` → **0 errors/exceptions**.

---

## 9. Keputusan Terbuka (Menunggu Konfirmasi Sebelum Phase 0)

Sebelum kita lanjut ke **Phase 0 (scaffolding proyek C#)**, mohon konfirmasi 4 hal singkat ini:

1. **Nama Mod:** Apakah nama **`VectorHUD`** sudah cocok, atau ingin diganti (misal `VectorDeck`, `FlightDeck`, dll.)?
2. **Elemen Stock yang Disembunyikan Secara Default:** Apakah default cukup menyembunyikan **NavBall + Altimeter + tombol SAS stock** (sementara Staging, TimeWarp, AppLauncher/Toolbar, dan Kerbal Portraits tetap stock), atau mau **Kerbal Portraits** ikut disembunyikan default?
3. **Tema Awal NavBall:** Pilih default antara **`AerospaceMatte`** (biru-cokelat matte), **`KsaDarkTactical`** (steel-blue & charcoal), atau **`AvionicsMono`** (wireframe hijau avionik)? *(Ketiganya tetap bisa diganti nanti lewat pengaturan.)*
4. **Cakupan Shortcut MechJeb:** Apakah ingin langsung merencanakan ketiganya (**Keyboard Hotkeys + Command Palette `Ctrl+Space` + Pinned Shortcut Strip**), atau cukup **Keyboard Hotkeys + Command Palette** saja agar layar makin bersih?
