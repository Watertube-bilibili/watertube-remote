using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace WaterTubeLauncher
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.Combine(baseDir, "scripts", "launch-desktop.js");
            if (!File.Exists(scriptPath))
            {
                MessageBox.Show("找不到启动脚本：" + scriptPath, "WaterTube Remote", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string nodeExe = FindNodeExe();
            if (nodeExe == null)
            {
                MessageBox.Show("未检测到 Node.js（请先安装 Node.js >= 20）。", "WaterTube Remote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                Arguments = "\"" + scriptPath + "\"",
                WorkingDirectory = baseDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }

        static string FindNodeExe()
        {
            string[] known = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"),
                @"D:\nodejs\node.exe",
                @"C:\nodejs\node.exe"
            };
            foreach (var k in known)
            {
                if (File.Exists(k)) return k;
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';'))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "node.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return null;
        }
    }
}
