# stt-maimai

**Windows の入力欄に、話した日本語をそのまま入力。** 音声認識は PC の CPU 上で動くので、専用 GPU や音声認識サービスの API キーは不要です。モデルはインストーラーに含まれ、オフラインでも認識できます。

<p align="center">
  <img src="docs/images/idle.png" width="158" alt="待機中のカプセル。録音キーは右Ctrl">
  &nbsp;&nbsp;
  <img src="docs/images/listening.png" width="382" alt="録音中の表示例。音声の波形と経過時間、その上に認識候補が表示される">
</p>
<p align="center"><small>待機中と録音中のカプセル。録音中の文章と波形は表示例です。</small></p>

## 使い方

1. 入力したい場所にカーソルを置き、**右Ctrl** を一度押して離します。
2. 話し始めると、カプセルの上に認識候補が表示されます。少し間を置くと、確定した文から順に入力されます。
3. もう一度 **右Ctrl** を押して離すと録音が止まり、残りの文が入力されます。

予備キーの **Ctrl + Alt + J** でも開始・停止できます。取り消しても、すでに入力された文章は残ります。

入力先を確認できなくなった場合、未入力の確定文は「認識履歴」に残ります。**「コピー」が表示されたままでも、次の入力欄にカーソルを置き、録音キーを1回押すと新しい録音を開始できます。** 前の文章は新しい欄には入りません。前の録音の確定中に次の録音キーを押した場合は、確定後に入力先を再確認して開始します。

## 特徴

- **入力のタイミングを選べます。** 録音キーで開始したときは、話の区切りごとに入力するか、録音停止時にまとめて入力するかを設定できます。
- **チャットの送信は自分で行えます。** メッセージ欄に文章を追加し、送信ボタンや Enter は操作しません。
- **認識結果を後から確認できます。** カプセルの右クリックメニューから「認識履歴」を開いたり、「直前の文をコピー」で別の場所に貼り付けたりできます。

## 対応アプリと動作確認

これまでの確認範囲です。アプリのバージョンや入力欄の種類によっては入力できない場合があります。

| アプリ | 入力先・使い方 | 確認方法 |
|---|---|---|
| Google Chrome / Microsoft Edge | Web ページ内の入力欄 | 実ブラウザーで日本語音声からの入力を確認 |
| サクラエディタ | 本文。ステータスバーを表示し、挿入モードで使用 | 実機で順次入力を確認 |
| Codex（Windows 版） | メッセージ欄 | 利用者の実機で末尾までの入力を確認 |
| ChatGPT / Claude / Microsoft Copilot（Windows 版） | メッセージ欄 | 模擬入力欄で追記と誤送信防止を試験 |
| メモ帳 | 本文 | 入力条件を自動テスト |
| Excel | 録音停止時にまとめて入力 | 入力結果の判定と数式入力の防止を自動テスト |
| Chrome の「Gemini に相談」 | プロンプト欄 | 入力欄の判定を自動テスト |

### Windows Terminal・従来の Windows コンソール（0.3.4 以降）

Codex CLI、Claude Code、Google Antigravity CLI（agy）など、端末の対話入力欄で使うための機能です。**入力するのは文字だけです。Enter や送信操作は自分で行ってください。**

1. CLI の起動とログインを済ませ、通常の文字入力ができるプロンプトを表示します。
2. 文字の選択と IME 変換を解除し、右Ctrl などの録音キーで録音を開始します。
3. 同じタブ・ペインのまま録音キーで停止します。順次入力の設定にかかわらず、停止後にまとめて入力します。
4. 入力内容を確認してから、自分で実行してください。

改行、タブ、制御文字などを含む認識結果は入力しません。入力先の変更を検出した場合、カプセルのボタンで停止した場合、自動停止した場合は履歴を確認してください。端末側での文字の反映までは判定できないため、再入力する前に端末を確認してください。パスワード欄、確認ダイアログ、単一キーで操作を実行する画面では使わないでください。

| 確認対象 | 確認内容 |
|---|---|
| Windows Terminal 1.25.3551.0 / 従来の Windows コンソール | 試験用の入力プログラムで日本語音声から認識した37文字と受信文字列が一致。停止前の入力と Enter はともにゼロ |
| Codex CLI 0.180.0-alpha.5.1 / Claude Code 2.1.358 / agy 1.6.5 | 起動確認のみ。各 CLI の対話欄への入力は未確認 |

