using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using Regua.Audio;
using Regua.Model;
using Forms = System.Windows.Forms;

namespace Regua.Ui;

/// <summary>Ícone junto ao relógio, atalhos e vida da app.</summary>
sealed class Shell : IDisposable
{
    readonly Hub _hub;
    readonly Forms.NotifyIcon _tray;
    readonly Icon _icon, _iconMuted;
    readonly Osd _osd = new();
    MainWindow? _window;
    bool? _micMuted;

    public Hotkeys Keys { get; } = new();
    public bool Quitting { get; private set; }
    public Updater Updates { get; } = new();
    public Phones Phones { get; }

    public Shell(Hub hub)
    {
        _hub = hub;
        Phones = new Phones(_hub.Read(x => x.PhoneAccept));
        Phones.Changed += () => _hub.SetPhones(Phones.List.Where(p => p.State == PhoneState.On).Select(p => p.Name));
        using (var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/regua.ico")).Stream)
            _icon = new Icon(s, Forms.SystemInformation.SmallIconSize);
        _iconMuted = WithDot(_icon);
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = "Régua", Visible = true, ContextMenuStrip = new Forms.ContextMenuStrip() };
        _tray.ContextMenuStrip.Opening += (_, e) => { FillMenu(); e.Cancel = false; };
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };

        Keys.Pressed += name =>
        {
            if (name == "mic") _hub.ToggleMicMute(m => Say(m ? "Microfone desligado" : "Microfone ligado", m));
            if (name == "next") _hub.NextOutput(n => Say(n, false));
            if (name == "mute") { bool was = _hub.Current?.GeneralMute == true; _hub.ToggleGeneralMute(); Say(was ? "Som ligado" : "Tudo silenciado", !was); }
        };
        Keys.Register(_hub.Read(x => new Dictionary<string, string>(x.Hotkeys)));

        // Com a janela fechada, o ícone continua a mostrar o estado do microfone.
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) => { if (_hub.Current is { } s) Update(s); };
        t.Start();

        var u = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        u.Tick += async (_, _) =>
        {
            u.Interval = TimeSpan.FromHours(6);
            if (_hub.Read(x => x.AutoUpdate)) await Updates.Check();
        };
        u.Start();
        if (!_hub.Read(x => x.AppsChosen)) ChooseFirstApps();
    }

    /// <summary>Na primeira vez, põe na mesa as aplicações instaladas que costumam ter som.</summary>
    async void ChooseFirstApps()
    {
        try
        {
            var all = await Catalog.Background(Catalog.Load);
            var pick = AppKey.Suggest(all.Select(a => a.Key).ToHashSet()).Select(k => all.First(a => a.Key == k)).ToList();
            _hub.EditApps(x => { foreach (var a in pick) x.Pin(a.Key, a.Name, a.Icon); x.AppsChosen = true; });
        }
        catch (Exception e) { Log.Write("Aplicações instaladas: " + e.Message); }
    }

    /// <summary>Instala já a versão nova; a portátil abre a página de onde se descarrega.</summary>
    public void UpdateNow()
    {
        if (Updater.Install(tray: _window?.IsVisible != true)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updater.Page) { UseShellExecute = true });
    }

    public async void ConnectPhone(string id)
    {
        if (await Phones.Connect(id) is { } problem) Say(problem, true);
    }

    public void Say(string text, bool alert) => Application.Current.Dispatcher.BeginInvoke(() => _osd.Say(text, alert));

    static Icon WithDot(Icon icon)
    {
        using var b = icon.ToBitmap();
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float d = b.Width * 0.5f;
            g.FillEllipse(Brushes.White, b.Width - d - 1, b.Height - d - 1, d + 1, d + 1);
            using var red = new SolidBrush(Color.FromArgb(209, 56, 44));
            g.FillEllipse(red, b.Width - d, b.Height - d, d - 1, d - 1);
        }
        return Icon.FromHandle(b.GetHicon());
    }

    public void Update(Snapshot s)
    {
        if (_micMuted == s.MicMute) return;
        _micMuted = s.MicMute;
        _tray.Icon = s.MicMute ? _iconMuted : _icon;
        _tray.Text = s.MicMute ? "Régua, microfone desligado" : "Régua";
    }

    void FillMenu()
    {
        var m = _tray.ContextMenuStrip!.Items;
        m.Clear();
        var s = _hub.Current;
        if (s != null)
        {
            foreach (var o in s.Outputs)
                m.Add(new Forms.ToolStripMenuItem(o.Name, null, (_, _) => _hub.Solo(o.Id)) { Checked = o.On });
            m.Add(new Forms.ToolStripSeparator());
            foreach (var c in s.Scenes) m.Add(new Forms.ToolStripMenuItem(c.Name, null, (_, _) => _hub.ApplyScene(c)));
            if (s.Scenes.Count > 0) m.Add(new Forms.ToolStripSeparator());
            m.Add(new Forms.ToolStripMenuItem("Microfone ligado", null, (_, _) => _hub.ToggleMicMute()) { Checked = !s.MicMute });
            m.Add(new Forms.ToolStripSeparator());
        }
        if (Updates.Ready is { } r) m.Add($"Atualizar para a versão {r.Version}", null, (_, _) => UpdateNow());
        m.Add("Abrir a Régua", null, (_, _) => Open());
        m.Add("Sair", null, (_, _) => Quit());
    }

    public void Open()
    {
        _window ??= new MainWindow(_hub, this);
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void TellAboutTray()
    {
        if (_hub.Read(x => x.SeenTrayTip)) return;
        _hub.Edit(x => x.SeenTrayTip = true);
        _tray.ShowBalloonTip(4000, "A Régua continua a trabalhar", "Está aqui, junto ao relógio. Para a fechar de vez, clique direito e Sair.", Forms.ToolTipIcon.None);
    }

    public void Quit()
    {
        if (Quitting) return;
        Quitting = true;
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        Quitting = true;
        _tray.Visible = false;
        _tray.Dispose();
        Keys.Dispose();
        Phones.Dispose();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool AutoStart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Regua") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Regua", $"\"{Environment.ProcessPath}\" --bandeja");
            else k.DeleteValue("Regua", false);
        }
    }
}
