using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Windows;

namespace DockPad;

internal static class Program
{
    public static volatile bool RestartRequested;

    [STAThread]
    private static void Main()
    {
        var mutex = new Mutex(true, @"Local\DockPadNativeSingleInstance", out bool createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            try
            {
                Win32Native.AllowSetForegroundWindow(-1);
                long clickMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                try { clickMs = new DateTimeOffset(Process.GetCurrentProcess().StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(); } catch { }
                using var client = new NamedPipeClientStream(".", "DockPadWakePipe", PipeDirection.Out);
                client.Connect(800);
                using var sw = new StreamWriter(client, Encoding.UTF8);
                sw.Write($"toggle:{clickMs}");
                sw.Flush();
            }
            catch { }
            return;
        }

        try
        {
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var controller = new NativeDockApp();
            app.Startup += (_, _) => controller.Start();
            app.Run();
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }

        if (RestartRequested)
        {
            try { Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath) { UseShellExecute = true }); }
            catch { }
        }
    }
}
