using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    // Each incoming file remains a unique .part until the last in-order chunk.
    // File.Move fails on a name collision, including one created mid-transfer.
    sealed class IncomingFiles
    {
        internal const long MaxFile = 1024L * 1024 * 1024;
        internal const int MaxChunk = 32768;
        internal static readonly long IdleTicks = 60L * Stopwatch.Frequency;
        static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
        static readonly Regex Reserved = new Regex(
            @"\A(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        sealed class Transfer
        {
            public string Name;
            public FileStream Stream;
            public long LastWrite;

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

        public static bool ValidFileName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.Length<=220 &&
                name.IndexOfAny(InvalidNameChars)<0 && !name.EndsWith(".",StringComparison.Ordinal) &&
                !name.EndsWith(" ",StringComparison.Ordinal) && !Reserved.IsMatch(name);
        }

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

        // Called from the same UI dispatcher as Receive and Cancel. A lost cancel
        // should not occupy one of the four slots until the whole session ends.
        public List<string> CancelIdle(long now)
        {
            var expired=new List<string>();
            foreach(var entry in pending)
                if(now-entry.Value.LastWrite>=IdleTicks) expired.Add(entry.Key);
            foreach(string id in expired) Cancel(id);
            return expired;
        }

        Transfer Begin(string id,string name,string destination)
        {
            if (pending.Count>=4 || File.Exists(destination) || Directory.Exists(destination))
                throw new IOException("文件已存在或传输繁忙");
            foreach(var other in pending.Values)
                if(string.Equals(name,other.Name,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("正在接收同名文件");
            Directory.CreateDirectory(folder);
            string temp=Path.Combine(folder,".wt-"+Guid.NewGuid().ToString("N")+".part");
            var item=new Transfer {Name=name,Stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)};
            pending.Add(id,item);
            return item;
        }

        static byte[] DecodeChunk(string encoded)
        {
            if(encoded==null || encoded.Length>4*((MaxChunk+2)/3)) throw new InvalidDataException();
            byte[] bytes;
            try { bytes=Convert.FromBase64String(encoded); }
            catch(FormatException ex) { throw new InvalidDataException("文件数据不完整",ex); }
            if(bytes.Length>MaxChunk || encoded.Length!=4*((bytes.Length+2)/3)) throw new InvalidDataException();
            return bytes;
        }

        public Packet Receive(Packet message)
        {
            string id=SessionWire.Field(message,"transferId");
            if (!Regex.IsMatch(id,@"\A[0-9a-f]{32}\z")) throw new InvalidDataException();
            Transfer item;
            pending.TryGetValue(id,out item);
            try
            {
                string name=SessionWire.Field(message,"fileName");
                object position, finished, encoded;
                // Generic JSON coercion would round fractional offsets, treat
                // nonzero numbers as true and silently save missing bytes as "".
                if (!message.TryGetValue("offset",out position) || !(position is int || position is long) ||
                    !message.TryGetValue("done",out finished) || !(finished is bool) ||
                    !message.TryGetValue("dataBase64",out encoded)) throw new InvalidDataException();
                long offset=Convert.ToInt64(position);
                bool done=(bool)finished;
                if (item==null ? offset!=0 || !ValidFileName(name) : name!=item.Name || offset!=item.Stream.Position)
                    throw new InvalidDataException();
                byte[] bytes=DecodeChunk(encoded as string);
                if ((!done && bytes.Length==0) || offset>MaxFile-bytes.Length) throw new InvalidDataException();
                string destination=Path.Combine(folder,name);
                if (item==null) item=Begin(id,name,destination);
                item.Stream.Write(bytes,0,bytes.Length);
                item.LastWrite=Stopwatch.GetTimestamp();
                if (!done) return null;

                string path=item.Stream.Name;
                item.Stream.Dispose();
                File.Move(path,destination);
                pending.Remove(id);
                return new Packet {{"type","file-saved"},{"transferId",id},{"name",name}};
            }
            catch
            {
                if (item!=null) Cancel(id);
                throw;
            }
        }
    }
}
