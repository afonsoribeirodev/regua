using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Regua.Audio;
using Regua.Model;
using Regua.Ui;

namespace Regua;

public partial class App : Application
{
    Mutex? _single;
    EventWaitHandle? _wake, _quit;
    Hub? _hub;
    Shell? _shell;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _single = new Mutex(true, "Regua.Unica", out bool first);
        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Regua.Abrir");
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Regua.Sair");
        bool leave = e.Args.Contains("--sair");
        if (!first)
        {
            (leave ? _quit : _wake).Set();
            // O instalador espera por aqui até a outra cópia repor o som e fechar.
            if (leave) try { _single.WaitOne(8000); } catch (AbandonedMutexException) { }
            Shutdown();
            return;
        }
        if (leave) { Shutdown(); return; }

        DispatcherUnhandledException += (_, x) =>
        {
            // Um erro de desenho não deve cortar o som; fica registado e a app continua.
            Log.Write("Janela: " + x.Exception);
            x.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => { Log.Write("Fatal: " + x.ExceptionObject); _hub?.Dispose(); };
        SessionEnding += (_, _) => _hub?.Dispose();

        Theme.Start();
        var settings = Settings.Load();
        // Antes de pegar no som, para a troca de versão não se ouvir.
        if (settings.AutoUpdate && Updater.Install(e.Args.Contains("--bandeja"))) { Shutdown(); return; }
        _hub = new Hub(settings);
        _shell = new Shell(_hub);
        if (!e.Args.Contains("--bandeja")) _shell.Open();
        ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) => Dispatcher.BeginInvoke(() => _shell.Open()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(() => _shell.Quit()), null, -1, true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shell?.Dispose();
        _hub?.Dispose();
        base.OnExit(e);
    }
}
