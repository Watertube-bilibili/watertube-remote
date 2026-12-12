using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        Form manualWindow;

        // This exchange carries only the WebRTC description and candidates.
        // Pairing proof and local approval use the normal encrypted session path.
        Session BeginManual(string code, string[] ice)
        {
            if (!sharing || Busy || DateTime.UtcNow < blocked) return null;
            if (code==null || code.Length>180000) throw new FormatException();
            code=Regex.Replace(code,@"\s","");
            if (!code.StartsWith("WT1.",StringComparison.Ordinal)) throw new FormatException();
            var invitation=JsonHelper.DeserializeDict(new UTF8Encoding(false,true).GetString(Convert.FromBase64String(code.Substring(4))));
            string id=Field(invitation,"id");
            object raw;
            if (!Regex.IsMatch(id,@"\Aweb-[0-9a-f]{32}\z") || !invitation.TryGetValue("signals",out raw) || !(raw is IList))
                throw new FormatException();
            var signals=Items<Packet>(invitation,"signals");
            if (signals.Count>65 || signals.Count!=((IList)raw).Count) throw new FormatException();
            int offers=0;
            foreach (var packet in signals)
            {
                string type=Field(packet,"type");
                if (type=="offer")
                {
                    var sdp=Field(packet,"sdp");
                    if (++offers>1 || !sdp.StartsWith("v=0",StringComparison.Ordinal) || sdp.Length>=65536 ||
                        !sdp.Contains("a=fingerprint:") || !sdp.Contains("m=application ") || sdp.Contains("\0"))
                        throw new FormatException();
                }
                else if (type!="candidate" || !Regex.IsMatch(Field(packet,"candidate"),@"\Acandidate:[^\0\r\n]{1,2038}\z") ||
                    !Regex.IsMatch(Field(packet,"mid"),@"\A[^\r\n\0]{0,64}\z")) throw new FormatException();
            }
            if (offers!=1) throw new FormatException();
            var session=new Session {Id=id,Name="手动配对设备",Host=true,Manual=true};
            active=session;
            StartPeer(session,ice);
            foreach (var packet in signals) session.Peer.HandleSignal(packet);
            return session;
        }

        static string ManualAnswer(Session s)
        {
            if (s==null || !s.Manual || s.Closed || !s.Replies.Exists(p=>Field(p,"type")=="answer")) return "";
            string json=JsonHelper.Serialize(new Packet {{"id",s.Id},{"signals",s.Replies}});
            return "WT1."+Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        void OpenManual()
        {
            if (Busy) return;
            ChangePage(0);
            if (!sharing) { Notice("请先开启共享，将临时密码告知对方，再点「网页配对」");share.Focus();return; }
            if (DateTime.UtcNow<blocked) {Notice("配对失败次数过多，请稍后再试");return;}
            using (var popup=new Form {Text="网页配对",ClientSize=new Size(P(548),P(356)),StartPosition=FormStartPosition.CenterParent,
                BackColor=Ink.Sheet,ForeColor=Ink.Text,Font=Ink.Face(14),FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,Icon=Icon})
            using (var gather=new Timer {Interval=5000})
            {
                var heading=new Label {Text="粘贴对方生成的邀请",Font=Ink.Face(19,true)};
                var help=new Label {Text="邀请以 WT1. 开头。仅与可信设备交换，配对码包含网络地址。"};
                var box=new TextBox {Multiline=true,MaxLength=180000,ScrollBars=ScrollBars.Vertical,Font=Ink.Face(13,false,"Consolas"),BackColor=Ink.Canvas,ForeColor=Ink.Text};
                var note=new Label {Text="通过 STUN 尝试直连。收到连接请求后仍需本机允许。",ForeColor=Ink.Muted};
                popup.Controls.AddRange(new Control[]{heading,help,box,note});
                Place(heading,24,20,500,34);Place(help,24,60,502,41);Place(box,24,102,500,123);Place(note,24,237,502,40);
                Session request=null;
                bool copied=false;
                var next=ButtonFor(popup,"生成应答","",()=>{},"primary");
                var cancel=ButtonFor(popup,"取消","",()=>popup.Close(),"subtle");
                Place(cancel,237,287,103,43);Place(next,352,287,172,43);
                next.Click+=(o,e)=>
                {
                    if(request!=null)
                    {
                        try { Clipboard.SetText(box.Text);copied=true;popup.Close();Notice("已复制应答，发给对方并等待连接。点「断开连接」可取消"); }
                        catch {box.SelectAll();note.Text="剪贴板暂不可用。请手动复制，保留窗口直到收到请求。";}
                        return;
                    }
                    try {request=BeginManual(box.Text,new[]{"stun:stun.cloudflare.com:3478"});}
                    catch(Exception){note.Text="无法识别邀请，请重新复制完整的 WT1. 配对码。";return;}
                    if(request==null) {note.Text="已有连接或配对暂时受限，请稍后再试。";return;}
                    next.Enabled=false;box.ReadOnly=true;note.Text="正在收集可用的直连地址，大约需要 5 秒…";gather.Start();
                };
                gather.Tick+=(o,e)=>
                {
                    gather.Stop();
                    if(active!=request || request==null) {popup.Close();return;}
                    box.Text=ManualAnswer(request);
                    if (box.Text=="") {End("没有生成应答，请重新配对",false);return;}
                    heading.Text="将应答发给对方";
                    help.Text="请对方在生成邀请后的 3 分钟内粘贴应答，并点击「使用应答连接」。";
                    note.Text="请勿公开发布配对码。";next.Text="复制应答并等待";next.Enabled=true;
                };
                manualWindow=popup;
                try {popup.ShowDialog(this);}
                finally
                {
                    manualWindow=null;
                    if(request!=null && active==request && !request.Asked && !copied) End("已取消网页配对",false);
                }
            }
        }
    }
}
