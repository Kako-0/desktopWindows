using DepthClockWin.App;
using DepthClockWin.Core;
using DepthClockWin.Core.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace DepthClockWin.Settings;

/// <summary>
/// Hospeda a janela de configurações (WinUI 3) numa thread STA própria, criada na primeira vez que a
/// janela é pedida. A thread do overlay nunca espera por ela (NF-07): <see cref="Show"/> só agenda.
/// O <see cref="Application"/> do WinUI só pode ser iniciado uma vez por processo, então a thread fica
/// viva (sem janela) depois de fechar a janela, até o app sair.
/// </summary>
internal sealed class SettingsUi : IDisposable
{
    private const string Component = "Settings";

    private readonly AppController _controller;
    private readonly AppPaths _paths;
    private readonly ILog _log;
    private readonly Lock _gate = new();
    private Thread? _thread;
    private DispatcherQueue? _dispatcher;
    private bool _pendingShow;
    private bool _failed;
    private bool _disposed;

    // Só na thread do WinUI:
    private SettingsWindow? _window;

    public SettingsUi(AppController controller, AppPaths paths, ILog log)
    {
        _controller = controller;
        _paths = paths;
        _log = log;
    }

    /// <summary>Abre (ou traz para a frente) a janela. Pode ser chamado de qualquer thread; não bloqueia.</summary>
    public void Show()
    {
        DispatcherQueue? dispatcher;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_failed)
            {
                _controller.Notify("DepthClockWin", "Não foi possível abrir as configurações. Veja o log para detalhes.");
                return;
            }

            dispatcher = _dispatcher;
            if (dispatcher is null)
            {
                _pendingShow = true;
                StartThread();
                return;
            }
        }

        dispatcher.TryEnqueue(ShowOnUiThread);
    }

    private void StartThread()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Run) { IsBackground = true, Name = "DepthClockWin.SettingsUi" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            _log.Info(Component, "iniciando a interface WinUI 3");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(callback =>
            {
                var dispatcher = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(dispatcher));
                _ = new SettingsApp(OnLaunched, _log);
            });
            _log.Info(Component, "interface WinUI 3 encerrada");
        }
        catch (Exception ex)
        {
            _log.Error(Component, "não foi possível iniciar a interface WinUI 3", ex);
            bool notify;
            lock (_gate)
            {
                _failed = true;
                notify = _pendingShow;
                _pendingShow = false;
                _dispatcher = null;
            }

            if (notify)
            {
                _controller.Notify("DepthClockWin", "Não foi possível abrir as configurações. Veja o log para detalhes.");
            }
        }
    }

    private void OnLaunched()
    {
        bool show;
        lock (_gate)
        {
            _dispatcher = DispatcherQueue.GetForCurrentThread();
            show = _pendingShow && !_disposed;
            _pendingShow = false;
        }

        if (show)
        {
            ShowOnUiThread();
        }
    }

    private void ShowOnUiThread()
    {
        try
        {
            if (_window is null)
            {
                var window = new SettingsWindow(_controller, _paths, _log);
                window.Closed += () => _window = null;
                _window = window;
            }

            _window.Activate();
        }
        catch (Exception ex)
        {
            _log.Error(Component, "erro ao abrir a janela de configurações", ex);
            _window = null;
        }
    }

    public void Dispose()
    {
        DispatcherQueue? dispatcher;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            dispatcher = _dispatcher;
        }

        if (dispatcher is not null && dispatcher.TryEnqueue(() =>
            {
                _window?.Close();
                Application.Current?.Exit();
            }))
        {
            _thread?.Join(TimeSpan.FromSeconds(2));
        }
    }
}

/// <summary>
/// <see cref="Application"/> do WinUI sem XAML. Implementa <see cref="IXamlMetadataProvider"/> (o que o
/// compilador de XAML geraria) para os temas dos controles carregarem, e não encerra quando a última
/// janela fecha (a thread espera o próximo pedido).
/// </summary>
public sealed partial class SettingsApp : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _metadata = new();
    private readonly Action _launched;
    private readonly ILog _log;

    internal SettingsApp(Action launched, ILog log)
    {
        _launched = launched;
        _log = log;
        UnhandledException += (_, e) =>
        {
            _log.Error("Settings", $"exceção na interface: {e.Message}", e.Exception);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        _launched();
    }

    public IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);

    public IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);

    public XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();
}
