using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // The UI thread owns the active upload. The worker publishes progress
        // only on its own object, so a late worker cannot clear a newer file.
        sealed class FileUpload
        {
            public readonly string Id=Guid.NewGuid().ToString("N");
            public long LastProgress=Stopwatch.GetTimestamp();
            // Either the final chunk starts or the user cancels. A cancelled
            // transfer can never send a subsequent "done" chunk.
            int state;
            public volatile int Percent;
            public bool FinalChunk {get {return Volatile.Read(ref state)==1;}}
            public bool BeginFinal() {return Interlocked.CompareExchange(ref state,1,0)==0;}
            public bool StopBeforeFinal() {return Interlocked.CompareExchange(ref state,2,0)==0;}
        }

        public void SendFileOverSession(string id,string path)
        {
            var s=active;
            if (s==null || s.Closed || s.Host || !s.Approved || s.Id!=id || !s.AcceptsFiles) return;
            if (s.OutgoingFile!=null) { Notice("正在发送上一个文件");return; }
            string name;
            try { name=Path.GetFileName(path); }
            catch (ArgumentException) { Notice("文件路径无效");return; }
            if (!IncomingFiles.ValidFileName(name)) { Notice("请先将文件改为有效的 Windows 文件名");return; }

            var upload=new FileUpload();
            s.OutgoingFile=upload;
            if(s.Viewer!=null) s.Viewer.ShowUpload(0);
            Notice("正在发送 "+name);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { WriteFileChunks(s,upload,path,name); }
                catch (Exception ex)
                {
                    Post(()=>CancelUpload(s,upload,"发送失败  "+ex.Message));
                }
            });
        }

        static void WriteFileChunks(Session s,FileUpload upload,string path,string name)
        {
            using (var file=File.OpenRead(path))
            {
                long length=file.Length;
                if (length>IncomingFiles.MaxFile) throw new IOException("单个文件不能超过 1 GB");
                var buffer=new byte[IncomingFiles.MaxChunk];
                do
                {
                    if (s.Closed || s.OutgoingFile!=upload) return;
                    long offset=file.Position;
                    int size=file.Read(buffer,0,buffer.Length);
                    if (s.Closed || s.OutgoingFile!=upload) return;
                    if ((size==0 && offset<length) || file.Position>length)
                        throw new IOException("文件在传输期间发生变化");
                    // A small local transfer can return its receipt inside TrySend.
                    lock(upload)
                    {
                        if (s.Closed || s.OutgoingFile!=upload) return;
                        if (file.Position==length && !upload.BeginFinal()) return;
                        if (!Send(s,"native-bulk",new Packet{{"type","file-chunk"},{"transferId",upload.Id},
                            {"offset",offset},{"fileName",name},{"dataBase64",Convert.ToBase64String(buffer,0,size)},
                            {"done",upload.FinalChunk}})) throw new IOException("连接中断");
                        upload.Percent=length==0?100:(int)(file.Position*100/length);
                    }
                    Interlocked.Exchange(ref upload.LastProgress,Stopwatch.GetTimestamp());
                } while (!upload.FinalChunk);
            }
        }

        void HandleFileReply(Session s,Packet payload)
        {
            var upload=s.OutgoingFile;
            if (upload==null || Field(payload,"transferId")!=upload.Id) return;
            bool saved=Field(payload,"type")=="file-saved";
            if (saved && !upload.FinalChunk) return;
            s.OutgoingFile=null;
            if(s.Viewer!=null) s.Viewer.ShowUpload(-1);
            Notice(saved?"对方已收到文件":"对方无法接收，请检查文件名、大小或重名文件");
        }

        internal bool HandleUploadClick(string id)
        {
            var s=active;
            if(s==null || s.Id!=id || !s.Approved || s.Host || !s.AcceptsFiles || s.Closed) return true;
            var upload=s.OutgoingFile;
            if(upload==null) return false;
            if(upload.StopBeforeFinal()) CancelUpload(s,upload,"已取消文件传输");
            else if(s.Viewer!=null) s.Viewer.ShowUpload(100);
            return true;
        }

        void CancelUpload(Session s,FileUpload upload,string reason)
        {
            if (active!=s || s.Closed || s.OutgoingFile!=upload) return;
            s.OutgoingFile=null;
            if(s.Viewer!=null) s.Viewer.ShowUpload(-1);
            Notice(reason);
            // A chunk may be waiting on transport backpressure. Order cancel
            // after it on a worker, without blocking the viewer or tray.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try {lock(upload) Send(s,"native-bulk",new Packet{{"type","file-cancel"},{"transferId",upload.Id}});}
                catch (Exception) { /* The peer may already have disconnected. */ }
            });
        }

        void TickFileTransfers(Session s)
        {
            long now=Stopwatch.GetTimestamp();
            if (s.Host)
            {
                foreach(string id in host.ExpireTransfers(now))
                    Send(s,"native-bulk",new Packet{{"type","file-error"},{"transferId",id},{"error","文件接收超时"}});
                return;
            }
            var upload=s.OutgoingFile;
            if(upload!=null && s.Viewer!=null) s.Viewer.ShowUpload(upload.FinalChunk?100:upload.Percent);
            if (upload!=null && now-Interlocked.Read(ref upload.LastProgress)>=IncomingFiles.IdleTicks)
                CancelUpload(s,upload,upload.FinalChunk?"等待对方保存文件超时，请先确认对方是否收到":"发送超时，请检查网络");
        }
    }
}
