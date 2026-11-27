# Rencana Desain & Implementasi: AGY Live Usage HUD untuk MacBook Touch Bar (Windows)

> **Untuk eksekutor agen:** Gunakan alur `superpowers:subagent-driven-development` atau `superpowers:executing-plans` saat mengeksekusi rencana ini per Task. Setiap langkah memakai kotak centang (`- [ ]`) untuk pelacakan progres.

**Goal:** Menambahkan widget real-time **AGY Live Usage HUD** (`AgyUsage`) pada MacBook Pro Touch Bar (`60 FPS` Avalonia framebuffer) dan jendela pengaturan **Touch Bar Control Center** untuk memantau status agen Antigravity, model aktif, serta pemakaian token langsung dari log lokal tanpa koneksi jaringan.

**Architecture:** Komponen baru `AgyTelemetryMonitor` memantau direktori `%USERPROFILE%\.gemini\antigravity\brain\*\.system_generated\logs\transcript.jsonl` secara read-only dan inkremental (hanya membaca byte baru di background timer tiap `1000 ms`), lalu mengalirkan state ke `AgyTelemetryViewModel` di dalam `DFRContentHost`. Tampilan kapsul interaktif ditempatkan di `RightControlsPanel` (`MainView.xaml`) sehingga lebar Dock aplikasi di sisi kiri menyesuaikan otomatis dan bisa di-tap jari untuk mengganti mode tampilan ringkas/detail.

**Tech Stack:** C# 8+, `.NET Core 3.0 / 3.1` (`Microsoft.WindowsDesktop.App` untuk kompatibilitas langsung dengan runtime portable bawaan `TouchBar-Windows-v1.0.1\dotnet`), `Avalonia 0.8.2`, `ReactiveUI`, `System.Text.Json`, WPF (`TouchBarSettings`).

**Lokasi Repo:** `C:\Users\fhn\Documents\MacBook_TouchBar_Windows`
**Target Deploy Runtime:** `C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1`

---

## 1. Spesifikasi Visual & Interaksi di Touch Bar

### Sketsa Tampilan (`RightControlsPanel`)

```text
[ esc ] [ Dock Aplikasi Aktif ... ] | [ ● G4-Carbon · 80.8k ] [☀] [🔊] | [ 02:52 | 🔋98% | 54° ] | [⏻]
```

### Tiga Mode Tampilan (Tap pada Kapsul AGY untuk Berganti Mode)

1. **Mode 0 (`Compact`, Default):**
   - Contoh teks: `G4-Carbon · 80.8k`
   - Lebar rata-rata: `~125 px` (hemat ruang agar Dock aplikasi kiri tetap lega).
   - Angka `80.8k` adalah total konteks aktif pada respons terakhir (`input_tokens + cache_read_tokens + output_tokens`), sehingga mencerminkan seberapa penuh konteks sesi saat ini.
2. **Mode 1 (`Breakdown`, 1x Tap):**
   - Contoh teks: `G4-Carbon · In 3.0k · C 77.4k · Out 374`
   - Menampilkan rincian token input baru, cache read, dan output dari langkah terakhir.
3. **Mode 2 (`SessionStats`, 2x Tap):**
   - Contoh teks: `Sesi: 142.5k out · Step #4240`
   - Menampilkan akumulasi output token pada sesi aktif dan nomor `step_index` terakhir. Tap sekali lagi kembali ke Mode 0 (`Compact`).

### Indikator Warna Status Dot (`8x8 px` Bulat di Kiri Kapsul)

| Status Agen | Kondisi Deteksi di `transcript.jsonl` | Warna Dot | Efek Visual |
| :--- | :--- | :--- | :--- |
| **THINKING** | Baris terakhir adalah `USER_INPUT` atau `PLANNER_RESPONSE` berstatus belum `DONE` (usia `< 180 detik`) | `#0A84FF` (Biru) | Denyut halus (`Opacity 0.45..1.0`) |
| **TOOL / RUNNING** | `PLANNER_RESPONSE` terakhir memuat `tool_calls` dan belum ditutup respons teks akhir (usia `< 180 detik`) | `#BF5AF2` (Ungu) | Denyut halus (`Opacity 0.45..1.0`) |
| **IDLE (Aktif)** | Respons terakhir selesai (`DONE`) dalam `< 30 menit` terakhir | `#30D158` (Hijau) | Statis (`Opacity 1.0`) |
| **SLEEP / STANDBY** | Tidak ada aktivitas percakapan dalam `>= 30 menit` atau folder log belum ada | `#8E8E93` (Abu) | Statis (`AGY · Standby`) |

