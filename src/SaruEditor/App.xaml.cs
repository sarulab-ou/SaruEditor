using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using SaruEditor.Core;
using SaruEditor.Core.Updates;

namespace SaruEditor;

public partial class App : Application
{
    public static string VersionText => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    private readonly CancellationTokenSource lifetime = new();
    private Mutex? instanceMutex;
    private bool ownsMutex;
    private bool updating;
    private bool closingForUpdate;
    private string pipeName = "";
    private readonly List<string> startupWarnings = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var identity = Environment.UserName + "|" + AppContext.BaseDirectory.ToUpperInvariant();
        pipeName = "SaruEditor-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
        instanceMutex = new Mutex(true, "Local\\" + pipeName, out var created);
        ownsMutex = created;
        if (!created)
        {
            try { Task.Run(() => SendToPrimaryAsync(e.Args)).GetAwaiter().GetResult(); }
            catch (Exception error) { MessageBox.Show("起動中の SaruEditor に接続できません。少し待ってから開き直してください。\n\n" + error.Message, "SaruEditor"); }
            Shutdown();
            return;
        }

        _ = ListenAsync();
        var restoreIndex = Array.IndexOf(e.Args, "--restore-session");
        if (restoreIndex >= 0 && restoreIndex + 1 < e.Args.Length) RestoreSession(e.Args[restoreIndex + 1]);
        else OpenArguments(e.Args);
        if (Windows.Count == 0) OpenDocument(null);
        var readyIndex = Array.IndexOf(e.Args, "--update-ready");
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (readyIndex >= 0 && readyIndex + 1 < e.Args.Length)
            {
                try { File.WriteAllText(e.Args[readyIndex + 1], VersionText); }
                catch (IOException) { Shutdown(1); return; }
                catch (UnauthorizedAccessException) { Shutdown(1); return; }
            }
            // A missing document is recoverable. It must not block the updater's startup handshake.
            if (startupWarnings.Count > 0)
                MessageBox.Show(string.Join("\n\n", startupWarnings), "SaruEditor — 復元のお知らせ", MessageBoxButton.OK, MessageBoxImage.Warning);
        }));
    }

    public void OpenDocument(string? path)
    {
        if (closingForUpdate) return;
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                path = Path.GetFullPath(path);
                var existing = Windows.OfType<MainWindow>().FirstOrDefault(window =>
                    string.Equals(window.DocumentPath, path, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                    existing.Activate();
                    return;
                }
            }
            var window = new MainWindow(path is null ? null : DocumentFile.Load(path));
            window.Show();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { MessageBox.Show("ファイルを開けません。\n\n" + error.Message, "SaruEditor", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenArguments(string[] arguments)
    {
        var paths = arguments.Where(x => !x.StartsWith("--", StringComparison.Ordinal)).Take(32).ToArray();
        if (paths.Length == 0)
        {
            var active = Windows.OfType<MainWindow>().FirstOrDefault();
            if (active is null) OpenDocument(null);
            else { if (active.WindowState == WindowState.Minimized) active.WindowState = WindowState.Normal; active.Activate(); }
        }
        else foreach (var path in paths) OpenDocument(path);
    }

    public async Task CheckForUpdatesAsync(Window owner)
    {
        if (updating) return;
        updating = true;
        using var service = new UpdateService();
        var progress = new UpdateProgressWindow { Owner = owner };
        var lockedWindows = new List<MainWindow>();
        progress.Show();
        try
        {
            var update = await service.CheckAsync(new Version(VersionText), progress.Token);
            progress.Token.ThrowIfCancellationRequested();
            progress.Hide();
            if (update is null)
            {
                MessageBox.Show(owner, $"SaruEditor {VersionText}\n利用可能な新しい公開版はありません。", "更新", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(owner, $"SaruEditor {update.DisplayVersion} に更新します。\n\nダウンロード後に未保存の変更を確認し、アプリを再起動します。", "更新",
                MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
            progress.SetMessage("更新ファイルをダウンロード・検証しています…");
            progress.Show();
            var staged = await service.StageAsync(update, progress.Token);
            progress.Token.ThrowIfCancellationRequested();
            progress.Hide();
            closingForUpdate = true;
            var windows = Windows.OfType<MainWindow>().ToArray();
            foreach (var window in windows) { window.IsEnabled = false; lockedWindows.Add(window); }
            foreach (var window in windows)
            {
                window.IsEnabled = true;
                if (!window.TryPrepareClose()) return;
                window.IsEnabled = false;
            }
            var sessionPath = Path.Combine(staged.DirectoryPath, "session.json");
            File.WriteAllText(sessionPath, JsonSerializer.Serialize(windows.Select(window => window.CaptureSession()).ToArray()));
            service.StartApply(staged, AppContext.BaseDirectory, sessionPath, Environment.ProcessId);
            foreach (var window in windows) window.MarkCloseApproved();
            Shutdown();
        }
        catch (OperationCanceledException) when (progress.Token.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            progress.Hide();
            MessageBox.Show(owner, "更新の通信がタイムアウトしました。時間を置いてから再試行してください。", "更新", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception error)
        {
            progress.Hide();
            MessageBox.Show(owner, "更新できませんでした。現在のアプリを引き続き使用できます。\n\n" + error.Message,
                "更新", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            foreach (var window in lockedWindows) window.IsEnabled = true;
            progress.Close();
            closingForUpdate = false;
            updating = false;
        }
    }

    private void RestoreSession(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024) throw new IOException("復元情報が大きすぎます。");
            var sessions = JsonSerializer.Deserialize<WindowSession[]>(File.ReadAllText(path)) ?? [];
            foreach (var session in sessions.Take(32))
            {
                try
                {
                    var document = session.Path is null ? null : DocumentFile.Load(session.Path);
                    var window = new MainWindow(document);
                    window.Show();
                    window.RestoreSession(session);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { startupWarnings.Add("文書を復元できません。\n" + session.Path + "\n" + error.Message); }
            }
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        { startupWarnings.Add("更新後のウィンドウを復元できませんでした。\n" + error.Message); }
    }

    private async Task SendToPrimaryAsync(string[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeout.Token);
        using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, leaveOpen: true);
        var normalized = arguments.Where(x => !x.StartsWith("--", StringComparison.Ordinal)).Select(Path.GetFullPath).ToArray();
        await writer.WriteLineAsync(JsonSerializer.Serialize(normalized).AsMemory(), timeout.Token);
        if (await reader.ReadLineAsync(timeout.Token) != "OK") throw new IOException("アプリは更新中です。");
    }

    private async Task ListenAsync()
    {
        while (!lifetime.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(lifetime.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                using var reader = new StreamReader(server, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                var json = await reader.ReadLineAsync(timeout.Token);
                if (json is null || json.Length > 65536) continue;
                var arguments = JsonSerializer.Deserialize<string[]>(json) ?? [];
                if (closingForUpdate) await writer.WriteLineAsync("BUSY");
                else
                {
                    await Dispatcher.InvokeAsync(() => OpenArguments(arguments));
                    await writer.WriteLineAsync("OK");
                }
            }
            catch (Exception error) when (error is IOException or JsonException or OperationCanceledException) { }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        lifetime.Cancel();
        if (ownsMutex) instanceMutex?.ReleaseMutex();
        instanceMutex?.Dispose();
        lifetime.Dispose();
        base.OnExit(e);
    }
}
