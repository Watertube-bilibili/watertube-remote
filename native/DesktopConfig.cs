using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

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

        public static DesktopConfig Load(string baseDir)
        {
            var cfg = new DesktopConfig();
            string path = GetConfigPath(baseDir);
            bool useProfile = !File.Exists(path);
            try
            {
                if (File.Exists(path))
                {
                    var d = JsonHelper.DeserializeDict(File.ReadAllText(path, Encoding.UTF8));
                    cfg.DeviceId = JsonHelper.Str(d, "deviceId", "");
                    cfg.Theme = JsonHelper.Str(d, "theme", "pearl");
                    cfg.CustomWsUrl = JsonHelper.Str(d, "customWsUrl", cfg.CustomWsUrl);
                    if (!SignalSocket.ValidUrl(cfg.CustomWsUrl) || (JsonHelper.Int(d,"version",1)<2 && cfg.CustomWsUrl.StartsWith("ws://",StringComparison.OrdinalIgnoreCase))) cfg.CustomWsUrl = "";
                    useProfile = JsonHelper.Int(d,"version",1)<2 && cfg.CustomWsUrl.Length==0;
                    string token = JsonHelper.Str(d, "protectedToken", "");
                    if (token.Length != 0 && cfg.CustomWsUrl.Length != 0)
                        try { cfg.CustomToken = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(token), null, DataProtectionScope.CurrentUser)); } catch { }
                    cfg.PinOff = JsonHelper.Bool(d,"pinOff",false);
                    cfg.MinimizeToTray = JsonHelper.Bool(d,"minimizeToTray",true);
                    cfg.CloseToTray = JsonHelper.Bool(d,"closeToTray",true);
                    cfg.CertPin = JsonHelper.Str(d,"certPin","");
                    cfg.AllowControl = JsonHelper.Int(d, "version", 1) >= 2 && JsonHelper.Bool(d, "allowControl", false);
                    cfg.AllowFiles = JsonHelper.Int(d, "version", 1) >= 2 && JsonHelper.Bool(d, "allowFiles", false);
                    cfg.AllowRelay = JsonHelper.Int(d, "version", 1) >= 2 && JsonHelper.Bool(d, "allowRelay", false);
                    cfg.PreferRelay = JsonHelper.Bool(d, "preferRelay", false);
                    cfg.AutoCheckUpdate = JsonHelper.Int(d, "version", 1) >= 2 && JsonHelper.Bool(d, "autoCheckUpdate", false);

                    if (d.ContainsKey("wolDevices") && d["wolDevices"] is IList)
                    {
                        foreach (object item in (IList)d["wolDevices"])
                        {
                            var wd = item as Dictionary<string, object>;
                            if (wd != null) cfg.WolDevices.Add(wd);
                        }
                    }
                    if (d.ContainsKey("recentPeers") && d["recentPeers"] is IList)
                    {
                        foreach (object item in (IList)d["recentPeers"])
                        {
                            var rp = item as Dictionary<string, object>;
                            if (rp != null) cfg.RecentPeers.Add(rp);
                        }
                    }
                }
            }
            catch { }

            if (useProfile) cfg.TryLoadServerProfile();
            if (!Pairing.IsId(cfg.DeviceId))
            {
                cfg.DeviceId = Pairing.Digits(9);
                cfg.Save(baseDir);
            }
            return cfg;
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
                    { "autoCheckUpdate", AutoCheckUpdate },
                    { "wolDevices", WolDevices },
                    { "recentPeers", RecentPeers }
                };
                string destination=GetConfigPath(baseDir);
                string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    File.WriteAllText(temp,JsonHelper.Serialize(d),Encoding.UTF8);
                    if(File.Exists(destination)) File.Replace(temp,destination,null);
                    else File.Move(temp,destination);
                    return true;
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception) { return false; }
        }
    }

}
