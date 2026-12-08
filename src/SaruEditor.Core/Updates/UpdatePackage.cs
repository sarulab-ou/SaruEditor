using System.IO.Compression;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace SaruEditor.Core.Updates;

public sealed record UpdateFile(string Name, long Length, string Sha256);
public sealed record UpdateManifest(int Schema, string Version, UpdateFile[] Files);

/// <summary>The package is data until both its archive hash and each owned file have been checked.</summary>
public static class UpdatePackage
{
    public const long MaximumBytes = 350L * 1024 * 1024;
    public static readonly string[] OwnedFiles = ["SaruEditor.exe", "SaruEditor.Updater.exe", "LICENSE", "third-party-licenses.txt"];
    public static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string SafeFile(string directory, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new InvalidDataException("更新ファイルの名前が不正です。");
        var root = Path.GetFullPath(directory);
        var info = new DirectoryInfo(root);
        for (DirectoryInfo? current = info; current != null; current = current.Parent)
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("リンク先のフォルダーは更新できません。");
        var result = Path.Combine(root, name);
        try
        {
            if (File.GetAttributes(result).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("リンク先のファイルは更新できません。");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        return result;
    }

    public static UpdateManifest ReadManifest(Stream stream, string expectedVersion)
    {
        using var memory = new MemoryStream();
        CopyLimited(stream, memory, 65536);
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(memory.ToArray(), JsonOptions)
            ?? throw new InvalidDataException("更新情報を読み込めません。");
        if (manifest.Schema != 1 || manifest.Version != expectedVersion || manifest.Files == null || manifest.Files.Length != OwnedFiles.Length)
            throw new InvalidDataException("更新情報の形式またはバージョンが一致しません。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var file in manifest.Files)
        {
            if (file == null || !OwnedFiles.Contains(file.Name, StringComparer.Ordinal) || !seen.Add(file.Name)
                || file.Length <= 0 || file.Length > MaximumBytes || file.Sha256 == null || file.Sha256.Length != 64
                || !file.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("更新ファイルの一覧が不正です。");
            total += file.Length;
            if (total > MaximumBytes) throw new InvalidDataException("更新ファイルが大きすぎます。");
        }
        return manifest;
    }

    public static UpdateManifest ValidateDirectory(string directory, string version)
    {
        using var input = File.OpenRead(SafeFile(directory, "update.json"));
        var manifest = ReadManifest(input, version);
        foreach (var file in manifest.Files) ValidateFile(SafeFile(directory, file.Name), file);
        return manifest;
    }

    public static void ValidateFile(string path, UpdateFile file)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != file.Length || !HashFile(path).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"更新ファイルの検証に失敗しました: {file.Name}");
    }

    public static void ValidateExecutables(string directory, string version)
    {
        foreach (var name in new[] { "SaruEditor.exe", "SaruEditor.Updater.exe" })
        {
            var productVersion = FileVersionInfo.GetVersionInfo(SafeFile(directory, name)).ProductVersion?.Split('+')[0];
            if (productVersion != version) throw new InvalidDataException($"実行ファイルのバージョンが一致しません: {name}");
        }
    }

    public static UpdateManifest Extract(string archivePath, string destination, string version, string expectedSha256)
    {
        if (new FileInfo(archivePath).Length > MaximumBytes || expectedSha256.Length != 64
            || !HashFile(archivePath).Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新用ZIPのSHA-256が一致しません。");
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("展開先は既に存在します。");
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count != OwnedFiles.Length + 1) throw new InvalidDataException("更新用ZIPのファイル数が不正です。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var mode = (entry.ExternalAttributes >> 16) & 0xF000;
            if ((!OwnedFiles.Contains(entry.FullName, StringComparer.Ordinal) && entry.FullName != "update.json")
                || !seen.Add(entry.FullName) || entry.Length <= 0 || entry.Length > MaximumBytes
                || mode == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("更新用ZIPに許可されていない項目があります。");
        }
        using var manifestStream = archive.GetEntry("update.json")!.Open();
        var manifest = ReadManifest(manifestStream, version);
        foreach (var file in manifest.Files)
            if (archive.GetEntry(file.Name)!.Length != file.Length) throw new InvalidDataException("更新ファイルのサイズが一致しません。");
        Directory.CreateDirectory(destination);
        foreach (var file in manifest.Files)
        {
            using var input = archive.GetEntry(file.Name)!.Open();
            var target = SafeFile(destination, file.Name);
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                if (CopyLimited(input, output, file.Length) != file.Length) throw new InvalidDataException("更新ファイルが不足しています。");
            ValidateFile(target, file);
        }
        File.WriteAllText(SafeFile(destination, "update.json"), JsonSerializer.Serialize(manifest, JsonOptions));
        return manifest;
    }

    private static long CopyLimited(Stream input, Stream output, long maximum)
    {
        var buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = input.Read(buffer)) > 0)
        {
            total += count;
            if (total > maximum) throw new InvalidDataException("更新データが大きすぎます。");
            output.Write(buffer, 0, count);
        }
        return total;
    }
}
