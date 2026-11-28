using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Avalonia.Threading;

namespace DFRContentHost.Models
{
    public sealed class ConfigManager
    {
        private static readonly Lazy<ConfigManager> _lazy = new Lazy<ConfigManager>(() => new ConfigManager());
        public static ConfigManager Instance => _lazy.Value;

        private AppConfig _current;
        private readonly object _lock = new object();
        private FileSystemWatcher _watcher;
        private Timer _debounceTimer;
        private string _configFilePath;

        public event Action<AppConfig> ConfigChanged;

        public AppConfig Current
        {
            get
            {
                lock (_lock)
                {
                    return _current ?? (_current = AppConfig.CreateDefault());
                }
            }
            private set
            {
                lock (_lock)
                {
                    _current = value;
                }
            }
        }

        public string ConfigPath => _configFilePath;

        private ConfigManager()
        {
            InitializePath();
            Load();
            SetupWatcher();
        }

        private void InitializePath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string parentConfig = Path.Combine(baseDir, "..", "config.json");
            if (File.Exists(parentConfig))
            {
                _configFilePath = Path.GetFullPath(parentConfig);
            }
            else if (File.Exists(Path.Combine(baseDir, "config.json")))
            {
                _configFilePath = Path.Combine(baseDir, "config.json");
            }
            else
            {
                _configFilePath = Path.GetFullPath(parentConfig);
            }
        }

