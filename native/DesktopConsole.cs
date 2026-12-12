using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        Form console;
        Action<string> consoleLog;

        public void OpenConsole()
        {
            if (console!=null && !console.IsDisposed) { console.Activate();return; }
            var window=console=new Form {Text="水管命令行",StartPosition=FormStartPosition.CenterParent,
                ShowInTaskbar=false,Icon=Icon,BackColor=Ink.Canvas,ForeColor=Ink.Text,AutoScaleMode=AutoScaleMode.None,
                Font=Ink.Face(14),ClientSize=new Size(P(630),P(446))};
            window.MinimumSize=new Size(P(520),P(360));
            var body=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,
                BackColor=Ink.Sheet,ForeColor=Ink.Text,Font=Ink.Face(15,false,"Consolas"),AccessibleName="命令结果" };
            var field=new TextBox {MaxLength=64,BorderStyle=BorderStyle.FixedSingle,Font=Ink.Face(17,false,"Consolas"),
                ForeColor=Ink.Text,BackColor=Ink.Sheet,AccessibleName="输入水管命令"};
            var hint=new Label {Text="仅执行水管内置命令    ↑ ↓ 历史记录    Enter 执行    Esc 关闭",ForeColor=Ink.Muted};
            var run=ButtonFor(window,"执行","",()=>{},"primary");
            window.Controls.AddRange(new Control[]{body,field,hint});
            var history=new List<string>();int position=0;
            consoleLog=message=>
            {
                if(body.IsDisposed)return;
                if(body.TextLength>24000)body.Clear();
                body.AppendText(message+Environment.NewLine);
                body.SelectionStart=body.TextLength;
                body.ScrollToCaret();
            };
            Action submit=()=>
            {
                string command=field.Text.Trim().ToLowerInvariant();field.Clear();
                if(command.Length==0) return;
                if(command=="clear"){body.Clear();field.Focus();return;}
                if(command=="exit"){window.Close();return;}
                if (!Regex.IsMatch(command,@"\A[a-z]+(?: [a-z0-9]+)?\z"))
                {consoleLog("格式不正确，输入 help 查看命令。");return;}
                string response=LocalCommand(command);
                if (!response.StartsWith("找不到"))
                {
                    if(history.Count>=40) history.RemoveAt(0);
                    history.Add(command); position=history.Count;
                    consoleLog("> "+command);
                }
                consoleLog(response);field.Focus();
            };
            run.Click+=(s,e)=>submit();
            field.KeyDown+=(s,e)=>
            {
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;submit();}
                else if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down)
                {
                    e.SuppressKeyPress=true;
                    position=Math.Max(0,Math.Min(history.Count,position+(e.KeyCode==Keys.Up?-1:1)));
                    field.Text=position<history.Count?history[position]:"";field.SelectionStart=field.TextLength;
                }
            };
            window.KeyPreview=true;
            window.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){window.Close();e.Handled=true;}};
            Action layout=()=>
            {
                int w=(int)(window.ClientSize.Width/Ink.Scale),h=(int)(window.ClientSize.Height/Ink.Scale);
                Place(hint,18,14,w-36,28);
                Place(body,18,52,w-36,h-134);
                Place(field,18,h-56,w-151,34);
                Place(run,w-117,h-64,99,42);
            };
            window.Resize+=(s,e)=>layout();
            window.Shown+=(s,e)=>{layout();consoleLog(LocalCommand("help"));field.Focus();};
            window.FormClosed+=(s,e)=>{console=null;consoleLog=null;};
            window.Show(this);
        }

        // Only local UI can call this parser. No arbitrary program or shell is
        // launched from typed commands, network packets or device names.
        string LocalCommand(string line)
        {
            string[] words=line.Split(' ');
            if (words.Length==1)
            {
                switch(line)
                {
                    case "help": return
                        "本机命令\r\n  status  连接状态     devices  在线设备     ping  信令延迟\r\n"+
                        "  version  版本        disconnect  断开       clear  清屏\r\n"+
                        "  exit  关闭命令行\r\n\r\n远程窗口命令\r\n"+
                        "  stats                查看连接路线、画质和屏幕\r\n"+
                        "  quality 720p         540p / 720p / 1080p / native / unlimited\r\n"+
                        "  fps 60               目标帧率 15 到 144\r\n"+
                        "  screen 1             切换显示器\r\n"+
                        "  zoom 150             缩放 100% 到 400%\r\n"+
                        "  fit  适应窗口        top  置顶       fullscreen  全屏\r\n"+
                        "  view on / view off   切换仅查看，受对方授权限制";
                    case "version": return "WaterTube Remote v"+AppVersion+"  ·  Windows x64";
                    case "status": return networkState+"  ·  "+(sharing?"共享已开启":"共享已关闭")+"  ·  "+
                        (active==null?"无会话":active.Approved?active.Route+" 已连接":"等待连接确认");
                    case "devices":
                        if (list.Items.Count==0)return "没有发现在线设备";
                        var names=new List<string>();foreach (object item in list.Items)names.Add(item.ToString());
                        return String.Join("\r\n",names.ToArray());
                    case "ping":
                        if(!authenticated)return "信令未连接";
                        PingServer();return "已发送延迟测试";
                    case "disconnect":
                        if(active==null)return "没有活动会话";
                        End("已断开连接",true);return "已断开连接";
                }
            }
            if(Array.IndexOf(new[]{"stats","quality","fps","screen","zoom","fit","top","fullscreen","view"},words[0])<0)
                return "找不到该命令，输入 help 查看列表。";
            if(active==null || active.Host || !active.Approved || active.Viewer==null || active.Viewer.IsDisposed)
                return "请先连接一台电脑";
            return active.Viewer.RunViewerCommand(words);
        }

        // Exposed only as two user-clicked local controls, never via the peer.
        void LocalTerminal(bool powershell)
        {
            if (preview || (active!=null && active.Host)) {Notice("共享会话期间无法从这里打开本机终端");return;}
            string app=powershell?@"WindowsPowerShell\v1.0\powershell.exe":"cmd.exe";
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,app)) {
                UseShellExecute=true,WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}); }
            catch {Notice("本机终端不可用");}
        }
    }
}
