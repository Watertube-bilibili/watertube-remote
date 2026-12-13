using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Packet=System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    static class GlassGfx
    {
        public static GraphicsPath RoundRectPath(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Max(2f, r * 2f), Math.Min(w, h));
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void PaintBackdrop(Graphics g, int w, int h, bool dark)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h));
            using (var bg = new LinearGradientBrush(rc,
                dark ? Color.FromArgb(9, 14, 28) : Color.FromArgb(241, 246, 255),
                dark ? Color.FromArgb(14, 22, 42) : Color.FromArgb(228, 238, 255), 35f))
            {
                g.FillRectangle(bg, rc);
            }
            // Subtle refractive cobalt / sky ambient orbs
            DrawGlowOrb(g, -w * 0.10f, -h * 0.14f, w * 0.56f, w * 0.56f,
                dark ? Color.FromArgb(44, 22, 93, 255) : Color.FromArgb(46, 56, 189, 248));
            DrawGlowOrb(g, w * 0.62f, h * 0.54f, w * 0.52f, w * 0.52f,
                dark ? Color.FromArgb(40, 14, 165, 233) : Color.FromArgb(38, 22, 93, 255));
            DrawGlowOrb(g, w * 0.72f, -h * 0.18f, w * 0.36f, w * 0.36f,
                dark ? Color.FromArgb(24, 99, 102, 241) : Color.FromArgb(22, 99, 102, 241));
        }

        private static void DrawGlowOrb(Graphics g, float x, float y, float w, float h, Color centerColor)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(x, y, Math.Max(10f, w), Math.Max(10f, h));
                using (var pgb = new PathGradientBrush(p))
                {
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new[] { Color.FromArgb(0, centerColor) };
                    g.FillPath(pgb, p);
                }
            }
        }

        public static void PaintGlassSurface(Graphics g, RectangleF r, float radius, bool dark, int pointerX, bool hasPointer, int elev = 2)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Soft layered ambient shadow
            for (int i = elev; i >= 1; i--)
            {
                float pad = i * 3.5f;
                using (var sp = RoundRectPath(r.X - pad * 0.25f, r.Y + i * 3.2f, r.Width + pad * 0.5f, r.Height + pad * 0.45f, radius + 2f))
                using (var sb = new SolidBrush(Color.FromArgb(dark ? 28 : 11, 8, 16, 36)))
                {
                    g.FillPath(sb, sp);
                }
            }

            using (var path = RoundRectPath(r.X, r.Y, r.Width, r.Height, radius))
            {
                using (var fill = new LinearGradientBrush(r,
                    dark ? Color.FromArgb(215, 20, 30, 52) : Color.FromArgb(236, 255, 255, 255),
                    dark ? Color.FromArgb(196, 14, 22, 40) : Color.FromArgb(212, 242, 247, 255), 90f))
                {
                    g.FillPath(fill, path);
                }

                // Optical cursor-tracking specular sheen
                if (hasPointer)
                {
                    float sx = Math.Max(r.X, Math.Min(r.Right, pointerX)) - 130f;
                    var sr = new RectangleF(sx, r.Y - 30f, 260f, Math.Min(r.Height + 40f, 180f));
                    using (var sp = new GraphicsPath())
                    {
                        sp.AddEllipse(sr);
                        using (var pgb = new PathGradientBrush(sp))
                        {
                            pgb.CenterColor = Color.FromArgb(dark ? 38 : 95, 255, 255, 255);
                            pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                            var state = g.Save();
                            try
                            {
                                g.SetClip(path, CombineMode.Intersect);
                                g.FillPath(pgb, sp);
                            }
                            finally { g.Restore(state); }
                        }
                    }
                }

                // Top specular catchlight + refractive edge rim
                using (var rim = new Pen(dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(225, 255, 255, 255), 1.5f))
                {
                    g.DrawPath(rim, path);
                }
                using (var innerRim = new Pen(dark ? Color.FromArgb(46, 56, 189, 248) : Color.FromArgb(32, 22, 93, 255), 1f))
                {
                    using (var ip = RoundRectPath(r.X + 0.8f, r.Y + 0.8f, Math.Max(4f, r.Width - 1.6f), Math.Max(4f, r.Height - 1.6f), Math.Max(2f, radius - 0.8f)))
                    {
                        g.DrawPath(innerRim, ip);
                    }
                }
            }
        }
    }

    enum GlassBtnKind { Primary, Subtle, Danger }

    class GlassButton : Control
    {
        public GlassBtnKind Kind { get; set; }
        public bool Dark { get; set; }
        private bool _hover = false;
        private bool _down = false;

        public GlassButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            MouseEnter += (s, e) => { _hover = true; Invalidate(); };
            MouseLeave += (s, e) => { _hover = false; _down = false; Invalidate(); };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } };
            MouseUp += (s, e) => { _down = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dy = _down ? 1f : (_hover ? -0.5f : 0f);
            var rc = new RectangleF(1f, 1f + dy, Math.Max(8f, Width - 3f), Math.Max(8f, Height - 3f));
            float r = Math.Min(rc.Height / 2f, 18f);
            using (var p = GlassGfx.RoundRectPath(rc.X, rc.Y, rc.Width, rc.Height, r))
            {
                Color c1, c2, fg;
                if (Kind == GlassBtnKind.Primary)
                {
                    c1 = _hover ? Color.FromArgb(37, 110, 255) : Color.FromArgb(22, 93, 255);
                    c2 = _hover ? Color.FromArgb(14, 145, 233) : Color.FromArgb(3, 105, 200);
                    fg = Color.White;
                }
                else if (Kind == GlassBtnKind.Danger)
                {
                    c1 = _hover ? Color.FromArgb(254, 210, 218) : Color.FromArgb(254, 226, 232);
                    c2 = Color.FromArgb(253, 205, 216);
                    fg = Color.FromArgb(159, 18, 57);
                }
                else
                {
                    c1 = Dark ? Color.FromArgb(_hover ? 72 : 48, 255, 255, 255) : Color.FromArgb(_hover ? 255 : 225, 255, 255, 255);
                    c2 = Dark ? Color.FromArgb(_hover ? 52 : 34, 255, 255, 255) : Color.FromArgb(215, 235, 244, 255);
                    fg = Dark ? Color.FromArgb(238, 245, 255) : Color.FromArgb(15, 23, 42);
                }
                using (var br = new LinearGradientBrush(rc, c1, c2, 90f)) g.FillPath(br, p);
                using (var pen = new Pen(Kind == GlassBtnKind.Primary ? Color.FromArgb(80, 255, 255, 255) : (Dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(85, 22, 93, 255)), 1f))
                {
                    g.DrawPath(pen, p);
                }
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                using (var tb = new SolidBrush(fg)) g.DrawString(Text, Font, tb, rc, sf);
            }
        }
    }

    // Owned toolbar. Showing it should leave keyboard focus on the viewer.
    class FloatingHudForm : Form
    {
        private readonly RemoteViewerForm _viewer;
        private readonly Label _telemetryLbl, _route;
        public void SetRoute(string route)
        {
            _route.Text = "  ≡  " + route;
            if (route=="TCP 中转" && !_qualitySelected) SetQuality(4,false);
        }
        private bool _qualitySelected;
        private readonly string[] _labels={"不限制","原画","1080P","720P","540P"};
        public bool ChooseQuality(string name)
        {
            int index=Array.IndexOf(_qualities,name);
            if(index<0) return false;
            SetQuality(index,true);return true;
        }
        private void SetQuality(int index,bool send)
        {
            _qIdx=index;
            _qualityBtn.Text="画质 " + _labels[index];
            if (!send) return;
            _qualitySelected=true;
            _viewer.SendStreamConfig(_qualities[index],index==0?144:index==4?20:60);
        }
        private readonly Label _relayBadgeLbl;
        private readonly GlassButton _qualityBtn, filesBtn;
        public void ShowUpload(int percent)
        {
            string label=percent<0?"发文件":percent>=100?"等回执":"取消 "+percent+"%";
            if(filesBtn.Text==label) return;
            filesBtn.Text=label;
            filesBtn.Invalidate();
            _tip.SetToolTip(filesBtn,percent<0?"发送一个文件":percent>=100?"文件已提交，正在等待接收方确认":"点击取消当前文件传输");
        }
        public void SetFilePermission(bool allow) {filesBtn.Enabled=allow; _tip.SetToolTip(filesBtn,allow?"发送一个文件":"对方未开放文件接收");}
        private readonly ToolTip _tip;
        private string[] _qualities = new[] { "unlimited", "native", "1080p", "720p", "540p" };
        private int _qIdx = 1;
        private bool _dragging = false;
        private Point _dragStart;
        private Point _origLoc;
        private readonly Rectangle[] _logicalBounds;
        private readonly Font[] _designFonts, _scaledFonts;
        private float _scale;
        private const int DesignWidth=834, DesignHeight=48;
        protected override bool ShowWithoutActivation { get { return true; } }

        public FloatingHudForm(RemoteViewerForm viewer)
        {
            _viewer = viewer;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;
            Size = new Size(DesignWidth,DesignHeight);
            Opacity = 0.94;
            BackColor = Color.FromArgb(245, 249, 255);

            _tip = new ToolTip { InitialDelay = 120, AutoPopDelay = 5000 };

            _route = new Label
            {
                Text = "  ≡  协商中",
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 61, 163),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(82, 48),
                Location = new Point(6, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.SizeAll
            };
            _route.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = Cursor.Position; _origLoc = Location; } };
            _route.MouseMove += (s,e) =>
            {
                if(!_dragging) return;
                Point cursor=Cursor.Position;
                Location=Constrain(new Point(_origLoc.X+cursor.X-_dragStart.X,_origLoc.Y+cursor.Y-_dragStart.Y),
                                   Size,Screen.FromPoint(cursor).WorkingArea);
            };
            _route.MouseUp += (s, e) => { _dragging = false; };
            _route.MouseCaptureChanged += (s, e) => { if (!_route.Capture) _dragging = false; };
            _tip.SetToolTip(_route, "按住拖动液态玻璃悬浮球");

            _relayBadgeLbl = new Label
            {
                Text = "第 1 棒",
                Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(22, 93, 255),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(54, 24),
                Location = new Point(88, 12),
                Visible = false
            };

            _telemetryLbl = new Label
            {
                Text = "等待画面",
                Font = new Font("Consolas", 8.5f),
                ForeColor = Color.FromArgb(30, 41, 59),
                BackColor = Color.Transparent,
                Size = new Size(188, 48),
                Location = new Point(146, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };

            int x = 336;
            _qualityBtn = new GlassButton { Text = "画质 原画", Location = new Point(x, 8), Size = new Size(88, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            _qualityBtn.Click += (s, e) =>
            {
                var menu=new PopupMenu();
                for(int i=0;i<_qualities.Length;i++)
                {
                    int index=i;
                    var choice=new ToolStripMenuItem(_labels[i]+(i==0?"    让画质自己飞":i==4?"    适合中转":"")) { Checked=i==_qIdx };
                    choice.Click+=(o,args)=>SetQuality(index,true);
                    menu.Items.Add(choice);
                }
                menu.Show(_qualityBtn,0,_qualityBtn.Height);
            };
            _tip.SetToolTip(_qualityBtn, "让画质自己飞，不限制");
            Disposed+=(o,e)=>_tip.Dispose();
            x += 94;

            var keyboard=new GlassButton {Text="\uE765",AccessibleName="键盘与快捷键",Location=new Point(x,8),Size=new Size(44,32),
                Kind=GlassBtnKind.Subtle,Font=new Font("Segoe MDL2 Assets",13f)};
            keyboard.Click+=(s,e)=>_viewer.KeyboardMenu(keyboard);
            _tip.SetToolTip(keyboard,"键盘、文字和快捷键");
            x+=50;
            var relayBtn = new GlassButton { Text = "接力", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            relayBtn.Click += (s, e) => _viewer.OpenRelayDialog();
            x += 64;

            var ctrlBtn = new GlassButton { Text = "调控", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            ctrlBtn.Click += (s, e) => _viewer.OpenControlMenu(ctrlBtn);
            x += 64;

            filesBtn = new GlassButton { Text = "发文件", Location = new Point(x, 8), Size = new Size(80, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            filesBtn.Click += (s, e) => _viewer.OpenToolsWindow();
            x += 86;

            var fsBtn = new GlassButton { Text = "全屏", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            fsBtn.Click += (s, e) => _viewer.ToggleFullscreen();
            x += 64;

            var discBtn = new GlassButton { Text = "断开", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Danger, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            discBtn.Click += (s, e) => _viewer.Close();

            Controls.AddRange(new Control[] { _route, _relayBadgeLbl, _telemetryLbl, _qualityBtn, keyboard, relayBtn, ctrlBtn, filesBtn, fsBtn, discBtn });
            _logicalBounds=new Rectangle[Controls.Count];
            _designFonts=new Font[Controls.Count];
            _scaledFonts=new Font[Controls.Count];
            for(int i=0;i<Controls.Count;i++)
            {
                _logicalBounds[i]=Controls[i].Bounds;
                _designFonts[i]=Controls[i].Font;
            }
            Disposed+=(s,e)=>
            {
                foreach(var font in _designFonts) font.Dispose();
                foreach(var font in _scaledFonts) if(font!=null) font.Dispose();
            };
            FitToDisplay(Screen.FromControl(viewer).WorkingArea.Width);
        }

        // Recompute from the design bounds rather than scaling the last result.
        // Moving across displays must not accumulate rounding or font drift.
        internal void FitToDisplay(int availableWidth)
        {
            // WinForms also limits top-level windows to the system's tracking width.
            int limit=Math.Min(availableWidth,SystemInformation.MaxWindowTrackSize.Width);
            float scale=Math.Min(Math.Max(1f,Ink.Scale),Math.Max(1,limit-12)/(float)DesignWidth);
            if(scale==_scale) return;
            _scale=scale;
            SuspendLayout();
            try
            {
                Size=new Size(Math.Max(1,(int)Math.Round(DesignWidth*scale)),Math.Max(1,(int)Math.Round(DesignHeight*scale)));
                for(int i=0;i<Controls.Count;i++)
                {
                    Control child=Controls[i];
                    var rect=_logicalBounds[i];
                    child.Bounds=Rectangle.FromLTRB((int)Math.Round(rect.Left*scale),(int)Math.Round(rect.Top*scale),
                        (int)Math.Round(rect.Right*scale),(int)Math.Round(rect.Bottom*scale));
                    var font=_designFonts[i];
                    var old=_scaledFonts[i];
                    _scaledFonts[i]=new Font(font.FontFamily,Math.Max(1f,font.SizeInPoints*scale*96f/72f),font.Style,GraphicsUnit.Pixel);
                    child.Font=_scaledFonts[i];
                    if(old!=null) old.Dispose();
                }
                using(var path=GlassGfx.RoundRectPath(0,0,Width,Height,Height/2f))
                    Region=new Region(path);
            }
            finally {ResumeLayout(false);}
        }

        internal static Point Constrain(Point desired,Size bar,Rectangle area)
        {
            return new Point(Math.Max(area.Left,Math.Min(desired.X,area.Right-bar.Width)),
                             Math.Max(area.Top,Math.Min(desired.Y,area.Bottom-bar.Height)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Transparent children paint this background too. Keep it stable on hover.
            GlassGfx.PaintGlassSurface(e.Graphics, new RectangleF(0f, 0f, Width - 1f, Height - 1f), Height/2f, false, 0, false, 1);
        }

        public void UpdateStats(string statsText, int hopCount)
        {
            if (IsDisposed) return;
            _telemetryLbl.Text = statsText;
            if (hopCount > 0)
            {
                _relayBadgeLbl.Visible = true;
                _relayBadgeLbl.Text = "第 " + hopCount + " 棒";
            }
            else
            {
                _relayBadgeLbl.Visible = false;
            }
        }
    }

    // Full Native Double-Buffered Remote Desktop Viewer Form (with F11 Fullscreen & Scaling)
    partial class RemoteViewerForm : Form
    {
        private readonly WaterTubeMainForm _main;
        private readonly string _sessionId;
        private readonly bool _isDemo;
        private readonly List<Dictionary<string, object>> _monitors;
        private readonly List<Dictionary<string, object>> _relayChain;
        private readonly FloatingHudForm _hud;
        private Bitmap _currentFrame;
        private readonly object _frameLock = new object();
        private bool _viewOnly = false;
        private bool _forceViewOnly;
        private bool _fullscreen = false;
        private bool _changingFullscreen;
        private readonly HashSet<Keys> _localShortcuts=new HashSet<Keys>();
        private readonly string _baseTitle;
        private MouseButtons _heldButtons;
        private FormWindowState _prevState = FormWindowState.Normal;
        private Rectangle _prevBounds;
        private int _monitorIdx = 0;
        private float _zoom = 1.0f;
        private DateTime _lastMoveSent = DateTime.MinValue;
        private long _bytesThisSec = 0;
        private int _framesThisSec = 0;
        private readonly System.Windows.Forms.Timer _statsTimer;
        private readonly System.Windows.Forms.Timer _demoTimer;
        private int _demoTick = 0;
        private string _lastBatonCode = "";

        public RemoteViewerForm(WaterTubeMainForm main, string sessionId, string hostTitle, List<Dictionary<string, object>> monitors, List<Dictionary<string, object>> relayChain, bool isDemo)
        {
            _main = main;
            _sessionId = sessionId;
            _isDemo = isDemo;
            _viewOnly=_forceViewOnly=!isDemo;
            _monitors = monitors ?? new List<Dictionary<string, object>>();
            _relayChain = relayChain ?? new List<Dictionary<string, object>>();

            _baseTitle="WaterTube Remote — " + hostTitle + (_isDemo ? " (悬浮球与接力演练)" : "");
            Text=_baseTitle;
            var area=Screen.FromControl(main).WorkingArea;
            Size=new Size(Math.Min(1240,area.Width),Math.Min(760,area.Height));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(6, 10, 20);
            DoubleBuffered = true;
            AllowDrop = false;
            KeyPreview = true;

            _hud = new FloatingHudForm(this);
            _hud.SetFilePermission(false);
            if (_isDemo) _hud.SetRoute("预览");
            _statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _statsTimer.Tick += (s, e) =>
            {
                double mbps = (_bytesThisSec * 8.0) / 1000000.0;
                _bytesThisSec = 0;
                int fps = _framesThisSec;
                _framesThisSec = 0;
                string modeTag = (_main.LastRttMs >= 0 ? (_main.LastRttMs + "ms") : "--ms");
                // Keep the line count stable as the number of digits changes.
                _hud.UpdateStats(_isDemo ? "离线预览" : string.Format("{0} · {1} FPS\r\n{2:F1} Mbps", modeTag, fps, mbps), _relayChain.Count);
            };
            _statsTimer.Start();

            if (_isDemo)
            {
                _demoTimer = new System.Windows.Forms.Timer { Interval = 60 };
                _demoTimer.Tick += (s, e) =>
                {
                    if (!Visible || WindowState==FormWindowState.Minimized) return;
                    _demoTick++; RenderDemoFrame();
                };
                _demoTimer.Start();
                RenderDemoFrame();
            }

            Shown += (s, e) =>
            {
                PositionHud();
                _hud.Show(this);
            };
            LocationChanged += (s, e) => PositionHud();
            Resize += (s, e) => { lock(_frameLock) ClampPan(); PositionHud(); Invalidate(); };
            Disposed += (s, e) =>
            {
                _statsTimer.Dispose();
                lock (_frameLock) { if (_currentFrame != null) _currentFrame.Dispose(); _currentFrame = null; }
                if (_demoTimer != null) _demoTimer.Dispose();
                if (!_hud.IsDisposed) _hud.Dispose();
                if (!_isDemo) _main.NotifyViewerClosed(_sessionId);
            };

            Deactivate += (s,e) => { _localShortcuts.Clear(); ReleaseViewerInput(); };
            MouseCaptureChanged += (s,e) =>
            {
                if (Capture) return;
                _panning=false;
                if (_heldButtons!=MouseButtons.None) ReleaseViewerInput();
            };
            MouseMove += (s,e) =>
            {
                if (_panning) { PanTo(e.Location); return; }
                if (_viewOnly || _isDemo || (DateTime.UtcNow-_lastMoveSent).TotalMilliseconds<15) return;
                PointF pt;
                if (!TryMapPointer(e.Location,_heldButtons!=MouseButtons.None,out pt)) return;
                _lastMoveSent=DateTime.UtcNow;
                _main.SendSessionInput(_sessionId,new Packet{{"type","move"},{"x",pt.X},{"y",pt.Y},{"monitor",_monitorIdx}});
            };
            MouseDown += (s,e) => PointerButton(e,true);
            MouseUp += (s,e) => PointerButton(e,false);
            MouseWheel += (s,e) =>
            {
                if (e.Delta==0) return;
                if ((ModifierKeys & Keys.Control) != 0)
                {
                    ZoomAt(_zoom+(e.Delta>0?0.2f:-0.2f),e.Location);
                    return;
                }
                PointF point;
                if (!_viewOnly && !_isDemo && TryMapPointer(e.Location,false,out point))
                    _main.SendSessionInput(_sessionId,new Packet{{"type","wheel"},{"dx",0},{"dy",e.Delta}});
            };
            KeyDown += (s,e) =>
            {
                // Keep a local shortcut local until key-up, including auto-repeat
                // after the user lets go of its modifiers.
                if (_localShortcuts.Contains(e.KeyCode)) {e.Handled=true;return;}
                bool chord=e.Control && e.Shift;
                if (e.KeyCode==Keys.F11 || (chord && (e.KeyCode==Keys.F || e.KeyCode==Keys.V || e.KeyCode==Keys.K)))
                {
                    _localShortcuts.Add(e.KeyCode);
                    e.Handled=true;
                    if(e.KeyCode==Keys.V) ToggleViewOnly();
                    else if(e.KeyCode==Keys.K) _main.OpenConsole();
                    else ToggleFullscreen();
                    return;
                }
                if (!_viewOnly && !_isDemo)
                {
                    _main.SendSessionInput(_sessionId,new Packet{{"type","key"},{"vk",(int)e.KeyCode},{"action","down"}});
                    e.Handled=true;
                }
            };
            KeyUp += (s,e) =>
            {
                if (_localShortcuts.Remove(e.KeyCode) || e.KeyCode==Keys.F11) {e.Handled=true;return;}
                if (!_viewOnly && !_isDemo)
                {
                    _main.SendSessionInput(_sessionId,new Packet{{"type","key"},{"vk",(int)e.KeyCode},{"action","up"}});
                    e.Handled=true;
                }
            };
            DragEnter += (s,e) => { if (AllowDrop && !_isDemo && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                if(!AllowDrop || _isDemo) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) _main.SendFileOverSession(_sessionId, files[0]);
            };
        }

        public void ToggleFullscreen()
        {
            if (_changingFullscreen) return;
            // A frame-style change can fire both Move and Resize several times.
            // Move the owned toolbar once, after the final bounds are known.
            _changingFullscreen = true;
            try
            {
                if (!_fullscreen)
                {
                    _prevState = WindowState;
                    _prevBounds = _prevState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    Rectangle display = Screen.FromControl(this).Bounds;
                    FormBorderStyle = FormBorderStyle.None;
                    WindowState = FormWindowState.Normal;
                    Bounds = display;
                    _fullscreen = true;
                }
                else
                {
                    FormBorderStyle = FormBorderStyle.Sizable;
                    Bounds = _prevBounds;
                    WindowState = _prevState;
                    _fullscreen = false;
                }
            }
            finally { _changingFullscreen = false; }
            PositionHud();
            Invalidate();
        }

        private void PositionHud()
        {
            if (!_changingFullscreen && WindowState != FormWindowState.Minimized && _hud != null && !_hud.IsDisposed)
            {
                var screen=Screen.FromControl(this);
                Rectangle area=_fullscreen ? screen.Bounds : screen.WorkingArea;
                _hud.FitToDisplay(area.Width);
                int topY=Location.Y+(_fullscreen?14:Height-ClientSize.Height+8);
                var desired=new Point(Location.X+(Width-_hud.Width)/2,topY);
                _hud.Location=FloatingHudForm.Constrain(desired,_hud.Size,area);
            }
        }

        public void SetRoute(string route)
        {
            if(route=="TCP 中转" && _routeName=="协商中") {_qualityName="540p";_targetFps=20;}
            _routeName=route;_hud.SetRoute(route);
        }

        public void SetFilePermission(bool allow) { AllowDrop=allow;_hud.SetFilePermission(allow); }
        public void SetViewOnly(bool value)
        {
            _forceViewOnly=value;
            ApplyViewOnly(value);
        }

        private void ReleaseViewerInput()
        {
            _panning=false;
            _heldButtons=MouseButtons.None;
            if(!_isDemo && !_viewOnly)
                _main.SendSessionInput(_sessionId,new Packet{{"type","releaseAll"}});
        }

        private void ApplyViewOnly(bool value)
        {
            if(value && !_viewOnly) ReleaseViewerInput();
            _viewOnly=value;
            Text=_baseTitle+(_viewOnly?"  ·  仅查看":"");
        }

        private void ToggleViewOnly()
        {
            if (!_forceViewOnly) ApplyViewOnly(!_viewOnly);
        }

#if TEST_CAPTURE
        internal int TestFrameWidth, TestFrameHeight, TestFrameCount;
#endif
        internal bool SupportsMonitorRevision;
        int displayRevision;

        public void PushFrame(byte[] jpegBytes,int revision=0)
        {
            if (IsDisposed || revision!=displayRevision || jpegBytes == null || jpegBytes.Length == 0) return;
            _bytesThisSec += jpegBytes.Length;
            _framesThisSec++;
            using (var ms = new MemoryStream(jpegBytes))
            {
                Bitmap bmp;
                using (var src = new Bitmap(ms))
                {
                    if ((long)src.Width*src.Height>36000000) throw new InvalidDataException("画面过大");
                    bmp = new Bitmap(src);
                }
#if TEST_CAPTURE
                TestFrameWidth=bmp.Width;
                TestFrameHeight=bmp.Height;
                TestFrameCount++;
#endif
                lock (_frameLock)
                {
                    bool sizeChanged=_currentFrame==null || _currentFrame.Size!=bmp.Size;
                    if (_currentFrame != null) _currentFrame.Dispose();
                    _currentFrame = bmp;
                    if(sizeChanged) ClampPan();
                }
            }
            Invalidate();
        }

        private void RenderDemoFrame()
        {
            var bmp = new Bitmap(1280, 720);
            using (var g = Graphics.FromImage(bmp))
            {
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 1280, 720), Color.FromArgb(12, 27, 58), Color.FromArgb(25, 69, 143), 35f))
                {
                    g.FillRectangle(br, 0, 0, 1280, 720);
                }
                using (var pen = new Pen(Color.FromArgb(28, 255, 255, 255), 1f))
                {
                    for (int x = 80; x < 1280; x += 80) g.DrawLine(pen, x, 0, x, 720);
                    for (int y = 72; y < 720; y += 72) g.DrawLine(pen, 0, y, 1280, y);
                }
                GlassGfx.PaintGlassSurface(g, new RectangleF(180, 110, 920, 480), 22f, true, 640, true, 2);
                using (var label=new Font("Microsoft YaHei UI",16f,FontStyle.Bold))
                using (var hint=new Font("Microsoft YaHei UI",12f))
                {
                    g.DrawString("水管远控   ·   离线预览",label,Brushes.White,218,154);
                    g.DrawString("拖动顶部工具栏调整位置，按 F11 切换全屏。",hint,Brushes.LightSkyBlue,220,221);
                    g.DrawString("此窗口不会发送键鼠操作，也不会采集你的屏幕。",hint,Brushes.Gainsboro,220,265);
                }
                using (var dot=new SolidBrush(Color.FromArgb(58,168,255)))
                    g.FillEllipse(dot,220+(_demoTick*3)%790,438,16,16);
            }
            lock (_frameLock)
            {
                if (_currentFrame != null) _currentFrame.Dispose();
                _currentFrame = bmp;
            }
            Invalidate();
        }

        private Rectangle GetDrawRect(int imgW, int imgH)
        {
            if(ClientSize.Width<=0 || ClientSize.Height<=0 || imgW<=0 || imgH<=0) return Rectangle.Empty;
            double scale=Math.Min((double)ClientSize.Width/imgW,(double)ClientSize.Height/imgH)*_zoom;
            int w=Math.Max(1,(int)Math.Round(imgW*scale)), h=Math.Max(1,(int)Math.Round(imgH*scale));
            return new Rectangle(DrawOrigin(ClientSize.Width-w,_pan.X),DrawOrigin(ClientSize.Height-h,_pan.Y),w,h);
        }

        private static int DrawOrigin(int spare,int pan)
        {
            return spare>=0 ? spare/2 : Math.Max(spare,Math.Min(0,spare/2+pan));
        }

        private bool TryMapPointer(Point p,bool clampDrag,out PointF point)
        {
            point=PointF.Empty;
            lock (_frameLock)
            {
                if (_currentFrame==null) return false;
                Rectangle r=GetDrawRect(_currentFrame.Width,_currentFrame.Height);
                // A press on a letterbox must never hit the nearest desktop edge.
                // A drag already in progress still needs its matching release.
                if(r.IsEmpty || (!clampDrag && !r.Contains(p))) return false;
                point.X=Math.Max(0f,Math.Min(1f,(p.X-r.X)/(float)Math.Max(1,r.Width-1)));
                point.Y=Math.Max(0f,Math.Min(1f,(p.Y-r.Y)/(float)Math.Max(1,r.Height-1)));
                return true;
            }
        }

        private void PointerButton(MouseEventArgs e,bool down)
        {
            if(e.Button==MouseButtons.Middle && (_panning || (down && _zoom>1)))
            {
                _panning=down;
                _panStart=e.Location;
                return;
            }
            if(_viewOnly || _isDemo || (_panning && down)) return;
            string button;
            switch(e.Button)
            {
                case MouseButtons.Left: button="left"; break;
                case MouseButtons.Right: button="right"; break;
                case MouseButtons.Middle: button="middle"; break;
                default: return;
            }
            if(!down && (_heldButtons & e.Button)==0) return;
            PointF pt;
            if(!TryMapPointer(e.Location,!down,out pt))
            {
                if(!down) ReleaseViewerInput();
                return;
            }
            if(down) _heldButtons|=e.Button;
            else _heldButtons&=~e.Button;
            _main.SendSessionInput(_sessionId,new Packet{
                {"type","mouse"},{"button",button},{"action",down?"down":"up"},
                {"x",pt.X},{"y",pt.Y},{"monitor",_monitorIdx}});
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            lock (_frameLock)
            {
                if (_currentFrame == null)
                {
                    using (var font = new Font("Microsoft YaHei UI", 12f))
                        e.Graphics.DrawString("正在等待被控端桌面首帧画面…", font, Brushes.LightSteelBlue, 40, 100);
                    return;
                }
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var imageRect=GetDrawRect(_currentFrame.Width,_currentFrame.Height);
                if(!imageRect.IsEmpty) e.Graphics.DrawImage(_currentFrame,imageRect);
            }
        }

        public void SendStreamConfig(string quality, int fps)
        {
            _qualityName=quality;_targetFps=fps;
            if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "stream-config" }, { "quality", quality }, { "fps", fps } });
        }

        public void OpenControlMenu(Control anchor)
        {
            var menu = new PopupMenu();
            var viewItem = new ToolStripMenuItem(_forceViewOnly?"对方仅允许查看":"仅查看模式") { Checked = _viewOnly, Enabled=!_forceViewOnly };
            viewItem.Click += (s,e) => ToggleViewOnly();
            menu.Items.AddRange(new ToolStripItem[] { viewItem, new ToolStripSeparator() });

            var rates=new ToolStripMenuItem("帧率目标  ·  "+_targetFps+" FPS");
            foreach(int rate in new[]{15,20,30,45,60,90,120,144})
            {
                int n=rate;
                var option=new ToolStripMenuItem(n+" FPS") {Checked=n==_targetFps};
                option.Click+=(s,e)=>SendStreamConfig(_qualityName,n);
                rates.DropDownItems.Add(option);
            }
            menu.Items.Add(rates);
            menu.Items.Add("适应窗口     Ctrl+滚轮缩放，中键平移",null,(s,e)=>ZoomAt(1,Point.Empty));
            var above=new ToolStripMenuItem("窗口置顶") {Checked=TopMost};
            above.Click+=(s,e)=>TopMost=!TopMost;
            menu.Items.Add(above);
            menu.Items.Add("水管命令行",null,(s,e)=>_main.OpenConsole());
            menu.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < Math.Max(1, _monitors.Count); i++)
            {
                int idx = i;
                var mItem = new ToolStripMenuItem("切换屏幕 " + (i + 1)) { Checked = _monitorIdx == i };
                mItem.Click += (s,e)=>ChangeScreen(idx);
                menu.Items.Add(mItem);
            }
            menu.Items.Add(new ToolStripSeparator());
            if (!_viewOnly)
            {
            menu.Items.Add("Win + D 桌面", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "showDesktop" } }); });
            menu.Items.Add("Alt + Tab 切换", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "altTab" } }); });
            menu.Items.Add("任务管理器", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "taskMgr" } }); });
            menu.Items.Add("锁屏 (Win + L)", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "lock" } }); });
            }
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        internal void ShowUpload(int percent) {if(!IsDisposed) _hud.ShowUpload(percent);}

        public void OpenToolsWindow()
        {
            if (_isDemo || !AllowDrop || _main.HandleUploadClick(_sessionId)) return;
            using (var file = new OpenFileDialog())
                if (file.ShowDialog(this) == DialogResult.OK) _main.SendFileOverSession(_sessionId, file.FileName);
        }

        public void OpenRelayDialog()
        {
            if (_sessionId.StartsWith("lan-")) { MessageBox.Show(this, "接力需要双方使用同一台信令服务器。"); return; }
            using (var dlg = new Form { Text = "接力远控 · 轨迹链与传棒", Size = new Size(470, 360), StartPosition = FormStartPosition.CenterParent })
            {
                var sb = new StringBuilder();
                for (int i = 0; i < _relayChain.Count; i++)
                {
                    if (i > 0) sb.Append("  →  ");
                    sb.Append("第 " + (i + 1) + " 棒 " + JsonHelper.Str(_relayChain[i], "hostname", "控制端"));
                }
                if (sb.Length == 0) sb.Append("第 1 棒 · 当前控制端");

                var chainLbl = new Label { Text = sb.ToString(), Location = new Point(18, 16), Size = new Size(420, 42), Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
                var targetBox = new TextBox { Location = new Point(18, 72), Width = 240, Text = "" };
                var sendPeerBtn = new Button { Text = "递给指定设备码", Location = new Point(268, 70), Size = new Size(168, 28) };
                sendPeerBtn.Click += (s, e) =>
                {
                    string tid = targetBox.Text.Replace(" ", "").Trim();
                    if (string.IsNullOrEmpty(tid)) return;
                    if (_isDemo)
                    {
                        _relayChain.Add(new Dictionary<string, object> { { "deviceId", tid }, { "hostname", "伙伴 " + tid }, { "hop", _relayChain.Count + 1 } });
                        chainLbl.Text = chainLbl.Text + "  →  第 " + _relayChain.Count + " 棒 伙伴 " + tid;
                    }
                    else
                    {
                        _main.SendWsJson(new Dictionary<string, object> { { "type", "relay-handoff" }, { "sessionId", _sessionId }, { "targetDeviceId", tid } });
                        MessageBox.Show("已递出接力棒，等待对方接住。", "接力远控");
                    }
                };

                var genBatonBtn = new Button { Text = "生成一次性 6 位接力棒码", Location = new Point(18, 118), Size = new Size(200, 32) };
                var batonLbl = new Label { Text = string.IsNullOrEmpty(_lastBatonCode) ? "尚未生成" : _lastBatonCode, Location = new Point(230, 122), Size = new Size(200, 26), Font = new Font("Consolas", 12f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 61, 163) };
                _main.RelayBatonHook = (code) => { _lastBatonCode = code; if (!dlg.IsDisposed) dlg.BeginInvoke((Action)(() => { batonLbl.Text = code; try { Clipboard.SetText(code); } catch { } })); };
                genBatonBtn.Click += (s, e) =>
                {
                    if (_isDemo)
                    {
                        _lastBatonCode = "WT" + new Random().Next(1000, 9999);
                        batonLbl.Text = _lastBatonCode + " (演练)";
                    }
                    else
                    {
                        _main.SendWsJson(new Dictionary<string, object> { { "type", "relay-create-baton" }, { "sessionId", _sessionId } });
                    }
                };

                var hint = new Label
                {
                    Text = "接力时当前会话会结束。新设备连接前，需要被控端再次确认。",
                    Location = new Point(18, 174),
                    Size = new Size(416, 48),
                    ForeColor = Color.DimGray
                };
                dlg.Controls.AddRange(new Control[] { chainLbl, targetBox, sendPeerBtn, genBatonBtn, batonLbl, hint });
                dlg.ShowDialog(this);
                _main.RelayBatonHook = null;
            }
        }
    }


}