---

## 2. Pemilihan Pendekatan Sumber Data (Approaches & Trade-offs)

1. **Pendekatan A (Dipilih): Incremental Tail Reader pada `transcript.jsonl` Lokal**
   - Membaca langsung file `%USERPROFILE%\.gemini\antigravity\brain\<conv-id>\.system_generated\logs\transcript.jsonl` yang paling baru dimodifikasi.
   - **Kelebihan:** `0` koneksi jaringan/HTTP, tidak membutuhkan port atau CSRF token internal daemon, 100% aman secara privasi, otomatis menangkap sesi aktif dari Antigravity IDE maupun CLI, dan memiliki data paling lengkap (`model`, `input_tokens`, `cache_read_tokens`, `output_tokens`, `step_index`, `status`).
   - **Trade-off:** Perlu menangani pembacaan file yang sedang ditulis aktif (`FileShare.ReadWrite | FileShare.Delete`) dan baris JSON parsial di ekor file.
2. **Pendekatan B (Ditolak): Polling HTTP `ConversationService` (`127.0.0.1:<port>`)**
   - **Alasan ditolak:** Membutuhkan ekstraksi `ANTIGRAVITY_CSRF_TOKEN` per proses language server, memicu overhead koneksi HTTP setiap detik, dan respons metadata percakapan tidak menyertakan rincian `cache_read_tokens` per langkah.
3. **Pendekatan C (Ditolak): Membaca SQLite `conversation_summaries.db`**
   - **Alasan ditolak:** Hanya menyimpan ringkasan judul/bab percakapan, bukan telemetri token maupun status langkah real-time.

---

## 3. Global Constraints

- **Zero Network Calls:** Dilarang menambahkan `HttpClient`, socket, atau telemetri eksternal apa pun ke dalam proyek.
- **Target Framework:** Tetap kompatibel dengan `netcoreapp3.0` (`DFRContentHost`) dan `netcoreapp3.1` (`TouchBarSettings`) agar binary `.dll` hasil kompilasi berjalan langsung di atas runtime portable `C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1\dotnet\dotnet.exe` (`v3.1.32`) tanpa instalasi runtime global tambahan.
- **Non-Blocking UI Thread:** Semua operasi I/O disk dan parsing JSON wajib berjalan di background thread/task, hanya meng-update properti `ReactiveUI` via `Dispatcher.UIThread.Post` ketika nilai tampilan benar-benar berubah.
- **CPU Budget:** Tambahan beban CPU rata-rata wajib `< 0.05%` saat idle dan tidak mengganggu frame rate `60 FPS` pada `\\.\DFRDisplayKm`.
- **Pembersihan Kode Warisan:** Hapus 5 pemanggilan debug hardcoded `C:\Users\Gleb\.gemini\antigravity\scratch\DFRDisplayKm\click_log.txt` di `MainViewModel.cs` agar tidak memicu exception I/O tersembunyi setiap kali pengguna menekan tombol slider/power.

---

## 4. Review Focus (5 Edge Cases Kritis yang Wajib Diuji)

