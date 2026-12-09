# SaruEditor

Windows 用のシンプルなコードエディターです。SaruMD の日本語メニュー、フルパス表示、1文書1ウィンドウの操作感を引き継ぎ、コードの閲覧と編集に絞っています。

**[Windows x64 インストーラ](https://github.com/sarulab-ou/SaruEditor/releases/download/v0.1.0/SaruEditor_0.1.0_x64-setup.exe)** · [ZIP 版](https://github.com/sarulab-ou/SaruEditor/releases/download/v0.1.0/SaruEditor_0.1.0_win-x64.zip) · [リリースノート](https://github.com/sarulab-ou/SaruEditor/releases/tag/v0.1.0)

## 起動

Windows x64 用です。.NET ランタイムを同梱しています。

- **セットアップ EXE**：実行すると、現在のユーザーの `%LOCALAPPDATA%\Programs\SaruEditor` にインストールします。スタートメニューの「SaruEditor」から起動でき、Windows の「インストールされているアプリ」からアンインストールできます。
- **ZIP**：書き込み可能なフォルダーにすべて展開し、`SaruEditor.exe` を開きます。`SaruEditor.Updater.exe` とライセンスファイルも同じフォルダーに置いてください。

どちらの方法で導入しても、以降はアプリの「ヘルプ → 更新を確認…」から再起動して更新できます。

ダウンロードの検証には各 SHA-256 を使用できます。[セットアップ EXE の SHA-256](https://github.com/sarulab-ou/SaruEditor/releases/download/v0.1.0/SaruEditor_0.1.0_x64-setup.exe.sha256) · [ZIP の SHA-256](https://github.com/sarulab-ou/SaruEditor/releases/download/v0.1.0/SHA256SUMS.txt)

## 使い方

- **View / Edit**：既存ファイルは読み取り専用の View、新しい文書は Edit で開きます。上部のボタンまたは Ctrl+E で切り替えます。切り替えても本文・選択範囲・Undo 履歴は保持します。View はソースの閲覧モードです。HTML や JavaScript を実行しません。
- **ハイライト**：Python、C、C++、Rust、HTML、JavaScript を拡張子から判定します。JSON、CSS、XML、C#、プレーンテキストにも対応し、右上で手動選択できます。
- **行番号**：両モードで常時表示します。下部にはカーソルの行・列、文字コード、改行、拡大率を表示します。
- **ファイル操作**：メニュー、ファイルのドラッグ＆ドロップ、コマンドライン引数から開けます。同じファイルを再び開くと既存ウィンドウを前面に出します。
- **保存**：明示的に保存します。終了時は未保存の変更を確認します。外部変更を検知したファイルは無断で上書きしません。
- **更新**：「ヘルプ → 更新を確認…」から、公開された新しい安定版をダウンロードし、保存確認後に再起動します。インストーラーは起動しません。未公開の場合や新しい安定版がない場合は、その旨を表示します。

| 操作 | キー |
| --- | --- |
| 新しいウィンドウ / 開く | Ctrl+N / Ctrl+O |
| 保存 / 名前を付けて保存 | Ctrl+S / Ctrl+Shift+S |
| View / Edit 切り替え | Ctrl+E |
| 検索 / 置換 | Ctrl+F / Ctrl+H |
| 次を検索 / 前を検索 | F3 / Shift+F3 |
| 元に戻す / やり直す | Ctrl+Z / Ctrl+Y |
| 日時を挿入 | F5（Edit） |
| アドレスバーを選択 | Alt+D |
| 拡大 / 縮小 / 100% | Ctrl++ または Ctrl+; / Ctrl+- / Ctrl+0 |
| ウィンドウを閉じる | Ctrl+W / Alt+F4 |

## ファイルと更新の扱い

UTF-8（BOM 有無）と BOM 付き UTF-16 LE/BE に対応し、元の文字コードと改行を保持します。ファイル上限は32 MiBです。Shift-JISなどの非対応文字コード、バイナリはエラーにして原本を変更しません。改行が混在するファイルはそのまま保持します。自動保存、コード実行、補完、デバッガー、タブ機能はありません。

更新は `sarulab-ou/SaruEditor` の GitHub Releases にある安定版 ZIP を使います。HTTPS、ZIP 全体の SHA-256、ファイル一覧・サイズ・個別 SHA-256 を検証します。専用ヘルパーが終了を待ってアプリファイルのみを置き換え、起動を確認できなければ元のファイルに戻します。保存された文書のパスと画面状態を復元します。保存せず破棄した本文は復元しません。更新フォルダーへの書き込み権限が必要です。認証付きの非公開リポジトリ、プレリリースは自動更新の対象外です。

## 開発

.NET 10 SDK、Windows、AvalonEdit 6.3.1.120 を使用します。初回 restore には NuGet への接続が必要です。

```powershell
$env:PYTHONUTF8='1'
$env:PYTHONIOENCODING='utf-8'
$env:CI='true'
dotnet build src/SaruEditor/SaruEditor.csproj
dotnet run --project tests/SaruEditor.Tests
dotnet run --project tests/SaruEditor.UpdateTests
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1
```

セットアップ EXE を作るには、上のパッケージ生成後に NSIS 3.x を用意し、`./scripts/package-installer.ps1` を実行します。`artifacts/SaruEditor_0.1.0_x64-setup.exe` と SHA-256 を生成します。

[設計・更新仕様](docs/design.md) · [検証記録](docs/verification.md) · [MITライセンス](LICENSE) · [第三者ライセンス](docs/third-party-licenses.txt)
