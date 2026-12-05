using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;

namespace WaterTubeSetup
{
    class InstallerForm : Form
    {
        private readonly string _installDir;
        private readonly Label _statusLabel;
        private readonly ProgressBar _bar;
        private readonly Button _installBtn;
        private readonly CheckBox _launchCheck;

        public InstallerForm()
        {
            _installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "WaterTubeRemote"
            );

            Text = "WaterTube Remote v1.0.0 安装向导";
            Size = new Size(460, 270);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(238, 244, 255);

            var title = new Label
            {
                Text = "WaterTube Remote 安装程序",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                ForeColor = Color.FromArgb(11, 19, 36),
                Location = new Point(24, 20),
                Size = new Size(400, 32)
            };

            var pathLbl = new Label
            {
                Text = "安装目录：" + _installDir,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(51, 65, 85),
                Location = new Point(24, 58),
                Size = new Size(400, 34)
            };

            _statusLabel = new Label
            {
                Text = "点击“立即安装”将部署 P2P 远程控制客户端并创建桌面快捷方式。",
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(51, 65, 85),
                Location = new Point(24, 98),
                Size = new Size(400, 26)
            };

            _bar = new ProgressBar
            {
                Location = new Point(24, 130),
                Size = new Size(396, 18),
                Style = ProgressBarStyle.Blocks
            };

            _launchCheck = new CheckBox
            {
                Text = "安装完成后立即启动 WaterTube Remote",
                Checked = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(11, 19, 36),
                Location = new Point(24, 162),
                Size = new Size(280, 26)
            };

            _installBtn = new Button
            {
                Text = "立即安装",
                BackColor = Color.FromArgb(0, 88, 214),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                Location = new Point(308, 174),
                Size = new Size(112, 36)
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += (s, e) => RunInstallGui();

            Controls.AddRange(new Control[] { title, pathLbl, _statusLabel, _bar, _launchCheck, _installBtn });
        }

        private void RunInstallGui()
        {
            _installBtn.Enabled = false;
            _bar.Value = 35;
            _statusLabel.Text = "正在解压安装文件…";
            Application.DoEvents();
            try
            {
                Program.PerformInstall(_installDir);
                _bar.Value = 100;
                _statusLabel.Text = "安装完成！已创建桌面与开始菜单快捷方式。";
                if (_launchCheck.Checked)
                {
                    string launcher = Path.Combine(_installDir, "WaterTubeLauncher.exe");
                    if (File.Exists(launcher)) Process.Start(launcher);
                }
                MessageBox.Show("WaterTube Remote 安装成功！", "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                _installBtn.Enabled = true;
                MessageBox.Show("安装失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool silent = false;
            foreach (var a in args) if (a == "--silent") silent = true;

            if (silent)
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "WaterTubeRemote"
                );
                PerformInstall(dir);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
        }

        public static void PerformInstall(string installDir)
        {
            Directory.CreateDirectory(installDir);
            string tempZip = Path.Combine(Path.GetTempPath(), "watertube-payload-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.zip"))
                {
                    if (res == null) throw new InvalidOperationException("安装包载荷丢失");
                    using (var fs = File.Create(tempZip)) res.CopyTo(fs);
                }
                using (var archive = ZipFile.OpenRead(tempZip))
                {
                    foreach (var entry in archive.Entries)
                    {
                        string destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                        if (!destPath.StartsWith(Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destPath);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                            entry.ExtractToFile(destPath, true);
                        }
                    }
                }
            }
            finally
            {
                if (File.Exists(tempZip)) try { File.Delete(tempZip); } catch { }
            }

            string targetExe = Path.Combine(installDir, "WaterTubeLauncher.exe");
            string iconPath = Path.Combine(installDir, "assets", "icon.ico");
            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WaterTube Remote.lnk");
            string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WaterTube Remote");
            Directory.CreateDirectory(startDir);
            string startLnk = Path.Combine(startDir, "WaterTube Remote.lnk");

            CreateShortcut(desktopLnk, targetExe, installDir, iconPath);
            CreateShortcut(startLnk, targetExe, installDir, iconPath);
        }

        static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string iconPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDir;
            if (File.Exists(iconPath)) shortcut.IconLocation = iconPath;
            shortcut.Description = "WaterTube Remote — P2P 远程控制";
            shortcut.Save();
        }
    }
}