1. **File Sedang Ditulis Aktif oleh Antigravity (`Sharing Violation`):** Pembukaan `transcript.jsonl` wajib menggunakan `new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)` agar tidak pernah mengunci file milik Antigravity dan tidak gagal dengan `IOException`.
2. **Baris JSON Parsial (Setengah Tertulis di Ekor File):** Jika Antigravity sedang menulis baris besar saat polling terjadi, byte setelah newline (`\n`) terakhir belum valid sebagai JSON utuh. Parser wajib hanya memproses hingga karakter `\n` terakhir dan menahan `lastOffset` tepat di awal baris yang belum selesai.
3. **File `transcript.jsonl` Berukuran Besar (`> 20 MB`, Ribuan Step):** Saat pertama kali membuka sesi percakapan panjang (misal 4.200+ step), monitor tidak boleh membaca dari byte `0` di awal. Monitor wajib melakukan *tail-bootstrap* (`256 KB` terakhir dimulai dari batas `\n` utuh berikutnya) untuk mendapatkan model & token terakhir dalam `< 5 ms`, lalu melanjutkan pembacaan inkremental.
4. **Migrasi `config.json` Lama:** Pengguna sudah memiliki `config.json` aktif dengan 8 item `Widgets` bawaan tanpa `Id = "AgyUsage"`. Fungsi `EnsureWidgetsList` di `DFRContentHost` maupun `ConfigRepository.Load` di `TouchBarSettings` wajib menyisipkan `{ Id = "AgyUsage", Enabled = true, Order = 4 }` secara otomatis bila belum ada.
5. **Ruang Touch Bar Sempit Saat Slider Terbuka:** Ketika pengguna membuka kapsul slider Volume, Brightness, atau Power (`ExpandedSliderWidth >= 30`, `IsTelemetryVisible == false`), kapsul `AgyUsage` wajib otomatis disembunyikan sementara agar area Dock kiri tidak terhimpit habis.

---

## 5. Pemetaan Struktur File

| Status | Path File (Relatif terhadap Repo) | Tanggung Jawab |
| :--- | :--- | :--- |
| **Create** | `DFRContentHost/Interop/AgyTelemetrySnapshot.cs` | Model immutable hasil bacaan telemetri (`AgentState`, nama model asli & ringkas, token input/cache/output, total output sesi, `StepIndex`, `LastUpdatedUtc`) + helper pemendek nama model & angka ribuan (`80.8k`, `1.2M`). |
| **Create** | `DFRContentHost/Interop/AgyTelemetryMonitor.cs` | Discovery sesi `brain\*\logs\transcript.jsonl` terbaru, *tail-bootstrap* `256 KB`, pembacaan inkremental berbasis byte offset, dan parser `JsonDocument` tahan baris parsial. |
| **Create** | `DFRContentHost/ViewModels/AgyTelemetryViewModel.cs` | `ReactiveObject` pengelola siklus `DisplayMode` (`Compact`, `Breakdown`, `SessionStats`), warna status dot, animasi denyut saat `THINKING`/`TOOL`, dan sinkronisasi UI thread. |
| **Create** | `TestLocator/AgyTelemetryVerifier.cs` | Suite pengujian mandiri untuk memverifikasi *tail-bootstrap*, baris JSON parsial, pemendekan nama model/token, dan migrasi `config.json`. |
| **Create** | `Deploy-CustomTouchBar.ps1` | Skrip build rilis, backup `.dll` asli (`*.bak`), hot-swap `.dll` ke `C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1`, dan restart proses `TouchBar.exe` otomatis. |
| **Modify** | `DFRContentHost/Models/AppConfig.cs` | Tambah default widget `AgyUsage` pada `CreateDefault()`. |
| **Modify** | `DFRContentHost/Models/ConfigManager.cs` | Tambah injeksi migrasi `AgyUsage` pada `EnsureWidgetsList(AppConfig)`. |
| **Modify** | `DFRContentHost/ViewModels/MainViewModel.cs` | Tambah `AgyTelemetry`, `IsAgyUsageWidgetEnabled`, `ShowAgyUsageWidget` (`IsAgyUsageWidgetEnabled && IsTelemetryVisible`), wiring `ApplyConfig`, dan hapus log debug `C:\Users\Gleb\...`. |
| **Modify** | `DFRContentHost/MainView.xaml` & `MainView.xaml.cs` | Tambah kapsul tombol `AgyUsage` di `RightControlsPanel` dan event handler `OnAgyUsageClicked` untuk tap ganti mode. |
| **Modify** | `TouchBarSettings/Models/AppConfig.cs` & `TouchBarSettings/I18n.cs` | Tambah migrasi `AgyUsage` dan lokalisasi `"Widget_AgyUsage"` (`"AGY Live Usage (Model & Token)"`) agar muncul di daftar checkbox Control Center. |

---

## 6. Rincian Task Implementasi

### Task 1: Siapkan Lingkungan Build `.NET SDK` & Verifikasi Baseline Compile

