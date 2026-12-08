using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SaruEditor.Core;

namespace SaruEditor;

public partial class MainWindow : Window
{
    private LoadedDocument? _document;
    private bool _isEditMode;
    private bool _initialized;
    private bool _loading;
    private bool _closeApproved;
    private bool _checkingDisk;
    private int _zoom = 100;
    private string? _diskWarning;
    private readonly App _app = (App)Application.Current;

    public string? DocumentPath => _document?.Path;
    public bool IsEditMode => _isEditMode;
    public bool HasUnsavedChanges => Editor.IsModified;

    public MainWindow(LoadedDocument? document = null)
    {
        InitializeComponent();
        Editor.Options.IndentationSize = 4;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.TextArea.SelectionBrush = Brush("#CDE2FC");
        Editor.TextArea.SelectionForeground = null;
        Editor.FontFamily = new FontFamily(new Uri("pack://application:,,,/SaruEditor;component/"), "./Fonts/#UDEV Gothic HS, Consolas, Yu Gothic UI");
        LanguageSelector.ItemsSource = EditorLanguages.All;
        LanguageSelector.SelectedIndex = 0;
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdatePosition();
        Editor.Document.UndoStack.PropertyChanged += (_, _) => { if (_initialized) UpdateChrome(); };
        CommandManager.AddPreviewExecutedHandler(Editor.TextArea, Editor_PreviewExecuted);
        _initialized = true;
        if (document is not null) LoadDocument(document);
        else ApplyLanguage();
        SetEditMode(document is null);
        Loaded += (_, _) => Editor.Focus();
        Activated += (_, _) => CheckExternalChanges();
        UpdateChrome();
    }

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    private void LoadDocument(LoadedDocument document)
    {
        _loading = true;
        try
        {
            _document = document;
            Editor.Text = document.Text;
            Editor.Document.UndoStack.ClearAll();
            Editor.IsModified = false;
            _diskWarning = null;
            ApplyLanguage();
        }
        finally { _loading = false; }
        UpdateChrome();
    }

    public void SetEditMode(bool editing)
    {
        _isEditMode = editing;
        Editor.IsReadOnly = !editing;
        ViewButton.IsChecked = !editing;
        EditButton.IsChecked = editing;
        ViewMenu.IsChecked = !editing;
        EditMenu.IsChecked = editing;
        ModeHint.Text = editing ? "編集できます" : "読み取り専用";
        Editor.Background = editing ? Brushes.White : Brush("#FAFBFD");
        CutMenu.IsEnabled = PasteMenu.IsEnabled = TimestampMenu.IsEnabled = editing;
        ReplaceOneButton.IsEnabled = ReplaceAllButton.IsEnabled = ReplaceText.IsEnabled = editing;
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        if (!_initialized) return;
        var name = DocumentPath is null ? "無題" : Path.GetFileName(DocumentPath);
        Title = $"{(HasUnsavedChanges ? "* " : "")}{name} — SaruEditor";
        AddressBar.Text = DocumentPath ?? "無題 — 保存先はまだ選択されていません";
        SaveStatus.Text = _diskWarning ?? (HasUnsavedChanges ? "未保存の変更があります" : DocumentPath is null ? "新しい文書" : "保存済み");
        SaveStatus.ToolTip = SaveStatus.Text;
        SaveStatus.Foreground = _diskWarning is not null ? Brush("#A34B10") : Brush("#627086");
        UndoMenu.IsEnabled = _isEditMode && Editor.CanUndo;
        RedoMenu.IsEnabled = _isEditMode && Editor.CanRedo;
        var encoding = _document?.Encoding switch
        {
            TextEncoding.Utf8Bom => "UTF-8 BOM",
            TextEncoding.Utf16Le => "UTF-16 LE",
            TextEncoding.Utf16Be => "UTF-16 BE",
            _ => "UTF-8",
        };
        var newline = _document is null ? "CRLF" : _document.MixedNewLines ? "混在" : _document.NewLine switch
        {
            "\r\n" => "CRLF",
            "\r" => "CR",
            _ => "LF",
        };
        EncodingStatus.Text = $"{encoding}  ·  {newline}";
        ZoomStatus.Text = $"{_zoom}%";
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        if (!_initialized) return;
        PositionStatus.Text = $"行 {Editor.TextArea.Caret.Line}、列 {Editor.TextArea.Caret.Column}";
    }

