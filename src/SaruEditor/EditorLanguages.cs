using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace SaruEditor;

public sealed record EditorLanguage(string Id, string Name, string? HighlightingName)
{
    public override string ToString() => Name;
}

public static class EditorLanguages
{
    public static IReadOnlyList<EditorLanguage> All { get; } =
    [
        new("auto", "自動判定", null),
        new("text", "Plain Text", null),
        new("python", "Python", "Python"),
        new("c", "C", "C++"),
        new("cpp", "C++", "C++"),
        new("rust", "Rust", "Rust"),
        new("html", "HTML", "HTML"),
        new("javascript", "JavaScript", "JavaScript"),
        new("json", "JSON", "JavaScript"),
        new("css", "CSS", "CSS"),
        new("xml", "XML", "XML"),
        new("csharp", "C#", "C#"),
    ];

    private static readonly Lazy<IHighlightingDefinition> Rust = new(() =>
    {
        using var reader = XmlReader.Create(new StringReader(RustDefinition));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    });

    public static EditorLanguage ById(string id) => All.FirstOrDefault(x => x.Id == id) ?? All[1];

    public static EditorLanguage Detect(string? path) => ById(Path.GetExtension(path ?? "").ToLowerInvariant() switch
    {
        ".py" or ".pyw" or ".pyi" => "python",
        ".c" or ".h" => "c",
        ".cpp" or ".cc" or ".cxx" or ".hpp" or ".hh" or ".hxx" => "cpp",
        ".rs" => "rust",
        ".html" or ".htm" => "html",
        ".js" or ".mjs" or ".cjs" or ".jsx" => "javascript",
        ".json" or ".jsonc" => "json",
        ".css" => "css",
        ".xml" or ".xaml" or ".svg" or ".csproj" => "xml",
        ".cs" => "csharp",
        _ => "text",
    });

    public static IHighlightingDefinition? Resolve(EditorLanguage language) => language.Id == "rust"
        ? Rust.Value
        : language.HighlightingName is null ? null : HighlightingManager.Instance.GetDefinition(language.HighlightingName);

    private const string RustDefinition = """
        <SyntaxDefinition name="Rust" extensions=".rs" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#6A737D" fontStyle="italic" />
          <Color name="String" foreground="#A31515" />
          <Color name="Keyword" foreground="#1757AB" fontWeight="bold" />
          <Color name="Type" foreground="#267F99" />
          <Color name="Number" foreground="#8057A7" />
          <Color name="Macro" foreground="#795E26" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" ruleSet="Comments" />
            <Span color="String" begin="&quot;" end="&quot;" multiline="true">
              <RuleSet><Rule foreground="#AF5B00">\\.</Rule></RuleSet>
            </Span>
            <Rule color="String">'(?:\\.|[^'\\])'</Rule>
            <Keywords color="Keyword">
              <Word>as</Word><Word>async</Word><Word>await</Word><Word>break</Word><Word>const</Word><Word>continue</Word>
              <Word>crate</Word><Word>dyn</Word><Word>else</Word><Word>enum</Word><Word>extern</Word><Word>false</Word>
              <Word>fn</Word><Word>for</Word><Word>if</Word><Word>impl</Word><Word>in</Word><Word>let</Word><Word>loop</Word>
              <Word>match</Word><Word>mod</Word><Word>move</Word><Word>mut</Word><Word>pub</Word><Word>ref</Word><Word>return</Word>
              <Word>self</Word><Word>Self</Word><Word>static</Word><Word>struct</Word><Word>super</Word><Word>trait</Word>
              <Word>true</Word><Word>type</Word><Word>unsafe</Word><Word>use</Word><Word>where</Word><Word>while</Word>
            </Keywords>
            <Keywords color="Type">
              <Word>bool</Word><Word>char</Word><Word>str</Word><Word>String</Word><Word>Vec</Word><Word>Option</Word><Word>Result</Word>
              <Word>Some</Word><Word>None</Word><Word>Ok</Word><Word>Err</Word><Word>u8</Word><Word>u16</Word><Word>u32</Word>
              <Word>u64</Word><Word>u128</Word><Word>usize</Word><Word>i8</Word><Word>i16</Word><Word>i32</Word><Word>i64</Word>
              <Word>i128</Word><Word>isize</Word><Word>f32</Word><Word>f64</Word>
            </Keywords>
            <Rule color="Macro">\b[a-zA-Z_][a-zA-Z_0-9]*!</Rule>
            <Rule color="Number">\b(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|0[oO][0-7_]+|[0-9][0-9_]*(?:\.[0-9_]+)?)(?:[uif](?:8|16|32|64|128|size))?\b</Rule>
          </RuleSet>
          <RuleSet name="Comments">
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" ruleSet="Comments" />
          </RuleSet>
        </SyntaxDefinition>
        """;
}
