# Spesifikasi & Rencana Implementasi: Touch Bar "✦ Ask Gemini" Instant Ticker

**Goal:** Menambahkan tombol manual **`✦` Ask Gemini** (`AskGemini`) pada MacBook Touch Bar yang hanya membaca teks clipboard ketika tombol disentuh pengguna, mengirimkannya ke model cepat `Gemini 3.8 Flash (Low)` via CLI resmi lokal (`~/.gemini/bin/agy.exe`), dan menampilkan jawabannya sebagai *smooth ticker* langsung di layar Touch Bar.

---

## 1. Kontrak Privasi & UX

1. **100% Manual Trigger (Nol Pemantauan Clipboard Background):**
   - Menekan `Ctrl + C` di Windows **tidak pernah** memicu pembacaan clipboard atau pemanggilan AI.
   - Tidak ada `AddClipboardFormatListener` maupun polling clipboard. Fungsi `Win32ClipboardHelper.GetText()` hanya dieksekusi di dalam klik tombol `OnAskGeminiClicked`.
2. **Alur Sentuh di Touch Bar:**
   - **Tap Tombol `✦` (di sebelah kapsul AGY):**
     - Bila clipboard kosong: menampilkan pesan singkat `"Clipboard kosong · Ctrl+C teks dulu"` selama `3.5 detik` tanpa memanggil AI.
     - Bila ada teks (dipotong aman maksimal `2500` karakter): area kiri Touch Bar beralih mulus ke **Gemini Ticker Strip** bertuliskan `"✦ Gemini berpikir..."` dengan indikator ungu-biru berdenyut.
   - **Saat Jawaban Tiba (`~3 s.d. 6 detik`):**
     - Jawaban satu kalimat padat Bahasa Indonesia tampil tajam di Touch Bar; bila teks lebih panjang dari ruang panel kiri, teks otomatis berjalan halus (`60 FPS` *smooth marquee*).
     - **Tap Teks Jawaban / Tombol `Salin`:** Menyalin jawaban Gemini ke clipboard dan menampilkan konfirmasi hijau `"✓ Tersalin!"` selama `1.8 detik`.
     - **Tap Tombol `✕` (atau Tap `✦` lagi):** Menutup ticker seketika (sekaligus membatalkan proses `agy.exe` bila masih berjalan) dan mengembalikan tampilan Dock/Media normal. Auto-dismiss setelah `45 detik`.
3. **Engine AI Lokal Tanpa Konfigurasi API Key Tambahan:**
   - Memakai autentikasi akun Antigravity yang sudah aktif lewat `~/.gemini/bin/agy.exe --model "Gemini 3.8 Flash (Low)" --disable-slash-commands --print-timeout 35s -p ...` dengan instruksi eksplisit tanpa pemanggilan tool agar respons cepat dan aman.

---

## 2. Pemetaan File

- **Create:** `DFRContentHost/Interop/Win32ClipboardHelper.cs` (baca/tulis `CF_UNICODETEXT` murni Win32 tanpa ketergantungan thread STA WinForms)
- **Create:** `DFRContentHost/Interop/GeminiCliClient.cs` (wrapper async `agy.exe` dengan `CancellationToken`, pembatas `2500` karakter, dan pembersih output satu baris)
- **Create:** `DFRContentHost/ViewModels/AskGeminiViewModel.cs` (state machine `Hidden` / `Thinking` / `ShowingAnswer` / `Copied`, kalkulasi *smooth marquee*, auto-dismiss, dan pembatalan proses)
- **Modify:** `DFRContentHost/Models/AppConfig.cs`, `DFRContentHost/Models/ConfigManager.cs`
- **Modify:** `TouchBarSettings/Models/AppConfig.cs`, `TouchBarSettings/I18n.cs`
- **Modify:** `DFRContentHost/ViewModels/MainViewModel.cs`, `DFRContentHost/Program.cs`
- **Modify:** `DFRContentHost/MainView.xaml`, `DFRContentHost/MainView.xaml.cs`
- **Modify:** `TestLocator/AgyTelemetryVerifier.cs`, `README.md`
