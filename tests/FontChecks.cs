using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using WaterTubeDesktop;
using WaterTubeSetup;

// Compile with the installer and a Payload.zip containing only fonts/*.
// Exercise registration with a dictionary and a disposable directory. Never
// call the real user-font registration, broadcast, or launch a setup window.
internal static class FontChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void ExpectConflict(Action action)
    {
        try { action(); }
        catch (IOException) { return; }
        catch (InvalidDataException) { return; }
        throw new Exception("Font conflict was ignored");
    }

    static void CheckReuse(string root)
    {
        var none = new List<string>();
        var full = UserFonts.Planned(root + "-new", none, false);
        var slim = UserFonts.Planned(root + "-new", none, true);
        Check(full.Count == 3 && slim.Count == 1 && slim.Contains(AppFonts.License),
            "Fresh installs must include the license and keep fallback weights if needed");
        foreach (string name in full)
        {
            string entry = "fonts/" + name;
            Check(UserFonts.SkipWeight(entry, false, true) == (name != AppFonts.License) &&
                !UserFonts.SkipWeight(entry, true, true) && !UserFonts.SkipWeight(entry, false, false),
                "Incorrect payload selection: " + name);
        }
        Check(!UserFonts.SkipWeight("other/" + AppFonts.Bold, false, true), "Skipped unrelated file");
        Check(UserFonts.Planned(root, none, false).Count == 0, "Claimed pre-existing user files");
        Check(UserFonts.Planned(root, full, false).Count == 3, "Lost ownership on full upgrade");
        string regular = Path.Combine(root, "fonts", AppFonts.Regular);
        string bold = Path.Combine(root, "fonts", AppFonts.Bold);
        UserFonts.RemoveOwned(root, AppFonts.Regular, none);
        Check(File.Exists(regular), "Removed a user's matching font");
        using (File.Open(regular, FileMode.Open, FileAccess.Read, FileShare.None))
            UserFonts.RemoveOwned(root, AppFonts.Regular, full);
        Check(File.Exists(regular), "Removed a locked font");
        File.WriteAllText(bold, "custom");
        ExpectConflict(() => UserFonts.CheckBundledCopy(bold));
        UserFonts.RemoveOwned(root, AppFonts.Bold, full);
        Check(File.ReadAllText(bold) == "custom", "Removed a modified font");
        UserFonts.RemoveOwned(root, AppFonts.Regular, full);
        Check(!File.Exists(regular) && File.Exists(Path.Combine(root, "fonts", AppFonts.License)),
            "Failed to reclaim original weight or removed license");
        Check(UserFonts.Planned(root, slim, true).Count == 1 &&
            UserFonts.Planned(root, slim, false).Contains(AppFonts.Regular), "Repeated upgrade or fallback failed");
    }

    static void Exercise(string temp)
    {
        bool installed = AppFonts.SystemInstalled;
        int reads = 0;
        AppFonts.Initialize(name => { ++reads; return Program.ReadPreviewFont(name); });
        Check(reads == (installed ? 0 : 2), "Incorrect preview font detection");
        Check(AppFonts.HasInstalledFaces() == installed, "Private load changed installation check");
        Check(AppFonts.FamilyName == AppFonts.Preferred, "Unexpected app family");
        using (var bold = AppFonts.Create(16, FontStyle.Bold, GraphicsUnit.Pixel))
            Check(bold.Name == AppFonts.Preferred && bold.Bold && bold.Unit == GraphicsUnit.Pixel, "Wrong bold font");
        using (var faces = new AppFonts.PrivateFaces(Program.ReadPreviewFont))
        using (var regular = new Font(faces.Family, 12f))
            Check(regular.Name == AppFonts.Preferred && !regular.Bold, "Private family mismatch");

        using(var confirm=new SetupNotice("卸载水管远控？",new string('长',480),NoticeKind.ConfirmRemoval))
        {
            var cancel=confirm.ActiveControl as System.Windows.Forms.Button;
            Check(cancel!=null && confirm.AcceptButton==cancel && confirm.CancelButton==cancel &&
                cancel.DialogResult==System.Windows.Forms.DialogResult.Cancel, "Removal must default to Cancel");
            int approvals=0;
            foreach(System.Windows.Forms.Control c in confirm.Controls)
            {
                var button=c as System.Windows.Forms.Button;
                if(button!=null && button.DialogResult==System.Windows.Forms.DialogResult.Yes) ++approvals;
                Check(confirm.ClientRectangle.Contains(c.Bounds), "Setup control clipped");
            }
            Check(approvals==1 && confirm.Region!=null, "Expected one explicit removal button on a rounded sheet");
        }
        using(var failure=new SetupNotice("卸载未完成","设备忙",NoticeKind.RemoveError))
            Check(failure.ActiveControl.Text=="关闭","Removal error needs a close button");

        string warning;
        string root = Program.PerformInstall(Path.Combine(temp, "extracted"), false, false, true, out warning);
        Check(warning == null && !File.Exists(Path.Combine(root, "Uninstall.exe")), "Unexpected extract-only output");
        var mock = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string target = Path.Combine(temp, "mock-fonts");
        Action write = () => UserFonts.Write(root, target, mock.ContainsKey, mock.Add);

        mock.Add("HarmonyOS Sans SC Bold (TrueType)", "preexisting");
        ExpectConflict(write);
        Check(!Directory.Exists(target) && mock.Count == 1, "Registration conflict left changes");
        mock.Clear();

        Directory.CreateDirectory(target);
        string collision = Path.Combine(target, AppFonts.Bold);
        File.WriteAllText(collision, "different");
        ExpectConflict(write);
        Check(File.ReadAllText(collision) == "different" && Directory.GetFiles(target).Length == 1 &&
            mock.Count == 0, "Existing font was changed");
        File.Delete(collision);

        string regularPath = Path.Combine(target, AppFonts.Regular);
        File.Copy(Path.Combine(root, "fonts", AppFonts.Regular), regularPath);
        var modified = File.GetLastWriteTimeUtc(regularPath);
        write();
        Check(mock.Count == 2 && mock["HarmonyOS Sans SC (TrueType)"] == regularPath &&
            mock["HarmonyOS Sans SC Bold (TrueType)"] == collision, "Unexpected registration values");
        Check(modified == File.GetLastWriteTimeUtc(regularPath), "Identical file rewritten");
        AppFonts.Verify(AppFonts.Bold, File.ReadAllBytes(collision));
        AppFonts.Verify(AppFonts.License, File.ReadAllBytes(Path.Combine(target, "HarmonyOS_Sans_SC_WaterTube_LICENSE.txt")));
        ExpectConflict(write);
        CheckReuse(root);
        Console.WriteLine("Private fonts, extraction, installed font reuse and isolated registration passed. Existing family = " + installed);
    }

    [STAThread]
    public static int Main()
    {
        string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "font-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            Exercise(temp);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }
}
