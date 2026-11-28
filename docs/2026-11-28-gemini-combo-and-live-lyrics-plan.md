# Spesifikasi & Rencana Implementasi: Kombo Gemini Tap+Long-Press & Live Synced Lyrics (YouTube / Spotify)

**Goal:** Memperkaya Touch Bar dengan dua peningkatan terpadu: (1) kombo **Tap Singkat** (clipboard ticker) + **Long-Press `0.45 detik`** / tombol **`App`** untuk langsung memanggil aplikasi resmi **Google Gemini Desktop** (`Alt + Space` / `Gemini.exe`), serta (2) **Live Synced Karaoke Lyrics** untuk YouTube, YouTube Music, dan Spotify berbasis SMTC + LRCLIB dengan cache lokal.

---

## 1. Fitur A: Kombo Gemini Tap + Long-Press & Tombol `[App]`

- **Tap Singkat (`< 450 ms`) pada Tombol Bintang Gemini:** Tetap membaca clipboard secara manual saat ditekan lalu menampilkan jawaban 1 kalimat padat di ticker Touch Bar (`Gemini 3.8 Flash (Low)`).
- **Tahan Sebentar (`>= 450 ms`, *Long-Press*) pada Tombol Bintang Gemini:**
  - Langsung memicu **`Alt + Space`** via Win32 `SendInput` saat daemon `GeminiAppLauncher` aktif untuk memunculkan *Mini-Chat Overlay* **Google Gemini Desktop**.
  - Bila daemon tidak aktif, otomatis membuka `%LOCALAPPDATA%\Google\Gemini\Gemini.exe`.
  - Menampilkan *flash* sorotan cyan pada border tombol sebagai umpan balik visual bahwa *Long-Press* terpicu.
- **Tombol `[App]` di Ticker:** Ditempatkan di samping tombol `[Salin]` agar setelah membaca ringkasan di Touch Bar, pengguna bisa langsung membuka aplikasi **Google Gemini Desktop** dengan 1 sentuhan.

---

## 2. Fitur B: Live Synced Karaoke Lyrics (YouTube, YT Music, & Spotify)

- **Pembersih Judul Pintar (`SyncedLyricsService.CleanTrackQuery`):**
  - Menghapus suffix channel YouTube (`- Topic`, `VEVO`, `Official`) dan tag video (`(Official Music Video)`, `(Lyrics)`, `[MV]`, `(Audio)`, `(4K)`, `| ...`).
  - Memisahkan pola judul YouTube `"Artis - Judul Lagu"` secara otomatis agar pencarian LRCLIB akurat.
- **Parser `.lrc` & Sinkronisasi Real-Time:**
  - Mendukung timestamp tunggal maupun ganda (`[00:12.00][01:05.50] Chorus`), mencari baris aktif dengan *binary search* + *visual lead* `+150 ms`.
  - Memilih hasil LRCLIB dengan selisih durasi terkecil terhadap durasi SMTC.
  - Menyimpan hasil ke cache disk lokal (`%LOCALAPPDATA%\MacBookTouchBar\lyrics_cache\`) agar pemutaran ulang nol permintaan jaringan.
- **Tampilan Karaoke 2 Baris + Animasi *Slide-Up* 60 FPS:**
  - Tombol vektor SVG mikrofon/nada (`26x26`) di Media Strip untuk mengaktifkan/menonaktifkan mode lirik (menyala merah muda `#FA243C` saat aktif).
  - Saat aktif, area judul + scrubber berganti menjadi panel lirik lebar (`285 px`): baris utama putih terang (`11 pt` SemiBold, animasi geser naik `180 ms` tiap pergantian bait) dan baris berikutnya abu halus (`8.5 pt`) di bawahnya.
  - Terdaftar sebagai widget `Id = "LiveLyrics"` (`"Live Karaoke Lyrics (YT / Spotify)"`) di `config.json` dan **Touch Bar Control Center**.

---

## 3. Pemetaan File

- **Create:** `DFRContentHost/Interop/SyncedLyricsService.cs`
- **Create:** `DFRContentHost/ViewModels/LiveLyricsViewModel.cs`
- **Modify:** `DFRContentHost/Interop/KeyboardInputHelper.cs`, `DFRContentHost/ViewModels/AskGeminiViewModel.cs`
- **Modify:** `DFRContentHost/Models/AppConfig.cs`, `DFRContentHost/Models/ConfigManager.cs`
- **Modify:** `TouchBarSettings/Models/AppConfig.cs`, `TouchBarSettings/I18n.cs`
- **Modify:** `DFRContentHost/ViewModels/MainViewModel.cs`, `DFRContentHost/MainView.xaml`, `DFRContentHost/MainView.xaml.cs`, `DFRContentHost/Program.cs`
- **Modify:** `TestLocator/AgyTelemetryVerifier.cs`, `README.md`
