using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WaterTubeDesktop
{
    class DesktopConfig
    {
        public string DeviceId = "";
        public string Theme = "pearl";
        public string CustomWsUrl = "";
        public string CustomToken = "";
        public bool PinOff;
        public string CertPin = "";
        public bool AllowControl = false;
        public bool AllowFiles = false;
        public bool AllowRelay = false;
        public bool PreferRelay;
        public bool LanEnabled;
        public bool AutoCheckUpdate = false;
        public bool MinimizeToTray = true;
        public bool CloseToTray = true;
        public List<Dictionary<string, object>> WolDevices = new List<Dictionary<string, object>>();
        public List<Dictionary<string, object>> RecentPeers = new List<Dictionary<string, object>>();

        public static string GetConfigPath(string baseDir)
        {
            string dataDir = Path.Combine(baseDir, "data");
            try
            {
                Directory.CreateDirectory(dataDir);
                return Path.Combine(dataDir, "desktop-config.json");
            }
            catch
            {
                string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaterTubeRemote");
                Directory.CreateDirectory(fallback);
                return Path.Combine(fallback, "desktop-config.json");
            }
        }

        public string LoadNotice { get; private set; }
        bool readOnly, backUpOriginal;

        static DesktopConfig Temporary(string message)
        {
            return new DesktopConfig {DeviceId=Pairing.Digits(9),readOnly=true,LoadNotice=message};
        }

        public static DesktopConfig Load(string baseDir)
        {
            string raw=null;
            try
            {
                string path=GetConfigPath(baseDir);
                try {raw=File.ReadAllText(path,Encoding.UTF8);}
                catch (FileNotFoundException) { /* Fresh installation. */ }
            }
            catch (Exception)
            {
                // A locked or inaccessible file can contain a valid identity.
                // Do not overwrite it later when a preference is changed.
                return Temporary("暂时无法读取设置，已使用临时设备码。请退出后重试");
            }

            var cfg=new DesktopConfig();
            if(raw==null)
            {
                cfg.DeviceId=Pairing.Digits(9);
                cfg.TryLoadServerProfile();
                if (!cfg.Save(baseDir)) cfg.LoadNotice="当前目录不可写，设备码和设置仅本次生效";
                return cfg;
            }
            try
            {
                var data=JsonHelper.DeserializeDict(raw);
                int version=JsonHelper.Int(data,"version",1);
                if (version>2) return Temporary("设置来自较新版本，原文件已保留。请升级后重试");
                cfg.DeviceId=JsonHelper.Str(data,"deviceId","");
                if (!Pairing.IsId(cfg.DeviceId) || version<1) throw new InvalidDataException();
                cfg.ReadSettings(data,version);
                return cfg;
            }
            catch (Exception)
            {
                // Never reuse partially decoded permissions or provision a
                // server when a previously offline installation is damaged.
                cfg=new DesktopConfig {DeviceId=Pairing.Digits(9),backUpOriginal=true};
                cfg.LoadNotice=cfg.Save(baseDir)
                    ?"原设置损坏，已在同目录备份并生成新设备码。请检查网络和权限"
                    :"设置损坏，原文件已保留。当前使用临时设备码";
                return cfg;
            }
        }

        void ReadSettings(Dictionary<string,object> data,int version)
        {
            Theme=JsonHelper.Str(data,"theme","pearl");
            PinOff=JsonHelper.Bool(data,"pinOff",false);
            MinimizeToTray=JsonHelper.Bool(data,"minimizeToTray",true);
            CloseToTray=JsonHelper.Bool(data,"closeToTray",true);
            CertPin=JsonHelper.Str(data,"certPin","");
            AllowControl=version>=2 && JsonHelper.Bool(data,"allowControl",false);
            AllowFiles=version>=2 && JsonHelper.Bool(data,"allowFiles",false);
            AllowRelay=version>=2 && JsonHelper.Bool(data,"allowRelay",false);
            PreferRelay=JsonHelper.Bool(data,"preferRelay",false);
            LanEnabled=version>=2 && JsonHelper.Bool(data,"lanEnabled",false);
            AutoCheckUpdate=version>=2 && JsonHelper.Bool(data,"autoCheckUpdate",false);
            ReadList(data,"wolDevices",WolDevices);
            ReadList(data,"recentPeers",RecentPeers);

            string url=JsonHelper.Str(data,"customWsUrl","");
            if (!SignalSocket.ValidUrl(url) || (version<2 && url.StartsWith("ws://",StringComparison.OrdinalIgnoreCase)))
            {
                if(version<2) TryLoadServerProfile();
                return;
            }
            string token=JsonHelper.Str(data,"protectedToken","");
            if (token.Length>0)
            {
                try
                {
                    byte[] bytes=ProtectedData.Unprotect(Convert.FromBase64String(token),null,DataProtectionScope.CurrentUser);
                    try {CustomToken=Encoding.UTF8.GetString(bytes);}
                    finally {Array.Clear(bytes,0,bytes.Length);}
                }
                catch (Exception)
                {
                    backUpOriginal=true;
                    LoadNotice="当前账户无法读取令牌，暂用局域网。请重新填写服务器和令牌";
                    return;
                }
            }
            CustomWsUrl=url;
        }

        static void ReadList(Dictionary<string,object> data,string key,List<Dictionary<string,object>> target)
        {
            object value;
            if(!data.TryGetValue(key,out value) || !(value is IList)) return;
            foreach(object item in (IList)value)
            {
                var entry=item as Dictionary<string,object>;
                if(entry!=null) target.Add(entry);
            }
        }

        // Optional per-user provisioning for fresh installs. A deliberately
        // blank server in an existing v2 configuration always stays blank.
        void TryLoadServerProfile()
        {
            try
            {
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WaterTubeRemote","server-profile.json");
                if (!File.Exists(path)) return;
                var data=JsonHelper.DeserializeDict(File.ReadAllText(path,Encoding.UTF8));
                string url=JsonHelper.Str(data,"customWsUrl",""), fingerprint=JsonHelper.Str(data,"certPin","");
                if (!SignalSocket.ValidUrl(url) || !url.StartsWith("wss://",StringComparison.OrdinalIgnoreCase) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(fingerprint,@"^[A-Fa-f0-9]{64}$")) return;
                byte[] secret=ProtectedData.Unprotect(Convert.FromBase64String(JsonHelper.Str(data,"protectedToken","")),null,DataProtectionScope.CurrentUser);
                if (secret.Length==0 || secret.Length>512) return;
                CustomToken=Encoding.UTF8.GetString(secret);
                CertPin=fingerprint;
                CustomWsUrl=url;
                Array.Clear(secret,0,secret.Length);
            }
            catch (Exception) { /* Invalid or transferred credentials do not enable networking. */ }
        }

        public bool Save(string baseDir)
        {
            if(readOnly) return false;
            try
            {
                var d = new Dictionary<string, object>
                {
                    { "deviceId", DeviceId },
                    { "theme", Theme },
                    { "customWsUrl", CustomWsUrl },
                    { "protectedToken", string.IsNullOrEmpty(CustomToken) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(CustomToken), null, DataProtectionScope.CurrentUser)) },
                    { "version", 2 },
                    { "pinOff", PinOff },
                    { "minimizeToTray", MinimizeToTray },
                    { "closeToTray", CloseToTray },
                    { "certPin", CertPin },
                    { "allowControl", AllowControl },
                    { "allowFiles", AllowFiles },
                    { "allowRelay", AllowRelay },
                    { "preferRelay", PreferRelay },
                    { "lanEnabled", LanEnabled },
                    { "autoCheckUpdate", AutoCheckUpdate },
                    { "wolDevices", WolDevices },
                    { "recentPeers", RecentPeers }
                };
                string destination=GetConfigPath(baseDir);
                string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    File.WriteAllText(temp,JsonHelper.Serialize(d),Encoding.UTF8);
                    if(File.Exists(destination))
                    {
                        string backup=backUpOriginal?destination+"."+Guid.NewGuid().ToString("N")+".bak":null;
                        File.Replace(temp,destination,backup);
                    }
                    else File.Move(temp,destination);
                    backUpOriginal=false;
                    return true;
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception) { return false; }
        }
    }

}
