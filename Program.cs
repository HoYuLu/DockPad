using System.IO.Pipes;
using System.Text;

namespace DockPad;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\DockPadWv2SingleInstance", out bool createdNew);
        if (!createdNew)
        {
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

        ApplicationConfiguration.Initialize();
        Application.Run(new DockApp());
    }
}