端末が対応していない場合は、認識後にカプセルを右クリックして「直前の文をコピー」を選び、端末に貼り付けられます。

## 設定画面

カプセルまたは通知領域のアイコンを右クリックし、「設定…」を開きます。

![設定画面。単独キーは右Ctrl、予備キーはCtrl + Alt + J、話の区切りでの入力はオン](docs/images/settings.png)

- **右Ctrl を普段の操作に使いたい場合**は、単独キーを「なし」にして予備キーを使えます。
- **話し終えてから入力したい場合**は、「録音中も話の区切りで入力する」をオフにして保存します。カプセルのボタンから開始した場合も停止時にまとめて入力します。


## インストールと更新

[GitHub Releases](https://github.com/T-Hamada0101/stt-maimai/releases/latest) の `stt-maimai-Setup.exe` を実行してください。モデルと .NET はインストーラーに含まれます。カプセルまたは通知領域のアイコンを右クリックすると、設定、認識履歴、About を開けます。

スタートメニューから起動すると、ランチャーが GitHub Releases で更新を確認します。About の「更新を確認」からも実行できます。更新がある場合は署名を検証して保存します。「完全終了」後にスタートメニューから起動すると更新を適用し、起動確認に失敗した場合は元の版に戻します。接続できない場合もインストール済みの版を使用できます。

更新確認では GitHub にバージョン情報ファイルを要求します。音声や認識履歴は送信しません。自動更新の対象は VoiceInputIME.dll です。ランチャー、音声モデル、依存ライブラリ、ランタイムの変更には新しいインストーラーを使用してください。

## 使用ライブラリと音声認識モデル

画面と入力操作は C# と .NET 10、音声認識は別プロセスで動く speech.cpp が担当します。配布版には .NET ランタイムと音声モデルが含まれます。**音声入力に Python、専用 GPU、クラウドの API キーは不要です。**

### マイクで話してから文字が入るまで

1. [録音処理](src/Desktop/Maimai.Desktop.VoiceInput/Audio/Microphone.cs) が Windows の WASAPI でマイクの音声を取り込みます。
2. **Silero VAD** が人の話している区間を検出し、話の切れ目を判断します。
3. **speech.cpp** が **ggml** を使い、CPU 上で **Haas** の日本語モデルを動かして音声を文字に変換します。
4. カプセルに認識候補を表示し、[入力先を再確認](src/VoiceInputIme/Maimai.VoiceInputIme.Host/Input/TargetCheck.cs)してから、確定した文を入力します。

| 処理 | 採用したライブラリ・モデル | ライセンス |
|---|---|---|
| 発話区間の検出 | [Silero VAD](https://github.com/snakers4/silero-vad/tree/v6.2) v6.2（[GGUF 版](https://huggingface.co/sakasegawa/silero-vad-GGUF)、309K・F32） | [MIT](https://github.com/snakers4/silero-vad/blob/v6.2/LICENSE) |
| 日本語音声認識 | Third Intelligence の [Haas-ja-v1.0](https://huggingface.co/third-intelligence/Haas-ja-v1.0)（[Sakasegawa による GGUF 量子化版](https://huggingface.co/sakasegawa/Haas-ja-v1.0-GGUF)、616M・Q4_K） | [Apache-2.0](https://huggingface.co/sakasegawa/Haas-ja-v1.0-GGUF/blob/main/LICENSE) |
| 音声モデルの読み込み・推論 | [speech.cpp](https://github.com/nyosegawa/speech.cpp/releases/tag/v0.18.1) 0.18.1（Windows x64） | [MIT](https://github.com/nyosegawa/speech.cpp/blob/v0.18.1/LICENSE) |
| CPU でのテンソル演算 | [ggml](https://github.com/ggml-org/ggml)（speech.cpp 0.18.1 同梱版） | [MIT](https://github.com/ggml-org/ggml/blob/2e0321200c448d94b3528ff69e432125967a8430/LICENSE) |

### 画面表示・文字入力・配布

| 用途 | ライブラリとバージョン | ライセンス |
|---|---|---|
| カプセル・設定画面・通知領域 | [Windows Forms](https://github.com/dotnet/winforms)（.NET 10） | MIT |
| 入力欄やカーソル位置の確認 | Windows UI Automation、Win32 API | Windows 標準機能 |
| マイク録音 | Windows Audio Session API（WASAPI） | Windows 標準機能 |
| 更新ファイルの取得・署名検証 | [.NET 10](https://github.com/dotnet/runtime) の HttpClient、ECDsa | [MIT](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) ほか |
| インストーラーの作成 | [Inno Setup](https://jrsoftware.org/isinfo.php) 6 | [Inno Setup License](https://github.com/jrsoftware/issrc/blob/main/license.txt) |

音声モデルと DLL のファイル名・SHA-256 は [speech.lock.json](src/Desktop/Maimai.Desktop.VoiceInput/speech.lock.json)、取得元とライセンスの照合方法は [音声資産の準備スクリプト](scripts/prepare-voice-input.ps1) で確認できます。

## 開発

Windows x64、PowerShell 7、.NET 10 SDK が必要です。リポジトリ直下で実行します。

~~~powershell
./scripts/prepare-voice-input.ps1 -Download
./scripts/voice-input-ime/build-host.ps1
./scripts/invoke-dotnet-safe.ps1 -Command test -ReuseTestOutput -DotNetArguments @('stt-maimai.slnx')
./installer/test-local-update.ps1
~~~

開発版の実行ファイルは `.local/tmp/voice-input-ime/app/VoiceInputIME.exe` です。開発版は更新先を持ちません。ローカル更新テストは一時鍵とテスト用の二つの版を使い、署名の検証と適用・復元を確認します。

## GitHub Releases での配布

1. Inno Setup 6（日本語言語ファイルを含む）を用意します。ホストの [プロジェクト](src/VoiceInputIme/Maimai.VoiceInputIme.Host/Maimai.VoiceInputIme.Host.csproj) の Version をリリースごとに上げます。
2. 配布元 PC で次のコマンドを実行します。既定の更新先は `T-Hamada0101/stt-maimai` です。フォークから配布する場合は `-Repository` で更新先を変更してください。初回のみ `-InitializeKey` を付けます。

~~~powershell
./installer/build.ps1 -Repository 'T-Hamada0101/stt-maimai' -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' -InitializeKey
~~~

3. GitHub で新しいリリースの下書きを作り、次の3ファイルを名前を変えずにリリース直下に添付します。すべて揃ってから通常の最新版（Latest）として公開してください。

| ファイル | 用途 |
|---|---|
| `.local/dist/stt-maimai-Setup.exe` | 新規インストール・全体更新 |
| `.local/dist/updates/latest.txt` | 4要素のバージョン番号 |
| `.local/dist/updates/VoiceInputIME-<バージョン>.pkg` | 上記の番号に対応する署名付き本体 |

ランチャーは [GitHub の最新版アセット URL](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases) を使用します。リポジトリは公開設定が必要です。更新用の秘密鍵はビルド元ユーザーの Windows CNG に保存され、配布物には公開鍵だけが入ります。同じ PC とユーザーで次版もビルドしてください。鍵を失った場合は新しい鍵を使ったインストーラーでの再導入が必要です。既存の利用者に互換性のない DLL を配布しないでください。

## ライセンス

アプリ本体は [MIT License](LICENSE) です。Copyright (c) 2026 stt-maimai contributors

音声認識モデルと依存ライブラリには、それぞれのライセンスが適用されます。配布版ではカプセルまたは通知領域のアイコンを右クリックし、「About…」→「ライセンスと著作権表示」から原文をオフラインで確認できます。

- speech.cpp 関連の同梱通知：[cpp-httplib（MIT）](https://github.com/nyosegawa/speech.cpp/blob/v0.18.1/vendor/cpp-httplib/LICENSE) ／ [miniaudio（Public Domain または MIT-0）](https://github.com/nyosegawa/speech.cpp/blob/v0.18.1/vendor/miniaudio/LICENSE)
- .NET ランタイム：[ライセンス](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) ／ [第三者ライセンス通知](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT)