**Files:**
- Modify: `TestLocator/TestLocator.csproj` (hanya jika diperlukan penyesuaian target verifikasi)

**Interfaces:**
- Produces: Kemampuan kompilasi penuh `DFRContentHost.sln` menghasilkan `DFRContentHost.dll` dan `TouchBarSettings.dll` dengan `0` error.

- [ ] **Step 1: Cek atau pasang `.NET SDK` lokal**
  Jalankan: `winget install Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements` (serta pastikan targeting pack `netcoreapp3.1` / `netcoreapp3.0` ter-restore otomatis lewat NuGet `Microsoft.NETCore.App.Ref`).
- [ ] **Step 2: Verifikasi build baseline solusi tanpa perubahan kode**
  Jalankan di root repo: `dotnet build DFRContentHost.sln -c Release`
  Ekspektasi: `Build succeeded. 0 Error(s)` dan menghasilkan `DFRContentHost\bin\Release\netcoreapp3.0\DFRContentHost.dll` serta `TouchBarSettings\bin\Release\netcoreapp3.1\TouchBarSettings.dll`.

---

### Task 2: Bangun Core Parser & Monitor `AgyTelemetryMonitor` (TDD)

**Files:**
- Create: `DFRContentHost/Interop/AgyTelemetrySnapshot.cs`
- Create: `DFRContentHost/Interop/AgyTelemetryMonitor.cs`
- Create: `TestLocator/AgyTelemetryVerifier.cs`
- Modify: `TestLocator/Program.cs`

**Interfaces:**
- Produces:
  - `public enum AgyAgentState { Standby, Idle, Thinking, RunningTool }`
  - `public sealed class AgyTelemetrySnapshot` dengan properti `AgyAgentState State`, `string RawModel`, `string ShortModel`, `long InputTokens`, `long CacheReadTokens`, `long OutputTokens`, `long TotalContextTokens`, `long SessionOutputTokens`, `int StepIndex`, `DateTime LastActivityUtc`, serta helper statis `FormatShortModel(string rawModel)` dan `FormatCompactCount(long count)`.
  - `public sealed class AgyTelemetryMonitor : IDisposable` dengan konstruktor `AgyTelemetryMonitor(string brainRootPath = null)` dan method `AgyTelemetrySnapshot PollOnce()`.

- [ ] **Step 1: Tulis unit test verifikasi di `TestLocator/AgyTelemetryVerifier.cs`**
  Uji 5 skenario spesifik:
  1. `FormatShortModel("gemini-4-carbon-high") == "G4-Carbon"`, `FormatShortModel("gemini-2.5-pro") == "G2.5-Pro"`, `FormatShortModel("claude-sonnet-4-5") == "Sonnet-4.5"`.
  2. `FormatCompactCount(950) == "950"`, `FormatCompactCount(80765) == "80.8k"`, `FormatCompactCount(1420000) == "1.42M"`.
  3. Parsing sekuens `USER_INPUT` diikuti baris JSON terpotong `{"step_index":4241,"type":"PLAN` -> status tetap `Thinking` tanpa melempar exception, lalu ketika sisa baris ditulis pada `PollOnce()` berikutnya -> status berubah ke `Idle` dengan angka token akurat.
  4. Parsing `PLANNER_RESPONSE` yang memiliki array `tool_calls` non-kosong -> status `RunningTool`.
  5. *Tail-bootstrap* pada file dummy `> 300 KB` -> hanya membaca ekor file tanpa kehilangan model dan step terakhir.
- [ ] **Step 2: Jalankan `dotnet run --project TestLocator -c Release` dan pastikan gagal sebelum implementasi**
  Ekspektasi: Gagal kompilasi/asersi karena `AgyTelemetryMonitor` belum diimplementasikan.
- [ ] **Step 3: Implementasikan `AgyTelemetrySnapshot.cs` dan `AgyTelemetryMonitor.cs`**
  Gunakan `FileStream` dengan `FileShare.ReadWrite | FileShare.Delete`, caching direktori sesi aktif selama `3 detik` (cek `LastWriteTimeUtc` subdirektori `brain\*`), *tail-bootstrap* `262144` byte (`256 KB`) saat berpindah file percakapan, dan `JsonDocument.Parse` per baris lengkap yang berakhiran `\n`.
