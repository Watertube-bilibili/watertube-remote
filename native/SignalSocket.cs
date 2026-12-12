using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace WaterTubeDesktop
{
    static class Pairing
    {
        public static bool IsId(string id) { return id != null && System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[0-9]{9}\z"); }
        public static string Digits(int count)
        {
            var result = new StringBuilder();
            using (var random = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                var x = new byte[1];
                while (result.Length < count)
                {
                    random.GetBytes(x);
                    if (x[0] >= 250 || (result.Length == 0 && x[0] % 10 == 0)) continue;
                    result.Append((char)('0' + x[0] % 10));
                }
            }
            return result.ToString();
        }
    }

    // Signaling is never a fallback for screen or input traffic.
    sealed class SignalSocket : IDisposable
    {
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly SemaphoreSlim writer = new SemaphoreSlim(1,1);

        // Only the configured signaling authority can use this exact certificate.
        // Keep platform trust checks for GitHub and every other HTTPS request.
        public static void ConfigureTrust(string url, string expected)
        {
            if (string.IsNullOrEmpty(expected))
            {
                System.Net.ServicePointManager.ServerCertificateValidationCallback=null;
                return;
            }
            var uri=new Uri(url);
            System.Net.ServicePointManager.ServerCertificateValidationCallback=(sender,cert,chain,errors)=>
            {
                var request=sender as System.Net.HttpWebRequest;
                if (request==null || request.Address.Host!=uri.Host || request.Address.Port!=uri.Port)
                    return errors==System.Net.Security.SslPolicyErrors.None;
                if (cert==null) return false;
                using(var leaf=new System.Security.Cryptography.X509Certificates.X509Certificate2(cert))
                using(var hash=System.Security.Cryptography.SHA256.Create())
                {
                    var digest=BitConverter.ToString(hash.ComputeHash(leaf.RawData)).Replace("-","");
                    return DateTime.Now >= leaf.NotBefore && DateTime.Now <= leaf.NotAfter &&
                        string.Equals(digest,expected,StringComparison.OrdinalIgnoreCase);
                }
            };
        }

        public static bool ValidUrl(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.UserInfo == "" &&
                   uri.Query == "" && uri.Fragment == "" && !string.IsNullOrWhiteSpace(uri.Host) &&
                   (uri.Scheme == "wss" || (uri.Scheme == "ws" && uri.IsLoopback));
        }

        public async Task Run(string url, Action<Dictionary<string,object>> receive)
        {
            if (!ValidUrl(url)) throw new ArgumentException("请输入 wss:// 地址");
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                timeout.CancelAfter(18000);
                await socket.ConnectAsync(new Uri(url), timeout.Token).ConfigureAwait(false);
            }
            byte[] buf = new byte[8192];
            using (var msg = new MemoryStream())
            {
                while (!stop.IsCancellationRequested)
                {
                    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buf), stop.Token).ConfigureAwait(false);
                    if (part.MessageType != WebSocketMessageType.Text || msg.Length + part.Count > 512 * 1024) return;
                    msg.Write(buf, 0, part.Count);
                    if (!part.EndOfMessage) continue;
                    receive(JsonHelper.DeserializeDict(Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length)));
                    msg.SetLength(0);
                }
            }
        }

        public async void Send(Dictionary<string, object> data)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonHelper.Serialize(data));
                await writer.WaitAsync(stop.Token).ConfigureAwait(false);
                try
                {
                    await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
                }
                finally { writer.Release(); }
            }
            catch { Dispose(); }
        }

        public void Dispose()
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
            socket.Dispose();
        }
    }
}
