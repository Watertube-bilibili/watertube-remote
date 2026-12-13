using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using WaterTubeDesktop;
using Packet = System.Collections.Generic.Dictionary<string,object>;

static class NativeFeatures
{
    static void Assert(bool condition) { if (!condition) throw new Exception("Feature regression"); }

    static Packet Chunk(string id,string name,int offset,string text,bool done)
    {
        return new Packet{ {"type","file-chunk"}, {"transferId",id},{"fileName",name},{"offset",offset},
            {"dataBase64",Convert.ToBase64String(Encoding.UTF8.GetBytes(text))},{"done",done} };
    }

    static void ExpectError(IncomingFiles files,Packet item)
    {
        try { files.Receive(item); }
        catch (InvalidDataException) { return; }
        catch (IOException) { return; }
        throw new Exception("Invalid file transfer accepted");
    }

    static void CheckReceiverEdges(string dir)
    {
        var files=new IncomingFiles(dir);
        string first=Guid.NewGuid().ToString("N"),other=Guid.NewGuid().ToString("N");
        files.Receive(Chunk(first,"pending.txt",0,"a",false));
        ExpectError(files,Chunk(other,"PENDING.txt",0,"b",false));
        files.Cancel(other);
        Assert(files.Receive(Chunk(first,"pending.txt",1,"c",true))["type"].ToString()=="file-saved");
        Assert(File.ReadAllText(Path.Combine(dir,"pending.txt"))=="ac");

        string occupied=Path.Combine(dir,"occupied.txt");
        files.Receive(Chunk(first,"occupied.txt",0,"ab",false));
        File.WriteAllText(occupied,"keep");
        ExpectError(files,Chunk(first,"occupied.txt",2,"cd",true));
        Assert(File.ReadAllText(occupied)=="keep");
        Directory.CreateDirectory(Path.Combine(dir,"folder"));
        ExpectError(files,Chunk(first,"folder",0,"x",false));

        foreach(string field in new[]{"done","offset","dataBase64"})
        {
            files.Receive(Chunk(first,"partial.txt",0,"a",false));
            var broken=Chunk(first,"partial.txt",1,"b",true);
            broken.Remove(field);
            ExpectError(files,broken);
            Assert(!File.Exists(Path.Combine(dir,"partial.txt")));
        }
        var malformed=Chunk(first,"bad.txt",0,"x",true);
        malformed["done"]=2;
        ExpectError(files,malformed);
        malformed["done"]=true;
        malformed["offset"]=0.1m;
        ExpectError(files,malformed);
        malformed["offset"]=0;
        malformed["dataBase64"]="???";
        ExpectError(files,malformed);
        ExpectError(files,Chunk(first,"too-large",0,new string('x',32769),true));
        ExpectError(files,Chunk(first,"empty-nonfinal",0,"",false));
        files.Receive(Chunk(first,"before.txt",0,"x",false));
        ExpectError(files,Chunk(first,"renamed.txt",1,"a",true));
        Assert(Directory.GetFiles(dir,"*.part").Length==0);

        // A stale partial cannot block a slot indefinitely. Old nonzero-offset
        // chunks cannot resurrect a cancelled transfer.
        for(int i=0;i<4;i++)
            files.Receive(Chunk(i.ToString("x32"),"busy"+i,0,"x",false));
        ExpectError(files,Chunk(other,"also-busy",0,"x",false));
        Assert(files.CancelIdle(Stopwatch.GetTimestamp()).Count==0);
        Assert(files.CancelIdle(Stopwatch.GetTimestamp()+IncomingFiles.IdleTicks).Count==4);
        ExpectError(files,Chunk(0.ToString("x32"),"busy0",1,"x",true));
        Assert(Directory.GetFiles(dir,"*.part").Length==0);
        files.Receive(Chunk(other,"retry",0,"",true));
        Assert(new FileInfo(Path.Combine(dir,"retry")).Length==0);
        Console.WriteLine("[features] concurrent names, late collision, invalid chunks, exhausted slots and idle cleanup passed");
    }