- [ ] **Step 4: Jalankan ulang `dotnet run --project TestLocator -c Release`**
  Ekspektasi: `ALL AGY TELEMETRY TESTS PASSED (5/5)`.
- [ ] **Step 5: Commit Task 2**
  ```powershell
  git add DFRContentHost/Interop/AgyTelemetrySnapshot.cs DFRContentHost/Interop/AgyTelemetryMonitor.cs TestLocator/
  git commit -m "feat(telemetry): add incremental Antigravity transcript monitor and tests"
  ```

---

### Task 3: Integrasi Konfigurasi Widget `AgyUsage` & `TouchBarSettings` GUI

**Files:**
- Modify: `DFRContentHost/Models/AppConfig.cs`
- Modify: `DFRContentHost/Models/ConfigManager.cs`
- Modify: `TouchBarSettings/Models/AppConfig.cs`
- Modify: `TouchBarSettings/I18n.cs`
- Modify: `TestLocator/AgyTelemetryVerifier.cs`

**Interfaces:**
- Consumes: Struktur `WidgetConfigItem` yang sudah ada.
- Produces: ID widget resmi `"AgyUsage"` terdaftar di default config, migrasi config lama, dan daftar checkbox GUI `TouchBarSettings`.

- [ ] **Step 1: Tambahkan tes migrasi `EnsureWidgetsList` di `AgyTelemetryVerifier.cs`**
  Verifikasi bahwa `AppConfig` yang hanya berisi 8 widget lama (`Media`..`Power`) otomatis memiliki 9 widget termasuk `Id == "AgyUsage"` dengan `Enabled == true` setelah dimuat.
- [ ] **Step 2: Update `AppConfig.cs` & `ConfigManager.cs` di `DFRContentHost`, serta `AppConfig.cs` & `I18n.cs` di `TouchBarSettings`**
  Tambahkan `{ "Widget_AgyUsage", ("AGY Live Usage (Модель и токены)", "AGY Live Usage (Model & Tokens)") }` di `I18n.cs` dan pastikan helper migrasi menyisipkan `"AgyUsage"` sebelum `"Clock"` (`Order = 4`, menggeser urutan widget setelahnya bila belum ada).
- [ ] **Step 3: Build & jalankan tes**
  Jalankan: `dotnet build DFRContentHost.sln -c Release && dotnet run --project TestLocator -c Release`
  Ekspektasi: `0 Error(s)` dan seluruh tes lulus.
- [ ] **Step 4: Commit Task 3**
  ```powershell
  git add DFRContentHost/Models/ TouchBarSettings/Models/ TouchBarSettings/I18n.cs TestLocator/
  git commit -m "feat(settings): register AgyUsage widget with automatic config migration"
  ```

---

### Task 4: Bangun `AgyTelemetryViewModel` & Render Kapsul Interaktif di `MainView.xaml`

**Files:**
- Create: `DFRContentHost/ViewModels/AgyTelemetryViewModel.cs`
- Modify: `DFRContentHost/ViewModels/MainViewModel.cs`
- Modify: `DFRContentHost/MainView.xaml`
- Modify: `DFRContentHost/MainView.xaml.cs`

**Interfaces:**
- Consumes: `AgyTelemetryMonitor`, `AgyTelemetrySnapshot`, `ConfigManager`.
- Produces:
  - `AgyTelemetryViewModel` dengan properti `IBrush StatusDotBrush`, `double StatusDotOpacity`, `string PrimaryText`, `string SecondaryText`, `bool HasSecondaryText`, dan `void CycleDisplayMode()`.
  - Properti `MainViewModel.AgyTelemetry`, `MainViewModel.IsAgyUsageWidgetEnabled`, dan `MainViewModel.ShowAgyUsageWidget` (`IsAgyUsageWidgetEnabled && IsTelemetryVisible`).