        public void Load()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    string json = File.ReadAllText(_configFilePath);
                    var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json, opts);
                    if (loaded != null)
                    {
                        EnsureWidgetsList(loaded);
                        Current = loaded;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config_err.log"),
                        $"[{DateTime.Now}] Load error: {ex}\n");
                }
                catch { }
            }

            // If file doesn't exist or failed to load, initialize default and save
            Current = AppConfig.CreateDefault();
            Save(Current);
        }

        public static void EnsureWidgetsList(AppConfig config)
        {
            if (config == null) return;
            if (config.Widgets == null || config.Widgets.Count == 0)
            {
                config.Widgets = AppConfig.CreateDefault().Widgets;
                return;
            }

            bool hasAgy = config.Widgets.Exists(w => string.Equals(w.Id, "AgyUsage", StringComparison.OrdinalIgnoreCase));
            if (!hasAgy)
            {
                var clockItem = config.Widgets.Find(w => string.Equals(w.Id, "Clock", StringComparison.OrdinalIgnoreCase));
                int insertOrder = clockItem != null ? clockItem.Order : 4;
                foreach (var w in config.Widgets)
                {
                    if (w.Order >= insertOrder)
                    {
                        w.Order++;
                    }
                }

                int insertIdx = Math.Max(0, Math.Min(insertOrder, config.Widgets.Count));
                config.Widgets.Insert(insertIdx, new WidgetConfigItem
                {
                    Id = "AgyUsage",
                    Name = "AGY Live Usage (Model & Tokens)",
                    Enabled = true,
                    Order = insertOrder
                });
            }

            bool hasAmbient = config.Widgets.Exists(w => string.Equals(w.Id, "AmbientBar", StringComparison.OrdinalIgnoreCase));
            if (!hasAmbient)
            {
                int maxOrder = 0;
                foreach (var w in config.Widgets)
                {
                    if (w.Order >= maxOrder) maxOrder = w.Order + 1;
                }
                config.Widgets.Add(new WidgetConfigItem
                {
                    Id = "AmbientBar",
                    Name = "Ambient Progress Bar (2px Focus)",
                    Enabled = true,
                    Order = maxOrder
                });
            }

            bool hasAskGemini = config.Widgets.Exists(w => string.Equals(w.Id, "AskGemini", StringComparison.OrdinalIgnoreCase));
            if (!hasAskGemini)
            {
                int maxOrder = 0;
                foreach (var w in config.Widgets)
                {
                    if (w.Order >= maxOrder) maxOrder = w.Order + 1;
                }
                config.Widgets.Add(new WidgetConfigItem
                {
                    Id = "AskGemini",
                    Name = "Ask Gemini (Clipboard Ticker)",
                    Enabled = true,
                    Order = maxOrder
                });
            }

            bool hasLyrics = config.Widgets.Exists(w => string.Equals(w.Id, "LiveLyrics", StringComparison.OrdinalIgnoreCase));
            if (!hasLyrics)
            {
                int maxOrder = 0;
                foreach (var w in config.Widgets)
                {
                    if (w.Order >= maxOrder) maxOrder = w.Order + 1;
                }
                config.Widgets.Add(new WidgetConfigItem
                {
                    Id = "LiveLyrics",
                    Name = "Live Karaoke Lyrics (YT / Spotify)",
                    Enabled = true,
                    Order = maxOrder
                });
            }

            AppendMissingWidget(config, "QuickScreenshot", "Quick Screenshot (Snip / Full)");
            AppendMissingWidget(config, "KeepAwake", "Keep-Awake / Caffeinate Toggle");
        }

        private static void AppendMissingWidget(AppConfig config, string id, string name)
        {
            if (config.Widgets.Exists(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            int maxOrder = 0;
            foreach (var w in config.Widgets)
            {
                if (w.Order >= maxOrder) maxOrder = w.Order + 1;
            }
            config.Widgets.Add(new WidgetConfigItem
            {
                Id = id,
                Name = name,
                Enabled = true,
                Order = maxOrder
            });
        }

        public void Save(AppConfig config)
        {
            lock (_lock)
            {
                try
                {
                    if (_watcher != null) _watcher.EnableRaisingEvents = false;

                    var opts = new JsonSerializerOptions { WriteIndented = true };
                    string json = JsonSerializer.Serialize(config, opts);
                    File.WriteAllText(_configFilePath, json);

                    Current = config;
                }
                catch (Exception ex)
                {
                    try
                    {
                        File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config_err.log"),
                            $"[{DateTime.Now}] Save error: {ex}\n");
                    }
                    catch { }
                }
                finally
                {
                    if (_watcher != null) _watcher.EnableRaisingEvents = true;
                }
            }
        }

        private void SetupWatcher()
        {
            try
            {
                string dir = Path.GetDirectoryName(_configFilePath);
                string file = Path.GetFileName(_configFilePath);

                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    _watcher = new FileSystemWatcher(dir, file)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                        EnableRaisingEvents = true
                    };

                    _watcher.Changed += OnConfigFileChanged;
                    _watcher.Created += OnConfigFileChanged;
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config_err.log"),
                        $"[{DateTime.Now}] Watcher setup error: {ex}\n");
                }
                catch { }
            }
        }

        private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
        {
            // Debounce rapid writes
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(_ =>
            {
                try
                {
                    // Allow brief file release
                    Thread.Sleep(50);
                    ReloadAndNotify();
                }
                catch { }
            }, null, 100, Timeout.Infinite);
        }

        public void ReloadAndNotify()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    // Retry loop to ensure file handle is freed by writer
                    string json = null;
                    for (int retry = 0; retry < 5; retry++)
                    {
                        try
                        {
                            using var fs = new FileStream(_configFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            using var reader = new StreamReader(fs);
                            json = reader.ReadToEnd();
                            break;
                        }
                        catch (IOException)
                        {
                            Thread.Sleep(40);
                        }
                    }

                    if (!string.IsNullOrEmpty(json))
                    {
                        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        var updated = JsonSerializer.Deserialize<AppConfig>(json, opts);
                        if (updated != null)
                        {
                            EnsureWidgetsList(updated);
                            Current = updated;

                            // Post notification to UI thread
                            Dispatcher.UIThread.Post(() =>
                            {
                                try
                                {
                                    ConfigChanged?.Invoke(Current);
                                }
                                catch { }
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config_err.log"),
                        $"[{DateTime.Now}] Reload error: {ex}\n");
                }
                catch { }
            }
        }
    }
}
