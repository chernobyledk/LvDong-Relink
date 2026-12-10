using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("LvDong Relink")]
[assembly: AssemblyProduct("LvDong Relink")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0-public-preview")]

internal static class Launcher
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--qa-profile")) return 2;
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string desktop = Path.Combine(root, "Ameki", "LvDongRelink.Desktop.exe");

        try
        {
            if (!File.Exists(desktop))
            {
                MessageBox.Show("请完整解压 LvDong Relink，并保留启动文件旁的 Ameki 文件夹。",
                    "LvDong Relink", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            using (Process child = Process.Start(new ProcessStartInfo
            {
                FileName = desktop,
                Arguments = args.Length == 1 ? "--qa-profile" : "",
                WorkingDirectory = root,
                UseShellExecute = false
            }))
            {
                return child == null ? 1 : 0;
            }
        }
        catch (Win32Exception)
        {
            MessageBox.Show("启动失败。请确认已完整解压，并检查 Windows x64 和 .NET Framework 4.8 运行环境。",
                "LvDong Relink", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
