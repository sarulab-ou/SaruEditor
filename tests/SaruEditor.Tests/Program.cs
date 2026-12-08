using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using SaruEditor;
using SaruEditor.Core;

namespace SaruEditor.Tests;

internal static class Program
{
    private static int passed;
    private static int failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Run("text files round-trip byte-for-byte across supported encodings", RoundTripFiles);
        Run("external modifications cannot be silently overwritten", ExternalChange);
        Run("a deleted source cannot be silently recreated", DeletedSource);
        Run("malformed, binary and oversized input is rejected", RejectInvalidFiles);
        Run("failed saves retain the original and remove temporary files", FailedSaves);
        Run("six requested languages produce real highlighted token spans", LanguageHighlighting);
        Run("existing files open in View with line numbers", DefaultView);
        Run("Edit / View preserves unsaved content and undo history", ModeAndUndo);
        Run("View blocks delete, cut, paste, undo and replace commands", ReadOnlyCommands);
        Run("replace and save retain mixed newlines and track the saved undo point", ReplaceAndSave);
        Run("session restores language, mode, selection, zoom and scrolling", SessionRestoration);
        Run("bundled UDEV Gothic font resolves to a real font face", BundledFont);
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
        app.Shutdown(failed == 0 ? 0 : 1);
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine($"PASS {name}"); }
        catch (Exception error) { failed++; Console.WriteLine($"FAIL {name}\n{error}"); }
    }

    private static void RoundTripFiles()
    {
        using var scratch = new Scratch();
        (TextEncoding Format, Encoding Codec)[] formats =
        [
            (TextEncoding.Utf8, new UTF8Encoding(false, true)),
            (TextEncoding.Utf8Bom, new UTF8Encoding(true, true)),
            (TextEncoding.Utf16Le, new UnicodeEncoding(false, true, true)),
            (TextEncoding.Utf16Be, new UnicodeEncoding(true, true, true)),
        ];
        string[] texts = ["", "日本語 café 🐒", "a\nb\n", "a\r\nb\r\n", "a\r\nb\nc\r\n末尾", "a\rb\r"];
        foreach (var (format, codec) in formats)
        foreach (var text in texts)
        {
            var path = scratch.FilePath($"{format}.txt");
            var bytes = codec.GetPreamble().Concat(codec.GetBytes(text)).ToArray();
            File.WriteAllBytes(path, bytes);
            var loaded = DocumentFile.Load(path);
            Equal(text, loaded.Text, "decoded text");
            Equal(format, loaded.Encoding, "encoding");
            Equal(text.Contains("\r\nb\n", StringComparison.Ordinal), loaded.MixedNewLines, "mixed line endings");
            var saved = DocumentFile.Save(path, loaded.Text, loaded.Encoding, loaded.Fingerprint);
            BytesEqual(bytes, File.ReadAllBytes(path), "unchanged save bytes");
            Equal(loaded.Fingerprint, saved.Fingerprint, "unchanged fingerprint");
            var edited = text + "\n変更";
            DocumentFile.Save(path, edited, loaded.Encoding, saved.Fingerprint);
            BytesEqual(codec.GetPreamble().Concat(codec.GetBytes(edited)).ToArray(), File.ReadAllBytes(path), "edited save bytes");
        }
        NoTemporaryFiles(scratch.Path);
    }

    private static void ExternalChange()
    {
        using var scratch = new Scratch();
        var path = scratch.FilePath("shared.py");
        File.WriteAllText(path, "original", new UTF8Encoding(false));
        var original = DocumentFile.Load(path);
        File.WriteAllText(path, "external writer", new UTF8Encoding(false));
        Throws<FileChangedException>(() => DocumentFile.Save(path, "my edits", original.Encoding, original.Fingerprint));
        Equal("external writer", File.ReadAllText(path), "external writer preserved");
        NoTemporaryFiles(scratch.Path);
    }

    private static void DeletedSource()
    {
        using var scratch = new Scratch();
        var path = scratch.FilePath("deleted.rs");
        File.WriteAllText(path, "fn main() {}", new UTF8Encoding(false));
        var original = DocumentFile.Load(path);
        File.Delete(path);
        Throws<FileChangedException>(() => DocumentFile.Save(path, "new text", original.Encoding, original.Fingerprint));
        Check(!File.Exists(path), "Deleted source must stay absent.");
        NoTemporaryFiles(scratch.Path);
    }

    private static void RejectInvalidFiles()
    {
        using var scratch = new Scratch();
        byte[][] inputs = [[0xC3, 0x28], [0x00, 0x41], [0xFF, 0xFE, 0x00], [0xFE, 0xFF, 0xD8, 0x00]];
        for (var i = 0; i < inputs.Length; i++)
        {
            var path = scratch.FilePath($"bad-{i}.txt");
            File.WriteAllBytes(path, inputs[i]);
            Throws<IOException>(() => DocumentFile.Load(path));
            BytesEqual(inputs[i], File.ReadAllBytes(path), "rejected input unchanged");
        }
        var large = scratch.FilePath("large.txt");
        using (var stream = File.Create(large)) stream.SetLength(DocumentFile.MaxBytes + 1L);
        Throws<IOException>(() => DocumentFile.Load(large));
    }

    private static void FailedSaves()
    {
        using var scratch = new Scratch();
        var path = scratch.FilePath("protected.txt");
        File.WriteAllText(path, "keep me", new UTF8Encoding(false));
        var original = DocumentFile.Load(path);
        Throws<IOException>(() => DocumentFile.Save(path, "bad\0text", original.Encoding, original.Fingerprint));
        Equal("keep me", File.ReadAllText(path), "invalid save preserves source");
        Throws<EncoderFallbackException>(() => DocumentFile.Save(path, "bad\uD800", original.Encoding, original.Fingerprint));
        Equal("keep me", File.ReadAllText(path), "invalid surrogate preserves source");
        Throws<IOException>(() => DocumentFile.Save(path, new string('x', DocumentFile.MaxBytes + 1), original.Encoding, original.Fingerprint));
        Equal("keep me", File.ReadAllText(path), "oversized save preserves source");
        var directory = scratch.FilePath("directory.txt");
        Directory.CreateDirectory(directory);
        Throws<IOException>(() => DocumentFile.Save(directory, "cannot replace a directory", TextEncoding.Utf8));
        Check(Directory.Exists(directory), "Destination directory survives a failed commit.");
        NoTemporaryFiles(scratch.Path);
    }

    private static void LanguageHighlighting()
    {
        (string FileName, string Code, string Token)[] samples =
        [
            ("hello.py", "def greet(name):\n    return \"Hello \" + name", "def"),
            ("hello.c", "int main(void) { return 0; }", "return"),
            ("hello.cpp", "class Greeter { public: int value = 42; };", "class"),
            ("hello.rs", "fn main() { let message = \"Hello\"; println!(\"{}\", message); }", "fn"),
            ("hello.html", "<html><body class=\"greeting\">Hello</body></html>", "html"),
            ("hello.js", "function greet(name) { return \"Hello \" + name; }", "function"),
        ];
        foreach (var (fileName, code, token) in samples)
        {
            var language = EditorLanguages.Detect(fileName);
            var definition = EditorLanguages.Resolve(language);
            Check(definition is not null, $"{fileName} has a highlighting definition.");
            var document = new TextDocument(code);
            using var highlighter = new DocumentHighlighter(document, definition!);
            var tokenStart = code.IndexOf(token, StringComparison.Ordinal);
            var highlighted = highlighter.HighlightLine(document.GetLineByOffset(tokenStart).LineNumber);
            Check(highlighted.Sections.Any(section => section.Offset <= tokenStart && section.Offset + section.Length >= tokenStart + token.Length
                && (section.Color.Foreground is not null || section.Color.FontWeight is not null)), $"{fileName}: '{token}' must receive visible token styling.");
        }
        Check(EditorLanguages.Resolve(EditorLanguages.Detect("readme.unknown")) is null, "Unknown extensions use plain text.");
    }

    private static void DefaultView()
    {
        WithWindow("print('こんにちは')\r\n", window =>
        {
            var editor = Element<TextEditor>(window, "Editor");
            Check(editor.IsReadOnly, "Existing document starts read-only.");
            Check(Element<ToggleButton>(window, "ViewButton").IsChecked == true, "View mode is selected.");
            Check(editor.ShowLineNumbers, "Line numbers are enabled.");
            Equal("Python", editor.SyntaxHighlighting.Name, "file extension sets highlighting");
            Check(!window.Title.Contains('*'), "Initial document is clean.");
        });
    }

    private static void ModeAndUndo()
    {
        WithWindow("print('hello')\n", window =>
        {
            var editor = Element<TextEditor>(window, "Editor");
            var document = editor.Document;
            Click(window, "EditButton");
            Check(!editor.IsReadOnly, "Edit mode accepts changes.");
            editor.Select(0, 5);
            EditingCommands.Delete.Execute(null, editor.TextArea);
            Equal("('hello')\n", editor.Text, "edit command changes the document");
            var selection = (editor.SelectionStart, editor.SelectionLength);
            Click(window, "ViewButton");
            Check(ReferenceEquals(document, editor.Document), "Mode change keeps the document and undo stack.");
            Equal("('hello')\n", editor.Text, "View retains unsaved edits");
            Equal(selection, (editor.SelectionStart, editor.SelectionLength), "selection survives mode change");
            Check(window.Title.Contains('*'), "Unsaved state remains visible in View.");
            Click(window, "EditButton");
            ApplicationCommands.Undo.Execute(null, editor.TextArea);
            Equal("print('hello')\n", editor.Text, "undo survives mode switch");
            Check(!window.Title.Contains('*'), "Undo back to saved text is clean.");
        });
    }

    private static void ReadOnlyCommands()
    {
        WithWindow("print('hello')\n", window =>
        {
            var editor = Element<TextEditor>(window, "Editor");
            Click(window, "EditButton");
            editor.Select(0, 5);
            EditingCommands.Delete.Execute(null, editor.TextArea);
            Click(window, "ViewButton");
            var before = editor.Text;
            editor.Select(0, 3);
            foreach (var command in new RoutedCommand[] { EditingCommands.Delete, EditingCommands.Backspace, ApplicationCommands.Cut, ApplicationCommands.Paste, ApplicationCommands.Undo, ApplicationCommands.Redo })
            {
                command.Execute(null, editor.TextArea);
                Equal(before, editor.Text, $"View blocks {command.Name}");
            }
            foreach (var name in new[] { "UndoMenu", "RedoMenu", "CutMenu", "PasteMenu", "TimestampMenu", "ReplaceOneButton", "ReplaceAllButton" })
                Check(!Element<Control>(window, name).IsEnabled, $"{name} is disabled in View.");
            Element<TextBox>(window, "FindText").Text = "hello";
            Element<TextBox>(window, "ReplaceText").Text = "changed";
            Click(window, "ReplaceAllButton");
            Equal(before, editor.Text, "View guards replace handler as well as disabled buttons");
        });
    }

    private static void ReplaceAndSave()
    {
        const string initial = "hello\r\nHello\nhello";
        const string saved = "world\r\nworld\nworld";
        WithWindow(initial, window =>
        {
            var editor = Element<TextEditor>(window, "Editor");
            Click(window, "EditButton");
            Element<TextBox>(window, "FindText").Text = "hello";
            Element<TextBox>(window, "ReplaceText").Text = "world";
            Click(window, "ReplaceAllButton");
            Equal(saved, editor.Text, "replace all respects case-insensitive default and mixed line endings");
            ApplicationCommands.Undo.Execute(null, editor.TextArea);
            Equal(initial, editor.Text, "replace all is one undo operation");
            ApplicationCommands.Redo.Execute(null, editor.TextArea);
            Check(window.SaveDocument(), "Existing file saves without a picker.");
            BytesEqual(Encoding.UTF8.GetBytes(saved), File.ReadAllBytes(window.DocumentPath!), "UI save retains exact mixed line endings and no trailing newline");
            Check(!window.HasUnsavedChanges, "Saving marks current text clean.");
            ApplicationCommands.Undo.Execute(null, editor.TextArea);
            Equal(initial, editor.Text, "Undo remains available after saving.");
            Check(window.HasUnsavedChanges, "Undo away from the newly saved text is dirty.");
        }, saved);
    }

    private static void BundledFont()
    {
        WithWindow("# 日本語 / underscores_are_visible", window =>
        {
            var editor = Element<TextEditor>(window, "Editor");
            var typeface = new Typeface(editor.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Check(typeface.TryGetGlyphTypeface(out var glyphs), "Font family must resolve to a concrete font face.");
            var families = string.Join(", ", glyphs.FamilyNames.Values.Distinct());
            Check(glyphs.FamilyNames.Values.Any(name => name.Contains("UDEV Gothic", StringComparison.OrdinalIgnoreCase)), $"Expected bundled UDEV Gothic, resolved {families}.");
            Check(glyphs.CharacterToGlyphMap.ContainsKey('あ'), "Bundled font contains Japanese glyphs.");
            Check(glyphs.CharacterToGlyphMap.ContainsKey('_'), "Bundled font contains underscores.");
        });
    }

    private static void SessionRestoration()
    {
        WithWindow(string.Join("\n", Enumerable.Range(1, 250).Select(i => $"print('row {i}: {'x',60}')")), window =>
        {
            var requested = new WindowSession
            {
                Path = window.DocumentPath, IsEditMode = true, CaretOffset = 99, SelectionStart = 93, SelectionLength = 6,
                Zoom = 150, WordWrap = false, LanguageId = "rust", VerticalOffset = 800, HorizontalOffset = 40,
                Left = 50, Top = 60, Width = 920, Height = 680,
            };
            window.RestoreSession(requested);
            Pump();
            var actual = window.CaptureSession();
            Equal(requested.Path, actual.Path, "session path");
            Equal(requested.IsEditMode, actual.IsEditMode, "session mode");
            Equal(requested.SelectionStart, actual.SelectionStart, "session selection start");
            Equal(requested.SelectionLength, actual.SelectionLength, "session selection length");
            Equal(requested.Zoom, actual.Zoom, "session zoom");
            Equal(requested.WordWrap, actual.WordWrap, "session word wrapping");
            Equal(requested.LanguageId, actual.LanguageId, "session language");
            Check(actual.VerticalOffset > 0, "Session restores a nonzero vertical scroll position.");
            Check(actual.HorizontalOffset > 0, "Session restores a nonzero horizontal scroll position.");
            Check(!Element<TextEditor>(window, "Editor").IsReadOnly, "Restored Edit mode is writable.");
        });
    }

    private static void WithWindow(string text, Action<MainWindow> check, string? expectedSavedText = null)
    {
        using var scratch = new Scratch();
        var path = scratch.FilePath("example.py");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var window = new MainWindow(DocumentFile.Load(path))
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000,
        };
        try { window.Show(); Pump(); check(window); }
        finally { window.MarkCloseApproved(); window.Close(); Pump(); }
        Equal(expectedSavedText ?? text, File.ReadAllText(path), "UI fixture has only the explicitly expected saved content");
    }

    private static void Click(MainWindow window, string name) =>
        Element<ButtonBase>(window, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static T Element<T>(MainWindow window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"Missing control {name}.");
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void NoTemporaryFiles(string path) => Check(!Directory.EnumerateFiles(path, "*.tmp").Any(), "Staging files must be removed.");
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Equal<T>(T expected, T actual, string message) => Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}: expected {expected}, got {actual}.");
    private static void BytesEqual(byte[] expected, byte[] actual, string message) => Check(expected.SequenceEqual(actual), message);
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class Scratch : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SaruEditor-tests-" + Guid.NewGuid().ToString("N"));
        public Scratch() => Directory.CreateDirectory(Path);
        public string FilePath(string name) => System.IO.Path.Combine(Path, name);
        public void Dispose()
        {
            // Delete only the exact test-created directory; never a caller-supplied location.
            var resolved = System.IO.Path.GetFullPath(Path);
            var temporaryRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()));
            Check(string.Equals(System.IO.Path.GetDirectoryName(resolved), temporaryRoot, StringComparison.OrdinalIgnoreCase)
                && System.IO.Path.GetFileName(resolved).StartsWith("SaruEditor-tests-", StringComparison.Ordinal), "Test cleanup stays within its temporary directory.");
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }
}
