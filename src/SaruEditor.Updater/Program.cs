using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using SaruEditor.Core.Updates;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint hWnd, string text, string caption, uint type);

    private static int Main(string[] args)
    {
        UpdatePlan? plan = null;
        var parentExited = false;
        try
        {
            if (args.Length != 2 || args[0] != "--plan") throw new ArgumentException("更新パラメーターが不正です。");
            if (new FileInfo(args[1]).Length > 65536) throw new InvalidDataException("更新パラメーターが大きすぎます。");
            plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(args[1]), UpdatePackage.JsonOptions)
                ?? throw new InvalidDataException("更新パラメーターを読み込めません。");
            if (plan.ProcessId <= 0 || !Version.TryParse(plan.Version, out _) || !Path.IsPathFullyQualified(plan.SessionPath))
                throw new InvalidDataException("更新パラメーターが不正です。");
            UpdatePackage.ValidateDirectory(plan.PayloadDirectory, plan.Version);
            UpdatePackage.ValidateExecutables(plan.PayloadDirectory, plan.Version);
            var jobDirectory = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
            File.WriteAllText(UpdatePackage.SafeFile(jobDirectory, "accepted"), "ready");
            using (var parent = FindProcess(plan.ProcessId))
            {
                if (parent != null && parent.StartTime.ToUniversalTime().Ticks == plan.ProcessStartTicks && !parent.WaitForExit(120000))
                    throw new IOException("SaruEditor が終了しなかったため更新を中止しました。");
            }
            parentExited = true;
            UpdateTransaction.Apply(plan.InstallDirectory, plan.PayloadDirectory, plan.Version, () => StartAndVerify(plan));
            return 0;
        }
        catch (Exception error)
        {
            if (plan != null && !parentExited)
            {
                using var remaining = FindProcess(plan.ProcessId);
                parentExited = remaining == null || remaining.StartTime.ToUniversalTime().Ticks != plan.ProcessStartTicks;
            }
            var message = error.Message;
            if (args.Length == 2)
            {
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "update-error.txt"), error.ToString()); }
                catch (Exception) { }
            }
            if (plan != null && parentExited && error is not AggregateException)
            {
                try { using var oldProcess = StartApp(plan, null); }
                catch (Exception restartError) { message += "\n再起動に失敗しました: " + restartError.Message; }
            }
            MessageBox(0, message, "SaruEditor — 更新できませんでした", 0x10);
            return 1;
        }
    }

    private static Process? FindProcess(int id)
    {
        try { return Process.GetProcessById(id); }
        catch (ArgumentException) { return null; }
    }

    private static Process StartApp(UpdatePlan plan, string? readyPath)
    {
        var start = new ProcessStartInfo(UpdatePackage.SafeFile(plan.InstallDirectory, "SaruEditor.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = plan.InstallDirectory
        };
        start.ArgumentList.Add("--restore-session");
        start.ArgumentList.Add(plan.SessionPath);
        if (readyPath != null)
        {
            start.ArgumentList.Add("--update-ready");
            start.ArgumentList.Add(readyPath);
        }
        return Process.Start(start) ?? throw new IOException("SaruEditor を再起動できません。");
    }

    private static void StartAndVerify(UpdatePlan plan)
    {
        var jobDirectory = Path.GetDirectoryName(Path.GetFullPath(plan.PayloadDirectory))!;
        var ready = UpdatePackage.SafeFile(jobDirectory, "ready-" + Guid.NewGuid().ToString("N"));
        using var process = StartApp(plan, ready);
        try
        {
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < TimeSpan.FromSeconds(45))
            {
                if (File.Exists(ready)) { File.Delete(ready); return; }
                if (process.WaitForExit(200)) throw new IOException("更新後の SaruEditor が起動中に終了しました。");
            }
            throw new IOException("更新後の SaruEditor の起動を確認できませんでした。");
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill();
                if (!process.WaitForExit(10000)) throw new IOException("新しいアプリを終了できません。バックアップからの復元が必要です。");
            }
            throw;
        }
    }
}
