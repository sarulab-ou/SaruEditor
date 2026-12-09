# 検証記録

## v0.1.0 — 2026-12-09

Windows 11 x64、.NET SDK 10.0.404、AvalonEdit 6.3.1.120 で実施。

| 検証 | 結果 |
| --- | --- |
| Windows アプリ・更新ヘルパーの Release ビルド | 成功。警告0、エラー0 |
| 文書・WPF コントロールの自動テスト | 12グループ成功 |
| 更新パッケージ・ロールバックの自動テスト | 17件成功 |
| 配布版の隔離フォルダー内での更新 | 7項目成功。EXE置換、再起動、文書復元、原本不変を確認 |
| 自己完結型 EXE、ZIP、チェックサム生成 | 成功 |
| 配布 EXE を通常起動 | 「無題 — SaruEditor」のウィンドウ起動を確認 |

文書テストでは、UTF-8/BOM/UTF-16 の完全往復、混在改行と末尾改行なし、外部変更と削除の保護、不正入力、保存失敗の原本保護を確認した。WPF の STA スレッド上で実際のコントロールを使い、指定6言語の色付きトークン、行番号、View の編集禁止、モード切替と Undo、置換と保存、セッション、同梱フォントの日本語・アンダースコア字形を確認した。

更新テストでは、ハッシュ不一致、余分・重複ファイル、パストラバーサル、ZIP内リンク、サイズ上限、破損、部分置換後と起動失敗後のロールバック、無関係なファイルの保持を確認した。

配布版の実更新テストは同一バージョンを隔離コピーへ適用しており、GitHub の新しい版をネットワークから取得する旧版→新版の全経路検証ではない。GUIの全項目の目視・実操作確認、日本語IME入力、複数モニター、高DPI、電源断復旧は未検証。画面操作はユーザーのEsc操作で終了した。

再現コマンド：

```powershell
$env:PYTHONUTF8='1'
$env:PYTHONIOENCODING='utf-8'
$env:CI='true'
dotnet run --project tests/SaruEditor.Tests -c Release
dotnet run --project tests/SaruEditor.UpdateTests -c Release
./scripts/package.ps1
# 以下は PowerShell 7 以降。生成済みパッケージを隔離コピーして試験する。
./scripts/test-update-smoke.ps1 -PackageDirectory ./artifacts/SaruEditor_0.1.0_win-x64
```

更新の実動作テストは `artifacts/update-smoke-result.json` に結果を記録する。ビルド成果物と一時試験データは Git 対象外。

## v0.1.0 セットアップ EXE — 2026-12-09

Windows 11 x64 で、WSL の NSIS 3.09 を使って `SaruEditor_0.1.0_x64-setup.exe` を生成した。配布済み ZIP の5ファイルと、セットアップの元になった5ファイルのハッシュがすべて一致した。製品用セットアップのアーカイブ検査と SHA-256 照合は成功。

製品名だけを分離したテスト版で、サイレントインストール、5ファイル一致、スタートメニュー、Windows のアンインストール登録、アプリ起動、再インストール、起動中・更新ロック中の操作拒否、ユーザーファイルを保持するアンインストールまで、23項目が成功した。結果は `artifacts/installer-smoke-result.json` に記録した。セットアップの対話画面と、インストール済みアプリの公開版をまたぐネットワーク更新は未検証。

再現するには `package-installer.ps1` に `-ProductName SaruEditorSmoke-<8桁以上の16進数>` を渡して固有名のセットアップを作成し、PowerShell 7 で `test-installer.ps1` に `-InstallerPath`、`-PackageDirectory`、`-ProductName` を指定する。