    private void ApplyLanguage()
    {
        if (!_initialized) return;
        var selected = LanguageSelector.SelectedItem as EditorLanguage ?? EditorLanguages.All[0];
        var actual = selected.Id == "auto" ? EditorLanguages.Detect(DocumentPath) : selected;
        Editor.SyntaxHighlighting = EditorLanguages.Resolve(actual);
        LanguageStatus.Text = actual.Name;
    }

    private void Editor_TextChanged(object? sender, EventArgs e)
    {
        if (!_initialized || _loading) return;
        Dispatcher.BeginInvoke(UpdateChrome, DispatcherPriority.Background);
    }

    private void Editor_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_isEditMode && (e.Command == ApplicationCommands.Undo || e.Command == ApplicationCommands.Redo ||
            e.Command == ApplicationCommands.Cut || e.Command == ApplicationCommands.Paste || e.Command == ApplicationCommands.Delete))
            e.Handled = true;
    }

    public bool SaveDocument(bool saveAs = false)
    {
        var path = DocumentPath;
        string? fingerprint = _document?.Fingerprint;
        if (saveAs || path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "名前を付けて保存",
                FileName = path is null ? "無題.txt" : Path.GetFileName(path),
                InitialDirectory = path is null ? "" : Path.GetDirectoryName(path),
                Filter = "すべてのファイル (*.*)|*.*|テキスト (*.txt)|*.txt|Python (*.py)|*.py|C / C++ (*.c;*.cpp;*.h)|*.c;*.cpp;*.h|Rust (*.rs)|*.rs|HTML (*.html)|*.html|JavaScript (*.js)|*.js",
                AddExtension = true,
                DefaultExt = "txt",
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
            var otherWindow = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(window =>
                window != this && string.Equals(window.DocumentPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            if (otherWindow is not null)
            {
                MessageBox.Show(this, "このファイルは別の SaruEditor ウィンドウで開いています。別の名前で保存してください。",
                    "保存先が開かれています", MessageBoxButton.OK, MessageBoxImage.Information);
                if (otherWindow.WindowState == WindowState.Minimized) otherWindow.WindowState = WindowState.Normal;
                otherWindow.Activate();
                return false;
            }
            try { fingerprint = File.Exists(path) ? DocumentFile.Load(path).Fingerprint : null; }
            catch (Exception ex) when (IsFileError(ex)) { ShowError("保存先を確認できません", ex); return false; }
        }
        try
        {
            var saved = DocumentFile.Save(path, Editor.Text, _document?.Encoding ?? TextEncoding.Utf8, fingerprint);
            _document = saved;
            Editor.IsModified = false;
            _diskWarning = null;
            ApplyLanguage();
            UpdateChrome();
            return true;
        }
        catch (FileChangedException)
        {
            _diskWarning = "ファイルが外部で変更されました。編集内容は保持されています。";
            UpdateChrome();
            var answer = MessageBox.Show(this,
                "ディスク上のファイルが変更されています。現在の編集を別のファイル名で保存しますか？\n\n「いいえ」を選ぶと、編集をそのまま保持して戻ります。",
                "外部の変更を検出", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes && SaveDocument(true);
        }
        catch (Exception ex) when (IsFileError(ex)) { ShowError("保存できません", ex); return false; }
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private void ShowError(string title, Exception ex) => MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public bool TryPrepareClose()
    {
        if (!HasUnsavedChanges) return true;
        var answer = MessageBox.Show(this,
            $"{(DocumentPath is null ? "無題" : Path.GetFileName(DocumentPath))} の変更を保存しますか？",
            "未保存の変更", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch { MessageBoxResult.Yes => SaveDocument(), MessageBoxResult.No => true, _ => false };
    }

    public void MarkCloseApproved() => _closeApproved = true;

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_closeApproved && !TryPrepareClose()) e.Cancel = true;
    }

    private void CheckExternalChanges()
    {
        if (!_initialized || _loading || _checkingDisk || _document is null) return;
        _checkingDisk = true;
        try
        {
            var current = DocumentFile.Load(_document.Path);
            if (current.Fingerprint == _document.Fingerprint) return;
            if (HasUnsavedChanges)
            {
                _diskWarning = "ファイルが外部で変更されました。保存時に確認します。";
                UpdateChrome();
                return;
            }
            var session = CaptureSession();
            LoadDocument(current);
            RestoreEditorPosition(session);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            _diskWarning = "ディスク上のファイルを確認できません。表示内容は保持されています。";
            UpdateChrome();
        }
        finally { _checkingDisk = false; }
    }

    public WindowSession CaptureSession()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        return new WindowSession
        {
            Path = DocumentPath,
            IsEditMode = _isEditMode,
            CaretOffset = Editor.CaretOffset,
            SelectionStart = Editor.SelectionStart,
            SelectionLength = Editor.SelectionLength,
            VerticalOffset = Editor.VerticalOffset,
            HorizontalOffset = Editor.HorizontalOffset,
            Zoom = _zoom,
            WordWrap = Editor.WordWrap,
            LanguageId = (LanguageSelector.SelectedItem as EditorLanguage)?.Id ?? "auto",
            Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
            IsMaximized = WindowState == WindowState.Maximized,
        };
    }

    public void RestoreSession(WindowSession session)
    {
        if (double.IsFinite(session.Width) && double.IsFinite(session.Height))
        {
            Width = Math.Clamp(session.Width, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
            Height = Math.Clamp(session.Height, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        }
        if (double.IsFinite(session.Left) && double.IsFinite(session.Top))
        {
            Left = Math.Clamp(session.Left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100);
            Top = Math.Clamp(session.Top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100);
        }
        SetEditMode(session.IsEditMode);
        SetZoom(session.Zoom);
        Editor.WordWrap = session.WordWrap;
        WrapMenu.IsChecked = session.WordWrap;
        LanguageSelector.SelectedItem = EditorLanguages.All.FirstOrDefault(x => x.Id == session.LanguageId) ?? EditorLanguages.All[0];
        if (session.IsMaximized) WindowState = WindowState.Maximized;
        if (IsLoaded) RestoreEditorPosition(session);
        else Loaded += (_, _) => RestoreEditorPosition(session);
    }

    private void RestoreEditorPosition(WindowSession session)
    {
        var start = Math.Clamp(session.SelectionStart, 0, Editor.Document.TextLength);
        Editor.Select(start, Math.Clamp(session.SelectionLength, 0, Editor.Document.TextLength - start));
        Editor.CaretOffset = Math.Clamp(session.CaretOffset, 0, Editor.Document.TextLength);
        Dispatcher.BeginInvoke(() =>
        {
            if (double.IsFinite(session.VerticalOffset)) Editor.ScrollToVerticalOffset(Math.Max(0, session.VerticalOffset));
            if (double.IsFinite(session.HorizontalOffset)) Editor.ScrollToHorizontalOffset(Math.Max(0, session.HorizontalOffset));
        }, DispatcherPriority.Loaded);
    }

    private void SetZoom(int zoom)
    {
        _zoom = Math.Clamp(zoom, 50, 300);
        Editor.FontSize = 15 * _zoom / 100d;
        UpdateChrome();
    }

    private void New_Click(object sender, RoutedEventArgs e) => _app.OpenDocument(null);
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "ファイルを開く",
            Filter = "コード / テキスト (*.py;*.c;*.cpp;*.rs;*.html;*.js;*.txt)|*.py;*.pyw;*.pyi;*.c;*.cpp;*.cc;*.cxx;*.h;*.hpp;*.rs;*.html;*.htm;*.js;*.mjs;*.cjs;*.json;*.txt;*.css;*.xml;*.md|すべてのファイル (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true) foreach (var file in dialog.FileNames) _app.OpenDocument(file);
    }
    private void Save_Click(object sender, RoutedEventArgs e) => SaveDocument();
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveDocument(true);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentPath is null || !TryPrepareClose()) return;
        try { var session = CaptureSession(); LoadDocument(DocumentFile.Load(DocumentPath)); RestoreEditorPosition(session); }
        catch (Exception ex) when (IsFileError(ex)) { ShowError("再読み込みできません", ex); }
    }
    private void View_Click(object sender, RoutedEventArgs e) { SetEditMode(false); Editor.Focus(); }
    private void Edit_Click(object sender, RoutedEventArgs e) { SetEditMode(true); Editor.Focus(); }
    private void ToggleMode_Click(object sender, RoutedEventArgs e) { SetEditMode(!_isEditMode); Editor.Focus(); }
    private void Wrap_Click(object sender, RoutedEventArgs e) => Editor.WordWrap = WrapMenu.IsChecked;
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom + 10);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom - 10);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(100);
    private void Language_Changed(object sender, SelectionChangedEventArgs e) => ApplyLanguage();
    private void Undo_Click(object sender, RoutedEventArgs e) { if (_isEditMode) Editor.Undo(); }
    private void Redo_Click(object sender, RoutedEventArgs e) { if (_isEditMode) Editor.Redo(); }
    private void Cut_Click(object sender, RoutedEventArgs e) { if (_isEditMode) Editor.Cut(); }
    private void Copy_Click(object sender, RoutedEventArgs e) => Editor.Copy();
    private void Paste_Click(object sender, RoutedEventArgs e) { if (_isEditMode) Editor.Paste(); }
    private void SelectAll_Click(object sender, RoutedEventArgs e) { Editor.SelectAll(); Editor.Focus(); }
    private void Timestamp_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditMode) Editor.SelectedText = DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentPath is null) return;
        try
        {
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            start.ArgumentList.Add("/select,");
            start.ArgumentList.Add(DocumentPath);
            Process.Start(start);
        }
        catch (Win32Exception ex) { ShowError("フォルダーを開けません", ex); }
    }
    private void CopyPath_Click(object sender, RoutedEventArgs e) { if (DocumentPath is not null) Clipboard.SetText(DocumentPath); }
    private async void Update_Click(object sender, RoutedEventArgs e) => await _app.CheckForUpdatesAsync(this);
    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        $"SaruEditor {App.VersionText}\n\nWindows 用のシンプルなコードエディター\nView：読み取り専用 / Edit：編集\nモード切り替え：Ctrl+E\n\nPython · C · C++ · Rust · HTML · JavaScript\n\nAvalonEdit / .NET / UDEV Gothic HS を使用しています。",
        "SaruEditor について", MessageBoxButton.OK, MessageBoxImage.Information);

    private void ShowFind(bool replace)
    {
        FindBar.Visibility = Visibility.Visible;
        ReplaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        if (Editor.SelectionLength > 0 && !Editor.SelectedText.Contains('\n')) FindText.Text = Editor.SelectedText;
        FindStatus.Text = replace && !_isEditMode ? "置換するには Edit モードへ切り替えてください。" : "Enter / Shift+Enter で次 / 前を検索";
        FindText.Focus();
        FindText.SelectAll();
    }
    private void Find_Click(object sender, RoutedEventArgs e) => ShowFind(false);
    private void Replace_Click(object sender, RoutedEventArgs e) => ShowFind(true);
    private void CloseFind_Click(object sender, RoutedEventArgs e) { FindBar.Visibility = Visibility.Collapsed; Editor.Focus(); }
    private void FindText_Changed(object sender, TextChangedEventArgs e) { if (_initialized) FindStatus.Text = "Enter / Shift+Enter で次 / 前を検索"; }
    private void FindText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { FindNext(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
    }
    private void FindNext_Click(object sender, RoutedEventArgs e) => FindNext(false);
    private void FindPrevious_Click(object sender, RoutedEventArgs e) => FindNext(true);
    private StringComparison SearchComparison => MatchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private void FindNext(bool backwards)
    {
        var term = FindText.Text;
        if (term.Length == 0) { ShowFind(false); return; }
        var text = Editor.Text;
        int found;
        if (backwards)
        {
            var before = Math.Clamp(Editor.SelectionStart, 0, text.Length);
            found = text[..before].LastIndexOf(term, SearchComparison);
            if (found < 0) found = text.LastIndexOf(term, SearchComparison);
        }
        else
        {
            var after = Math.Clamp(Editor.SelectionStart + Editor.SelectionLength, 0, text.Length);
            found = text.IndexOf(term, after, SearchComparison);
            if (found < 0) found = text.IndexOf(term, SearchComparison);
        }
        if (found < 0) { FindStatus.Text = "一致する文字列がありません。"; return; }
        Editor.Select(found, term.Length);
        var location = Editor.Document.GetLocation(found);
        Editor.ScrollTo(location.Line, location.Column);
        FindStatus.Text = $"行 {location.Line}、列 {location.Column}";
    }

    private void ReplaceOne_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode || FindText.Text.Length == 0) return;
        if (string.Equals(Editor.SelectedText, FindText.Text, SearchComparison)) Editor.SelectedText = ReplaceText.Text;
        FindNext(false);
    }

    private void ReplaceAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_isEditMode || FindText.Text.Length == 0) return;
        var text = Editor.Text;
        var positions = new List<int>();
        var offset = 0;
        while (offset <= text.Length - FindText.Text.Length)
        {
            var match = text.IndexOf(FindText.Text, offset, SearchComparison);
            if (match < 0) break;
            positions.Add(match);
            offset = match + FindText.Text.Length;
        }
        using (Editor.Document.RunUpdate())
            for (var index = positions.Count - 1; index >= 0; index--)
                Editor.Document.Replace(positions[index], FindText.Text.Length, ReplaceText.Text);
        FindStatus.Text = $"{positions.Count} 件を置換しました。";
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        if (modifiers == ModifierKeys.Alt && key == Key.D) { AddressBar.Focus(); AddressBar.SelectAll(); e.Handled = true; return; }
        if (key == Key.Escape && FindBar.Visibility == Visibility.Visible) { CloseFind_Click(this, e); e.Handled = true; return; }
        if (ctrl && !modifiers.HasFlag(ModifierKeys.Alt))
        {
            switch (key)
            {
                case Key.N: _app.OpenDocument(null); break;
                case Key.O: Open_Click(this, e); break;
                case Key.S: SaveDocument(shift); break;
                case Key.W: Close(); break;
                case Key.E: ToggleMode_Click(this, e); break;
                case Key.F: ShowFind(false); break;
                case Key.H: ShowFind(true); break;
                case Key.Add: case Key.OemPlus: case Key.OemSemicolon: SetZoom(_zoom + 10); break;
                case Key.Subtract: case Key.OemMinus: SetZoom(_zoom - 10); break;
                case Key.D0: case Key.NumPad0: SetZoom(100); break;
                case Key.Z: case Key.Y:
                    if (_isEditMode || !Editor.IsKeyboardFocusWithin) return;
                    break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        if (key == Key.F3) { FindNext(shift); e.Handled = true; }
        else if (key == Key.F5) { Timestamp_Click(this, e); e.Handled = true; }
        else if (!_isEditMode && Editor.IsKeyboardFocusWithin && modifiers == ModifierKeys.None && (key == Key.J || key == Key.K))
        {
            Editor.ScrollToVerticalOffset(Math.Max(0, Editor.VerticalOffset + (key == Key.J ? 1 : -1) * Editor.FontSize * 3));
            e.Handled = true;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }
    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        foreach (var path in files.Where(File.Exists)) _app.OpenDocument(path);
    }
}
