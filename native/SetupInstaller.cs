using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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

    // Setup compiles separately from the viewer. Keep native button, edit and
    // check semantics while drawing the same rounded surfaces as the desktop.
    class SetupSheet : Form
    {
        protected static readonly Color Canvas = Color.FromArgb(243,246,251), Line = Color.FromArgb(220,228,241),
            Ink = Color.FromArgb(24,39,68), Muted = Color.FromArgb(89,107,134), Blue = Color.FromArgb(30,97,230),
            Field = Color.FromArgb(249,251,255);
        protected readonly float scale;
        protected int P(int n) { return (int)Math.Round(n*scale); }
        protected Font Face(int size,bool bold=false)
        {
            return AppFonts.Create(P(size), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        protected Rectangle Box(int x,int y,int w,int h)
        {
            return Rectangle.FromLTRB(P(x),P(y),P(x+w),P(y+h));
        }
        protected T Put<T>(T c,int x,int y,int w,int h) where T:Control
        {
            c.Bounds=Box(x,y,w,h);
            c.TabIndex=Controls.Count;
            Controls.Add(c);
            return c;
        }
        protected Label Caption(string text,int x,int y,int w,int h,Color color,int size=13,bool bold=false)
        {
            return Put(new Label { Text=text, UseMnemonic=false, AutoEllipsis=true, ForeColor=color,
                BackColor=Color.Transparent, Font=Face(size,bold), TextAlign=ContentAlignment.MiddleLeft },x,y,w,h);
        }

        protected void Round(Graphics g,Rectangle area,int radius,Color fill,Color border)
        {
            WaterTubeDesktop.Ink.Round(g,area,radius,fill,border);
        }

        sealed class SheetButton : Button
        {
            internal bool Primary, Chrome, Danger;
            bool hover, pressed;
            public SheetButton()
            {
                FlatStyle=FlatStyle.Flat;
                FlatAppearance.BorderSize=0;
                Cursor=Cursors.Hand;
                MouseEnter+=(s,e)=>{hover=true;Invalidate();};
                MouseLeave+=(s,e)=>{hover=pressed=false;Invalidate();};
                MouseDown+=(s,e)=>{pressed=true;Invalidate();};
                MouseUp+=(s,e)=>{pressed=false;Invalidate();};
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var form=(SetupSheet)Parent;
                Color fill=!Enabled ? Line : Danger ? pressed ? Color.FromArgb(145,29,54) :
                    hover ? Color.FromArgb(174,37,65) : Color.FromArgb(193,43,72) : Primary ? pressed ? Color.FromArgb(14,67,181) :
                    hover ? Color.FromArgb(19,82,209) : Blue : pressed || hover ? Color.FromArgb(229,238,255) :
                    Chrome ? BackColor : Color.White;
                var fg=!Enabled ? Muted : Primary ? Color.White : Chrome ? Muted : Ink;
                form.Round(e.Graphics,ClientRectangle,8,fill,Primary || Chrome ? fill : Line);
                if(Focused && ShowFocusCues)
                    form.Round(e.Graphics,Rectangle.Inflate(ClientRectangle,-form.P(3),-form.P(3)),6,fill,Primary ? Color.White : Blue);
                TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,fg,
                    TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            }
        }
        protected Button Command(string text,int x,int y,int width,int height,bool primary=false,bool chrome=false,bool danger=false)
        {
            return Put(new SheetButton {Text=text,Primary=primary,Chrome=chrome,Danger=danger,Font=Face(14,primary)},x,y,width,height);
        }
        protected CheckBox Choice(string title,int x,int width,bool enabled=true)
        {
            return Put(new RoundedCheck {Text=title,BackColor=Color.White,Checked=enabled,Enabled=enabled},x,217,width,36);
        }

        protected SetupSheet(string title,int width,int height)
        {
            AutoScaleMode=AutoScaleMode.None;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))
            {
                var area=Screen.PrimaryScreen.WorkingArea;
                scale=Math.Min(g.DpiX/96f,Math.Min((area.Width-32)/548f,(area.Height-32)/352f));
            }
            WaterTubeDesktop.Ink.Scale=scale;
            Text=title;
            Font=Face(14);
            FormBorderStyle=FormBorderStyle.None;
            MaximizeBox=false;
            DoubleBuffered=true;
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(P(width),P(height));
            BackColor=Canvas;
            ForeColor=Ink;
            WindowStyle.RoundClip(this,16);
            var close=Command("×",width-46,12,32,32,false,true);
            close.AccessibleName="关闭";
            close.Font=Face(21);
            close.DialogResult=DialogResult.Cancel;
            close.Click+=(s,e)=>Close();
            close.TabStop=false;
            CancelButton=close;
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int WM_NCHITTEST=0x84,HTCLIENT=1,HTCAPTION=2;
            if(m.Msg==WM_NCHITTEST && m.Result==(IntPtr)HTCLIENT &&
                PointToClient(new Point(unchecked((int)m.LParam.ToInt64()))).Y<P(72))
                m.Result=(IntPtr)HTCAPTION;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Round(e.Graphics,ClientRectangle,16,Canvas,Line);
        }
        protected void Report(string title,string message,bool failure)
        {
            using(var dialog=new SetupNotice(title,message,failure?NoticeKind.InstallError:NoticeKind.Done))
            {
                dialog.ShowInTaskbar=false;
                dialog.ShowDialog(this);
            }
        }
    }

    enum NoticeKind { Done, InstallError, ConfirmRemoval, RemoveError }

    sealed class SetupNotice : SetupSheet
    {
        internal SetupNotice(string title,string message,NoticeKind kind):base(title,456,192)
        {
            bool confirm=kind==NoticeKind.ConfirmRemoval;
            bool failure=kind==NoticeKind.InstallError || kind==NoticeKind.RemoveError;
            message=message.Replace("\r\n","\n").Replace("\n","\r\n");
            int needed=TextRenderer.MeasureText(message,Font,new Size(P(402),int.MaxValue),
                TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
            int body=Math.Min(156,Math.Max(42,(int)Math.Ceiling(needed/scale)+4));
            ClientSize=new Size(P(456),P(body+150));
            WindowStyle.RoundClip(this,16);
            Caption(title,24,18,360,35,failure?Color.FromArgb(179,46,72):Ink,20,true);
            var result=Put(new TextBox {Text=message,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,
                BackColor=Canvas,ForeColor=Ink,TabStop=false,ScrollBars=needed>P(body)?ScrollBars.Vertical:ScrollBars.None},
                24,64,408,body);
            EditMenu.Attach(result);
            if(confirm)
            {
                var cancel=Command("取消",206,body+88,100,40);
                cancel.DialogResult=DialogResult.Cancel;
                CancelButton=cancel;
                // Enter and Escape are both safe until the user explicitly selects removal.
                AcceptButton=cancel;
                ActiveControl=cancel;
                var remove=Command("确认卸载",318,body+88,114,40,true,danger:true);
                remove.DialogResult=DialogResult.Yes;
            }
            else
            {
                var ok=Command(kind==NoticeKind.InstallError?"返回安装":failure?"关闭":"完成",318,body+88,114,40,true);
                ok.DialogResult=DialogResult.OK;
                AcceptButton=ok;
                ActiveControl=ok;
            }
        }
    }

    class InstallerForm : SetupSheet
    {
        readonly TextBox _dirBox;
        readonly Label _spaceLabel, _statusLabel;
        readonly Button _browseBtn, _installBtn;
        readonly CheckBox _desktopCheck, _startMenuCheck, _launchCheck;
        readonly double _payloadMb;
        readonly LinkLabel vcLink;
        int progress;

        public InstallerForm() : base("安装水管远控 · WaterTube Remote " + Program.Version,548,352)
        {
            _payloadMb=Program.GetPayloadSize()/(1024.0*1024.0);
            bool vcReady=Program.HasVisualCpp();
            StartPosition=FormStartPosition.CenterScreen;
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var minimize=Command("−",464,12,32,32,false,true);
            minimize.AccessibleName="最小化";
            minimize.TabStop=false;
            minimize.Font=Face(19);
            minimize.Click+=(s,e)=>WindowState=FormWindowState.Minimized;
            Caption("安装水管远控",82,14,360,32,Ink,22,true);
            Caption("WaterTube Remote    ·    Windows x64    ·    v"+Program.Version,83,47,368,22,Muted,13);

            Caption("安装位置",40,101,90,27,Ink,15,true);
            _spaceLabel=Caption("",134,101,374,27,Muted,12);
            _spaceLabel.TextAlign=ContentAlignment.MiddleRight;
            _dirBox=Put(new TextBox {Text=Program.GetSmartDefaultInstallDir(),AccessibleName="安装目录",
                BackColor=Field,ForeColor=Ink,BorderStyle=BorderStyle.None},52,144,340,24);
            EditMenu.Attach(_dirBox);
            _dirBox.Top=P(156)-_dirBox.PreferredHeight/2;
            _dirBox.TextChanged+=(s,e)=>UpdateSpaceReadout();
            _dirBox.GotFocus+=(s,e)=>Invalidate();
            _dirBox.LostFocus+=(s,e)=>Invalidate();
            _browseBtn=Command("浏览",416,136,92,40);
            _browseBtn.BackColor=Color.White;
            _browseBtn.Click+=(s,e)=>BrowseFolder();

            _desktopCheck=Choice("桌面快捷方式",37,143);
            _startMenuCheck=Choice("添加到开始菜单",197,163);
            _launchCheck=Choice("完成后启动",392,118,vcReady);
            _statusLabel=Caption(vcReady ? AppFonts.HasInstalledFaces() ? "使用系统已有的鸿蒙黑体" : "将为当前用户安装鸿蒙黑体" :
                "请先安装 Visual C++ x64 运行库",23,vcReady?294:282,239,30,Muted);
            if(!vcReady)
            {
                vcLink=Put(new LinkLabel {Text="下载运行库",LinkColor=Blue,LinkBehavior=LinkBehavior.HoverUnderline},23,315,126,26);
                vcLink.LinkClicked+=(s,e)=>Process.Start("https://aka.ms/vs/17/release/vc_redist.x64.exe");
            }
            var cancel=Command("取消",289,291,94,42);
            cancel.Click+=(s,e)=>Close();
            _installBtn=Command("立即安装",395,291,133,42,true);
            _installBtn.Click+=(s,e)=>RunInstallGui();
            AcceptButton=_installBtn;
            ActiveControl=_installBtn;
            UpdateSpaceReadout();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            if(Icon!=null) g.DrawIcon(Icon,Box(24,20,44,44));
            Round(g,Box(20,85,508,187),14,Color.White,Line);
            Round(g,Box(40,136,364,40),8,Field,_dirBox!=null && _dirBox.Focused ? Blue : Line);
            using(var pen=new Pen(Line)) g.DrawLine(pen,P(40),P(198),P(508),P(198));
            if(progress>0)
            {
                Round(g,Box(23,333,222,5),3,Line,Line);
                Round(g,Box(23,333,222*progress/100,5),3,Blue,Blue);
            }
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
                _statusLabel.Text = "请先选择安装目录。";
                _dirBox.Focus();
                return;
            }

            _installBtn.Enabled = false;
            _browseBtn.Enabled = false;
            _dirBox.Enabled = false;
            if (vcLink != null) vcLink.Visible = false;
            progress = 35;
            _statusLabel.Text = "正在写入文件与注册快捷方式…";
            Refresh();

            try
            {
                string fontWarning;
                targetDir = Program.PerformInstall(targetDir, _desktopCheck.Checked, _startMenuCheck.Checked, false,
                    out fontWarning);
                progress = 100;
                _statusLabel.Text = "安装完成";
                Refresh();
                if (_launchCheck.Checked)
                {
                    string exe = Path.Combine(targetDir, "WaterTubeRemote.exe");
                    if (File.Exists(exe))
                    {
                        Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = targetDir });
                    }
                }
                Report("安装完成", "水管远控已安装到\n" + targetDir +
                    (fontWarning == null ? "" : "\n\n" + fontWarning), false);
                Close();
            }
            catch (Exception ex)
            {
                _installBtn.Enabled = true;
                _browseBtn.Enabled = true;
                _dirBox.Enabled = true;
                progress = 0;
                if (vcLink != null) vcLink.Visible = true;
                _statusLabel.Text = "安装未完成";
                Invalidate();
                Report("安装未完成", ex.Message, true);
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
            bool reuse = AppFonts.HasInstalledFaces();
            using (var uninstaller = Resource("Uninstall.exe")) bytes = uninstaller.Length;
            using (var zip = new ZipArchive(Resource("Payload.zip"), ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                    if (!UserFonts.SkipWeight(entry.FullName, false, reuse)) bytes += entry.Length;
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
            bool reuse = !extractOnly && AppFonts.HasInstalledFaces();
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
                    if (string.IsNullOrEmpty(entry.Name) || UserFonts.SkipWeight(entry.FullName, extractOnly, reuse)) continue;
                    string destination = PayloadPath(root, entry.FullName);
                    if (upgrade && UserFonts.IsBundled(entry.FullName) && File.Exists(destination))
                    {
                        // Unchanged copies need no write. Never overwrite a customized font or license.
                        UserFonts.CheckBundledCopy(destination);
                        continue;
                    }
                    files.Add(new PayloadFile(destination, entry, upgrade));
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
            var previous = extractOnly ? null : UserFonts.Owned(root);
            bool reuse = !extractOnly && AppFonts.HasInstalledFaces();
            var bundled = extractOnly ? null : UserFonts.Planned(root, previous, reuse);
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
                reg.SetValue(UserFonts.Manifest, bundled.ToArray(), RegistryValueKind.MultiString);
            }
            fontWarning = UserFonts.Install(root);
            if (upgrade && reuse)
            {
                UserFonts.RemoveOwned(root, AppFonts.Regular, previous);
                UserFonts.RemoveOwned(root, AppFonts.Bold, previous);
            }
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
        internal const string Manifest = "BundledFontFiles";
        static readonly string[] Bundle = { AppFonts.Regular, AppFonts.Bold, AppFonts.License };

        internal static bool IsBundled(string path)
        {
            return Array.Exists(Bundle, name => string.Equals(path.Replace('\\','/'), "fonts/" + name,
                StringComparison.OrdinalIgnoreCase));
        }

        internal static bool SkipWeight(string path, bool extractOnly, bool reuse)
        {
            return reuse && !extractOnly && IsBundled(path) &&
                !string.Equals(Path.GetFileName(path), AppFonts.License, StringComparison.OrdinalIgnoreCase);
        }

        // An upgrade can target a portable or unrelated directory. Only the registered
        // installation owns old copies, and only pre-manifest releases shipped all three.
        internal static List<string> Owned(string root)
        {
            using (var reg = Registry.CurrentUser.OpenSubKey(Program.Registration))
            {
                if (reg != null && string.Equals(Convert.ToString(reg.GetValue("InstallLocation")), root,
                    StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, "Uninstall.exe")) &&
                    string.Equals(Convert.ToString(reg.GetValue("UninstallString")).Trim('"'),
                        Path.Combine(root, "Uninstall.exe"), StringComparison.OrdinalIgnoreCase))
                {
                    var files = reg.GetValue(Manifest);
                    if (files is string[]) return new List<string>((string[])files);
                    string version = Convert.ToString(reg.GetValue("DisplayVersion"));
                    if (files == null && (version == "1.4.0" || version == "1.5.0" || version == "1.6.0" || version == "1.6.1"))
                        return new List<string>(Bundle);
                }
            }
            return new List<string>();
        }

        internal static List<string> Planned(string root, List<string> previous, bool reuse)
        {
            var owned = new List<string>();
            foreach (string name in Bundle)
            {
                string entry = "fonts/" + name;
                if (SkipWeight(entry, false, reuse)) continue;
                if (previous.Contains(name) || !File.Exists(Program.PayloadPath(root, entry))) owned.Add(name);
            }
            return owned;
        }

        internal static void CheckBundledCopy(string file)
        {
            if (new FileInfo(file).Length > 16 * 1024 * 1024)
                throw new InvalidDataException("字体文件与原件不符，已保留已有文件。");
            AppFonts.Verify(Path.GetFileName(file), File.ReadAllBytes(file));
        }

        internal static void RemoveOwned(string root, string name, List<string> owned)
        {
            if (!owned.Contains(name) || !Array.Exists(Bundle, item => item == name)) return;
            try
            {
                string file = Program.PayloadPath(root, "fonts/" + name);
                if (!File.Exists(file)) return;
                CheckBundledCopy(file);
                File.Delete(file);
            }
            catch (InvalidDataException) { /* preserve modified files */ }
            catch (IOException) { /* preserve locked files and links */ }
            catch (UnauthorizedAccessException) { }
        }

        const string FontKey = @"Software\Microsoft\Windows NT\CurrentVersion\Fonts";
        static readonly string[] Entries = {
            AppFonts.Preferred + " (TrueType)", AppFonts.Preferred + " Bold (TrueType)"
        };

        internal static string Install(string root)
        {
            try
            {
                if (AppFonts.HasInstalledFaces()) return null;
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
            var files = Bundle;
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
        static DialogResult Ask(string title,string message,NoticeKind kind)
        {
            using(var dialog=new SetupNotice(title,message,kind))
            {
                dialog.StartPosition=FormStartPosition.CenterScreen;
                return dialog.ShowDialog();
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                string root = Program.NormalizeRoot(Program.InstalledDirectory());
                string original = Program.PayloadPath(root, "Uninstall.exe");
                string exe = Program.PayloadPath(root, "WaterTubeRemote.exe");
                if (args.Length == 0)
                {
                    if (!string.Equals(original, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return 2;
                    if (Ask("卸载水管远控？","个人设置和下载文件将保留。\r\n安装位置  " + root,
                        NoticeKind.ConfirmRemoval) != DialogResult.Yes) return 0;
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
                var fonts = UserFonts.Owned(root);
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("InstalledFiles")))
                {
                    string name;
                    while ((name = reader.ReadLine()) != null)
                    {
                        if (name.Length == 0) continue;
                        if (UserFonts.IsBundled(name))
                        {
                            UserFonts.RemoveOwned(root, Path.GetFileName(name), fonts);
                            directories.Add(Path.Combine(root, "fonts"));
                            continue;
                        }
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
                    try { Program.CheckLocalPath(dir); Directory.Delete(dir, false); }
                    catch (IOException) { /* absent or still holds user files */ }
                    catch (UnauthorizedAccessException) { /* keep protected directories */ }
                }
                Ask("卸载完成","水管远控已卸载，个人设置和下载文件已保留。",NoticeKind.Done);
                return 0;
            }
            catch (Exception ex)
            {
                Ask("卸载未完成",ex.Message,NoticeKind.RemoveError);
                return 1;
            }
        }
    }
}
