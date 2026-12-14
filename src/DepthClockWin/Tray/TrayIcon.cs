using DepthClockWin.Native;

namespace DepthClockWin.Tray;

/// <summary>
/// Item do menu da bandeja. <c>null</c> na lista vira separador. Com <see cref="Children"/>, vira um
/// submenu (F3: Estilo, Cor do texto, Monitor) e <see cref="OnClick"/> não é usado.
/// </summary>
internal sealed record TrayMenuItem(
    string Text, Action OnClick, bool Checked = false, bool Enabled = true, IReadOnlyList<TrayMenuItem?>? Children = null)
{
    public static TrayMenuItem Submenu(string text, IReadOnlyList<TrayMenuItem?> children) => new(text, () => { }, Children: children);
}

/// <summary>
/// Ícone da bandeja (F1-40/F1-41): tooltip "DepthClockWin" + estado e menu de contexto montado na hora
/// por <see cref="BuildMenu"/>. Vive na janela oculta do host; deve ser readicionado quando o Explorer
/// reinicia (<c>TaskbarCreated</c>).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    public const uint CallbackMessage = Win32.WM_APP + 10;
    private const uint IconId = 1;
    private const string Title = "DepthClockWin";

    private readonly nint _host;
    private readonly Func<IReadOnlyList<TrayMenuItem?>> _buildMenu;
    private string _status = "";
    private string? _detail;
    private bool _added;

    public TrayIcon(nint host, Func<IReadOnlyList<TrayMenuItem?>> buildMenu)
    {
        _host = host;
        _buildMenu = buildMenu;
    }

    public Func<IReadOnlyList<TrayMenuItem?>> BuildMenu => _buildMenu;

    public string Tooltip
    {
        get
        {
            var text = string.IsNullOrEmpty(_status) ? Title : $"{Title} — {_status}";
            return string.IsNullOrEmpty(_detail) ? text : $"{text}\n{_detail}";
        }
    }

    /// <summary>Adiciona o ícone (ou readiciona depois de o Explorer reiniciar).</summary>
    public bool Add()
    {
        var data = NewData(Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        Win32.Shell_NotifyIcon(Win32.NIM_DELETE, data);
        _added = Win32.Shell_NotifyIcon(Win32.NIM_ADD, data);
        if (_added)
        {
            data.UVersion = Win32.NOTIFYICON_VERSION_4;
            Win32.Shell_NotifyIcon(Win32.NIM_SETVERSION, data);
        }

        return _added;
    }

    public void SetStatus(string status)
    {
        if (status == _status)
        {
            return;
        }

        _status = status;
        if (_added)
        {
            Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, NewData(Win32.NIF_TIP | Win32.NIF_SHOWTIP));
        }
    }

    /// <summary>Segunda linha do tooltip (estado da profundidade, F2-42); <c>null</c> remove.</summary>
    public void SetDetail(string? detail)
    {
        if (detail == _detail)
        {
            return;
        }

        _detail = detail;
        if (_added)
        {
            Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, NewData(Win32.NIF_TIP | Win32.NIF_SHOWTIP));
        }
    }

    /// <summary>
    /// F2-41: aviso do Windows a partir do ícone da bandeja. No Windows 11 aparece como notificação
    /// (toast) e fica na Central de Notificações.
    /// </summary>
    public unsafe bool ShowNotification(string title, string text)
    {
        if (!_added)
        {
            return false;
        }

        var data = NewData(Win32.NIF_INFO);
        data.DwInfoFlags = Win32.NIIF_INFO;
        Win32.CopyTo(text, data.SzInfo, 256);
        Win32.CopyTo(title, data.SzInfoTitle, 64);
        return Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, data);
    }

    /// <summary>Trata o callback da bandeja. Retorna <c>true</c> se a mensagem era dela.</summary>
    public bool HandleCallback(uint msg, nint wParam, nint lParam)
    {
        if (msg != CallbackMessage)
        {
            return false;
        }

        // NOTIFYICON_VERSION_4: LOWORD(lParam) = evento; wParam = coordenadas da âncora.
        var notification = (uint)(ushort)Win32.LowWord(lParam);
        if (notification is Win32.WM_CONTEXTMENU or Win32.WM_RBUTTONUP)
        {
            ShowMenu(Win32.LowWord(wParam), Win32.HighWord(wParam));
        }

        return true;
    }

    private void ShowMenu(int x, int y)
    {
        var commands = new List<TrayMenuItem>();
        var menu = Win32.CreatePopupMenu();
        try
        {
            Append(menu, _buildMenu(), commands);

            // Sem isso o menu não fecha ao clicar fora (KB135788).
            Win32.SetForegroundWindow(_host);
            int command;
            using (NativeWindow.EnterModalLoop()) // NF-07: o tempo com o menu aberto não é bloqueio
            {
                command = Win32.TrackPopupMenuEx(
                    menu, Win32.TPM_RIGHTBUTTON | Win32.TPM_RETURNCMD | Win32.TPM_NONOTIFY | Win32.TPM_BOTTOMALIGN, x, y, _host, 0);
            }
            Win32.PostMessage(_host, Win32.WM_NULL, 0, 0);

            if (command > 0 && command <= commands.Count && commands[command - 1] is { Enabled: true } chosen)
            {
                chosen.OnClick();
            }
        }
        finally
        {
            Win32.DestroyMenu(menu); // destrói os submenus junto
        }
    }

    // Itens com ação ganham ids 1..n na ordem em que aparecem; submenus são anexados com MF_POPUP.
    private static void Append(nint menu, IReadOnlyList<TrayMenuItem?> items, List<TrayMenuItem> commands)
    {
        foreach (var entry in items)
        {
            if (entry is not { } item)
            {
                Win32.AppendMenu(menu, Win32.MF_SEPARATOR, 0, null);
                continue;
            }

            var state = (item.Checked ? Win32.MF_CHECKED : 0) | (item.Enabled ? 0 : Win32.MF_GRAYED);
            if (item.Children is { } children)
            {
                var submenu = Win32.CreatePopupMenu();
                Append(submenu, children, commands);
                Win32.AppendMenu(menu, Win32.MF_POPUP | state, (nuint)submenu, item.Text);
                continue;
            }

            commands.Add(item);
            Win32.AppendMenu(menu, Win32.MF_STRING | state, (nuint)commands.Count, item.Text);
        }
    }

    private unsafe NOTIFYICONDATAW NewData(uint flags)
    {
        var data = new NOTIFYICONDATAW
        {
            CbSize = Win32.SizeOf<NOTIFYICONDATAW>(),
            HWnd = _host,
            UId = IconId,
            UFlags = flags,
            UCallbackMessage = CallbackMessage,
            HIcon = Win32.LoadIcon(0, Win32.IDI_APPLICATION),
        };
        Win32.CopyTo(Tooltip, data.SzTip, 128);
        return data;
    }

    public void Dispose()
    {
        if (_added)
        {
            Win32.Shell_NotifyIcon(Win32.NIM_DELETE, NewData(0));
            _added = false;
        }
    }
}
