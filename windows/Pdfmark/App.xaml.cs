using System.Runtime.InteropServices;
using System.Windows;
using Pdfmark.Core;

namespace Pdfmark;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    static extern bool TerminateProcess(IntPtr process, uint exitCode);

    /// <summary>Windows' PDF reader (Windows.Data.Pdf) can crash while it is unloaded as a process ends,
    /// on some graphics drivers. Everything Pdfmark keeps is saved by now, so the process ends here,
    /// with its exit code, without unloading it.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        Console.Out.Flush();
        TerminateProcess(GetCurrentProcess(), unchecked((uint)e.ApplicationExitCode));
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        var sharedDir = SharedFiles.Locate(AppContext.BaseDirectory);
        if (sharedDir == null)
        {
            MessageBox.Show("Pdfmark's shared files are missing. Please download Pdfmark again.", "Pdfmark");
            Shutdown(1);
            return;
        }
        var shared = SharedFiles.Load(sharedDir);

        if (args.Length >= 2 && args[0] == "--self-test")
        {
            Shutdown(await SelfTest.Run(shared, args[1]));
            return;
        }

        var state = new AppState(shared);
        var window = new MainWindow(state);
        window.Closed += (_, _) =>
        {
            state.CleanUp();
            Shutdown();
        };
        window.Show();
        if (args.Length >= 2 && args[0] == "--screenshots")
        {
            Shutdown(await Screenshots.Run(state, window, args[1]));
            return;
        }
        // Files opened with Pdfmark from File Explorer.
        if (args.Length > 0) state.Open(args.Where(File.Exists).ToList());
    }
}