- [ ] **Step 1: Implementasikan `AgyTelemetryViewModel.cs`**
  Jalankan polling `Task.Run(() => _monitor.PollOnce())` setiap `1000 ms` dengan guard `_isPolling` agar tidak pernah bertumpuk. Saat `State` berupa `Thinking` atau `RunningTool`, aktifkan timer ringan (`80 ms`) yang mengubah `StatusDotOpacity` secara gelombang cosinus (`0.45` s.d. `1.0`) dan memanggil `BridgeFrameBufferPlatform.TopLevel?.Invalidate(default)`; matikan timer animasi segera saat kembali ke `Idle` atau `Standby` agar CPU kembali `~0%`.
- [ ] **Step 2: Sambungkan ke `MainViewModel.cs` & bersihkan log debug warisan**
  Inisialisasi `AgyTelemetry = new AgyTelemetryViewModel()`, tambahkan `case "AgyUsage": IsAgyUsageWidgetEnabled = w.Enabled; break;` di `ApplyConfig()`, pastikan `ExpandedSliderWidth` me-refresh `ShowAgyUsageWidget`, dan hapus 5 baris `File.AppendAllText(@"C:\Users\Gleb\...")`.
- [ ] **Step 3: Tambahkan kapsul XAML di `MainView.xaml` & handler tap di `MainView.xaml.cs`**
  Tempatkan kapsul `Height="26" Background="#262629" CornerRadius="8"` tepat di kiri tombol Brightness/Volume atau di kiri kapsul Telemetry di dalam `RightControlsPanel`, terikat ke `IsVisible="{Binding ShowAgyUsageWidget}"`, dengan `<Button Click="OnAgyUsageClicked">` yang memanggil `ViewModel?.AgyTelemetry?.CycleDisplayMode()`.
- [ ] **Step 4: Verifikasi build penuh seluruh solusi**
  Jalankan: `dotnet build DFRContentHost.sln -c Release`
  Ekspektasi: `Build succeeded. 0 Warning(s) / 0 Error(s)`.
- [ ] **Step 5: Commit Task 4**
  ```powershell
  git add DFRContentHost/ViewModels/AgyTelemetryViewModel.cs DFRContentHost/ViewModels/MainViewModel.cs DFRContentHost/MainView.xaml DFRContentHost/MainView.xaml.cs
  git commit -m "feat(ui): render interactive AGY Live Usage capsule on Touch Bar"
  ```

---

### Task 5: Skrip Hot-Swap Deployment & Verifikasi Live di Hardware Touch Bar

**Files:**
- Create: `Deploy-CustomTouchBar.ps1`

**Interfaces:**
- Consumes: Binary hasil build `Release` dari Task 3 & Task 4.
- Produces: Update instan pada instalasi aktif `C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1` dengan backup aman.

- [ ] **Step 1: Buat `Deploy-CustomTouchBar.ps1` di root repo**
  Skrip menjalankan:
  1. `dotnet build DFRContentHost.sln -c Release`
  2. Menghentikan proses `TouchBar` dan `dotnet` yang berasal dari `C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1`
  3. Menyalin backup satu kali (`DFRContentHost.dll.orig`, `TouchBarSettings.dll.orig`) bila belum ada
  4. Menyalin `DFRContentHost.dll` (+ `.pdb` jika perlu) ke `HostApp_v2\` dan `TouchBarSettings.dll` ke root `TouchBar-Windows-v1.0.1\`
  5. Meluncurkan kembali `TouchBar.exe --tray` secara detached via `Invoke-CimMethod -ClassName Win32_Process -MethodName Create`
- [ ] **Step 2: Jalankan `Deploy-CustomTouchBar.ps1` dan verifikasi live**
  Ekspektasi:
  - Proses `TouchBarSettings.dll` dan `DFRContentHost.dll` berstatus `Responding = True`.
  - Kapsul `AGY Live Usage` tampil tajam di Touch Bar dengan model sesi ini (`G4-Carbon`), dot berdenyut biru saat kita mengirim chat baru, berubah hijau saat selesai, dan berganti mode (`Compact` -> `Breakdown` -> `SessionStats`) saat disentuh jari.
  - Sensor `Apple T2 Touch ID` tetap berstatus `OK`.
- [ ] **Step 3: Commit Task 5**
  ```powershell
  git add Deploy-CustomTouchBar.ps1 docs/2026-11-28-agy-touchbar-hud-plan.md
  git commit -m "chore(deploy): add one-command hot-swap deployment script and design plan"
  ```
