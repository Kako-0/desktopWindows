using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using DepthClockWin.App;
using DepthClockWin.Core;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Native;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DepthClockWin.Settings;

/// <summary>
/// Janela de configurações (F3-50): prévia dos presets, cor do texto, monitor, iniciar com o Windows,
/// limpar o cache de máscaras, versão e pasta de dados. Tudo passa pelo <see cref="AppController"/> e
/// volta pelo <see cref="AppController.SettingsChanged"/>, então a bandeja e a janela ficam sempre
/// iguais (F3-51). Só roda na thread do WinUI.
/// </summary>
internal sealed class SettingsWindow
{
    private readonly AppController _controller;
    private readonly AppPaths _paths;
    private readonly ILog _log;
    private readonly DispatcherQueue _dispatcher;
    private readonly Window _window;
    private readonly List<RadioButton> _presetButtons = [];
    private readonly RadioButtons _colors = new();
    private readonly ComboBox _monitors = new() { MinWidth = 360 };
    private readonly ToggleSwitch _startup = new();
    private readonly Button _clearCache = new() { Content = "Limpar cache de máscaras" };
    private readonly TextBlock _clearStatus = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
    private IReadOnlyList<DisplayMonitor> _monitorList = [];
    private bool _syncing;

    public SettingsWindow(AppController controller, AppPaths paths, ILog log)
    {
        _controller = controller;
        _paths = paths;
        _log = log;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _window = new Window
        {
            Title = "DepthClockWin — Configurações",
            SystemBackdrop = new MicaBackdrop(),
            Content = BuildContent(),
        };
        _window.Closed += (_, _) =>
        {
            _controller.SettingsChanged -= OnSettingsChanged;
            _controller.FrameChanged -= OnFrameChanged;
            Closed?.Invoke();
        };
        _window.Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                Sync(_controller.Settings, refreshMonitors: true); // monitores podem ter mudado
            }
        };

        _controller.SettingsChanged += OnSettingsChanged;
        _controller.FrameChanged += OnFrameChanged; // F3-32: outro wallpaper pode ter outro preset
        Sync(_controller.Settings, refreshMonitors: true);
        Resize(880, 780);
    }

    public event Action? Closed;

    public void Activate() => _window.Activate();

    public void Close() => _window.Close();

    // ---------------- Montagem ----------------

    private UIElement BuildContent()
    {
        var root = new StackPanel { Spacing = 8, Padding = new Thickness(32, 24, 32, 32) };
        root.Children.Add(new TextBlock { Text = "Configurações", Style = Style("TitleTextBlockStyle"), Margin = new Thickness(0, 0, 0, 12) });

        // Estilo (F3-30): uma prévia por preset.
        root.Children.Add(Header("Estilo"));
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var preset in ClockPresets.All)
        {
            var button = new RadioButton
            {
                GroupName = "preset",
                Tag = preset.Id,
                Content = PresetPreview(preset),
                VerticalAlignment = VerticalAlignment.Top,
                VerticalContentAlignment = VerticalAlignment.Top,
            };
            button.Checked += (_, _) =>
            {
                if (!_syncing && _controller.CurrentPresetId != preset.Id)
                {
                    _controller.SetPreset(preset.Id);
                }
            };
            _presetButtons.Add(button);
            presets.Children.Add(button);
        }

        root.Children.Add(new ScrollViewer
        {
            Content = presets,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 0, 12),
        });

        // Cor do texto (F3-33).
        root.Children.Add(Header("Cor do texto"));
        _colors.Items.Add("Automática");
        _colors.Items.Add("Clara");
        _colors.Items.Add("Escura");
        _colors.MaxColumns = 3;
        _colors.SelectionChanged += (_, _) =>
        {
            // O RadioButtons avisa a seleção depois da sincronização: só grava se o valor mudou de fato.
            if (!_syncing && _colors.SelectedIndex >= 0 && (TextColorMode)_colors.SelectedIndex != _controller.Settings.TextColor)
            {
                _controller.SetTextColor((TextColorMode)_colors.SelectedIndex);
            }
        };
        root.Children.Add(_colors);
        root.Children.Add(Note("Antes da sugestão automática (Fase 4), \"Automática\" usa o texto claro."));

        // Monitor (F3-40/F3-41).
        root.Children.Add(Header("Monitor"));
        _monitors.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _monitors.SelectedIndex is var i and >= 0 && i < _monitorList.Count)
            {
                var settings = _controller.Settings;
                var monitor = _monitorList[i];
                if (!ReferenceEquals(monitor, DisplayMonitors.ResolveTarget(_monitorList, settings.MonitorDevicePath)))
                {
                    _controller.SetMonitor(string.IsNullOrEmpty(monitor.DevicePath) ? null : monitor.DevicePath);
                }
            }
        };
        root.Children.Add(_monitors);

        // Iniciar com o Windows (F1-42).
        root.Children.Add(Header("Inicialização"));
        _startup.Header = "Iniciar com o Windows";
        _startup.Toggled += (_, _) =>
        {
            if (!_syncing && _startup.IsOn != _controller.StartWithWindows)
            {
                _controller.SetStartWithWindows(_startup.IsOn);
                Sync(_controller.Settings); // o registro é o que vale; desfaz se não deu para gravar
            }
        };
        root.Children.Add(_startup);

        // Cache (F3-50).
        root.Children.Add(Header("Cache de máscaras"));
        _clearCache.Click += (_, _) => ClearCache();
        var cacheRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        cacheRow.Children.Add(_clearCache);
        cacheRow.Children.Add(_clearStatus);
        root.Children.Add(cacheRow);
        root.Children.Add(Note("Apaga as máscaras salvas; o wallpaper atual é recalculado em seguida."));

        // Sobre.
        root.Children.Add(Header("Sobre"));
        root.Children.Add(new TextBlock { Text = $"Versão {Version()}", IsTextSelectionEnabled = true });
        var folderRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        folderRow.Children.Add(new TextBlock
        {
            Text = $"Pasta de dados: {_paths.DataRoot}",
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });
        var open = new HyperlinkButton { Content = "Abrir" };
        open.Click += (_, _) => OpenDataFolder();
        folderRow.Children.Add(open);
        root.Children.Add(folderRow);

        // O foco inicial cai num controle do meio e a rolagem o acompanha; a janela deve abrir no topo.
        var scroll = new ScrollViewer { Content = root };
        scroll.Loaded += (_, _) => _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => scroll.ChangeView(null, 0, null, disableAnimation: true));
        return scroll;
    }

    /// <summary>Cartão com a hora e a data na fonte, peso e arranjo do preset.</summary>
    private static UIElement PresetPreview(ClockPreset preset)
    {
        var sample = new DateTime(2026, 12, 8, 9, 41, 0);
        const double k = 0.34; // tamanho da prévia em relação ao relógio real
        var time = new TextBlock
        {
            Text = string.Join("\n", ClockText.FormatTimeLines(sample, preset.StackedTime)),
            FontFamily = new FontFamily(preset.TimeFontFamily),
            FontWeight = new Windows.UI.Text.FontWeight((ushort)preset.TimeFontWeight),
            FontSize = preset.TimeFontSize * k,
            LineHeight = preset.TimeLineHeight * k,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };
        var date = new TextBlock
        {
            Text = ClockText.FormatDate(sample, CultureInfo.CurrentCulture, preset.DateStyle),
            FontFamily = new FontFamily(preset.DateFontFamily),
            FontWeight = new Windows.UI.Text.FontWeight((ushort)preset.DateFontWeight),
            FontSize = Math.Max(preset.DateFontSize * 0.6, 11),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 150,
        };

        var clock = new StackPanel { Spacing = 2, Width = 150, Padding = new Thickness(0, 8, 0, 8) };
        if (preset.DatePlacement == DatePlacement.Above)
        {
            clock.Children.Add(date);
            clock.Children.Add(time);
        }
        else
        {
            clock.Children.Add(time);
            clock.Children.Add(date);
        }

        clock.Children.Add(new TextBlock
        {
            Text = preset.Id,
            Opacity = 0.6,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        });
        return clock;
    }

    private static TextBlock Header(string text) =>
        new() { Text = text, Style = Style("SubtitleTextBlockStyle"), Margin = new Thickness(0, 16, 0, 4) };

    private static TextBlock Note(string text) =>
        new() { Text = text, Opacity = 0.65, FontSize = 12, TextWrapping = TextWrapping.Wrap };

    private static Style? Style(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) ? value as Style : null;

    // ---------------- Sincronização (F3-51) ----------------

    private void OnSettingsChanged(AppSettings settings) =>
        _dispatcher.TryEnqueue(() => Sync(settings));

    private void OnFrameChanged(ClockFrameState frame) =>
        _dispatcher.TryEnqueue(SyncPreset);

    private void SyncPreset()
    {
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            var current = ClockPresets.Get(_controller.CurrentPresetId).Id;
            foreach (var button in _presetButtons)
            {
                button.IsChecked = (string)button.Tag == current;
            }
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    private void Sync(AppSettings settings, bool refreshMonitors = false)
    {
        _syncing = true;
        try
        {
            SyncPreset();

            _colors.SelectedIndex = (int)settings.TextColor;
            _startup.IsOn = _controller.StartWithWindows;

            if (refreshMonitors || _monitorList.Count == 0)
            {
                _monitorList = DisplayMonitors.Enumerate();
                _monitors.Items.Clear();
                foreach (var monitor in _monitorList)
                {
                    _monitors.Items.Add(monitor.IsPrimary ? $"{monitor.Label} — principal" : monitor.Label);
                }
            }

            var target = DisplayMonitors.ResolveTarget(_monitorList, settings.MonitorDevicePath);
            _monitors.SelectedIndex = _monitorList.ToList().IndexOf(target);
            _monitors.PlaceholderText = settings.MonitorDevicePath is not null && !target.Matches(settings.MonitorDevicePath)
                ? "Monitor escolhido desconectado; usando o principal"
                : "";
        }
        finally
        {
            _syncing = false;
        }
    }

    // ---------------- Ações ----------------

    private void ClearCache()
    {
        _clearCache.IsEnabled = false;
        _clearStatus.Text = "Limpando…";
        _controller.ClearMaskCache(removed => _dispatcher.TryEnqueue(() =>
        {
            _clearCache.IsEnabled = true;
            _clearStatus.Text = removed == 1
                ? "1 máscara apagada; recalculando o wallpaper atual."
                : $"{removed} máscaras apagadas; recalculando o wallpaper atual.";
        }));
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(_paths.DataRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.DataRoot}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log.Warn("Settings", "não foi possível abrir a pasta de dados", ex);
        }
    }

    private static string Version()
    {
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        var plus = version.IndexOf('+');
        return plus > 0 ? version[..plus] : version; // sem o hash do commit
    }

    private void Resize(int widthDips, int heightDips)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        var scale = Win32.GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = 1;
        }

        _window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(widthDips * scale), (int)(heightDips * scale)));
    }
}
