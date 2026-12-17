using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace DockPad;

internal static class Program
{
    public static volatile bool RestartRequested;

    [STAThread]
    private static void Main()
    {
        var mutex = new Mutex(true, @"Local\DockPadWv2SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            try
            {
                Win32Native.AllowSetForegroundWindow(-1);
                using var client = new NamedPipeClientStream(".", "DockPadWakePipe", PipeDirection.Out);
                client.Connect(800);
                using var sw = new StreamWriter(client, Encoding.UTF8);
                sw.Write("open");
                sw.Flush();
            }
            catch { }
            return;
        }

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new DockApp());
        }
        finally
        {
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }

        // 在互斥锁完全释放后再拉起新进程，避免重启瞬间撞上单实例锁
        if (RestartRequested)
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true }); }
            catch { }
        }
    }
}
