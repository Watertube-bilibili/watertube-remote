using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // Exercise the real background sender and acknowledgement dispatcher,
        // with a bounded test file and no live desktop, network or user profile.
        sealed class UploadPeer : ISessionTransport
        {
            public readonly ConcurrentQueue<Packet> Sent=new ConcurrentQueue<Packet>();
            public ManualResetEventSlim Stall;
            public bool IsOpen { get { return true; } }
            public bool CanSendFrame { get { return false; } }
            public void Dispose() { }
            public void HandleSignal(Packet payload) { throw new NotSupportedException(); }
            public bool TrySendFrame(byte[] jpeg,int w,int h,string id,int revision=0) { throw new NotSupportedException(); }
            public bool TrySend(Packet packet)
            {
                var decoded=SessionWire.DecodeControl(Encoding.UTF8.GetBytes(JsonHelper.Serialize(packet)));
                Sent.Enqueue(Body(decoded));
                if(Stall!=null && Field(Body(decoded),"type")=="file-chunk") Stall.Wait(3000);
                return true;
            }

            public Packet Take()
            {
                PumpUntil(()=>!Sent.IsEmpty,"Missing file message");
                Packet part;
                Require(Sent.TryDequeue(out part),"Lost queued file message");
                return part;
            }
        }

        static void VerifyFileUploads()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"upload-test");
            Directory.CreateDirectory(root);
            string path=Path.Combine(root,"分块.bin"), emptyFile=Path.Combine(root,"zero.bin");
            byte[] bytes=new byte[IncomingFiles.MaxChunk*2+1];
            new Random(18).NextBytes(bytes);
            File.WriteAllBytes(path,bytes);
            File.WriteAllBytes(emptyFile,new byte[0]);
            var receiver=new IncomingFiles(Path.Combine(root,"received"));
            var peer=new UploadPeer();
            using(var form=new WaterTubeMainForm(root,true))
            {
                var session=form.active=new Session { Id="file-test",Approved=true,Peer=peer,Manual=true };
                Action<Packet> reply=payload=>form.Receive(session,new Packet {
                    {"sessionId",session.Id},{"type","native-bulk"},{"payload",payload}
                });
                form.SendFileOverSession(session.Id,path);
                Require(session.OutgoingFile==null && peer.Sent.IsEmpty,"Sender ignored permission");
                session.AcceptsFiles=true;
                form.SendFileOverSession(session.Id,path);
                var upload=session.OutgoingFile;
                form.SendFileOverSession(session.Id,emptyFile);
                Require(session.OutgoingFile==upload,"Second upload replaced an active one");
                Require(receiver.Receive(peer.Take())==null && receiver.Receive(peer.Take())==null,
                        "Intermediate chunk committed early");
                var receipt=receiver.Receive(peer.Take());
                Require(File.ReadAllBytes(Path.Combine(root,"received",Path.GetFileName(path))).SequenceEqual(bytes),
                        "Multi-chunk binary changed during transfer");
                reply(receipt);
                Require(session.OutgoingFile==null && peer.Sent.IsEmpty,"Upload did not release after receipt");

                // Hold a real send in progress. The button must not block on
                // the producer or allow a final write after the cancellation.
                peer.Stall=new ManualResetEventSlim(false);
                form.SendFileOverSession(session.Id,path);
                var chunk=peer.Take();
                Require(form.HandleUploadClick(session.Id) && session.OutgoingFile==null && peer.Sent.IsEmpty,
                        "Cancel waited for a blocked worker or sent out of order");
                peer.Stall.Set();
                var stopped=peer.Take();
                Require(Field(stopped,"type")=="file-cancel" && Field(stopped,"transferId")==Field(chunk,"transferId"),
                        "Sender continued after user cancellation");
                peer.Stall.Dispose();
                peer.Stall=null;
                Require(!form.HandleUploadClick(session.Id),"Cannot start a new file after cancellation");

                // Deterministic timeouts without sleeping or racing a live worker.
                var waiting=session.OutgoingFile=new FileUpload();
                var early=new Packet {{"type","file-saved"},{"transferId",waiting.Id}};
                reply(early);
                form.TickFileTransfers(session);
                Require(session.OutgoingFile==waiting,"Early receipt completed an unsent file");
                Require(waiting.BeginFinal() && form.HandleUploadClick(session.Id) && session.OutgoingFile==waiting,
                        "Cancelled an already committed transfer");
                waiting.LastProgress=Stopwatch.GetTimestamp()-IncomingFiles.IdleTicks;
                form.TickFileTransfers(session);
                var cancel=peer.Take();
                Require(session.OutgoingFile==null && Field(cancel,"type")=="file-cancel" &&
                    Field(cancel,"transferId")==waiting.Id,"Lost receipt blocked the next upload");
                form.SendFileOverSession(session.Id,emptyFile);
                receipt=receiver.Receive(peer.Take());
                reply(early);
                Require(session.OutgoingFile!=null,"Late receipt cleared the next upload");
                reply(receipt);
                Require(session.OutgoingFile==null && new FileInfo(Path.Combine(root,"received","zero.bin")).Length==0,
                    "Empty file or retry failed");

                form.SendFileOverSession(session.Id,Path.Combine(root,"missing.txt"));
                Require(Field(peer.Take(),"type")=="file-cancel" && session.OutgoingFile==null,
                    "Local read failure left the upload stuck");
                form.SendFileOverSession(session.Id,emptyFile);
                var last=peer.Take();
                reply(new Packet {{"type","file-error"},{"transferId",Field(last,"transferId")}});
                Require(session.OutgoingFile==null,"Negative receipt left the upload stuck");
                form.Close();
            }
            Console.WriteLine("[native-files] permission, binary chunks, user cancel during backpressure, busy gate, lost/late/negative receipts, retry and local failure passed");
        }
    }
}
