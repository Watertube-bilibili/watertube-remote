using System;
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
        loaded.PinOff=false;
        loaded.CustomToken=loaded.CustomWsUrl="";
        loaded.Save(root);
        var lan=DesktopConfig.Load(root);
        Assert(!lan.PinOff && lan.CustomToken=="" && lan.CustomWsUrl=="" && !lan.AllowControl);
        Assert(!SignalSocket.ValidUrl("ws://example.invalid/ws") && !SignalSocket.ValidUrl("wss://example.invalid/ws?token=bad"));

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
        Assert(disabled.HandleFileMessage(Chunk(id,filename,0,"a",true))["type"].ToString()=="file-error");
        Assert(files.Receive(Chunk(id,filename,0,"abc",false))==null && !File.Exists(destination));
        Assert(files.Receive(Chunk(id,filename,3,"xyz",true))["type"].ToString()=="file-saved");
        ExpectError(files,Chunk(id,filename,0,"replace",true));
        Assert(File.ReadAllText(destination)=="abcxyz");
        foreach(string name in new[]{"..\\outside","C:stream","aux.txt","end.","file ","a:b"})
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
    }
}
