using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using WaterTubeDesktop;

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
        private readonly double _payloadMb;

        public InstallerForm()
        {
            Text = "安装水管远控 · WaterTube Remote " + Program.Version;
            _payloadMb = Program.GetPayloadSize() / (1024.0 * 1024.0);
            bool vcReady = Program.HasVisualCpp();
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(560, 380);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(244, 247, 252);
            Font = AppFonts.Create(9.5f);

            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = Color.White
            };

            var title = new Label
            {
                Text = "水管远控    WaterTube Remote",
                Font = AppFonts.Create(14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(11, 19, 36),
                Location = new Point(24, 14),
                AutoSize = true
            };
            var subtitle = new Label
            {
                Text = "Windows x64    /    v" + Program.Version + "    /    使用 HarmonyOS Sans" +
                    (AppFonts.SystemInstalled ? "" : "（将为当前用户安装）"),
                Font = AppFonts.Create(9f),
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
                Font = AppFonts.Create(9.5f, FontStyle.Bold),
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
                Font = AppFonts.Create(8.5f),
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
                Text = "安装完成后启动水管远控",
                Checked = vcReady,
                Enabled = vcReady,
                Location = new Point(24, 224),
                Size = new Size(440, 26)
            };

            _statusLabel = new Label
            {
                Text = vcReady ? "准备就绪" : "运行前请先安装 Microsoft Visual C++ x64 运行库。",
                Location = new Point(24, 264),
                Size = new Size(386, 26),
                Font = AppFonts.Create(9f),
                ForeColor = Color.FromArgb(51, 65, 85)
            };

            var vcLink = new LinkLabel
            {
                Text = "下载运行库",
                Location = new Point(424, 264),
                AutoSize = true,
                Visible = !vcReady
            };
            vcLink.LinkClicked += (s, e) => Process.Start("https://aka.ms/vs/17/release/vc_redist.x64.exe");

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
                Font = AppFonts.Create(10f, FontStyle.Bold),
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
                _desktopCheck, _startMenuCheck, _launchCheck, vcLink,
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
                    string p = dlg.SelectedPath;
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
                _spaceLabel.Text = string.Format("安装大小约 {0:F1} MB     ·     {1} 可用空间 {2:F1} GB", _payloadMb, root, freeGb);
            }
            catch
            {
                _spaceLabel.Text = "请选择本地安装目录。";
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
            Refresh();

            try
            {
                string fontWarning;
                targetDir = Program.PerformInstall(targetDir, _desktopCheck.Checked, _startMenuCheck.Checked, false,
                    out fontWarning);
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
                MessageBox.Show("WaterTube Remote 已安装至：\n" + targetDir +
                    (fontWarning == null ? "" : "\n\n" + fontWarning),
                    "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        internal const string Registration = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WaterTubeRemote";
        internal static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        internal static bool HasVisualCpp()
        {
            foreach (string name in new string[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
                if (!File.Exists(Path.Combine(Environment.SystemDirectory, name))) return false;
            return true;
        }

        internal static string InstalledDirectory()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Registration))
                return key == null ? "" : Convert.ToString(key.GetValue("InstallLocation"));
        }

        public static string GetSmartDefaultInstallDir()
        {
            string current = InstalledDirectory();
            if (!string.IsNullOrWhiteSpace(current) && File.Exists(Path.Combine(current, "WaterTubeRemote.exe")))
                return current;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "WaterTubeRemote");
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            bool silent = false, shortcuts = false, extractOnly = false;
            string customDir = null;
            foreach (var a in args)
            {
                if (a == "--silent") silent = true;
                else if (a == "--shortcuts") shortcuts = true;
                else if (a == "--extract-only") extractOnly = true;
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                    customDir = a.Substring(6).Trim('"');
                else return 2;
            }
            if (silent || extractOnly)
            {
                if (extractOnly && (string.IsNullOrWhiteSpace(customDir) || shortcuts)) return 2;
                try
                {
                    string fontWarning;
                    PerformInstall(customDir ?? GetSmartDefaultInstallDir(), shortcuts, shortcuts, extractOnly,
                        out fontWarning);
                    if (fontWarning != null) Console.Error.WriteLine(fontWarning);
                    return 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }

            AppFonts.Initialize(ReadPreviewFont);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
            return 0;
        }

        internal static string NormalizeRoot(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new IOException("请选择本地安装目录。");
            string root = Path.GetFullPath(directory.Trim());
            if (root.StartsWith(@"\\") || root.Length <= Path.GetPathRoot(root).Length)
                throw new IOException("请使用本机磁盘中的单独文件夹。");
            root = root.TrimEnd(Path.DirectorySeparatorChar);
            CheckLocalPath(root);
            return root;
        }

        internal static void CheckLocalPath(string path)
        {
            if ((Directory.Exists(path) || File.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装文件路径不能是链接或重定向目录。");
        }

        internal static string PayloadPath(string root, string relative)
        {
            if (Path.IsPathRooted(relative) || relative.Contains(":")) throw new IOException("文件路径无效。");
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("文件超出安装目录。");
            for (string p = path; p.Length > root.Length; p = Path.GetDirectoryName(p))
                CheckLocalPath(p);
            return path;
        }

        static Stream Resource(string name)
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (stream == null) throw new InvalidDataException("缺少安装资源 " + name);
            return stream;
        }

        internal static byte[] ReadPreviewFont(string name)
        {
            using (var zip = new ZipArchive(Resource("Payload.zip"), ZipArchiveMode.Read))
            {
                var entry = zip.GetEntry("fonts/" + name);
                if (entry == null || entry.Length > 16 * 1024 * 1024)
                    throw new InvalidDataException("安装包缺少有效的字体文件。");
                using (var input = entry.Open())
                using (var data = new MemoryStream((int)entry.Length))
                {
                    input.CopyTo(data);
                    return data.ToArray();
                }
            }
        }

        public static long GetPayloadSize()
        {
            long bytes;
            using (var uninstaller = Resource("Uninstall.exe")) bytes = uninstaller.Length;
            using (var zip = new ZipArchive(Resource("Payload.zip"), ZipArchiveMode.Read))
                foreach (var entry in zip.Entries) bytes += entry.Length;
            return bytes;
        }

        sealed class PayloadFile
        {
            internal readonly string Destination, Pending, Backup;
            internal readonly ZipArchiveEntry Entry;
            internal bool Installed;

            internal PayloadFile(string destination, ZipArchiveEntry entry, bool upgrade)
            {
                Destination = destination;
                Entry = entry;
                if (Directory.Exists(destination))
                    throw new IOException("目标文件与已有目录重名：" + destination);
                string prefix = destination + "." + Guid.NewGuid().ToString("N");
                Pending = prefix + ".tmp";
                if (!File.Exists(destination)) return;
                if (!upgrade) throw new IOException("目标文件已存在，请选择独立的空文件夹。");
                EnsureClosed(destination);
                Backup = prefix + ".bak";
            }
        }

        static void DeleteTemporary(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void WritePayload(List<PayloadFile> files)
        {
            bool complete = false;
            try
            {
                // Finish all decompression and writes before touching any installed file.
                foreach (var file in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Destination));
                    using (var source = file.Entry == null ? Resource("Uninstall.exe") : file.Entry.Open())
                    using (var output = new FileStream(file.Pending, FileMode.CreateNew, FileAccess.Write))
                        source.CopyTo(output);
                }
                foreach (var file in files)
                {
                    if (file.Backup != null) File.Replace(file.Pending, file.Destination, file.Backup);
                    else File.Move(file.Pending, file.Destination);
                    file.Installed = true;
                }
                complete = true;
            }
            catch (Exception error)
            {
                // A file may have been opened since the initial checks.
                string failed = null;
                for (int i = files.Count - 1; i >= 0; i--)
                {
                    var file = files[i];
                    try
                    {
                        if (file.Backup != null && (file.Installed || File.Exists(file.Backup)))
                        {
                            if (File.Exists(file.Destination)) File.Replace(file.Backup, file.Destination, null);
                            else File.Move(file.Backup, file.Destination);
                        }
                        else if (file.Installed && file.Backup == null) File.Delete(file.Destination);
                    }
                    catch (Exception) { failed = file.Backup ?? file.Destination; }
                }
                if (failed != null)
                    throw new IOException("安装失败，无法完全恢复原文件，请检查：" + failed, error);
                throw;
            }
            finally
            {
                foreach (var file in files)
                {
                    DeleteTemporary(file.Pending);
                    if (complete && file.Backup != null) DeleteTemporary(file.Backup);
                }
            }
        }

        static bool InstallFiles(string root, bool extractOnly)
        {
            string exe = PayloadPath(root, "WaterTubeRemote.exe");
            string uninstaller = PayloadPath(root, "Uninstall.exe");
            bool upgrade = !extractOnly && File.Exists(exe);
            if (!upgrade && !extractOnly && File.Exists(uninstaller))
                throw new IOException("目标目录已有其他卸载程序，请选择独立的空文件夹。");
            using (var zip = new ZipArchive(Resource("Payload.zip"), ZipArchiveMode.Read))
            {
                var files = new List<PayloadFile>();
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    files.Add(new PayloadFile(PayloadPath(root, entry.FullName), entry, upgrade));
                }
                if (!extractOnly) files.Add(new PayloadFile(uninstaller, null, upgrade));
                WritePayload(files);
            }
            return upgrade;
        }

        public static string PerformInstall(string directory, bool desktop, bool start, bool extractOnly,
            out string fontWarning)
        {
            fontWarning = null;
            string root = NormalizeRoot(directory);
            bool upgrade = InstallFiles(root, extractOnly);
            if (extractOnly) return root;

            string exe = Path.Combine(root, "WaterTubeRemote.exe");
            string uninstaller = Path.Combine(root, "Uninstall.exe");
            if (desktop) Shortcut(DesktopLink, exe, false);
            if (start) Shortcut(StartLink, exe, false);

            using (var reg = Registry.CurrentUser.CreateSubKey(Registration))
            {
                // The old registered batch file erased the entire selected folder.
                // Preserve it as inert text when upgrading that same installation.
                string legacy = Path.Combine(root, "uninstall.bat");
                if (upgrade && string.Equals(Convert.ToString(reg.GetValue("UninstallString")).Trim('"'),
                    legacy, StringComparison.OrdinalIgnoreCase) && File.Exists(legacy) && !File.Exists(legacy + ".txt"))
                {
                    CheckLocalPath(legacy);
                    File.Move(legacy, legacy + ".txt");
                }
                reg.SetValue("DisplayName", "水管远控 · WaterTube Remote");
                reg.SetValue("DisplayVersion", Version);
                reg.SetValue("Publisher", "WaterTube");
                reg.SetValue("InstallLocation", root);
                reg.SetValue("DisplayIcon", exe);
                reg.SetValue("UninstallString", "\"" + uninstaller + "\"");
                reg.SetValue("NoModify", 1);
                reg.SetValue("NoRepair", 1);
            }
            fontWarning = UserFonts.Install(root);
            return root;
        }

        internal static void EnsureClosed(string path)
        {
            try { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException)
            {
                throw new IOException("无法访问 " + path + "。请右键单击任务栏右下角的水管远控图标，选择「退出水管远控」，并关闭其他占用该文件的程序后重试。");
            }
        }

        internal static string DesktopLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WaterTube Remote.lnk"); }
        }
        internal static string StartLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WaterTube Remote", "WaterTube Remote.lnk"); }
        }

        internal static void Shortcut(string shortcutPath, string targetPath, bool remove)
        {
            if (remove && !File.Exists(shortcutPath)) return;
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            if (!remove) Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            if (remove)
            {
                if (string.Equals((string)shortcut.TargetPath, targetPath, StringComparison.OrdinalIgnoreCase))
                    File.Delete(shortcutPath);
                return;
            }
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
            shortcut.IconLocation = targetPath + ",0";
            shortcut.Description = "水管远控 · WaterTube Remote";
            shortcut.Save();
        }
    }

    // Only a completed GUI or silent install reaches this code. The user owns
    // these copies independently of the application and its uninstaller.
    internal static class UserFonts
    {
        const string FontKey = @"Software\Microsoft\Windows NT\CurrentVersion\Fonts";
        static readonly string[] Entries = {
            AppFonts.Preferred + " (TrueType)", AppFonts.Preferred + " Bold (TrueType)"
        };

        internal static string Install(string root)
        {
            try
            {
                if (AppFonts.SystemInstalled) return null;
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) throw new IOException("找不到当前用户的字体目录。");
                string folder = Path.Combine(local, "Microsoft", "Windows", "Fonts");
                using (var key = Registry.CurrentUser.CreateSubKey(FontKey))
                {
                    Write(root, folder,
                        name => Array.Exists(key.GetValueNames(),
                            value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase)),
                        (name, path) => key.SetValue(name, path, RegistryValueKind.String));
                }
                int regular = AddFontResourceExW(Path.Combine(folder, AppFonts.Regular), 0, IntPtr.Zero);
                int bold = AddFontResourceExW(Path.Combine(folder, AppFonts.Bold), 0, IntPtr.Zero);
                SendNotifyMessageW(new IntPtr(0xffff), 0x001D, IntPtr.Zero, IntPtr.Zero); // WM_FONTCHANGE
                if (regular == 0 || bold == 0)
                    return "当前用户的 HarmonyOS Sans 字体可能需重新登录后生效。水管远控可使用内置字体。";
                return null;
            }
            catch (Exception error)
            {
                return "未能为当前用户安装 HarmonyOS Sans，水管远控将使用内置字体。\n" + error.Message;
            }
        }

        internal static void Write(string root, string folder, Func<string, bool> exists,
            Action<string, string> register)
        {
            foreach (string entry in Entries)
                if (exists(entry)) throw new IOException("已保留现有字体注册项。");

            Program.CheckLocalPath(folder);
            var files = new[] { AppFonts.Regular, AppFonts.Bold, AppFonts.License };
            var paths = new string[files.Length];
            var copies = new byte[files.Length][];
            // Verify both weights and the original license before making any changes.
            for (int i = 0; i < files.Length; ++i)
            {
                string name = files[i];
                string source = Program.PayloadPath(root, Path.Combine("fonts", name));
                paths[i] = Program.PayloadPath(folder,
                    name == AppFonts.License ? "HarmonyOS_Sans_SC_WaterTube_LICENSE.txt" : name);
                if (Directory.Exists(paths[i])) throw new IOException("字体文件与已有目录重名。");
                if (File.Exists(paths[i])) AppFonts.Verify(name, File.ReadAllBytes(paths[i]));
                else copies[i] = AppFonts.Verify(name, File.ReadAllBytes(source));
            }

            Directory.CreateDirectory(folder);
            for (int i = files.Length - 1; i >= 0; --i)
            {
                if (copies[i] == null) continue;
                using (var output = new FileStream(paths[i], FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(copies[i], 0, copies[i].Length);
            }
            for (int i = 0; i < Entries.Length; ++i)
            {
                if (exists(Entries[i])) throw new IOException("已保留现有字体注册项。");
                register(Entries[i], paths[i]);
            }
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int AddFontResourceExW(string path, uint flags, IntPtr reserved);
        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool SendNotifyMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    }

    // Never remove the selected folder recursively. Only remove files listed in
    // the signed-in user's installation and keep their settings and downloads.
    static class Uninstaller
    {
        [STAThread]
        static int Main(string[] args)
        {
            const string title = "卸载水管远控";
            try
            {
                string root = Program.NormalizeRoot(Program.InstalledDirectory());
                string original = Program.PayloadPath(root, "Uninstall.exe");
                string exe = Program.PayloadPath(root, "WaterTubeRemote.exe");
                if (args.Length == 0)
                {
                    if (!string.Equals(original, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return 2;
                    if (MessageBox.Show("卸载 " + root + " 中的水管远控？\r\n个人设置和下载文件将保留。", title,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return 0;
                    if (File.Exists(exe)) Program.EnsureClosed(exe);
                    // Run a temporary copy so the installed executable can be removed.
                    string temp = Path.Combine(Path.GetTempPath(), "WaterTube-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                    File.Copy(original, temp);
                    Process.Start(new ProcessStartInfo {
                        FileName = temp, Arguments = "--remove " + Process.GetCurrentProcess().Id, UseShellExecute = false
                    });
                    return 0;
                }
                int parentId;
                if (args.Length != 2 || args[0] != "--remove" || !int.TryParse(args[1], out parentId) ||
                    !string.Equals(Path.GetDirectoryName(Application.ExecutablePath), Path.GetTempPath().TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase)) return 2;
                try { using (var parent = Process.GetProcessById(parentId)) parent.WaitForExit(5000); }
                catch (ArgumentException) { /* already closed */ }
                if (File.Exists(exe)) Program.EnsureClosed(exe);
                var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("InstalledFiles")))
                {
                    string name;
                    while ((name = reader.ReadLine()) != null)
                    {
                        if (name.Length == 0) continue;
                        string file = Program.PayloadPath(root, name);
                        if (File.Exists(file)) File.Delete(file);
                        for (string dir = Path.GetDirectoryName(file); dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
                            directories.Add(dir);
                    }
                }
                Program.Shortcut(Program.DesktopLink, exe, true);
                Program.Shortcut(Program.StartLink, exe, true);
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (run != null && string.Equals(Convert.ToString(run.GetValue("WaterTubeRemote")).Trim('"'),
                        exe, StringComparison.OrdinalIgnoreCase)) run.DeleteValue("WaterTubeRemote", false);
                }
                File.Delete(original);
                Registry.CurrentUser.DeleteSubKey(Program.Registration, false);
                var ordered = new List<string>(directories);
                ordered.Sort((a, b) => b.Length.CompareTo(a.Length));
                ordered.Add(Path.GetDirectoryName(Program.StartLink));
                ordered.Add(root);
                foreach (var dir in ordered)
                {
                    try { Directory.Delete(dir, false); }
                    catch (IOException) { /* absent or still holds user files */ }
                }
                MessageBox.Show("水管远控已卸载。", title);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}
