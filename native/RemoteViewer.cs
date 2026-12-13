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
    // This owned window does not activate when shown. Its controls remain
    // keyboard accessible once the user explicitly focuses the toolbar.
    sealed class FloatingHudForm : Form
    {
        readonly RemoteViewerForm viewer;
        readonly ToolTip tips=new ToolTip {InitialDelay=300,AutoPopDelay=5000};
        readonly BarStatus status=new BarStatus();
        readonly ActionButton quality,files,fullscreen;
        readonly string[] qualities={"unlimited","native","1080p","720p","540p"};
        readonly string[] labels={"不限制","原画","1080p","720p","540p"};
        int qualityIndex=1;
        bool qualitySelected;
        float scale;
        bool compact;
        Font labelFont;
        protected override bool ShowWithoutActivation {get{return true;}}

        // Keep connection and performance details together so changing the
        // number of digits never moves the buttons or the drag target.
        sealed class BarStatus : Control
        {
            public string Route="协商中", Stats="等待画面";
            public int Hop;
            public Font Detail;
            public BarStatus()
            {
                AccessibleRole=AccessibleRole.StatusBar;
                Cursor=Cursors.SizeAll;
                TabStop=false;
                DoubleBuffered=true;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                float unit=Height/56f;
                var g=e.Graphics;
                g.Clear(Ink.Sheet);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var grip=new SolidBrush(Ink.Muted))
                    for(int i=0;i<6;i++)
                        g.FillEllipse(grip,(6+i%2*5)*unit,(21+i/2*6)*unit,2.3f*unit,2.3f*unit);
                using(var dot=new SolidBrush(Route=="协商中"?Ink.Blue:Ink.Pick(0x07966e,0x4ce1b3)))
                    g.FillEllipse(dot,24*unit,14*unit,8*unit,8*unit);
                const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|
                    TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
                int x=(int)(39*unit);
                TextRenderer.DrawText(g,Route+(Hop>0?"   ·   第 "+Hop+" 棒":""),Font,
                    new Rectangle(x,(int)(7*unit),Width-x,(int)(21*unit)),Ink.Text,flags);
                x=(int)(24*unit);
                TextRenderer.DrawText(g,Stats,Detail,new Rectangle(x,Height/2,Width-x,(int)(20*unit)),Ink.Muted,flags);
                using(var line=new Pen(Ink.Line)) g.DrawLine(line,Width-1,11*unit,Width-1,45*unit);
            }
        }

        public FloatingHudForm(RemoteViewerForm owner)
        {
            viewer=owner;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;
            BackColor=Ink.Sheet;
            WindowStyle.Tooltips(tips);
            Controls.Add(status);
            tips.SetToolTip(status,"按住此处拖动工具栏");
            Point origin=Point.Empty,first=Point.Empty;
            bool dragging=false;
            status.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left) return;
                dragging=true;first=Cursor.Position;origin=Location;
            };
            status.MouseMove+=(s,e)=>{
                if(!dragging) return;
                Point p=Cursor.Position;
                Location=Constrain(new Point(origin.X+p.X-first.X,origin.Y+p.Y-first.Y),Size,Screen.FromPoint(p).WorkingArea);
            };
            status.MouseUp+=(s,e)=>dragging=false;
            status.MouseCaptureChanged+=(s,e)=>{if(!status.Capture) dragging=false;};

            quality=AddButton("画质 原画","选择串流画质",b=>BuildQualityMenu().Show(b,0,b.Height));
            quality.Selected=true;
            AddButton("键盘","键盘、文字和快捷键",viewer.KeyboardMenu);
            AddButton("接力","邀请另一台设备接手",b=>viewer.OpenRelayDialog());
            AddButton("调控","调整帧率、缩放和显示器",viewer.OpenControlMenu);
            files=AddButton("发文件","发送一个文件",b=>viewer.OpenToolsWindow());
            fullscreen=AddButton("全屏","切换全屏  F11",b=>viewer.ToggleFullscreen());
            AddButton("断开","结束连接",b=>viewer.Close()).Mode="danger";
            Disposed+=(s,e)=>{
                tips.Dispose();
                if(labelFont!=null) labelFont.Dispose();
                if(status.Detail!=null) status.Detail.Dispose();
            };
            FitToDisplay(Screen.FromControl(viewer).WorkingArea.Width);
        }

        ActionButton AddButton(string label,string hint,Action<Control> click)
        {
            var b=new ActionButton {Text=label,AccessibleName=label};
            b.Click+=(s,e)=>click(b);
            tips.SetToolTip(b,hint);
            Controls.Add(b);
            return b;
        }

        // Always use logical sizes. Narrow desktops drop decorative glyphs
        // before reducing font size, and never round a previous layout again.
        static readonly int[] regular={204,112,74,74,74,96,74,78};
        static readonly int[] narrow={176,86,42,42,42,76,42,54};
        static readonly string[] icons={"","\uE7F4","\uE765","\uE71B","\uE713","\uE8B7","\uE740","\uE8BB"};
        internal void FitToDisplay(int availableWidth)
        {
            int limit=Math.Max(1,Math.Min(availableWidth,SystemInformation.MaxWindowTrackSize.Width)-12);
            float desired=Math.Max(1,Ink.Scale);
            bool small=limit<838*desired;
            int[] widths=small?narrow:regular;
            int total=small?610:838;
            float ratio=Math.Min(desired,limit/(float)total);
            if(ratio==scale && compact==small) return;
            compact=small;scale=ratio;
            SuspendLayout();
            try
            {
                Size=new Size(P(total),P(56));
                var prior=labelFont;
                labelFont=AppFonts.Create(Math.Max(1,13*scale),FontStyle.Regular,GraphicsUnit.Pixel);
                if(status.Detail!=null) status.Detail.Dispose();
                status.Detail=AppFonts.Create(Math.Max(1,11*scale),FontStyle.Regular,GraphicsUnit.Pixel);
                int x=8;
                for(int i=0;i<Controls.Count;i++)
                {
                    var child=Controls[i];
                    child.Font=labelFont;
                    int pad=i==0?1:9;
                    child.Bounds=Rectangle.FromLTRB(P(x),P(pad),P(x+widths[i]),P(56-pad));
                    if(i!=0) ((ActionButton)child).Glyph=small?"":icons[i];
                    x+=widths[i]+(i==0?(small?8:10):4);
                }
                if(prior!=null) prior.Dispose();
                using(var path=Ink.RoundRectPath(0,0,Width,Height,P(15))) Region=new Region(path);
                Invalidate(true);
            }
            finally {ResumeLayout(false);}
        }
        int P(int n) {return (int)Math.Round(n*scale);}
        internal static Point Constrain(Point desired,Size bar,Rectangle area)
        {
            return new Point(Math.Max(area.Left,Math.Min(desired.X,area.Right-bar.Width)),
                             Math.Max(area.Top,Math.Min(desired.Y,area.Bottom-bar.Height)));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int radius=Math.Max(1,(int)Math.Round(15*scale/Ink.Scale));
            Ink.Round(e.Graphics,ClientRectangle,radius,Ink.Sheet,Ink.Line);
        }

        internal PopupMenu BuildQualityMenu()
        {
            var menu=new PopupMenu();
            menu.AddHeader("串流画质","\uE7F4");
            string[] hints={"让画质自己飞 · 144 FPS","原始分辨率","60 FPS","60 FPS","适合中转 · 20 FPS"};
            for(int i=0;i<qualities.Length;i++)
            {
                int index=i;
                menu.AddOption(labels[i],()=>SetQuality(index,true),i==qualityIndex,"",hints[i]);
            }
            return menu;
        }
        public bool ChooseQuality(string name)
        {
            int index=Array.IndexOf(qualities,name);
            if(index<0) return false;
            SetQuality(index,true);return true;
        }
        void SetQuality(int index,bool send)
        {
            qualityIndex=index;
            quality.Text="画质 "+labels[index];
            quality.AccessibleName=quality.Text;
            if(!send) return;
            qualitySelected=true;
            viewer.SendStreamConfig(qualities[index],index==0?144:index==4?20:60);
        }
        public void SetRoute(string route)
        {
            status.Route=route;
            status.Invalidate();
            if(route=="TCP 中转" && !qualitySelected) SetQuality(4,false);
        }
        public void SetFullscreen(bool full) {fullscreen.Text=full?"还原":"全屏";fullscreen.AccessibleName=fullscreen.Text;}
        public void SetFilePermission(bool allow)
        {
            files.Enabled=allow;
            tips.SetToolTip(files,allow?"发送一个文件":"对方未开放文件接收");
        }
        public void ShowUpload(int percent)
        {
            var label=percent<0?"发文件":percent>=100?"等回执":"取消 "+percent+"%";
            if(files.Text==label) return;
            files.Text=files.AccessibleName=label;
            tips.SetToolTip(files,percent<0?"发送一个文件":percent>=100?"已提交，等待对方确认":"点击取消当前文件传输");
        }
        public void UpdateStats(string statsText,int hopCount)
        {
            if(IsDisposed) return;
            status.Hop=hopCount;
            status.Stats=statsText;
            status.AccessibleName=status.Route+" "+statsText;
            status.Invalidate();
            if(BackColor!=Ink.Sheet) {BackColor=Ink.Sheet;Invalidate(true);}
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
        internal Action<string,string> RelayStatus;
        internal bool InputReady { get {return !_viewOnly && !_isDemo && !IsDisposed && _currentFrame!=null;} }

        public RemoteViewerForm(WaterTubeMainForm main, string sessionId, string hostTitle, List<Dictionary<string, object>> monitors, List<Dictionary<string, object>> relayChain, bool isDemo)
        {
            _main = main;
            _sessionId = sessionId;
            _isDemo = isDemo;
            _viewOnly=_forceViewOnly=!isDemo;
            _monitors = monitors ?? new List<Dictionary<string, object>>();
            _relayChain = relayChain ?? new List<Dictionary<string, object>>();

            _baseTitle="WaterTube Remote — " + hostTitle + (_isDemo ? " (工具栏与接力演练)" : "");
            Text=_baseTitle;
            var area=Screen.FromControl(main).WorkingArea;
            Size=new Size(Math.Min(1240,area.Width),Math.Min(760,area.Height));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(6, 10, 20);
            DoubleBuffered = true;
            AllowDrop = false;
            KeyPreview = true;

            WindowStyle.Apply(this);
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
                _hud.UpdateStats(_isDemo ? "离线预览" : string.Format("{0} · {1} FPS · {2:F1} Mbps", modeTag, fps, mbps), _relayChain.Count);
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
            _hud.SetFullscreen(_fullscreen);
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
                using(var path=Ink.RoundRectPath(180,110,920,480,22))
                using(var panel=new SolidBrush(Color.FromArgb(23,43,83)))
                    g.FillPath(panel,path);
                using (var label=AppFonts.Create(16f,FontStyle.Bold))
                using (var hint=AppFonts.Create(12f))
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
                    using (var font = AppFonts.Create(12f))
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
            BuildControlMenu().Show(anchor,0,anchor.Height);
        }

        internal PopupMenu BuildControlMenu()
        {
            var menu=new PopupMenu();
            menu.AddOption(_forceViewOnly?"对方仅允许查看":"仅查看模式",ToggleViewOnly,
                _viewOnly,"\uE7B3",_forceViewOnly?"":"Ctrl+Shift+V").Enabled=!_forceViewOnly;
            menu.AddOption("窗口置顶",()=>TopMost=!TopMost,TopMost,"\uE718");
            menu.Items.Add(new ToolStripSeparator());
            var rates=menu.AddSubmenu("帧率目标","\uE9D9",_targetFps+" FPS");
            foreach(int rate in new[]{15,20,30,45,60,90,120,144})
            {
                int n=rate;
                rates.AddOption(n+" FPS",()=>SendStreamConfig(_qualityName,n),n==_targetFps);
            }
            var screens=menu.AddSubmenu("切换屏幕","\uE7F4","屏幕 "+(_monitorIdx+1));
            for(int i=0;i<Math.Max(1,_monitors.Count);i++)
            {
                int idx=i;
                var monitor=i<_monitors.Count?_monitors[i]:new Packet();
                int w=JsonHelper.Int(monitor,"width",0),h=JsonHelper.Int(monitor,"height",0);
                string title="屏幕 "+(i+1)+(JsonHelper.Bool(monitor,"primary",false)?" · 主屏":"");
                screens.AddOption(title,()=>ChangeScreen(idx),idx==_monitorIdx,"",w>0 && h>0?w+" × "+h:"");
            }
            menu.AddOption("适应窗口",()=>ZoomAt(1,Point.Empty),false,"\uE740","Ctrl+滚轮缩放 · 中键平移");
            menu.AddOption("水管命令行",_main.OpenConsole,false,"\uE756","Ctrl+Shift+K");
            if(!_viewOnly)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.AddOption("显示桌面",()=>SendCombo("showDesktop"),false,"\uE7F8","Win+D");
                menu.AddOption("切换窗口",()=>SendCombo("altTab"),false,"\uE8C4","Alt+Tab");
                menu.AddOption("任务管理器",()=>SendCombo("taskMgr"),false,"\uE9D2","Ctrl+Shift+Esc");
                menu.AddOption("锁定电脑",()=>SendCombo("lock"),false,"\uE72E","Win+L",true);
            }
            return menu;
        }

        void SendCombo(string name)
        {
            if(!_isDemo && !_viewOnly)
                _main.SendSessionInput(_sessionId,new Packet{{"type","combo"},{"name",name}});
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
            using(var dialog=BuildRelayDialog()) dialog.ShowDialog(this);
        }

        internal SheetDialog BuildRelayDialog()
        {
            if(_sessionId.StartsWith("lan-"))
            {
                var notice=new SheetDialog("接力连接",400,108,"\uE71B");
                Line(notice,"接力需要双方使用同一台信令服务器。",22,0,356,32);
                PanelButton(notice,"知道了",268,48,110,38,"primary",notice.Close);
                return notice;
            }
            var dlg=new SheetDialog("接力连接",470,316,"\uE71B");
            var chain=new StringBuilder();
            for(int i=0;i<_relayChain.Count;i++)
            {
                if(i>0) chain.Append("   →   ");
                chain.Append("第 "+(i+1)+" 棒 · "+JsonHelper.Str(_relayChain[i],"hostname","控制端"));
            }
            var chainLabel=Line(dlg,chain.Length>0?chain.ToString():"第 1 棒 · 当前控制端",22,0,426,36);
            chainLabel.ForeColor=Ink.Blue;
            Line(dlg,"对方设备码",22,50,426,22,true);
            var status=Line(dlg,"输入 9 位设备码邀请对方，也可以生成一次性接力码。",22,128,426,34);
            var code=Line(dlg,"",230,177,218,40,true);
            code.TextAlign=ContentAlignment.MiddleRight;
            code.ForeColor=Ink.Blue;
            code.Font=Ink.Face(16,true);
            ActionButton invite=null,generate=null;
            Action send=null;
            var target=new Entry("对方设备码",13,false,()=>{if(invite.Enabled) send();});
            target.Bounds=Box(22,79,288,42);
            dlg.Body.Controls.Add(target);

            Action<string> request=targetId=>{
                var error=_main.RequestRelay(this,targetId);
                if(error!=null) {status.Text=error;return;}
                target.Enabled=invite.Enabled=generate.Enabled=false;
                code.Text="";
                status.Text="正在等待服务器确认…";
            };
            send=()=>{
                string id=target.Value.Replace(" ","").Trim();
                if(!Pairing.IsId(id)) {status.Text="请输入 9 位数字设备码。";target.FocusField();return;}
                if(!_isDemo) {request(id);return;}
                _relayChain.Add(new Packet{{"deviceId",id},{"hostname","伙伴 "+id},{"hop",_relayChain.Count+1}});
                chainLabel.Text+="   →   第 "+_relayChain.Count+" 棒 · 伙伴 "+id;
            };
            invite=PanelButton(dlg,"发送邀请",320,79,128,42,"primary",send);
            generate=PanelButton(dlg,"生成一次性接力码",22,177,186,40,"subtle",()=>{
                if(_isDemo) code.Text="WT"+new Random().Next(1000,9999)+"（演练）";
                else request(null);
            });
            generate.Glyph="\uE72C";
            Line(dlg,"接力会结束当前会话。新设备连接前，被控端需要再次确认。",22,242,426,48);

            RelayStatus=(message,baton)=>{
                target.Enabled=invite.Enabled=generate.Enabled=true;
                status.Text=message;code.Text=baton;
                if(baton!="")
                {
                    try {Clipboard.SetText(baton);status.Text="接力码已复制，请只发给可信设备。";}
                    catch {status.Text="请手动记下接力码，剪贴板暂时不可用。";}
                }
            };
            dlg.Disposed+=(s,e)=>RelayStatus=null;
            dlg.Shown+=(s,e)=>target.FocusField();
            return dlg;
        }
    }
}
