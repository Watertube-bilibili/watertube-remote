using System;
using System.IO;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    // Each incoming file remains a unique .part until the last in-order chunk.
    // File.Move fails on a name collision, including one created mid-transfer.
    sealed class IncomingFiles
    {
        const long MaxFile = 1024L * 1024 * 1024;
        sealed class Transfer
        {
            public string Name;
            public FileStream Stream;
            public void Abort()
            {
                string path=Stream.Name;
                try { Stream.Dispose(); } catch (IOException) { }
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        readonly Dictionary<string,Transfer> pending=new Dictionary<string,Transfer>();
        readonly string folder;

        public IncomingFiles(string directory) { folder=directory; }
        public void Cancel(string id)
        {
            Transfer item;
            if (pending.TryGetValue(id,out item)) { pending.Remove(id); item.Abort(); }
        }
        public void CancelAll()
        {
            foreach (var transfer in pending.Values) transfer.Abort();
            pending.Clear();
        }

        public Packet Receive(Packet message)
        {
            string id=JsonHelper.Str(message,"transferId","");
            if (!Regex.IsMatch(id,@"\A[0-9a-f]{32}\z")) throw new InvalidDataException();
            Transfer item;
            pending.TryGetValue(id,out item);
            try
            {
                string name=JsonHelper.Str(message,"fileName","");
                if (string.IsNullOrWhiteSpace(name) || name.Length>220 || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    name!=name.TrimEnd('.',' ') || Regex.IsMatch(name,@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",RegexOptions.IgnoreCase))
                    throw new InvalidDataException();
                int offset=JsonHelper.Int(message,"offset",-1);
                byte[] bytes=Convert.FromBase64String(JsonHelper.Str(message,"dataBase64",""));
                bool done=JsonHelper.Bool(message,"done",false);
                if (bytes.Length>32768 || (!done && bytes.Length==0) || offset<0 || (long)offset+bytes.Length>MaxFile)
                    throw new InvalidDataException();
                string destination=Path.Combine(folder,name);
                if (item==null)
                {
                    if (pending.Count>=4 || offset!=0 || File.Exists(destination)) throw new IOException("文件已存在或传输繁忙");
                    Directory.CreateDirectory(folder);
                    string temp=Path.Combine(folder,".wt-"+Guid.NewGuid().ToString("N")+".part");
                    item=new Transfer {Name=name,Stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)};
                    pending.Add(id,item);
                }
                if (name!=item.Name || offset!=item.Stream.Position) throw new InvalidDataException();
                item.Stream.Write(bytes,0,bytes.Length);
                if (!done) return null;

                string path=item.Stream.Name;
                item.Stream.Dispose();
                File.Move(path,destination);
                pending.Remove(id);
                return new Packet {{"type","file-saved"},{"transferId",id},{"name",name}};
            }
            catch
            {
                if (item!=null) { pending.Remove(id); item.Abort(); }
                throw;
            }
        }
    }
}
