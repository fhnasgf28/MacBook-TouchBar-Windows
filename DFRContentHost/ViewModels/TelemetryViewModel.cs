using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using DFRContentHost.Interop;
using ReactiveUI;
using System;
using System.Globalization;
using System.Management;
using System.Threading.Tasks;

namespace DFRContentHost.ViewModels
{
    public class TelemetryViewModel : ReactiveObject
    {
        private string _timeString = DateTime.Now.ToString("HH:mm");
        public string TimeString
        {
            get => _timeString;
            set => this.RaiseAndSetIfChanged(ref _timeString, value);
        }

        private int _batteryPercent = 100;
        public int BatteryPercent
        {
            get => _batteryPercent;
            set
            {
                this.RaiseAndSetIfChanged(ref _batteryPercent, value);
                this.RaisePropertyChanged(nameof(BatteryText));
                this.RaisePropertyChanged(nameof(BatteryGlyph));
                this.RaisePropertyChanged(nameof(BatteryColor));
                if (DisplayMode == 2)
                {
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryText));
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryBrush));
                }
            }
        }

        public string BatteryText => $"{BatteryPercent}%";

        private bool _isBatteryPresent = false;
        public bool IsBatteryPresent
        {
            get => _isBatteryPresent;
            set => this.RaiseAndSetIfChanged(ref _isBatteryPresent, value);
        }

        private bool _isCharging = false;
        public bool IsCharging
        {
            get => _isCharging;
            set
            {
                this.RaiseAndSetIfChanged(ref _isCharging, value);
                this.RaisePropertyChanged(nameof(BatteryGlyph));
                this.RaisePropertyChanged(nameof(BatteryColor));
                if (DisplayMode == 2)
                {
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryText));
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryBrush));
                }
            }
        }

        private static readonly IBrush BrushGreen = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushRed = new SolidColorBrush(Color.Parse("#FF453A"));
        private static readonly IBrush BrushNormal = new SolidColorBrush(Color.Parse("#AEAEB2"));
        private static readonly IBrush BrushCyan = new SolidColorBrush(Color.Parse("#64D2FF"));
        private static readonly IBrush BrushAmber = new SolidColorBrush(Color.Parse("#FF9F0A"));

        public IBrush BatteryColor
        {
            get
            {
                if (IsCharging) return BrushGreen;
                if (BatteryPercent <= 20) return BrushRed;
                return BrushNormal;
            }
        }

        public string BatteryGlyph
        {
            get
            {
                if (IsCharging) return "\uEBB5"; // Battery Charging
                if (BatteryPercent >= 90) return "\uEBAA"; // Battery 10
                if (BatteryPercent >= 80) return "\uEBA9";
                if (BatteryPercent >= 70) return "\uEBA8";
                if (BatteryPercent >= 60) return "\uEBA7";
                if (BatteryPercent >= 50) return "\uEBA6";
                if (BatteryPercent >= 40) return "\uEBA5";
                if (BatteryPercent >= 30) return "\uEBA4";
                if (BatteryPercent >= 20) return "\uEBA3";
                if (BatteryPercent >= 10) return "\uEBA2";
                return "\uEBA0"; // Battery empty
            }
        }

        private int _cpuTemp = 0;
        public int CpuTemp
        {
            get => _cpuTemp;
            set
            {
                this.RaiseAndSetIfChanged(ref _cpuTemp, value);
                this.RaisePropertyChanged(nameof(CpuTempText));
            }
        }

        public string CpuTempText => $"{CpuTemp}\u00B0";

        private bool _isCpuTempAvailable = false;
        public bool IsCpuTempAvailable
        {
            get => _isCpuTempAvailable;
            set => this.RaiseAndSetIfChanged(ref _isCpuTempAvailable, value);
        }

        // 4-Mode Extended System Telemetry (0 = Battery/Temp, 1 = CPU/RAM, 2 = Disk/Batt, 3 = Net Speed/IP)
        private int _displayMode = 0;
        public int DisplayMode
        {
            get => _displayMode;
            private set
            {
                if (_displayMode != value)
                {
                    this.RaiseAndSetIfChanged(ref _displayMode, value);
                    this.RaisePropertyChanged(nameof(IsDefaultTelemetryMode));
                    this.RaisePropertyChanged(nameof(IsExtendedTelemetryMode));
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryText));
                    this.RaisePropertyChanged(nameof(ExtendedTelemetryBrush));
                }
            }
        }

        public bool IsDefaultTelemetryMode => DisplayMode == 0;
        public bool IsExtendedTelemetryMode => DisplayMode != 0;

        private int _cpuLoadPercent = 0;
        private double _ramUsedGb = 0.0;
        private double _ramTotalGb = 0.0;
        private double _diskFreeGb = 0.0;
        private double _rxBytesPerSec = 0.0;
        private double _txBytesPerSec = 0.0;
        private string _localIp = "Offline";
        private int _batteryLifeSeconds = -1;

        public string ExtendedTelemetryText
        {
            get
            {
                switch (DisplayMode)
                {
                    case 1:
                        if (_ramTotalGb > 0.1)
                        {
                            return string.Format(
                                CultureInfo.InvariantCulture,
                                "CPU {0}% \u00B7 RAM {1:0.0}/{2:0}G",
                                _cpuLoadPercent,
                                _ramUsedGb,
                                Math.Round(_ramTotalGb));
                        }
                        return string.Format(CultureInfo.InvariantCulture, "CPU {0}%", _cpuLoadPercent);
                    case 2:
                        string battSuffix;
                        if (IsCharging)
                        {
                            battSuffix = "AC";
                        }
                        else if (_batteryLifeSeconds > 60 && _batteryLifeSeconds < 259200)
                        {
                            int hrs = _batteryLifeSeconds / 3600;
                            int mins = (_batteryLifeSeconds % 3600) / 60;
                            battSuffix = string.Format(CultureInfo.InvariantCulture, "{0}h{1:D2}m", hrs, mins);
                        }
                        else
                        {
                            battSuffix = "Batt";
                        }
                        return string.Format(
                            CultureInfo.InvariantCulture,
                            "C: {0:0}G \u00B7 {1}% {2}",
                            Math.Round(_diskFreeGb),
                            BatteryPercent,
                            battSuffix);
                    case 3:
                        string ip = string.IsNullOrWhiteSpace(_localIp) ? "Offline" : _localIp;
                        return string.Format(
                            CultureInfo.InvariantCulture,
                            "\u2193 {0} \u2191 {1} \u00B7 {2}",
                            SystemMetricsHelper.FormatRate(_rxBytesPerSec),
                            SystemMetricsHelper.FormatRate(_txBytesPerSec),
                            ip);
                    default:
                        return string.Empty;
                }
            }
        }

        public IBrush ExtendedTelemetryBrush
        {
            get
            {
                switch (DisplayMode)
                {
                    case 1:
                        return _cpuLoadPercent >= 85 ? BrushRed : BrushCyan;
                    case 2:
                        if ((!IsCharging && BatteryPercent <= 20) || (_diskFreeGb > 0.1 && _diskFreeGb < 10.0))
                        {
                            return BrushRed;
                        }
                        return IsCharging ? BrushGreen : BrushAmber;
                    case 3:
                        return string.Equals(_localIp, "Offline", StringComparison.OrdinalIgnoreCase) ? BrushNormal : BrushGreen;
                    default:
                        return BrushNormal;
                }
            }
        }

        public void ApplyExtendedMetrics(
            int cpuLoadPercent,
            double ramUsedGb,
            double ramTotalGb,
            double diskFreeGb,
            double rxBytesPerSec,
            double txBytesPerSec,
            string localIp,
            int batteryPercent,
            bool isCharging,
            int batteryLifeSeconds)
        {
            _cpuLoadPercent = cpuLoadPercent;
            _ramUsedGb = ramUsedGb;
            _ramTotalGb = ramTotalGb;
            _diskFreeGb = diskFreeGb;
            _rxBytesPerSec = rxBytesPerSec;
            _txBytesPerSec = txBytesPerSec;
            _localIp = string.IsNullOrWhiteSpace(localIp) ? "Offline" : localIp;
            _batteryLifeSeconds = batteryLifeSeconds;
            BatteryPercent = batteryPercent;
            IsCharging = isCharging;
            this.RaisePropertyChanged(nameof(ExtendedTelemetryText));
            this.RaisePropertyChanged(nameof(ExtendedTelemetryBrush));
        }

        public void CycleDisplayMode()
        {
            DisplayMode = (DisplayMode + 1) % 4;
            if (_timersEnabled && DisplayMode > 0)
            {
                UpdateMetricsAsync();
            }
            try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
        }

        private static readonly CpuTemperatureMonitor s_cpuMonitor = new CpuTemperatureMonitor();
        private readonly SystemMetricsHelper _sysMetrics = new SystemMetricsHelper();
        private readonly bool _timersEnabled;
        private DispatcherTimer _timer;
        private bool _isUpdating = false;
        private bool _hasInitialBaseline = false;

        public static void Shutdown()
        {
            try
            {
                s_cpuMonitor?.Dispose();
            }
            catch { }
        }

        public TelemetryViewModel(bool startTimers = true)
        {
            _timersEnabled = startTimers;
            if (!_timersEnabled) return;

            UpdateMetricsSync();

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2000)
            };
            _timer.Tick += (s, e) => UpdateMetricsAsync();
            _timer.Start();

            // Trigger immediate background update on startup so temperature and battery status are available immediately
            UpdateMetricsAsync();
        }

        private void UpdateMetricsSync()
        {
            TimeString = DateTime.Now.ToString("HH:mm");

            if (NativeMethods.GetSystemPowerStatus(out var sps))
            {
                if (sps.BatteryFlag != 128 && sps.BatteryLifePercent <= 100)
                {
                    IsBatteryPresent = true;
                    BatteryPercent = sps.BatteryLifePercent;
                    IsCharging = (sps.ACLineStatus == 1) || ((sps.BatteryFlag & 8) != 0);
                    _batteryLifeSeconds = (sps.BatteryLifeTime != uint.MaxValue && sps.BatteryLifeTime <= int.MaxValue)
                        ? (int)sps.BatteryLifeTime
                        : -1;
                }
                else
                {
                    IsBatteryPresent = false;
                }
            }
        }

        private void UpdateMetricsAsync()
        {
            if (_isUpdating || DfrDisplayPipeline.IsScreenSleeping) return;
            _isUpdating = true;

            string time = DateTime.Now.ToString("HH:mm");
            bool sampleExtended = DisplayMode > 0 || !_hasInitialBaseline;

            Task.Run(() =>
            {
                bool hasBattery = false;
                int battPct = 100;
                bool charging = false;
                int battLifeSec = -1;

                try
                {
                    if (NativeMethods.GetSystemPowerStatus(out var sps))
                    {
                        if (sps.BatteryFlag != 128 && sps.BatteryLifePercent <= 100)
                        {
                            hasBattery = true;
                            battPct = sps.BatteryLifePercent;
                            charging = (sps.ACLineStatus == 1) || ((sps.BatteryFlag & 8) != 0);
                            if (sps.BatteryLifeTime != uint.MaxValue && sps.BatteryLifeTime <= int.MaxValue)
                            {
                                battLifeSec = (int)sps.BatteryLifeTime;
                            }
                        }
                    }
                }
                catch { }

                // Read CPU DTS temperature asynchronously via LibreHardwareMonitorLib without blocking UI or SMC
                int? tempVal = null;
                try
                {
                    tempVal = s_cpuMonitor.GetCpuTemperature();
                }
                catch { }

                SystemMetricsSnapshot extSnap = null;
                if (sampleExtended)
                {
                    try
                    {
                        extSnap = _sysMetrics.Sample();
                        _hasInitialBaseline = true;
                    }
                    catch { }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        TimeString = time;
                        IsBatteryPresent = hasBattery;
                        _batteryLifeSeconds = battLifeSec;
                        if (hasBattery)
                        {
                            BatteryPercent = battPct;
                            IsCharging = charging;
                        }
                        
                        if (tempVal.HasValue && tempVal.Value >= 15 && tempVal.Value <= 115)
                        {
                            if (CpuTemp != tempVal.Value)
                            {
                                CpuTemp = tempVal.Value;
                            }
                            if (!IsCpuTempAvailable)
                            {
                                IsCpuTempAvailable = true;
                            }
                        }
                        else
                        {
                            if (IsCpuTempAvailable)
                            {
                                IsCpuTempAvailable = false;
                            }
                        }

                        if (extSnap != null)
                        {
                            _cpuLoadPercent = extSnap.CpuLoadPercent;
                            _ramUsedGb = extSnap.RamUsedGb;
                            _ramTotalGb = extSnap.RamTotalGb;
                            _diskFreeGb = extSnap.DiskFreeGb;
                            _rxBytesPerSec = extSnap.RxBytesPerSec;
                            _txBytesPerSec = extSnap.TxBytesPerSec;
                            _localIp = extSnap.LocalIp;

                            if (DisplayMode > 0)
                            {
                                this.RaisePropertyChanged(nameof(ExtendedTelemetryText));
                                this.RaisePropertyChanged(nameof(ExtendedTelemetryBrush));
                                try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
                            }
                        }
                    }
                    finally
                    {
                        _isUpdating = false;
                    }
                });
            });
        }
    }
}