    static void VerifyDamagedSettings(string root)
    {
        foreach (string raw in new[]{"", "{", "null", "[]", "{\"version\":2,\"deviceId\":\"bad\",\"allowControl\":true,\"pinOff\":true}"})
        {
            string dir=Path.Combine(root,Guid.NewGuid().ToString("N"));
            string path=DesktopConfig.GetConfigPath(dir);
            File.WriteAllText(path,raw);
            var cfg=DesktopConfig.Load(dir);
            Assert(Pairing.IsId(cfg.DeviceId) && !cfg.PinOff && !cfg.AllowControl && cfg.CustomWsUrl=="" && cfg.LoadNotice!=null);
            string[] backups=Directory.GetFiles(Path.GetDirectoryName(path),"*.bak");
            Assert(backups.Length==1 && File.ReadAllText(backups[0])==raw);
            Assert(cfg.Save(dir) && DesktopConfig.Load(dir).DeviceId==cfg.DeviceId);
            Assert(File.ReadAllText(backups[0])==raw && Directory.GetFiles(Path.GetDirectoryName(path),"*.tmp").Length==0);
        }
        string protectedDir=Path.Combine(root,"locked");
        string file=DesktopConfig.GetConfigPath(protectedDir);
        string valid="{\"deviceId\":\"712304851\",\"version\":2}";
        File.WriteAllText(file,valid);
        DesktopConfig locked;
        using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            locked=DesktopConfig.Load(protectedDir);
        Assert(locked.LoadNotice!=null && !locked.Save(protectedDir) && File.ReadAllText(file)==valid);
        string newer=valid.Replace(":2}",":999}");
        File.WriteAllText(file,newer);
        Assert(!DesktopConfig.Load(protectedDir).Save(protectedDir) && File.ReadAllText(file)==newer);
        string broken=valid.TrimEnd('}')+",\"protectedToken\":\"!\",\"customWsUrl\":\"wss://example.invalid/ws\"}";
        File.WriteAllText(file,broken);
        var moved=DesktopConfig.Load(protectedDir);
        Assert(moved.DeviceId=="712304851" && moved.CustomWsUrl=="" && moved.CustomToken=="" && moved.LoadNotice!=null);
        Assert(moved.Save(protectedDir) && File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(file),"*.bak")[0])==broken);
        Console.WriteLine("[features] invalid settings backups, file locks, newer schemas and inaccessible tokens passed");
    }

    static void Main()
    {
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings-test");
        var cfg=new DesktopConfig { DeviceId="712304851",CustomWsUrl="wss://example.invalid/ws",
            CustomToken=Guid.NewGuid().ToString("N"),PinOff=true,PreferRelay=true,AllowFiles=false };
        cfg.Save(root);
        string raw=File.ReadAllText(DesktopConfig.GetConfigPath(root));
        Assert(!raw.Contains(cfg.CustomToken) && raw.Contains("protectedToken"));
        var loaded=DesktopConfig.Load(root);
        Assert(loaded.PinOff && loaded.PreferRelay && loaded.CustomToken==cfg.CustomToken && loaded.DeviceId==cfg.DeviceId);
        Assert(!loaded.LanEnabled);
        loaded.LanEnabled=true;
        loaded.PinOff=false;
        loaded.CustomToken=loaded.CustomWsUrl="";
        loaded.Save(root);
        var lan=DesktopConfig.Load(root);
        Assert(lan.LanEnabled && !lan.PinOff && lan.CustomToken=="" && lan.CustomWsUrl=="" && !lan.AllowControl);
        Assert(!SignalSocket.ValidUrl("ws://example.invalid/ws") && !SignalSocket.ValidUrl("wss://example.invalid/ws?token=bad"));

        VerifyDamagedSettings(root);
        var magic=NetTools.WolPacket("AA-BB-CC-11-22-33");
        Assert(magic.Length==102 && magic[0]==255 && magic[5]==255 && magic[6]==170 && magic[101]==51);
        Console.WriteLine("[features] per-user DPAPI, PIN persistence, offline preference, WSS URL and WoL passed");

        // Test the encoding only. Never pass real keyboard input to the OS.
        var keys=NativeHostEngine.TextInput("水管😀\t\n");
        Assert(keys.Length==12 && keys[0].U.ki.wScan=='水' && keys[1].U.ki.dwFlags==6);
        Assert(Char.IsHighSurrogate((char)keys[4].U.ki.wScan) && Char.IsLowSurrogate((char)keys[6].U.ki.wScan));
        Assert(keys[8].U.ki.wVk==9 && keys[10].U.ki.wVk==13);
        Assert(NativeHostEngine.TextInput("bad\0").Length==0 && NativeHostEngine.TextInput("\uD800").Length==0);
        Assert(NativeHostEngine.TextInput(new string('x',501)).Length==0);
        Console.WriteLine("[features] IME Unicode, supplementary pairs, controls and input bounds passed");
        string dir=Path.Combine(root,"receiver");
        var files=new IncomingFiles(dir);
        string id=Guid.NewGuid().ToString("N"), filename="样例.txt", destination=Path.Combine(dir,filename);
        var disabled=new NativeHostEngine(loaded);
        var rejected=disabled.HandleFileMessage(Chunk(id,filename,0,"a",true));
        Assert((string)rejected["type"]=="file-error" && (string)rejected["transferId"]==id);
        Assert(files.Receive(Chunk(id,filename,0,"abc",false))==null && !File.Exists(destination));
        Assert(files.Receive(Chunk(id,filename,3,"xyz",true))["type"].ToString()=="file-saved");
        ExpectError(files,Chunk(id,filename,0,"replace",true));
        Assert(File.ReadAllText(destination)=="abcxyz");
        foreach(string name in new[]{"..\\outside","C:stream","aux.txt","end.","file ","a:b","CON .txt","COM¹.txt","CONOUT$"})
            ExpectError(files,Chunk(id,name,0,"abc",true));
        files.Receive(Chunk(id,"partial.txt",0,"x",false));
        ExpectError(files,Chunk(id,"partial.txt",2,"y",true));
        files.Receive(Chunk(id,"cancel.txt",0,"abc",false));
        files.Cancel(id);
        Assert(Directory.GetFiles(dir).Length==1);
        files.Receive(Chunk(id,"disconnect.txt",0,"abc",false));
        files.CancelAll();
        Assert(Directory.GetFiles(dir).Length==1);
        Console.WriteLine("[features] gated file transfers, no overwrite, chunk order and partial cleanup passed");
        CheckReceiverEdges(Path.Combine(root,"edges"));
    }
}
