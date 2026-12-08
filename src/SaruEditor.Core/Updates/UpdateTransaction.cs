namespace SaruEditor.Core.Updates;

/// <summary>Replaces only known application files; never removes the whole installation directory.</summary>
public static class UpdateTransaction
{
    public static void Apply(string installDirectory, string payloadDirectory, string version, Action startAndVerify)
    {
        var manifest = UpdatePackage.ValidateDirectory(payloadDirectory, version);
        var names = UpdatePackage.OwnedFiles.Append("update.json").ToArray();
        foreach (var name in names) _ = UpdatePackage.SafeFile(installDirectory, name);
        using var updateLock = new FileStream(UpdatePackage.SafeFile(installDirectory, ".sarueditor-update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var transaction = Path.Combine(Path.GetFullPath(installDirectory), ".sarueditor-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(transaction);
        var pending = Path.Combine(transaction, "new");
        var backup = Path.Combine(transaction, "backup");
        Directory.CreateDirectory(pending);
        Directory.CreateDirectory(backup);
        var completed = new List<(string Name, bool Existed)>();
        try
        {
            foreach (var file in manifest.Files)
            {
                var path = UpdatePackage.SafeFile(pending, file.Name);
                File.Copy(UpdatePackage.SafeFile(payloadDirectory, file.Name), path, false);
                UpdatePackage.ValidateFile(path, file);
            }
            File.WriteAllText(UpdatePackage.SafeFile(pending, "update.json"), System.Text.Json.JsonSerializer.Serialize(manifest, UpdatePackage.JsonOptions));
            // Replace the main executable last, and retain the prior version until startup succeeds.
            foreach (var name in names.OrderBy(name => name == "SaruEditor.exe"))
            {
                var target = UpdatePackage.SafeFile(installDirectory, name);
                var existed = File.Exists(target);
                if (existed) File.Replace(UpdatePackage.SafeFile(pending, name), target, UpdatePackage.SafeFile(backup, name));
                else File.Move(UpdatePackage.SafeFile(pending, name), target);
                completed.Add((name, existed));
            }
            startAndVerify();
        }
        catch (Exception failure)
        {
            var rollbackErrors = new List<Exception>();
            foreach (var item in completed.AsEnumerable().Reverse())
            {
                try
                {
                    var target = UpdatePackage.SafeFile(installDirectory, item.Name);
                    if (item.Existed)
                    {
                        var oldFile = UpdatePackage.SafeFile(backup, item.Name);
                        if (File.Exists(target)) File.Replace(oldFile, target, null);
                        else File.Move(oldFile, target);
                    }
                    else File.Delete(target);
                }
                catch (Exception error) { rollbackErrors.Add(error); }
            }
            if (rollbackErrors.Count > 0)
                throw new AggregateException($"更新と復元に失敗しました。バックアップを保持しました: {backup}", new[] { failure }.Concat(rollbackErrors));
            CleanKnownFiles(pending);
            CleanKnownFiles(backup);
            Directory.Delete(transaction);
            throw new IOException("更新に失敗したため、元のファイルへ戻しました。", failure);
        }
        // Cleanup failures must not roll back an already running, verified new application.
        try
        {
            CleanKnownFiles(pending);
            CleanKnownFiles(backup);
            Directory.Delete(transaction);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void CleanKnownFiles(string directory)
    {
        foreach (var name in UpdatePackage.OwnedFiles.Append("update.json")) File.Delete(UpdatePackage.SafeFile(directory, name));
        Directory.Delete(directory);
    }
}
