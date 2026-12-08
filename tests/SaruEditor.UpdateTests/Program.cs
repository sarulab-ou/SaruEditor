using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SaruEditor.Core.Updates;

var root = Path.Combine(Path.GetTempPath(), "SaruEditor-update-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var passed = 0;
void Test(string name, Action action)
{
    action();
    Console.WriteLine("PASS " + name);
    passed++;
}
void Assert(bool result, string message = "Assertion failed") { if (!result) throw new Exception(message); }
void Reject(Action action)
{
    try { action(); }
    catch (Exception error) when (error is InvalidDataException or IOException or AggregateException) { return; }
    throw new Exception("Expected rejection");
}
string DirectoryFor(string name)
{
    var path = Path.Combine(root, name + "-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(path);
    return path;
}
UpdateManifest Payload(string directory, string contents)
{
    var files = UpdatePackage.OwnedFiles.Select(name =>
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, contents + " " + name);
        return new UpdateFile(name, new FileInfo(path).Length, UpdatePackage.HashFile(path));
    }).ToArray();
    var manifest = new UpdateManifest(1, "0.1.1", files);
    File.WriteAllText(Path.Combine(directory, "update.json"), JsonSerializer.Serialize(manifest, UpdatePackage.JsonOptions));
    return manifest;
}
string Archive(string payload, Action<ZipArchive>? mutate = null)
{
    var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
    ZipFile.CreateFromDirectory(payload, path);
    if (mutate != null)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        mutate(archive);
    }
    return path;
}
string Extract(string archive) {
    var destination = Path.Combine(root, "extracted-" + Guid.NewGuid().ToString("N"));
    UpdatePackage.Extract(archive, destination, "0.1.1", UpdatePackage.HashFile(archive));
    return destination;
}

var payload = DirectoryFor("payload");
var validManifest = Payload(payload, "new");
var validZip = Archive(payload);
Test("valid archive and manifest", () =>
{
    var output = Extract(validZip);
    UpdatePackage.ValidateDirectory(output, "0.1.1");
    Assert(File.ReadAllText(Path.Combine(output, "SaruEditor.exe")) == "new SaruEditor.exe");
});
Test("archive SHA-256 mismatch", () => Reject(() => UpdatePackage.Extract(validZip, Path.Combine(root, "wrong-hash"), "0.1.1", new string('0', 64))));
Test("path traversal entry", () => Reject(() => Extract(Archive(payload, zip =>
{
    zip.GetEntry("LICENSE")!.Delete();
    using var writer = new StreamWriter(zip.CreateEntry("../LICENSE").Open());
    writer.Write("outside");
}))));
Test("case duplicate entry", () => Reject(() => Extract(Archive(payload, zip =>
{
    zip.GetEntry("LICENSE")!.Delete();
    using var writer = new StreamWriter(zip.CreateEntry("sarueditor.exe").Open());
    writer.Write("duplicate");
}))));
Test("unexpected extra entry", () => Reject(() => Extract(Archive(payload, zip =>
{
    using var writer = new StreamWriter(zip.CreateEntry("uninstall.exe").Open());
    writer.Write("unwanted");
}))));
Test("symbolic link in ZIP", () => Reject(() => Extract(Archive(payload, zip => zip.GetEntry("LICENSE")!.ExternalAttributes = 0xA000 << 16))));
Test("manifest version mismatch", () => Reject(() => UpdatePackage.Extract(validZip, Path.Combine(root, "bad-version"), "0.1.2", UpdatePackage.HashFile(validZip))));
Test("file payload corruption", () =>
{
    var corrupted = DirectoryFor("corrupted");
    Payload(corrupted, "new");
    File.WriteAllText(Path.Combine(corrupted, "SaruEditor.exe"), "bad SaruEditor.exe");
    Reject(() => Extract(Archive(corrupted)));
});
Test("manifest duplicate filename", () =>
{
    var malformed = validManifest with { Files = [validManifest.Files[0], validManifest.Files[0], validManifest.Files[2], validManifest.Files[3]] };
    using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(malformed, UpdatePackage.JsonOptions));
    Reject(() => UpdatePackage.ReadManifest(stream, "0.1.1"));
});
Test("oversized manifest", () =>
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new string(' ', 65537)));
    Reject(() => UpdatePackage.ReadManifest(stream, "0.1.1"));
});
Test("manifest expanded size limit", () =>
{
    var malformed = validManifest with { Files = validManifest.Files.Select(f => f with { Length = UpdatePackage.MaximumBytes }).ToArray() };
    using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(malformed, UpdatePackage.JsonOptions));
    Reject(() => UpdatePackage.ReadManifest(stream, "0.1.1"));
});
Test("safe path rejects directory escape and NTFS stream", () =>
{
    Reject(() => UpdatePackage.SafeFile(payload, "../elsewhere"));
    Reject(() => UpdatePackage.SafeFile(payload, "SaruEditor.exe:stream"));
});
Test("successful transaction preserves unrelated files", () =>
{
    var install = DirectoryFor("install");
    Payload(install, "old");
    File.WriteAllText(Path.Combine(install, "user.py"), "keep");
    var launched = false;
    UpdateTransaction.Apply(install, payload, "0.1.1", () => launched = true);
    Assert(launched);
    Assert(File.ReadAllText(Path.Combine(install, "SaruEditor.exe")) == "new SaruEditor.exe");
    Assert(File.ReadAllText(Path.Combine(install, "user.py")) == "keep");
});
Test("startup readiness failure rolls back every owned file", () =>
{
    var install = DirectoryFor("rollback");
    Payload(install, "old");
    Reject(() => UpdateTransaction.Apply(install, payload, "0.1.1", () => throw new IOException("no ready marker")));
    foreach (var name in UpdatePackage.OwnedFiles) Assert(File.ReadAllText(Path.Combine(install, name)) == "old " + name);
});
Test("replacement failure after partial apply rolls back", () =>
{
    var install = DirectoryFor("locked");
    Payload(install, "old");
    using (var locked = new FileStream(Path.Combine(install, "SaruEditor.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        Reject(() => UpdateTransaction.Apply(install, payload, "0.1.1", () => throw new Exception("must not launch")));
    foreach (var name in UpdatePackage.OwnedFiles) Assert(File.ReadAllText(Path.Combine(install, name)) == "old " + name);
});
Test("corrupt staged manifest leaves installation untouched", () =>
{
    var install = DirectoryFor("untouched");
    Payload(install, "old");
    var bad = DirectoryFor("bad-manifest");
    Payload(bad, "new");
    File.WriteAllText(Path.Combine(bad, "update.json"), "{}");
    Reject(() => UpdateTransaction.Apply(install, bad, "0.1.1", () => throw new Exception("must not launch")));
    foreach (var name in UpdatePackage.OwnedFiles) Assert(File.ReadAllText(Path.Combine(install, name)) == "old " + name);
});
Test("newly introduced owned files are removed on rollback", () =>
{
    var install = DirectoryFor("new-files");
    File.WriteAllText(Path.Combine(install, "SaruEditor.exe"), "old");
    Reject(() => UpdateTransaction.Apply(install, payload, "0.1.1", () => throw new IOException("startup failure")));
    Assert(File.ReadAllText(Path.Combine(install, "SaruEditor.exe")) == "old");
    Assert(!File.Exists(Path.Combine(install, "SaruEditor.Updater.exe")));
});
Console.WriteLine($"{passed} update tests passed. Fixtures: {root}");
