# Spesifikasi & Rencana Implementasi: Touch Bar System Utilities Suite (Screenshot, Keep-Awake, & 4-Mode Telemetry)

**Goal:** Menambahkan tiga utilitas produktivitas harian tanpa gimmick pada Touch Bar: (1) tombol **Quick Screenshot** pengganti `PrtSc`, (2) toggle **Keep-Awake (Caffeinate)** anti-sleep berbasis Win32 `SetThreadExecutionState`, dan (3) siklus **4 mode sentuh** pada kapsul Telemetry kanan (Default -> CPU/RAM -> Disk/Baterai -> Kecepatan Internet & IP lokal).

---

## 1. Spesifikasi 3 Fitur

1. **Quick Screenshot (`QuickScreenshot`, `30x26` Vektor Kamera):**
   - **Tap Singkat (`< 450 ms`):** Mengirim `Win + Shift + S` via Win32 `SendInput` (Snipping Tool potong area ke clipboard).
   - **Tahan Sebentar (`0.45s`):** Mengirim `Win + PrintScreen` (simpan screenshot layar penuh otomatis ke `Pictures\Screenshots`).
2. **Keep-Awake / Caffeinate (`KeepAwake`, `30x26` Vektor Cangkir Kopi):**
   - **1-Tap Toggle:** Mengaktifkan/mematikan `SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED)` agar layar dan sistem tidak tidur sendiri saat build/download panjang.
   - Menyala amber hangat (`#FF9F0A`) saat aktif, otomatis melepas *execution state* saat dimatikan atau saat `DFRContentHost` keluar.
3. **Tap Kanan Kapsul Telemetry (4 Mode Siklus):**
   - Tap pada bagian **Jam (`HH:mm`)** tetap mengontrol **2px Ambient Focus Bar**.
   - Tap pada bagian kanan kapsul (**Baterai / Suhu CPU**) memutar 4 mode real-time:
     - **Mode 0 (Default):** `🔋 98% | 54°`
     - **Mode 1 (CPU & RAM):** `CPU 14% · RAM 9.4/16G`
     - **Mode 2 (Disk & Baterai):** `C: 48G · 98% AC` (atau estimasi sisa baterai `2h15m`)
     - **Mode 3 (Jaringan):** `↓ 2.4M ↑ 180K · 192.168.1.12` (laju download/upload real-time + IPv4 aktif)

---

## 2. Pemetaan File

- **Create:** `DFRContentHost/Interop/SystemMetricsHelper.cs`
- **Create:** `DFRContentHost/ViewModels/SystemUtilityViewModel.cs`
- **Modify:** `DFRContentHost/Interop/KeyboardInputHelper.cs`, `DFRContentHost/ViewModels/TelemetryViewModel.cs`
- **Modify:** `DFRContentHost/Models/AppConfig.cs`, `DFRContentHost/Models/ConfigManager.cs`
- **Modify:** `TouchBarSettings/Models/AppConfig.cs`, `TouchBarSettings/I18n.cs`
- **Modify:** `DFRContentHost/ViewModels/MainViewModel.cs`, `DFRContentHost/MainView.xaml`, `DFRContentHost/MainView.xaml.cs`, `DFRContentHost/Program.cs`
- **Modify:** `TestLocator/AgyTelemetryVerifier.cs`, `README.md`
