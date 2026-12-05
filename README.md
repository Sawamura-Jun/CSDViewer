# CSDViewer

CSDViewer は、DocuWorks 文書（`.xdw`）とバインダー（`.xbd`）を閲覧する Windows 11 向けのビューアーです。常駐による起動・拡大縮小等、軽快に動作し図面の取り扱いに特化しています。C# と WPF で実装し、Fluent ダークテーマを採用しています。

## 動作環境

- Windows 11（x64）
- DocuWorks 9.1 または 10 の x64 版（ライセンス認証版またはボリュームライセンス版）。文書の表示と差分作成に、DocuWorks がインストールする API（`xdwapi.dll`）を使用します。 [DocuWorks 9.1 の API 利用条件](https://www.fujifilm.com/fb/ja/support/software/document-management/docuworks/info/dw91/040)・[DocuWorks 10 の API 利用条件](https://www.fujifilm.com/fb/ja/support/software/document-management/docuworks/info/dw10/001)
- .NET 10 デスクトップランタイム（x64）。 [.NET 10 のダウンロード](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)

## 使い方

1. 配布 ZIP を展開し、展開先の `CSDViewer.exe` を起動します。
2. DocuWorks ファイルをウィンドウにドラッグ＆ドロップするか、`Ctrl+O` でファイルを選びます。起動時にファイルパスを引数で渡すこともできます。
3. ウィンドウをすべて閉じても通知領域に常駐します。再表示するには通知領域のアイコンをダブルクリックし、アプリを終了するにはアイコンを右クリックして「終了」を選びます。

通知領域アイコンの右クリックメニューにある「起動先を切り替える」で、DocuWorks ファイルを開くときの起動先を入れ替えられます。メニューには現在の割り当てが表示されます。

| 設定 | 通常クリック | `Ctrl`＋クリック |
| --- | --- | --- |
| 初期設定 | CSDViewer | DocuWorks Viewer |
| 切り替え後 | DocuWorks Viewer | CSDViewer |

同じメニューの「縮小品質を切り替える」で、操作停止後の縮小表示を `HighQuality` と `LowQuality` で切り替えられます。設定は起動中の全ウィンドウに共通で、起動時は `HighQuality` です。

`Page Up` または `Page Down` を220 ms以上押し続けると、以降のページ送りではサムネイルを表示します。キーを離すと最後のページを通常画質に切り替えます。通知領域のアイコンを右クリックし、「連続ページ送りの画像を切り替える」で通常画質での連続送りに変更できます。設定は起動中の全ウィンドウに共通で、起動時はサムネイル表示が有効です。

### 主な操作

| 操作 | キー・マウス操作 |
| --- | --- |
| 前後のページへ移動 | `Page Up` / `Page Down` または `1` / `2` |
| サムネイル一覧を切り替える | ［DW］の右にあるサムネイルボタン、または `V` |
| DocuWorksの埋め込みテキストを検索 | 検索欄に入力して `Enter`。前の一致は `B`、次の一致は `N` |
| 図面画像をTesseractで検索 | 虫眼鏡を `Ctrl`＋クリック、または `Ctrl+B` / `Ctrl+N`。検索欄では `Ctrl+Enter` |
| 同じフォルダーの前後の文書へ移動 | `Q` / `W`。`F5` でファイル一覧を更新 |
| 拡大・縮小 | ページ上でマウスホイール。`A` でウィンドウ連動ズームを切り替え |
| 拡大したページを移動 | 左ドラッグ |
| 全体表示 | `F` |
| ウィンドウのサイズを変更 | `Ctrl` を押しながらホイール、またはページ上で右ボタンを押しながらホイール |
| ページを右・左へ 90 度回転 | `R` / `L` |
| 新しいウィンドウを開く | `Ctrl+Shift+N` |
| ウィンドウを閉じる | `C` または画像表示エリアで中クリック。サムネイル一覧でも使えます。Sync 中は連動する 2 つのウィンドウを閉じます |
| 元の文書をコピー | 保存ボタンでデスクトップへコピー。`Ctrl+S` で保存先を指定 |
| 文書を DocuWorks Viewer で開く | ［DW］または `E` |

### サムネイルでページを選ぶ

一覧を開くと、画像表示エリアに全ページのサムネイルが並びます。直前に表示していたページが青い枠で選択され、ツールバーのサムネイルボタンも青く点灯します。

- マウスホイールで一覧を上下にスクロールできます。クリックで選択し、ダブルクリックでそのページを表示します。
- 一覧を開いたまま、埋め込みテキストや Tesseract OCR で検索できます。一致したページには赤枠が付き、前後の一致をたどると該当ページが選択され、見える位置まで自動でスクロールします。検索欄を空にすると赤枠が消えます。
- サムネイルボタンまたは `V` をもう一度押すと、一覧を開く直前のページに戻ります。［DW］または `E` を押すと、一覧で選択中のページを DocuWorks Viewer で開きます。

### 2 つの文書を比較する

- 同じモニター上で 2 つのウィンドウを開き、`S` を押すと左右に並び、ページ移動、ズーム、回転などが同期します。もう一度 `S` を押すと同期を解除します。
- 旧版と新版を別々のウィンドウで開き、新版のウィンドウで `D` を押すと、最も近い別ウィンドウの文書を旧版としてページごとに比較します。ピクチャフォルダーにある差分ファイルは比較候補から外れます。結果は毎回新しいファイルとしてピクチャフォルダーに保存され、そのまま表示されます。新版が `図面.xdw` の場合、差分ファイル名は `図面_dif_20261129_163045_123.xdw` のように保存時刻が付きます。

### ページの一部を PNG にする

ページを右ドラッグして範囲を選び、枠内を左クリックすると、400 DPI の PNG を保存してクリップボードにコピーします。`Ctrl+C` でコピーのみ、`Esc` で選択を解除できます。保存先はツールバーの「切り抜きの保存先を設定」で変更できます。

## ビルドとテスト

Windows 11（x64）に .NET 10 SDK をインストールし、リポジトリのルートで実行します。Visual Studio 2026 を使う場合は `CSDViewer/CSDViewer.slnx` を開きます。

```powershell
dotnet build .\CSDViewer\CSDViewer.slnx
dotnet test .\CSDViewer\CSDViewer.slnx
dotnet run --project .\CSDViewer\CSDViewer.csproj
```

`CSDViewer/` に WPF アプリ本体、`CSDViewer.Tests/` に xUnit テストがあります。実際の文書表示を確認するには、動作環境を満たす PC で `.xdw` または `.xbd` を開いてください。

配布用の x64 ビルドを作るには、次のコマンドを実行します。発行先は `CSDViewer/bin/Release/net10.0-windows/win-x64/publish/` です。配布先の PC には .NET 10 デスクトップランタイム（x64）が必要です。

発行前に、CSTViewer と同じ Windows x64 の Tesseract 5 一式を `resources/Tesseract-OCR/` に配置します。別の場所を使う場合は `-p:TesseractBundleDir=<フォルダー>` を指定します。発行時に実行ファイル、依存 DLL、学習データがアプリと同じ場所の `Tesseract-OCR/` にコピーされます。

```powershell
dotnet publish .\CSDViewer\CSDViewer.csproj -c Release -r win-x64 --self-contained false
```

## ライセンス

MIT ライセンス。詳細は [LICENSE](LICENSE) を参照してください。
