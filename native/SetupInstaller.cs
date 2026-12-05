using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WaterTubeSetup
{
    static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
    }

    class InstallerForm : Form
    {
        private readonly TextBox _dirBox;
        private readonly Label _spaceLabel;
        private readonly Label _statusLabel;
        private readonly ProgressBar _bar;
        private readonly Button _browseBtn;
        private readonly Button _installBtn;
        private readonly CheckBox _desktopCheck;
        private readonly CheckBox _startMenuCheck;
        private readonly CheckBox _launchCheck;

        public InstallerForm()
        {
            Text = "WaterTube Remote v1.2.0 安装向导";
            ClientSize = new Size(560, 380);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(238, 244, 255);
            Font = new Font("Microsoft YaHei UI", 9.5f);

            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = Color.White
            };

            var title = new Label
            {
                Text = "安装 WaterTube Remote",
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(11, 19, 36),
                Location = new Point(24, 14),
                AutoSize = true
            };
            var subtitle = new Label
            {
                Text = "纯原生轻量远控 · 零 127.0.0.1 / 零 WebView · 接力远控 & Ultra File",
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Location = new Point(26, 44),
                AutoSize = true
            };
            headerPanel.Controls.Add(title);
            headerPanel.Controls.Add(subtitle);

            var dirLabel = new Label
            {
                Text = "选择安装目录：",
                ForeColor = Color.FromArgb(11, 19, 36),
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                Location = new Point(24, 96),
                AutoSize = true
            };

            _dirBox = new TextBox
            {
                Text = Program.GetSmartDefaultInstallDir(),
                Location = new Point(24, 124),
                Size = new Size(416, 28),
                BackColor = Color.White
            };
            _dirBox.TextChanged += (s, e) => UpdateSpaceReadout();

            _browseBtn = new Button
            {
                Text = "浏览...",
                Location = new Point(448, 123),
                Size = new Size(88, 29),
                BackColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _browseBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            _browseBtn.Click += (s, e) => BrowseFolder();

            _spaceLabel = new Label
            {
                Location = new Point(24, 158),
                Size = new Size(512, 22),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = Color.FromArgb(71, 85, 105)
            };

            _desktopCheck = new CheckBox
            {
                Text = "创建桌面快捷方式",
                Checked = true,
                Location = new Point(24, 192),
                Size = new Size(220, 26)
            };

            _startMenuCheck = new CheckBox
            {
                Text = "创建开始菜单快捷方式",
                Checked = true,
                Location = new Point(260, 192),
                Size = new Size(240, 26)
            };

            _launchCheck = new CheckBox
            {
                Text = "安装完成后立即启动 WaterTube Remote（托盘驻留）",
                Checked = true,
                Location = new Point(24, 224),
                Size = new Size(440, 26)
            };

            _statusLabel = new Label
            {
                Text = "准备就绪，请确认安装路径后点击“立即安装”。",
                Location = new Point(24, 264),
                Size = new Size(512, 22),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = Color.FromArgb(51, 65, 85)
            };

            _bar = new ProgressBar
            {
                Location = new Point(24, 292),
                Size = new Size(512, 16),
                Style = ProgressBarStyle.Blocks
            };

            _installBtn = new Button
            {
                Text = "立即安装",
                BackColor = Color.FromArgb(0, 88, 214),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Location = new Point(406, 324),
                Size = new Size(130, 38),
                Cursor = Cursors.Hand
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += (s, e) => RunInstallGui();

            var cancelBtn = new Button
            {
                Text = "取消",
                BackColor = Color.White,
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                Location = new Point(304, 324),
                Size = new Size(92, 38)
            };
            cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            cancelBtn.Click += (s, e) => Close();

            Controls.AddRange(new Control[]
            {
                headerPanel, dirLabel, _dirBox, _browseBtn, _spaceLabel,
                _desktopCheck, _startMenuCheck, _launchCheck,
                _statusLabel, _bar, cancelBtn, _installBtn
            });

            UpdateSpaceReadout();
        }

        private void BrowseFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 WaterTube Remote 安装目录";
                dlg.SelectedPath = _dirBox.Text.Trim();
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    string p = dlg.SelectedPath.TrimEnd('\\');
                    if (!p.EndsWith("WaterTubeRemote", StringComparison.OrdinalIgnoreCase))
                    {
                        p = Path.Combine(p, "WaterTubeRemote");
                    }
                    _dirBox.Text = p;
                }
            }
        }

        private void UpdateSpaceReadout()
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(_dirBox.Text.Trim()));
                var di = new DriveInfo(root);
                double freeGb = di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                _spaceLabel.Text = string.Format("所需磁盘空间：约 0.4 MB  |  目标磁盘 ({0}) 可用空间：{1:F2} GB", root, freeGb);
            }
            catch
            {
                _spaceLabel.Text = "所需磁盘空间：约 0.4 MB（请输入有效本地路径）";
            }
        }

        private void RunInstallGui()
        {
            string targetDir = _dirBox.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("请先选择安装目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _installBtn.Enabled = false;
            _browseBtn.Enabled = false;
            _dirBox.Enabled = false;
            _bar.Value = 35;
            _statusLabel.Text = "正在写入文件与注册快捷方式…";
            Application.DoEvents();

            try
            {
                Program.PerformInstall(targetDir, _desktopCheck.Checked, _startMenuCheck.Checked);
                _bar.Value = 100;
                _statusLabel.Text = "安装完成！";
                if (_launchCheck.Checked)
                {
                    string exe = Path.Combine(targetDir, "WaterTubeRemote.exe");
                    if (File.Exists(exe))
                    {
                        Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = targetDir });
                    }
                }
                MessageBox.Show("WaterTube Remote 已安装至：\n" + targetDir, "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                _installBtn.Enabled = true;
                _browseBtn.Enabled = true;
                _dirBox.Enabled = true;
                MessageBox.Show("安装失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Program
    {
        public static string GetSmartDefaultInstallDir()
        {
            try
            {
                var d = new DriveInfo("D:\\");
                if (d.IsReady && d.AvailableFreeSpace > 512L * 1024L * 1024L)
                {
                    return @"D:\WaterTubeRemote";
                }
            }
            catch { }
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "WaterTubeRemote"
            );
        }

        [STAThread]
        static void Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }

            bool silent = false;
            bool createShortcuts = false;
            string customDir = null;
            foreach (var a in args)
            {
                if (a == "--silent") silent = true;
                else if (a == "--shortcuts") createShortcuts = true;
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                {
                    customDir = a.Substring(6).Trim('"');
                }
            }

            if (silent)
            {
                PerformInstall(customDir ?? GetSmartDefaultInstallDir(), createShortcuts, createShortcuts);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
        }

        public static void PerformInstall(string installDir, bool createDesktopShortcut, bool createStartMenuShortcut)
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

            string targetExe = Path.Combine(installDir, "WaterTubeRemote.exe");
            string iconPath = Path.Combine(installDir, "assets", "icon.ico");
            string uninstallBat = Path.Combine(installDir, "uninstall.bat");

            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WaterTube Remote.lnk");
            string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WaterTube Remote");
            string startLnk = Path.Combine(startDir, "WaterTube Remote.lnk");

            if (createDesktopShortcut) CreateShortcut(desktopLnk, targetExe, installDir, iconPath);
            if (createStartMenuShortcut)
            {
                Directory.CreateDirectory(startDir);
                CreateShortcut(startLnk, targetExe, installDir, iconPath);
            }

            string batContent =
                "@echo off\r\n" +
                "taskkill /F /IM WaterTubeRemote.exe >nul 2>&1\r\n" +
                "taskkill /F /IM WaterTubeHost.exe >nul 2>&1\r\n" +
                "del /F /Q \"" + desktopLnk + "\" >nul 2>&1\r\n" +
                "rmdir /S /Q \"" + startDir + "\" >nul 2>&1\r\n" +
                "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\WaterTubeRemote\" /f >nul 2>&1\r\n" +
                "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v WaterTubeRemote /f >nul 2>&1\r\n" +
                "cd /d \"%TEMP%\"\r\n" +
                "rmdir /S /Q \"" + installDir + "\"\r\n";
            File.WriteAllText(uninstallBat, batContent, Encoding.Default);

            try
            {
                using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WaterTubeRemote"))
                {
                    if (reg != null)
                    {
                        reg.SetValue("DisplayName", "WaterTube Remote");
                        reg.SetValue("DisplayVersion", "1.2.0");
                        reg.SetValue("Publisher", "WaterTube");
                        reg.SetValue("InstallLocation", installDir);
                        reg.SetValue("DisplayIcon", iconPath);
                        reg.SetValue("UninstallString", "\"" + uninstallBat + "\"");
                        reg.SetValue("NoModify", 1);
                        reg.SetValue("NoRepair", 1);
                    }
                }
            }
            catch { }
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
