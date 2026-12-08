using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace SaruEditor.Core.Updates;

public sealed record ReleaseUpdate(Version Version, string DisplayVersion, Uri ArchiveUrl, Uri ChecksumsUrl, string ArchiveName);
public sealed record StagedUpdate(string DirectoryPath, string Version);
public sealed record UpdatePlan(string InstallDirectory, string PayloadDirectory, string Version, string SessionPath, int ProcessId, long ProcessStartTicks);

public sealed class UpdateService : IDisposable
{
    private const string Repository = "sarulab-ou/SaruEditor";
    private readonly HttpClient client;
    public UpdateService()
    {
        client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SaruEditor/0.1");
        client.Timeout = TimeSpan.FromMinutes(10);
    }

    public async Task<ReleaseUpdate?> CheckAsync(Version current, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        cancellationToken = deadline.Token;
        using var response = await SendAsync(new Uri($"https://api.github.com/repos/{Repository}/releases/latest"), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var data = new MemoryStream();
        await CopyAsync(response, data, 1024 * 1024, cancellationToken);
        using var document = JsonDocument.Parse(data.ToArray());
        var release = document.RootElement;
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        var versionText = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(versionText, out var version) || release.GetProperty("draft").GetBoolean()
            || release.GetProperty("prerelease").GetBoolean() || Normalize(version) <= Normalize(current)) return null;
        var archiveName = $"SaruEditor_{versionText}_win-x64.zip";
        Uri? archive = null, checksums = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name != archiveName && name != "SHA256SUMS.txt") continue;
            var uri = new Uri(asset.GetProperty("browser_download_url").GetString() ?? "");
            if (uri.Scheme != "https" || uri.Host != "github.com" || !uri.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal))
                throw new InvalidDataException("更新ファイルの配布元が不正です。");
            if (name == archiveName) archive = uri;
            else checksums = uri;
        }
        if (archive == null || checksums == null) throw new InvalidDataException("リリースに更新用ZIPまたはSHA256SUMS.txtがありません。");
        return new ReleaseUpdate(version, versionText, archive, checksums, archiveName);
    }

    public async Task<StagedUpdate> StageAsync(ReleaseUpdate release, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        cancellationToken = deadline.Token;
        using var checksumResponse = await SendAsync(release.ChecksumsUrl, cancellationToken);
        checksumResponse.EnsureSuccessStatusCode();
        using var checksums = new MemoryStream();
        await CopyAsync(checksumResponse, checksums, 65536, cancellationToken);
        var lines = System.Text.Encoding.UTF8.GetString(checksums.ToArray()).Split('\n');
        var matches = lines.Select(line => line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2 && parts[1].TrimStart('*') == release.ArchiveName).ToArray();
        if (matches.Length != 1 || matches[0][0].Length != 64 || !matches[0][0].All(Uri.IsHexDigit))
            throw new InvalidDataException("更新用ZIPのチェックサムが不正です。");
        var jobDirectory = Path.Combine(Path.GetTempPath(), "SaruEditor-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(jobDirectory);
        var archivePath = UpdatePackage.SafeFile(jobDirectory, "package.zip");
        using (var response = await SendAsync(release.ArchiveUrl, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            using var output = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            await CopyAsync(response, output, UpdatePackage.MaximumBytes, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var payload = Path.Combine(jobDirectory, "payload");
        await Task.Run(() => UpdatePackage.Extract(archivePath, payload, release.DisplayVersion, matches[0][0]), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        UpdatePackage.ValidateExecutables(payload, release.DisplayVersion);
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(archivePath);
        return new StagedUpdate(payload, release.DisplayVersion);
    }

    public void StartApply(StagedUpdate staged, string installDirectory, string sessionPath, int processId)
    {
        UpdatePackage.ValidateDirectory(staged.DirectoryPath, staged.Version);
        UpdatePackage.ValidateExecutables(staged.DirectoryPath, staged.Version);
        var directory = Path.GetFullPath(installDirectory);
        foreach (var file in UpdatePackage.OwnedFiles) _ = UpdatePackage.SafeFile(directory, file);
        // Test the write permission before asking the running application to exit.
        var probe = UpdatePackage.SafeFile(directory, ".sarueditor-write-" + Guid.NewGuid().ToString("N"));
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        var helperSource = UpdatePackage.SafeFile(directory, "SaruEditor.Updater.exe");
        if (!File.Exists(helperSource)) throw new FileNotFoundException("更新プログラムがありません。配布用ZIPをすべて展開してください。", helperSource);
        var jobDirectory = Path.GetDirectoryName(Path.GetFullPath(staged.DirectoryPath))!;
        var helper = UpdatePackage.SafeFile(jobDirectory, "SaruEditor.Updater.exe");
        File.Copy(helperSource, helper, false);
        using var parent = Process.GetProcessById(processId);
        var plan = new UpdatePlan(directory, Path.GetFullPath(staged.DirectoryPath), staged.Version, Path.GetFullPath(sessionPath), processId, parent.StartTime.ToUniversalTime().Ticks);
        var planPath = UpdatePackage.SafeFile(jobDirectory, "plan.json");
        File.WriteAllText(planPath, JsonSerializer.Serialize(plan, UpdatePackage.JsonOptions));
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = jobDirectory };
        start.ArgumentList.Add("--plan");
        start.ArgumentList.Add(planPath);
        using var process = Process.Start(start) ?? throw new IOException("更新プログラムを起動できません。");
        var accepted = UpdatePackage.SafeFile(jobDirectory, "accepted");
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (File.Exists(accepted)) return;
            if (process.WaitForExit(100)) throw new IOException("更新プログラムが開始前に終了しました。アプリを終了せず、更新を中止しました。");
        }
        if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); }
        throw new IOException("更新プログラムの開始を確認できなかったため、更新を中止しました。");
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var redirect = 0; redirect < 6; redirect++)
        {
            if (uri.Scheme != "https" || !(uri.Host is "api.github.com" or "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("更新ダウンロード先が不正です。");
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            var location = response.Headers.Location;
            response.Dispose();
            if (location == null) throw new HttpRequestException("更新ダウンロード先を取得できません。");
            uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
        }
        throw new HttpRequestException("更新ダウンロードのリダイレクトが多すぎます。");
    }

    private static async Task CopyAsync(HttpResponseMessage response, Stream output, long maximum, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maximum) throw new InvalidDataException("更新ダウンロードが大きすぎます。");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += count;
            if (total > maximum) throw new InvalidDataException("更新ダウンロードが大きすぎます。");
            await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
        }
    }

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
    public void Dispose() => client.Dispose();
}
