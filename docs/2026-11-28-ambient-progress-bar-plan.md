# Spesifikasi & Rencana Implementasi: Ambient Progress Bar 2 Piksel (Opsi B)

**Goal:** Menambahkan garis cahaya tipis **2 piksel fisik OLED** (`Height="1"` logis pada skala Retina `2x`) di bibir paling bawah MacBook Touch Bar sebagai penanda waktu fokus dan pengingat istirahat mata yang tenang, dikontrol lewat sentuhan pada kapsul Jam (`Clock`) serta terintegrasi dengan **Touch Bar Control Center**.

**Tech Stack:** C# (`DFRContentHost` `netcoreapp3.0`, `TouchBarSettings` `netcoreapp3.1`), Avalonia XAML, ReactiveUI.

---

## 1. Perilaku & Interaksi (Opsi B: Murni Timer Fokus Tenang)

1. **Geometri Tanpa Makan Ruang Tombol:**
   - Ditempatkan di baris dasar `MainView.xaml` (`VerticalAlignment="Bottom"`, `Height="1"`, `IsHitTestVisible="False"`), memanfaatkan margin hitam `2 px` di bawah kapsul tombol `26 px`.
   - Latar belakang `Transparent` sehingga piksel yang belum terisi benar-benar mati (`#000000`, aman dari *burn-in* OLED).
2. **Gradasi Warna Progres Tenang:**
   - `0% s.d. < 65%`: Hijau/Teal teduh (`#30D158`)
   - `65% s.d. < 90%`: Biru tenang (`#0A84FF`)
   - `90% s.d. < 100%`: Amber hangat (`#FF9F0A`)
   - **Saat Mencapai `100%` (Fase `Rehat` selama `8 detik`):** Garis penuh berwarna `#64D2FF` berdenyut halus (`Opacity 0.25..1.0`) dan teks Jam menampilkan `"Rehat"` selama 8 detik, lalu otomatis mereset ke `0%` untuk siklus fokus berikutnya.
3. **Kontrol Cerdas 2-Tahap Lewat Tap Kapsul Jam (`HH:mm`):**
   - **Tap Pertama (Mode Intip / Peek `3 detik`):** Tanpa mereset progres yang sedang berjalan, teks Jam berganti sementara selama `3 detik` menampilkan preset dan sisa waktu (misal `25m · -18m`), lalu kembali ke `HH:mm`.
   - **Tap Kedua Saat Masih Mode Intip (`< 3 detik`):** Mengganti preset berurutan:
     - `25m` (`25m Focus`, default Pomodoro) -> `60m` (`60m Focus`, ngoding malam) -> `Off` (`Focus Off`, garis mati total) -> kembali ke `25m`.
   - Pilihan preset disimpan ke `config.json` (`AmbientBarPreset`) agar tetap diingat saat Touch Bar di-restart.
4. **Integrasi Control Center:**
   - Terdaftar sebagai widget `Id = "AmbientBar"` (`"Ambient Progress Bar (2px Focus)"`) dengan migrasi otomatis pada `config.json` lama.

---

## 2. Daftar File

- **Create:** `DFRContentHost/ViewModels/AmbientProgressViewModel.cs`
- **Modify:** `DFRContentHost/Models/AppConfig.cs`, `DFRContentHost/Models/ConfigManager.cs`
- **Modify:** `TouchBarSettings/Models/AppConfig.cs`, `TouchBarSettings/I18n.cs`
- **Modify:** `DFRContentHost/ViewModels/MainViewModel.cs`, `DFRContentHost/Program.cs`
- **Modify:** `DFRContentHost/MainView.xaml`, `DFRContentHost/MainView.xaml.cs`
- **Modify:** `TestLocator/AgyTelemetryVerifier.cs`
