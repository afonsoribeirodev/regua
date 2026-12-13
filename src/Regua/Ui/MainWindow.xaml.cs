using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Regua.Audio;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Ui;

public partial class MainWindow : Window
{
    readonly Hub _hub;
    readonly Shell _shell;
    readonly DispatcherTimer _timer;
    readonly ObservableCollection<OutputRow> _outputs = new();
    readonly ObservableCollection<AppRow> _apps = new();
    Snapshot? _snap;
    string _scenesShown = "?";
    long _generalHeld, _micHeld;
    OutputPrefs? _device;
    Spectrum? _spectrum;
    int _frame;

    internal MainWindow(Hub hub, Shell shell)
    {
        _hub = hub; _shell = shell;
        (Resources["AppWidth"], Resources["OutputWidth"], Resources["MicWidth"], Resources["GeneralWidth"]) = (92.0, 142.0, 104.0, 112.0);
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        OutputList.ItemsSource = _outputs;
        AppList.ItemsSource = _apps;
        Graph.Commit = a => _hub.Edit(_ => a());
        Graph.SelectionChanged += ShowBand;
        Graph.Edited += () => { ShowBand(); ShowPresets(); };
        _shell.Phones.Changed += ShowPhones;
        ShowPhones();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick(), Dispatcher);
        IsVisibleChanged += (_, _) => Activity();
        StateChanged += (_, _) => { Activity(); Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && MixPage.Visibility != Visibility.Visible && _recording == null) { BackClick(this, e); e.Handled = true; }
        };
    }

    void Activity()
    {
        bool on = IsVisible && WindowState != WindowState.Minimized;
        _hub.Visible = on;
        _timer.IsEnabled = on;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_shell.Quitting) return;
        e.Cancel = true;
        Hide();
        _shell.TellAboutTray();
    }

    static string Pct(double v) => Math.Round(v * 100).ToString("0");

    // ---------------------------------------------------------------- atualização

    void Tick()
    {
        var s = _hub.Current;
        if (s == null) return;
        if (!ReferenceEquals(s, _snap)) { _snap = s; Sync(s); }

        General.Level = Fall(General.Level, _hub.Level(Hub.GeneralKey));
        Mic.Level = Fall(Mic.Level, _hub.Level(Hub.MicKey));
        foreach (var o in _outputs) o.Level = Fall(o.Level, _hub.Level(o.Id));
        foreach (var a in _apps) a.Level = Fall(a.Level, _hub.Level(Hub.AppPrefix + a.Key));

        if (DevicePage.Visibility == Visibility.Visible && ++_frame % 2 == 0)
        {
            var sp = _device == null ? null : _hub.SpectrumOf(_device.Id);
            if (_spectrum != null && _spectrum != sp) _spectrum.Active = false;
            _spectrum = sp;
            Graph.ShowSpectrum(sp);
        }
    }

    // Sobe logo e desce com calma, como um ponteiro.
    static double Fall(double now, double next) => next >= now ? next : Math.Max(next, now * 0.86) is var v && v < 1e-4 ? 0 : v;

    void Sync(Snapshot s)
    {
        long t = Environment.TickCount64;
        MixerSwitch.IsChecked = _hub.Read(x => x.MixerOn);
        LevelSwitch.IsChecked = _hub.Read(x => x.Leveling);
        TakeOver.Visibility = s.VoicemeeterBlocks ? Visibility.Visible : Visibility.Collapsed;
        Problem.Visibility = s.Problem == null ? Visibility.Collapsed : Visibility.Visible;
        if (!_takingOver) ProblemText.Text = s.Problem ?? "";

        if (t > _generalHeld) { General.Value = s.General; GeneralValue.Text = Pct(s.General); }
        General.Muted = s.GeneralMute;
        GeneralIcon.Kind = s.GeneralMute ? "sem-som" : "som";
        GeneralText.Text = s.GeneralMute ? "Em silêncio" : "Silenciar";
        Light(GeneralMute, s.GeneralMute ? "Alert" : null);
        Light(NightKey, LevelSwitch.IsChecked == true ? "Signal" : null);
        GeneralMute.ToolTip = s.GeneralMute ? "Voltar a ouvir" : "Silenciar tudo";
        System.Windows.Automation.AutomationProperties.SetName(GeneralMute, (string)GeneralMute.ToolTip);

        if (t > _micHeld) { Mic.Value = s.MicVolume; MicValue.Text = Pct(s.MicVolume); }
        Mic.Muted = s.MicMute;
        Mic.IsEnabled = MicMute.IsEnabled = MicTestButton.IsEnabled = s.MicId != null;
        MicText.Text = s.MicMute ? "Desligado" : "Ligado";
        MicIcon.Kind = s.MicMute ? "microfone-desligado" : "microfone";
        Light(MicMute, s.MicMute ? "Alert" : "Signal");
        MicMute.ToolTip = s.MicMute ? "Ligar o microfone. Agora ninguém te ouve." : "Desligar o microfone";
        System.Windows.Automation.AutomationProperties.SetName(MicMute, (string)MicMute.ToolTip);
        MicName.Text = s.Mics.FirstOrDefault(m => m.Id == s.MicId)?.Name ?? "Nenhum";
        MicName.ToolTip = MicName.Text;

        Merge(_outputs, s.Outputs, r => r.Id, o => o.Id, o => new OutputRow(o.Id), (r, o) => r.Update(o, s, t));
        _hub.Read(x => { foreach (var r in _outputs) if (x.Outputs.FirstOrDefault(o => o.Id == r.Id) is { } p) r.Tone(p); return 0; });
        Merge(_apps, s.Apps, r => r.Key, a => a.Key, a => new AppRow(a), (r, a) => r.Update(a, s, t));
        FitStrips();
        NoApps.Visibility = s.Apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_shell.Updates.Ready is { } r) { UpdateButton.Content = $"Atualizar para {r.Version}"; UpdateButton.Visibility = Visibility.Visible; }
        NeedMixer.Visibility = s.MixerOn ? Visibility.Collapsed : Visibility.Visible;

        string names = string.Join("\n", s.Scenes.Select(x => x.Name));
        if (names != _scenesShown) { _scenesShown = names; ShowScenes(s.Scenes); }
        _shell.Update(s);
    }

    /// <summary>Acende uma tecla fora das listas: verde, vermelha ou apagada.</summary>
    static void Light(Button b, string? color)
    {
        if ((string?)b.Tag == (color ?? "")) return;
        b.Tag = color ?? "";
        b.SetResourceReference(BackgroundProperty, color ?? "Well");
        b.SetResourceReference(ForegroundProperty, color == null ? "Soft" : "On" + color);
    }

    /// <summary>Acerta a largura das tiras com a janela e, se forem mesmo muitas, alarga a janela.</summary>
    void FitStrips()
    {
        int apps = _apps.Count, outs = _outputs.Count;
        double side = MixPage.Margin.Left + MixPage.Margin.Right, screen = SystemParameters.WorkArea.Width;
        MinWidth = Math.Min(screen, Math.Max(900, StripLayout.Smallest(apps, outs) + side));
        if (WindowState == WindowState.Normal && Left + Width > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth)
            Left = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width;
        double room = MixPage.ActualWidth;
        if (room < 1) return;

        var fit = StripLayout.Fit(room, apps, outs);
        Set("AppWidth", fit.App); Set("OutputWidth", fit.Output); Set("MicWidth", fit.Mic); Set("GeneralWidth", fit.General);

        // Só desliza quando nem o ecrã inteiro chega, e mostra sempre tiras completas.
        double left = room - (fit.Total(apps, outs) - apps * (fit.App + StripLayout.Gap));
        AppScroll.MaxWidth = apps == 0 ? double.PositiveInfinity : Math.Max(1, Math.Floor(left / (fit.App + StripLayout.Gap))) * (fit.App + StripLayout.Gap);

        void Set(string key, double w) { if (!Equals(Resources[key], w)) Resources[key] = w; }
    }
    void MixSize(object s, SizeChangedEventArgs e) { if (e.WidthChanged) FitStrips(); }

    // A barra de deslizar fica por baixo das tiras, sem as encolher.
    void StripScrolled(object s, ScrollChangedEventArgs e)
    {
        var v = (ScrollViewer)s;
        v.Margin = new Thickness(v.Margin.Left, 0, 0, v.ComputedHorizontalScrollBarVisibility == Visibility.Visible ? -12 : 0);
    }
    void StripWheel(object s, MouseWheelEventArgs e)
    {
        var v = s == AppList ? AppScroll : OutputScroll;
        v.ScrollToHorizontalOffset(v.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    static void Merge<TRow, T>(ObservableCollection<TRow> rows, IReadOnlyList<T> items, Func<TRow, string> rk, Func<T, string> ik, Func<T, TRow> make, Action<TRow, T> update)
    {
        for (int i = 0; i < items.Count; i++)
        {
            string key = ik(items[i]);
            int at = -1;
            for (int j = i; j < rows.Count; j++) if (rk(rows[j]) == key) { at = j; break; }
            if (at < 0) rows.Insert(i, make(items[i]));
            else if (at != i) rows.Move(at, i);
            update(rows[i], items[i]);
        }
        while (rows.Count > items.Count) rows.RemoveAt(rows.Count - 1);
    }

    static T Row<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    // ---------------------------------------------------------------- página principal

    void MixerClick(object s, RoutedEventArgs e) => _hub.SetMixer(MixerSwitch.IsChecked == true);
    void LevelClick(object s, RoutedEventArgs e) { bool on = LevelSwitch.IsChecked == true; _hub.Edit(x => x.Leveling = on); }
    void GeneralMuteClick(object s, RoutedEventArgs e) => _hub.ToggleGeneralMute();
    void GeneralMoved(Slide r, double v)
    {
        _generalHeld = Environment.TickCount64 + 500;
        GeneralValue.Text = Pct(v);
        _hub.SetGeneral((float)v);
    }

    void CardPick(object s, RoutedEventArgs e) => _hub.Solo(Row<OutputRow>(s).Id);
    void CardJoin(object s, RoutedEventArgs e) => _hub.ToggleOutput(Row<OutputRow>(s).Id);
    void OutputMoved(Slide r, double v) { var row = Row<OutputRow>(r); row.Hold(v); _hub.SetOutputVolume(row.Id, (float)v); }
    void OutputMute(object s, RoutedEventArgs e) { var row = Row<OutputRow>(s); _hub.SetOutputMute(row.Id, !row.Mute); }
    void OutputOpen(object s, RoutedEventArgs e) => OpenDevice(Row<OutputRow>(s).Id);

    void StripTone(Slide r, double v) => EditRow(Row<OutputRow>(r), p => p.SetTone((string)r.Tag, v));
    void StripSwap(object s, RoutedEventArgs e) => EditRow(Row<OutputRow>(s), p => p.Swap = !p.Swap);
    void EditRow(OutputRow row, Action<OutputPrefs> a) => _hub.Edit(x =>
    {
        if (x.Outputs.FirstOrDefault(o => o.Id == row.Id) is not { } p) return;
        a(p);
        row.Tone(p);
    });
    void NightClick(object s, RoutedEventArgs e) => _hub.Edit(x => x.Leveling = !x.Leveling);

    void AppMoved(Slide r, double v) { var row = Row<AppRow>(r); row.Hold(v); _hub.SetAppVolume(row.Key, (float)v); }
    void AppMute(object s, RoutedEventArgs e) { var row = Row<AppRow>(s); _hub.SetAppMute(row.Key, !row.Mute); }

    // ---------------------------------------------------------------- telemóvel

    void ShowPhones()
    {
        var all = _shell.Phones.List;
        var on = all.FirstOrDefault(p => p.State == PhoneState.On);
        PhoneText.Text = on != null ? on.Name : all.Any(p => p.State == PhoneState.Connecting) ? "A ligar" : "Telemóvel";
        Light(PhoneButton, on != null ? "Signal" : null);
    }

    void PhoneClick(object s, RoutedEventArgs e)
    {
        if (!Phones.Supported)
        {
            OpenMenu(PhoneButton, new[] { new MenuItem { Header = "Precisa do Windows 10, versão 2004, ou mais recente", IsEnabled = false } });
            return;
        }
        var items = new List<object>();
        foreach (var p in _shell.Phones.List)
            items.Add(p.State == PhoneState.Off ? Item("Ligar " + p.Name, false, () => _shell.ConnectPhone(p.Id)) : Item("Desligar " + p.Name, false, () => _shell.Phones.Disconnect(p.Id)));
        if (items.Count > 0)
        {
            bool accept = _hub.Read(x => x.PhoneAccept);
            items.Add(Item("Ligar também a partir do telemóvel", accept, () => { _hub.Edit(x => x.PhoneAccept = !accept); _shell.Phones.Accept(!accept); }));
            items.Add(new Separator { Style = (Style)FindResource("MenuLine") });
        }
        else items.Add(new MenuItem { Header = "Emparelha o telemóvel uma vez, e ele aparece aqui", IsEnabled = false });
        items.Add(Item("Emparelhar um telemóvel", false, () => Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })));
        OpenMenu(PhoneButton, items);
    }

    void AppMenu(object s, RoutedEventArgs e)
    {
        var row = Row<AppRow>(s);
        if (_snap == null) return;
        var items = new List<object>();
        if (row.Key.StartsWith(Hub.PhonePrefix))
        {
            items.Add(Item("Baixar as outras quando este toca", row.Priority, () => _hub.SetAppPriority(row.Key, !row.Priority)));
            foreach (var p in _shell.Phones.List.Where(p => p.Name == row.Name && p.State == PhoneState.On))
                items.Add(Item("Desligar " + p.Name, false, () => _shell.Phones.Disconnect(p.Id)));
            OpenMenu((FrameworkElement)s, items);
            return;
        }
        if (row.Key != "sistema")
        {
            items.Add(Item("Igual ao resto", row.OutputId == null, () => _hub.SetAppOutput(row.Key, null)));
            foreach (var o in _snap.Outputs)
                items.Add(Item("Só em " + o.Name, row.OutputId == o.Id, () => _hub.SetAppOutput(row.Key, o.Id)));
            items.Add(new Separator { Style = (Style)FindResource("MenuLine") });
        }
        items.Add(Item("Baixar as outras quando esta toca", row.Priority, () => _hub.SetAppPriority(row.Key, !row.Priority)));
        items.Add(new Separator { Style = (Style)FindResource("MenuLine") });
        if (!row.Pinned && row.Key != "sistema") items.Add(Item("Manter sempre na mesa", false, () => _hub.EditApps(x => x.Pin(row.Key, row.Name, row.Path))));
        items.Add(Item("Esconder sempre", false, () => HideApp(row)));
        OpenMenu((FrameworkElement)s, items);
    }

    void AppHide(object s, RoutedEventArgs e) => HideApp(Row<AppRow>(s));
    void HideApp(AppRow row)
    {
        _hub.EditApps(x => x.HideApp(row.Key, row.Name));
        _shell.Say($"{row.Name} escondido", false);
    }
    void OutputHide(object s, RoutedEventArgs e) => HideOutput(Row<OutputRow>(s).Id);
    void HideOutput(string id)
    {
        if (_hub.Read(x => x.Outputs.FirstOrDefault(o => o.Id == id)) is not { } o) return;
        _hub.Edit(x => x.HideOutput(o.Name, true));
        _shell.Say($"{o.Label} escondido", false);
    }

    static MenuItem Item(string text, bool check, Action a)
    {
        var m = new MenuItem { Header = text, IsChecked = check };
        m.Click += (_, _) => a();
        return m;
    }

    static void OpenMenu(FrameworkElement at, IEnumerable<object> items)
    {
        var menu = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
        foreach (var i in items) menu.Items.Add(i);
        menu.IsOpen = true;
    }

    void MicPickClick(object s, RoutedEventArgs e)
    {
        if (_snap == null) return;
        var list = _snap.Mics.Select(m => (object)Item(m.Name, m.Id == _snap.MicId, () => _hub.SelectMic(m.Id))).ToList();
        if (list.Count == 0) list.Add(new MenuItem { Header = "Liga um microfone para o veres aqui", IsEnabled = false });
        OpenMenu(MicPick, list);
    }
    void MicMoved(Slide r, double v)
    {
        _micHeld = Environment.TickCount64 + 500;
        MicValue.Text = Pct(v);
        _hub.SetMicVolume((float)v);
    }
    void MicMuteClick(object s, RoutedEventArgs e) => _hub.ToggleMicMute();

    bool _testing;
    async void MicTestClick(object s, RoutedEventArgs e)
    {
        if (_testing || _snap?.MicId is not { } id) return;
        _testing = true;
        MicTestButton.Content = "Fala agora";
        try { await MicTest.Run(id, 4, () => Dispatcher.BeginInvoke(() => MicTestButton.Content = "A reproduzir")); MicTestButton.Content = "Testar"; }
        catch (Exception x)
        {
            Log.Write("Teste do microfone: " + x.Message);
            MicTestButton.Content = "Testar";
            MessageBox.Show(this, (uint)x.HResult == 0x80070005
                ? "O Windows não está a deixar usar o microfone. Abre as Definições do Windows, Privacidade e segurança, Microfone, e permite o acesso às aplicações de ambiente de trabalho."
                : "Não foi possível gravar deste microfone. Confirma que está ligado ou escolhe outro.", "Régua");
        }
        _testing = false;
    }

    // ---------------------------------------------------------------- cenas

    void ShowScenes(IReadOnlyList<Scene> scenes)
    {
        SceneList.Children.Clear();
        foreach (var scene in scenes)
        {
            var b = new Button { Content = scene.Name, Style = (Style)FindResource("Plain"), ToolTip = "Clique direito para apagar" };
            b.Click += (_, _) => { if (_hub.Read(x => x.Scenes.FirstOrDefault(c => c.Name == scene.Name)) is { } now) _hub.ApplyScene(now); };
            b.MouseRightButtonUp += (_, _) => OpenMenu(b, new[] { Item($"Apagar {scene.Name}", false, () => _hub.DeleteScene(scene.Name)) });
            SceneList.Children.Add(b);
        }
    }
    void SceneAddClick(object s, RoutedEventArgs e)
    {
        SceneName.Text = _snap?.Outputs.FirstOrDefault(o => o.On)?.Name ?? "";
        ScenePopup.IsOpen = true;
        Dispatcher.BeginInvoke(() => { SceneName.Focus(); SceneName.SelectAll(); }, DispatcherPriority.Input);
    }
    void SceneNameKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) SceneSave(s, e); if (e.Key == Key.Escape) ScenePopup.IsOpen = false; }
    void SceneSave(object s, RoutedEventArgs e)
    {
        string name = SceneName.Text.Trim();
        if (name.Length == 0) return;
        _hub.SaveScene(name);
        ScenePopup.IsOpen = false;
    }

    // ---------------------------------------------------------------- página de uma saída

    void Show(UIElement page)
    {
        foreach (var p in new UIElement[] { MixPage, DevicePage, SettingsPage, AppsPage }) p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        if (page != DevicePage && _spectrum != null) { _spectrum.Active = false; _spectrum = null; }
    }

    void BackClick(object s, RoutedEventArgs e)
    {
        Focusable = true; Focus();      // confirma o que estiver a ser escrito
        _device = null;
        Show(MixPage);
    }

    void OpenDevice(string id)
    {
        _device = _hub.Read(s => s.Outputs.FirstOrDefault(o => o.Id == id));
        if (_device == null) return;
        DeviceName.Text = _device.Label;
        Graph.Selected = 0;
        _beforeReset = null;
        ShowEq();
        SwapSwitch.IsChecked = _device.Swap;
        MonoSwitch.IsChecked = _device.Mono;
        (Bass.Value, Mid.Value, Treble.Value) = (_device.Bass, _device.Mid, _device.Treble);
        Balance.Value = _device.Balance;
        Delay.Value = _device.DelayMs;
        ShowBalance();
        Show(DevicePage);
    }

    void EditDevice(Action<OutputPrefs> a) { if (_device is { } d) _hub.Edit(_ => a(d)); }

    void DeviceNameKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { Focusable = true; Focus(); } }
    void DeviceNameDone(object s, RoutedEventArgs e)
    {
        if (_device == null) return;
        string t = DeviceName.Text.Trim(), standard = Names.Output(_device.Name);
        EditDevice(d => d.Alias = t.Length == 0 || t == standard ? null : t);
        if (t.Length == 0) DeviceName.Text = standard;
    }
    void DeviceHide(object s, RoutedEventArgs e) { if (_device is { } d) HideOutput(d.Id); BackClick(s, e); }
    void NeedMixerClick(object s, RoutedEventArgs e) => _hub.SetMixer(true);

    void ShowEq()
    {
        if (_device == null) return;
        var eq = _device.Eq;
        EqOn.IsChecked = eq.On;
        EqA.IsChecked = !eq.UseB;
        EqB.IsChecked = eq.UseB;
        Graph.Bypassed = !eq.On;
        Graph.Curve = eq.Active;
        ShowBand();
        ShowPresets();
    }

    void EqOnClick(object s, RoutedEventArgs e) { bool on = EqOn.IsChecked == true; EditDevice(d => d.Eq.On = on); ShowEq(); }
    void EqSlotClick(object s, RoutedEventArgs e) { bool b = EqB.IsChecked == true; EditDevice(d => d.Eq.UseB = b); _beforeReset = null; ShowEq(); }

    (EqCurve Curve, double Bass, double Mid, double Treble)? _beforeReset;

    /// <summary>Põe a curva à vista e os três potenciómetros a zero. Até à mudança seguinte, o mesmo botão desfaz.</summary>
    void EqResetClick(object s, RoutedEventArgs e)
    {
        if (_device is not { } dev) return;
        var back = _beforeReset;
        _beforeReset = back == null ? (dev.Eq.Active.Clone(), dev.Bass, dev.Mid, dev.Treble) : null;
        var to = back ?? (EqPresets.Flat(), 0, 0, 0);
        EditDevice(d => { d.Eq.Active = to.Curve; (d.Bass, d.Mid, d.Treble) = (to.Bass, to.Mid, to.Treble); });
        (Bass.Value, Mid.Value, Treble.Value) = (to.Bass, to.Mid, to.Treble);
        Graph.Selected = 0;
        ShowEq();
    }

    void ShowReset()
    {
        if (_device is not { } d) return;
        bool flat = d.Bass == 0 && d.Mid == 0 && d.Treble == 0 && EqPresets.Export(d.Eq.Active) == EqPresets.Export(EqPresets.Flat());
        if (!flat) _beforeReset = null;
        EqResetText.Text = _beforeReset == null ? "Repor tudo" : "Desfazer";
        System.Windows.Automation.AutomationProperties.SetName(EqReset, EqResetText.Text);
        EqReset.ToolTip = _beforeReset == null ? "Põe a zero os três botões, as bandas e o ganho desta afinação" : "Volta ao que tinhas antes de repor";
        EqReset.IsEnabled = !flat || _beforeReset != null;
    }

    void SetCurve(EqCurve c) { EditDevice(d => { d.Eq.Active = c; d.Eq.On = true; }); Graph.Selected = 0; ShowEq(); }

    void ToneMoved(Slide r, double v) { EditDevice(d => d.SetTone((string)r.Tag, v)); ShowReset(); }

    /// <summary>Mostra as afinações prontas e assinala a que está em uso.</summary>
    void ShowPresets()
    {
        if (_device == null) return;
        string now = EqPresets.Export(_device.Eq.Active);
        PresetStrip.Children.Clear();
        bool any = false;
        foreach (var (name, make) in EqPresets.All)
        {
            bool same = EqPresets.Export(make()) == now;
            any |= same;
            var r = new RadioButton { Content = name, Style = (Style)FindResource("Preset"), GroupName = "presets", IsChecked = same, Margin = new Thickness(0, 0, 4, 4) };
            r.Click += (_, _) => SetCurve(make());
            PresetStrip.Children.Add(r);
        }
        if (!any) PresetStrip.Children.Add(new RadioButton { Content = "A minha afinação", Style = (Style)FindResource("Preset"), GroupName = "presets", IsChecked = true });
    }

    void EqFileClick(object s, RoutedEventArgs e) => OpenMenu((FrameworkElement)s, new object[]
    {
        Item("Abrir perfil", false, OpenProfile),
        Item("Guardar perfil", false, SaveProfile),
        Item(_device?.Eq.UseB == true ? "Copiar B para A" : "Copiar A para B", false, () =>
            EditDevice(d => { if (d.Eq.UseB) d.Eq.A = d.Eq.B.Clone(); else d.Eq.B = d.Eq.A.Clone(); })),
    });

    void OpenProfile()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Perfis de equalizador (*.txt)|*.txt|Todos os ficheiros|*.*" };
        if (d.ShowDialog(this) != true) return;
        EqCurve? c = null;
        try { if (new FileInfo(d.FileName).Length < 1_000_000) c = EqPresets.Import(File.ReadAllText(d.FileName)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Write(x.Message); }
        if (c != null) SetCurve(c);
        else MessageBox.Show(this, "Este ficheiro não tem filtros que a Régua conheça. Usa um perfil do AutoEq ou do Equalizer APO, por exemplo \"ParametricEQ.txt\".", "Régua");
    }

    void SaveProfile()
    {
        if (_device == null) return;
        var d = new Microsoft.Win32.SaveFileDialog { Filter = "Perfil de equalizador (*.txt)|*.txt", FileName = DeviceName.Text + ".txt" };
        if (d.ShowDialog(this) != true) return;
        try { File.WriteAllText(d.FileName, EqPresets.Export(_device.Eq.Active)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, "Não foi possível guardar nessa pasta. Escolhe outra.", "Régua"); }
    }

    EqBand? Band => _device?.Eq.Active is { } c && Graph.Selected >= 0 && Graph.Selected < c.Bands.Count ? c.Bands[Graph.Selected] : null;

    static readonly (FilterType Type, string Name)[] Types =
    {
        (FilterType.Peak, "Sino"), (FilterType.LowShelf, "Graves"), (FilterType.HighShelf, "Agudos"),
        (FilterType.LowCut, "Corta graves"), (FilterType.HighCut, "Corta agudos"), (FilterType.Notch, "Anula"),
    };

    void ShowBand()
    {
        if (_device == null) return;
        ShowReset();
        var curve = _device.Eq.Active;
        if (BandStrip.Children.Count != curve.Bands.Count)
        {
            BandStrip.Children.Clear();
            for (int i = 0; i < curve.Bands.Count; i++)
            {
                int n = i;
                var r = new RadioButton { Content = (i + 1).ToString(), Style = (Style)FindResource("Choice"), GroupName = "band" };
                System.Windows.Automation.AutomationProperties.SetName(r, $"Banda {i + 1}");
                r.Click += (_, _) => { Graph.Selected = n; ShowBand(); };
                BandStrip.Children.Add(r);
            }
        }
        for (int i = 0; i < curve.Bands.Count; i++) ((RadioButton)BandStrip.Children[i]).IsChecked = i == Graph.Selected;

        PreampBox.Text = curve.Preamp.ToString("0.#");
        var b = Band;
        BandEdit.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
        if (b == null) return;
        BandType.Content = Types.First(t => t.Type == b.Type).Name;
        BandFreq.Text = b.Freq.ToString("0.#");
        BandGain.Text = b.Gain.ToString("0.#");
        BandGain.IsEnabled = EqPresets.HasGain(b.Type);
        BandQ.Text = b.Q.ToString("0.##");
        BandOn.IsChecked = b.On;
    }

    static double? Number(TextBox t)
    {
        string s = t.Text.Trim().Replace(',', '.').Replace('−', '-');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    }

    void BandKey(object s, KeyEventArgs e)
    {
        var box = (TextBox)s;
        if (e.Key == Key.Enter) { ApplyBox(box); box.SelectAll(); e.Handled = true; }
        if (e.Key is Key.Up or Key.Down && Number(box) is { } v)
        {
            int dir = e.Key == Key.Up ? 1 : -1;
            v = box == BandFreq ? v * (dir > 0 ? 1.03 : 1 / 1.03) : box == BandQ ? v + 0.1 * dir : v + 0.5 * dir;
            box.Text = v.ToString("0.##");
            ApplyBox(box);
            e.Handled = true;
        }
    }
    void BandDone(object s, RoutedEventArgs e) => ApplyBox((TextBox)s);

    void ApplyBox(TextBox box)
    {
        if (_device == null) return;
        if (Number(box) is { } v)
        {
            var b = Band;
            var curve = _device.Eq.Active;
            _hub.Edit(_ =>
            {
                if (box == PreampBox) curve.Preamp = Math.Clamp(v, -24, 12);
                else if (b == null) return;
                else if (box == BandFreq) b.Freq = Math.Clamp(Math.Round(v, 1), 20, 20000);
                else if (box == BandGain) b.Gain = Math.Clamp(Math.Round(v, 1), -24, 18);
                else if (box == BandQ) b.Q = Math.Clamp(Math.Round(v, 2), 0.1, 20);
            });
        }
        ShowBand();
        Graph.InvalidateVisual();
    }

    void BandTypeClick(object s, RoutedEventArgs e)
    {
        if (Band is not { } b) return;
        OpenMenu(BandType, Types.Select(t => Item(t.Name, b.Type == t.Type, () =>
        {
            _hub.Edit(_ => { b.Type = t.Type; if (t.Type != FilterType.Peak && t.Type != FilterType.Notch) b.Q = 0.71; });
            ShowBand(); Graph.InvalidateVisual();
        })));
    }
    void BandOnClick(object s, RoutedEventArgs e) { if (Band is { } b) { bool on = BandOn.IsChecked == true; _hub.Edit(_ => b.On = on); ShowReset(); Graph.InvalidateVisual(); } }
    void BandRemoveClick(object s, RoutedEventArgs e)
    {
        if (Band is not { } b || _device == null) return;
        var c = _device.Eq.Active;
        _hub.Edit(_ => c.Bands.Remove(b));
        ShowEq();
    }
    void BandAddClick(object s, RoutedEventArgs e)
    {
        if (_device?.Eq.Active is not { } c || c.Bands.Count >= Equalizer.MaxBands) return;
        _hub.Edit(_ => c.Bands.Add(new EqBand { Freq = 1000, Q = 1.2 }));
        Graph.Selected = c.Bands.Count - 1;
        ShowEq();
    }

    void SwapClick(object s, RoutedEventArgs e) { bool on = SwapSwitch.IsChecked == true; EditDevice(d => d.Swap = on); }
    void MonoClick(object s, RoutedEventArgs e) { bool on = MonoSwitch.IsChecked == true; EditDevice(d => d.Mono = on); }

    async void ChannelTest(object s, RoutedEventArgs e)
    {
        ChTest.IsEnabled = false;
        try { await ChannelSound.Play(); }
        catch (Exception x) { Log.Write("Teste de canais: " + x.Message); }
        ChTest.IsEnabled = true;
    }

    void ShowBalance()
    {
        double b = Math.Round(Balance.Value * 100);
        BalanceText.Text = b == 0 ? "Ao centro" : b < 0 ? $"{-b:0}% esquerda" : $"{b:0}% direita";
        DelayText.Text = Delay.Value < 0.5 ? "Nenhum" : $"{Delay.Value:0} ms";
    }
    void BalanceMoved(Slide r, double v) { EditDevice(d => d.Balance = v); ShowBalance(); }
    void DelayMoved(Slide r, double v) { EditDevice(d => d.DelayMs = Math.Round(v)); ShowBalance(); }

    // ---------------------------------------------------------------- escolher aplicações

    List<AppChoice> _choices = new();

    async void AppsClick(object s, RoutedEventArgs e)
    {
        AppSearch.Text = "";
        ChoiceList.ItemsSource = null;
        AppsNote.Text = "A procurar as aplicações instaladas.";
        AppsNote.Visibility = Visibility.Visible;
        Show(AppsPage);
        AppSearch.Focus();

        var installed = new List<CatalogApp>();
        try { installed = await Catalog.Background(Catalog.Load); }
        catch (Exception x) { Log.Write("Aplicações instaladas: " + x.Message); }

        // Às instaladas junta as que estão na mesa ou foram tiradas de lá, para ser sempre possível voltar atrás.
        var (pinned, hidden) = _hub.Read(x => (x.Apps.ToDictionary(a => a.Key), x.HiddenApps.ToList()));
        var all = installed.ToDictionary(a => a.Key, a => (a.Name, (string?)a.Icon));
        foreach (var p in pinned.Values) all.TryAdd(p.Key, (p.Name, p.Icon));
        foreach (var a in _snap?.Apps ?? Array.Empty<AppInfo>()) if (!a.Key.StartsWith(Hub.PhonePrefix)) all.TryAdd(a.Key, (a.Name, a.Path));
        foreach (var (key, name) in hidden) all.TryAdd(key, (name, null));

        _choices = all.Where(a => a.Key != "sistema" || hidden.Any(h => h.Key == a.Key))
            .Select(a => new AppChoice { Key = a.Key, Name = a.Value.Item1, IconPath = a.Value.Item2, On = pinned.ContainsKey(a.Key) })
            .OrderByDescending(c => c.On).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        FilterChoices();

        var list = _choices;
        await Catalog.Background(() =>
        {
            foreach (var c in list)
            {
                var icon = AppRow.LoadIcon(c.IconPath);
                Dispatcher.BeginInvoke(() => c.Icon = icon, DispatcherPriority.Background);
            }
            return 0;
        });
    }

    void AppSearchChanged(object s, TextChangedEventArgs e) => FilterChoices();
    void FilterChoices()
    {
        if (_choices.Count == 0) return;
        string q = AppSearch.Text.Trim();
        var hits = _choices.Where(c => CultureInfo.CurrentCulture.CompareInfo.IndexOf(c.Name, q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToList();
        ChoiceList.ItemsSource = hits;
        AppsNote.Text = "Não encontrei nenhuma com esse nome. Se a abrires e puseres a tocar, ela aparece na mesa.";
        AppsNote.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ChoiceChanged(object s, RoutedEventArgs e)
    {
        var c = Row<AppChoice>(s);
        bool on = ((ToggleButton)s).IsChecked == true;
        if (c.On == on) return;     // foi a própria lista a desenhar-se
        c.On = on;
        _hub.EditApps(x =>
        {
            if (!on) { x.Apps.RemoveAll(a => a.Key == c.Key); return; }
            if (c.Key == "sistema") x.HiddenApps.Remove(c.Key); else x.Pin(c.Key, c.Name, c.IconPath);
        });
    }

    // ---------------------------------------------------------------- definições

    void SettingsClick(object s, RoutedEventArgs e)
    {
        if (SettingsPage.Visibility == Visibility.Visible) { BackClick(s, e); return; }
        AutoStart.IsChecked = Shell.AutoStart;
        AutoUpdate.IsChecked = _hub.Read(x => x.AutoUpdate);
        UpdateCheck.Content = "Procurar agora";
        DuckRuler.Value = _hub.Read(x => x.DuckPercent) / 100.0;
        DuckText.Text = Pct(DuckRuler.Value) + "%";
        EntryPick.Content = _snap?.Entries.FirstOrDefault(o => o.Id == _snap.EntryId)?.Name ?? "Escolher uma saída";
        VersionLink.Content = $"Régua {typeof(App).Assembly.GetName().Version!.ToString(3)} no GitHub";
        ShowKeys();
        ShowHidden();
        Show(SettingsPage);
    }

    void ShowHidden()
    {
        var hidden = _hub.Read(x => x.Outputs.Where(o => o.Hidden).GroupBy(o => o.Name)
            .Select(g => (g.First().Label, Show: (Action)(() => _hub.Edit(y => y.HideOutput(g.Key, false)))))
            .Concat(x.HiddenApps.Select(a => (Label: a.Value, Show: (Action)(() => _hub.EditApps(y => y.HiddenApps.Remove(a.Key)))))).ToList());
        HiddenBlock.Visibility = hidden.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        HiddenList.Children.Clear();
        foreach (var (label, show) in hidden)
        {
            var row = new DockPanel { Width = 480, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            var b = new Button { Content = "Mostrar" };
            System.Windows.Automation.AutomationProperties.SetName(b, "Mostrar " + label);
            DockPanel.SetDock(b, Dock.Right);
            b.Click += (_, _) => { show(); ShowHidden(); };
            row.Children.Add(b);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            HiddenList.Children.Add(row);
        }
    }

    void AutoUpdateClick(object s, RoutedEventArgs e) { bool on = AutoUpdate.IsChecked == true; _hub.Edit(x => x.AutoUpdate = on); }
    void UpdateClick(object s, RoutedEventArgs e) { UpdateButton.IsEnabled = false; _shell.UpdateNow(); UpdateButton.IsEnabled = true; }
    async void UpdateCheckClick(object s, RoutedEventArgs e)
    {
        UpdateCheck.IsEnabled = false;
        UpdateCheck.Content = "A procurar";
        bool ok = await _shell.Updates.Check();
        UpdateCheck.Content = !ok ? "Sem resposta. Tentar outra vez" : _shell.Updates.Ready is { } r ? $"Há a versão {r.Version}" : "Já tens a mais recente";
        UpdateCheck.IsEnabled = true;
    }
    void AutoStartClick(object s, RoutedEventArgs e) => Shell.AutoStart = AutoStart.IsChecked == true;
    void DuckMoved(Slide r, double v) { DuckText.Text = Pct(v) + "%"; _hub.Edit(x => x.DuckPercent = (int)Math.Round(v * 100)); }

    void EntryPickClick(object s, RoutedEventArgs e)
    {
        if (_snap == null) return;
        OpenMenu(EntryPick, _snap.Entries.Where(o => !o.Name.Contains("Voicemeeter")).Select(o => Item(o.Name, o.Id == _snap.EntryId, () =>
        {
            bool on = _snap.MixerOn;
            _hub.SetMixer(false);
            _hub.Edit(x => { x.EntryId = o.Id; if (x.Outputs.FirstOrDefault(p => p.Id == o.Id) is { } p) p.Enabled = false; });
            if (on) _hub.SetMixer(true);
            EntryPick.Content = o.Name;
        })));
    }

    bool _takingOver;

    /// <summary>Copia a afinação do Voicemeeter, fecha-o e assume o som.</summary>
    async void TakeOverClick(object s, RoutedEventArgs e)
    {
        _takingOver = true;
        TakeOver.IsEnabled = false;
        ProblemText.Text = "A copiar a tua afinação e a fechar o Voicemeeter.";
        try
        {
            var buses = await Task.Run(Voicemeeter.Read);
            _hub.Edit(x => x.TakeFrom(buses));
            await Task.Run(Voicemeeter.Close);
        }
        catch (Exception x) { Log.Write("Voicemeeter: " + x.Message); }
        for (int i = 0; i < 20 && Voicemeeter.Running(); i++) await Task.Delay(250);
        if (Voicemeeter.Running())
        {
            ProblemText.Text = "O Voicemeeter não fechou. Fecha-o tu, com clique direito no ícone dele junto ao relógio, e a Régua continua sozinha.";
            await Task.Delay(8000);
        }
        TakeOver.IsEnabled = true;
        _takingOver = false;
    }

    void LinkClick(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo((string)((Button)s).Tag) { UseShellExecute = true });

    // ---------------------------------------------------------------- atalhos

    Button? _recording;

    void ShowKeys()
    {
        foreach (var b in new[] { KeyMic, KeyNext, KeyMute })
        {
            string key = _hub.Read(x => x.Hotkeys.GetValueOrDefault((string)b.Tag) ?? "");
            b.Content = key.Length == 0 ? "Sem atalho" : _shell.Keys.Failed.Contains((string)b.Tag) ? key + " (ocupado)" : key;
        }
    }
    void HotkeyClick(object s, RoutedEventArgs e) { _recording = (Button)s; _recording.Content = "Carrega nas teclas"; _shell.Keys.Clear(); }
    void HotkeyLost(object s, RoutedEventArgs e) { if (_recording != null) EndRecording(); }
    void EndRecording()
    {
        _recording = null;
        _shell.Keys.Register(_hub.Read(x => new Dictionary<string, string>(x.Hotkeys)));
        ShowKeys();
    }
    void HotkeyDown(object s, KeyEventArgs e)
    {
        if (_recording != s) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        string tag = (string)_recording.Tag;
        if (key is Key.Back) _hub.Edit(x => x.Hotkeys[tag] = "");
        else if (key != Key.Escape)
        {
            // Uma letra sozinha deixaria de funcionar em todo o Windows; só as teclas F podem ir sem Ctrl ou Alt.
            bool alone = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0;
            if (alone && key is not (>= Key.F1 and <= Key.F24) and not Key.Pause) { _recording.Content = "Junta Ctrl ou Alt"; return; }
            string text = Hotkeys.Format(Keyboard.Modifiers, key);
            _hub.Edit(x => x.Hotkeys[tag] = text);
        }
        EndRecording();
    }

    // ---------------------------------------------------------------- janela

    void CloseClick(object s, RoutedEventArgs e) => Close();
    void MinClick(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void MaxClick(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
