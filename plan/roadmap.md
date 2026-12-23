# zurari_w 開発ロードマップ

**作成**: 2026-07-20
**現状**: Phase 0〜5 完了。**Phase 6 の 6a〜6d・6f・6g を main にマージ済み**(2026-09-05、
`phase6a-location-foundation` を fast-forward)。その後 6e.1〜6e.6 と 6c.5 も main に入った。
**Phase 6 で残るのは 6e.9(ヘルプ画面)と 6f.2(JobEngine のキャンセル競合)で、どちらも判断により後回し。**
**Phase 7a(二画面分割)はブランチ `phase7a-screen-split` で完了、手動確認済み**(2026-11-19)。main への取り込みは未定。
**Phase 7b(`/` 検索・Leap・migemo)はブランチ `phase7b-search-leap`(7a から分岐)で完了、手動確認済み**(2026-11-20、v0.7.0。シングルクリックでファイルが開く不具合も修正)。
`/` で一致を黄色で強調、F3 で Leap(入力で列を絞り込み、単一フォルダは自動で入る、Leap 中はプレビューを空に)、
ローマ字で日本語名に一致(cmigemo があれば使い、無ければ内蔵の rustmigemo 移植 + BSD 辞書)。詳細は [phase7b-search-leap.md](phase7b-search-leap.md)。
Ctrl+W 分割 / Tab・Shift+Tab・クリックでフォーカス / Shift+O 入替 / `o` 同期 / `c`・`m` で他方へコピー・移動、
ペインごとのプレビューと並べ替え、分割状態の保存。詳細は [phase7a-screen-split.md](phase7a-screen-split.md)。
実機での手動確認(6d-4・6c-5)は 2026-09-19 に完了。6c-12(PDF/Office サムネイル)は TBD。
並べ替えは `S` → `N`/`E`/`S`/`M`(Shift で降順、キーを押すとモードは閉じる。`S` + 同じキーをもう一度で反転)、`S D` でフォルダ優先、隠しファイルは `Ctrl+Shift+.`(6e.8)—
1344 テスト green。
進捗の詳細は Phase 6 計画の Status 表と Records を見ること。
**この行のテスト数は `scripts/status.ps1` が書く。手で直さない** — check.ps1 が古いままの通過を拒否する
**コンセプト**: zurari(TUI版, 別名 zrr)の multi-column UX を Windows GUI へ。
アーキテクチャは rwf(Rust版)の純粋 Transition パターンの C# 移植。

---

## 凡例

- `[ ]` 未着手
- `[~]` 部分実装
- `[x]` 完了(`scripts/check.ps1` green で確認済み)

---

## フェーズ一覧

| Phase | 内容 | 状態 | 計画 | 主な成果物 |
|---|---|---|---|---|
| 0 | ソリューション骨格 + 品質ゲート | `[x]` | [phase0-foundation.md](phase0-foundation.md) | 4層構成、BannedApiAnalyzers、Arch.Tests、check.ps1 + pre-commit |
| 1 | Core 状態マシン + Runtime Worker Pool | `[x]` | [phase1-core-and-worker-pool.md](phase1-core-and-worker-pool.md) | `Transition.Apply`、`WorkerRuntime`、`MessageLoop` |
| 2 | ColumnBrowser コントロール | `[x]` | [phase2-columnbrowser.md](phase2-columnbrowser.md) | 仮想化列、リサイズ、カーソル/マーク表示、入力イベント化、Gallery |
| 3 | 実ファイルシステム接続 | `[x]` | [phase3-real-filesystem.md](phase3-real-filesystem.md) | `StateProjection`、composition root、ヘッドレス E2E |
| 4 | Windows シェル統合 | `[x]` | [phase4-shell-integration.md](phase4-shell-integration.md) | アイコン、ゴミ箱、IContextMenu、Explorer DnD、複数選択 |
| 5 | 内製ジョブエンジン + プレビュー | `[x]` | [phase5-jobs-and-preview.md](phase5-jobs-and-preview.md) | JobEngine(進捗/キャンセル/競合確認)、Ctrl+C/X/V、プレビュー(メタ/HEX/動画) |
| 6 | 基本操作の穴埋め + プレビュー刷新 | `[~]` | [phase6-basic-operations.md](phase6-basic-operations.md) | 6a `Location` 基盤 / 6b 生リスト+派生ビュー / 6c プレビューのキャンセル+サムネイルキャッシュ / 6d ドライブペイン(セクション・お気に入り・ピン・ゴミ箱) / 6e-bis カーソル移動の高速化。詳細は phase6 計画の Status 表 |
| 7 | 二画面分割 + 検索・ジャンプ系 | `[~]` | [phase7-dual-pane-and-search.md](phase7-dual-pane-and-search.md)(要約。サブフェーズごとに別ファイル) | 7a 画面分割 / 7b インクリメンタル検索・Leap / 7c ジャンプ一覧(完了・手動確認済み 2026-12-05、[計画](phase7c-jump-lists.md)) / 7d 操作レポート(実機確認済み 2026-12-24、v0.7.1。削除の進捗行だけ未対応、[計画](phase7d-operation-log.md)) / 7e 取り消し・やり直し(実装済み・実機確認待ち、[計画](phase7e-undo-redo.md))。設計は [spec](../docs/superpowers/specs/2026-09-19-phase7-dual-pane-and-search-design.md) |
| 8 | 仮想ロケーション基盤 | `[x]` | [phase8-virtual-locations.md](phase8-virtual-locations.md) | **Phase 6a として実施済み**(`2b74c1a`)。`Location` 型、`Entry.Target`、包含不変条件の削除 |
| 9 | アーカイブ操作 | `[ ]` | [phase9-archives.md](phase9-archives.md) | — |

完了フェーズの計画ファイルは**着手時に確定させたプランの原文**であり、実装との差異がある。
現在の仕様はコードを参照すること。Phase 6 以降の背景・判断は「[今後の候補](#今後の候補)」に置く。

### Phase 5 完了時点の実装済み機能(実機確認済み)

**ナビゲーション**: multi-column(Finder風)、ドライブ一覧、キーボード(↑↓/PageUp/PageDown/Home/End/←→/
Enter/Backspace)、マウス(クリックで潜行、Finder流タイミング判定)、F5/Ctrl+R 更新、列幅リサイズ、
プレビュー幅リサイズ(設定永続化)。

**選択**: カーソル、マーク(Ctrl+クリック / Space / 矩形選択 + 自動スクロール + 逐次ハイライト)、
Esc で解除、クリックでマーク集合を畳む。

**ファイル操作**: Explorer 相互運用の Ctrl+C/X/V(切り取り対象は薄表示)、内製ジョブエンジンによる
コピー/移動(進捗バー・キャンセル・同名衝突時の上書き/スキップ/中止選択・中断時の書きかけ削除)、
Delete でゴミ箱 / Shift+Delete で完全削除、Explorer との双方向ドラッグ&ドロップ、
シェルコンテキストメニュー(IContextMenu2/3 対応)。

**表示**: シェルアイコン、プレビューペイン(画像 / テキスト(UTF-8・Shift-JIS 判定) / バイナリ HEX ダンプ /
動画サムネイル(ffmpeg 連携))、メタデータブロック(名前・種類・サイズ・作成/更新日時・解像度・色深度)、
外部変更の自動検知(FileSystemWatcher)。

**診断**: `--debug-input` による入力パイプラインのトレースログ(`%TEMP%\zurari-input.log`)。

---

## 参照資産(このリポジトリの外、`C:\Users\user\source\repos\panzoux\`)

- **rwf/** (Rust) — アーキテクチャの本家
- **twf/** (C#) — ロジック移植元(Services/ 配下: ジョブ、検索、アーカイブ)
- **zurari/** (C#) — TUI版 zrr。multi-column UX・Unicode幅・種別判定の移植元
- **win_ctxmenu/** (C++) — IContextMenu ホストの実装例(Phase 4 で移植済み)

---

# 既知の問題 / 要調査

Phase 6 の作業中に見つかったもののうち、**そのフェーズの中で閉じない**もの。細目と計測値は
[phase6-basic-operations.md](phase6-basic-operations.md) の Records にある。

| # | 内容 | 状態 |
|---|---|---|
| 6f-4 | ~~ゴミ箱の列挙が他のシェル COM と同時だと短いリストを返す~~ → **調査の結果、アプリの不具合ではなかった**。原因は「別のテストが実際にファイルをゴミ箱へ捨てていた」こと。詳細と証拠は Phase 6 の Records 6f-4 | `[x]` 解決(2026-09-04) |
| 6f-2 | ~~`JobEngineTests` のキャンセル競合(50MB のコピーが先に終わると `JobCancelled` が来ない)~~ → コピー中の進捗通知の中からキャンセルを送り、先に終わらないようにした | `[x]` 解決(2026-12-24) |
| 7a-1 | 全テスト並列実行時に Runtime テストが1件だけ落ちたことがある(7a.11 の作業中、特定できず。単独では6回連続 green)。6f-2 と並ぶ候補が `LoadPreviewTests.Rapid_successive_previews_only_load_the_one_the_cursor_settles_on`: 最初の `PreviewLoaded` が世代6であることを前提にしているが、ワーカー2本と世代ごとの Task のため、負荷下では前の世代の速いテキスト読みが取消前に届きうる(main の 593194e 由来、7a とは無関係) | `[ ]` 未着手 |
| 6f-3 | ~~テストの `finally` にある無防備な `Directory.Delete`~~ → 共有ヘルパー `TempDirectory` を全テストアセンブリに導入し、89 箇所すべてを置換 | `[x]` 解決(2026-09-04) |
| help | **キーバインドの一覧がどこにも無い。** 「コマンドを足したらキーとヘルプ項目の両方を足す」という規約の後半が未実装で、Ctrl+B / Ctrl+D / Space / Apps は**発見不可能**だった。**ステータスバーの文脈ヒントは 6e.7 で入った**(並べ替え・隠しファイル・ピン留め、並べ替えモード中はその操作)。一覧としてのヘルプ画面は 6e.9 で、判断により後回し | `[~]` 6e.9 |
| 6c-12 | **TBD**: PDF / Office サムネイルの実機確認。ハンドラ(Office・Acrobat・PowerToys 等)が入った機で `.pdf` と `.docx` をプレビューし、ページが出ること・`Thumbs.db` が作られないことを確かめる。開発機にはハンドラが無く実施不可。Phase 6 の記録 6c-12 はこれを以て閉じた | `[ ]` TBD |
| 7e-1 | **空フォルダーが別ドライブへの移動で消える。** `JobEngine` はファイルだけを走査するので、空フォルダー(フォルダー内の空フォルダーも)はコピー先に作られず、移動では元だけが消える。レポートは OK と出る。使い捨てテストで再現(2026-12-24)。同じドライブ内の移動は無関係 | `[ ]` 未着手 |
| R-1 | ~~Phase 6 のコミットが main に一つもマージされていない~~ → 6d 完了時点(6a〜6d/6f/6g、43コミット)を main へ fast-forward | `[x]` 解決(2026-09-05) |

## 見送った案

- **取り出し(eject)専用キー。** 6d.8 で `Ctrl+E` を一度実装したが撤回した。理由は二つ:
  `Ctrl+E` は Explorer の標準ではないので学習が必要で、しかも**取り出しはシェルのコンテキストメニューに
  既にある**(ドライブ行で Apps キー / 右クリック → 取り出し)。専用キーの利点は「速い」という一点だけで、
  そのためにキー空間を一つ使い、ヘルプに一行増やし、Core に `Msg`/`Effect`/`Entry.IsEjectable` を
  抱えることになる。**素早い操作のために再検討する価値はある**ので、キー体系をまとめて決めるとき
  (ステータスバーの文脈ヒント + ヘルプ画面)に他のコマンドと一緒に判断する。
  マウント(`.iso` を Enter で開く)は残っている — こちらはコンテキストメニューの `mount` に対応する
  「開く」操作そのもので、キーではなく既存の動作の自然な拡張だから。

---

# 今後の候補

**棚卸し日**: 2026-07-20(Phase 5 完了直後)/ 動画サムネイルの項は 2026-08-22 更新

フェーズ一覧と各計画へのリンクは冒頭の「[フェーズ一覧](#フェーズ一覧)」を参照。
以下はその判断根拠と、着手前に確定させた事項。

- **PDF / Office の「中身が見える」プレビュー = `IPreviewHandler` のホスティング**(2026-09-12 記録)。
  Explorer のプレビューペインが PDF を出せるのは *サムネイル* ハンドラではなく **プレビューハンドラ**
  (`IPreviewHandler` `{8895b1c6-…}`)のため。この機の `.pdf` に登録されているのは "Microsoft PDF
  Previewer" `{3A84F9C2-…}` のみで、`IThumbnailProvider` は無い — 6c.6 のサムネイル経路で PDF が
  出ないのはこれが理由(phase6 記録 6c-8)。プレビューハンドラは HWND に描画するので画像として
  受け取れず、採用するならペインにその子ウィンドウをホストする方式になる。要調査はフォーカス・IME・
  DPI・ダークテーマの扱い。Phase 6 の範囲外。

## kbddnd 連携(2026-12-03 実装)

`-`(テンキーの `-` も)で、マーク中のファイル(無ければカーソルの1件)を `..\kbddnd`(キーボードで選んだウィンドウへドロップする別 exe)に渡す。
C# への移植ではなく外部プロセスで呼ぶ: kbddnd は DWM プレビュー・部品/位置選択・検索まで持ち、単体で改良が続くため。
- パスは標準入力(`/list:-`、UTF-8 1行1パス)で渡す。コマンドラインの 32,767 文字の上限と引用符の問題を避けるため
- 終了コード 0=送信(件数をステータスバーへ)/ 1=エラー / 2=取り消し(何も出さない)。kbddnd 0.6.0 で入った
- 探す順: exe の隣の `kbddnd\` → exe の隣 → PATH → `~\source\repos\panzoux\kbddnd`。毎回探すので置けば再起動不要
- 辞書: kbddnd 0.7.0(2026-12-03)から `dict\migemo-dict` に UTF-8 版を置く手順になり、cmigemo の結果を UTF-8、
  だめなら CP932 として読む。**UTF-8 版なら zurari_w と同じフォルダで `migemo.dll` と辞書を共用できる。**
  **CP932 版の辞書を zurari_w の隣に置いてはいけない**: zurari_w は同じ場所を UTF-8 として読む。
  `kbddnd\` サブフォルダを最初に探すのは、古い CP932 の構成を分けて置けるようにするため
- 実機確認: 未(このコミット時点)

## dirsizer の取り込み(2026-11-21 検討、未決定)

`..\dirsizer`(NTFS の MFT 直読み / ディレクトリ走査 / USN ジャーナルで更新するインデックスによるフォルダサイズ計算)の
成果を zurari_w に入れる案。現状、フォルダは `SizeBytes: -1` でサイズが出ず(`S S` のサイズ順は実質ファイルだけに効く)、
JobEngine の事前走査は `Directory.GetFileSystemEntries` の逐次再帰で、終わるまで進捗バーが不定表示。

| 段階 | 案 | 使う要素 | 効く所 |
|---|---|---|---|
| 1 | 選択フォルダのサイズ計算(明示操作)。プレビューに合計と子フォルダの大きい順の内訳 / ドライブのプレビュー(6d.7)にルート直下の内訳 | `DirSizer.Fs.Core` の Walker(`FindFirstFileExW` の並列走査、昇格不要、キャンセル・進捗つき) | プレビュー、6d.7、選択サイズ |
| 2 | 列にフォルダサイズを出し、サイズ順ソートをフォルダにも効かせる | 段階1の結果をキャッシュ | 一覧そのもの |
| 3 | JobEngine の事前走査を並列 Walker に置き換え(**先に計測**) | 同上 | 大きなツリーのコピーで合計が決まるまでの時間 |
| 4 | 前回から増えた/減ったフォルダ(掃除向け)、将来はドライブ全体の名前検索 | `dirsizer-index --changes`、インデックスの全名前 | 容量整理、7b の列外への拡張 |

注意点(着手前に決めること):
- **昇格**: MFT・FSCTL・USN は管理者トークンが必要。zurari_w 自体を昇格させると UIPI で非昇格 Explorer からの
  DnD を受け取れなくなる(Phase 4 が壊れる)。段階4は `dirsizer-index.exe` を UAC 付きの別プロセスで呼び JSON を
  受ける形のオプトインになる。段階1〜3は昇格不要の走査だけで完結する。
- **サイズの意味**が Explorer のプロパティと違う: ハードリンクは二重計上、リパースポイントには入らない、
  読めないディレクトリはスキップ、クラウドのプレースホルダは論理サイズ。「論理サイズ」と分かる表示とスキップ件数が要る。
- **規約**: dirsizer の `FsScanner`/`Walker`/`CorePipeline` は LINQ を使い、型は internal、警告水準も違う。
  ProjectReference ではなく Runtime への移植(Walker と Enumerator に限定)になり、コードは二重管理になる。
- **Core**: サイズのキャッシュを AppState のどこに置くか、DirectoryWatcher の変更で祖先方向へ無効化、
  逐次届く結果による列の作り直し(ProjectionCache)の間引き。世代番号はプレビューと同じ仕組みが使える。
- **I/O の取り合い**: ワーカー2本と一覧・プレビュー・サムネイルが競合する。ffmpeg と同様の専用枠にし、
  自動実行はローカル固定ドライブのみ、ネットワーク・リムーバブルは明示操作。
- **インデックスの重さ**: C: でファイル 112 MiB、ピークのワーキングセット 500〜600 MB。常駐ファイラーには
  抱えさせない。dirsizer-index の Server GC は WPF の UI プロセスには合わない。インデックスは権限外の名前も含む。
- **テスト**: 昇格が要る経路は check.ps1 に乗らない。走査の経路は %TEMP% のツリーで検証できる。

流用できる作法: 保存の `.tmp` → flush → rename + 末尾 SHA-256(`UserSettingsStore`・`ThumbnailCache` にも当てはまる)、
独立した集計との突き合わせ(dirsizer の `Compare-Fs.ps1 -Oracle`)。kanban の backlog に段階ごとのカードがある。

## 決定事項(2026-07-20 確認済み)

**アーカイブの実現方式**: 検出方式を採用する。標準では **zip のみ** .NET 標準ライブラリ
(`System.IO.Compression`)で対応し、7z/rar/tar 等はユーザーが 7-Zip を導入していれば使える。
7z.dll は同梱しない。動画サムネイル(ffmpeg)と同じ「あれば使う、無ければ縮退」方式で一貫させる。

**二画面分割は必要**。当初「クリップボード方式(Ctrl+C/V)があるので同時表示は不要では」と考えたが、
これは誤り。multi-column は **1本のパス系統しか表示できない**ため、別ドライブ間(`D:\` と `C:\`)や
無関係な2つのツリーを同時に見ることが原理的にできない。二画面ファイラーの本質はそこにあるので、
Phase 7 で実装する。

**フェーズ順は 6 → 7 → 8 → 9 のまま**。Phase 8(仮想ロケーション基盤)を前倒しする理由は無い:
Phase 7 の検索は zrr 同様「列内の絞り込み・ジャンプ」でありパス表現に触らず、Phase 6 が足す機能
(ソート・隠しファイル等)も Column レベルに閉じるため、後回しによる移行コストの増加は軽微。

## zrr(TUI版)との機能差

zurari_w に未実装のもの。影響度は日常操作への効き方。

| 機能 | zrr | 影響度 | 予定 |
|---|---|---|---|
| ファイルを開く(既定アプリ) | Ctrl+Enter | 大 | Phase 6 |
| 新規フォルダ作成 | Shift+K | 大 | Phase 6 |
| リネーム | あり | 大 | Phase 6 |
| **ドライブのプレビュー** | あり | 大 | Phase 6d.7(未着手) |
| プレビュー on/off トグル | Shift+V | 中 | 実装済み(Ctrl+Shift+V、2026-12-23) |
| カーソルメモリ(ディレクトリ毎に選択位置を記憶) | あり | 中 | Phase 6 |
| リンク/ジャンクションの判別・リンク先表示・**循環防止** | あり | 中 | Phase 6 |
| 拡張子ミスマッチ警告 | あり | 小 | Phase 6 |
| 音声/実行ファイル/PDF のメタ表示 | あり | 小 | Phase 6 |
| 二画面分割 | Ctrl+W / Tab | 大 | Phase 7 |
| インクリメンタル検索 + migemo | あり | 大 | Phase 7 |
| Leap ナビゲーション | F3 | 中 | Phase 7 |
| ブックマーク + 履歴ジャンプ | b / Shift+B | 中 | Phase 7 |
| 操作ログ | Shift+L | 小 | Phase 7 |
| アーカイブ内容のプレビュー | あり | 中 | Phase 9 |

**GUI 固有で欲しいもの**(zrr には無いが一般的なファイラーの必須機能):
パス直接入力(アドレスバー)、ソート順変更(名前/サイズ/日時/拡張子・昇降)、隠しファイル表示切替、
ステータスバー拡充(選択サイズ・空き容量)、キーヒント/ヘルプ表示、戻る/進む履歴、
キーバインドのカスタマイズ、ウィンドウ位置の永続化。

## 動画サムネイルの現況(2026-08-22 更新)

別セッション「MP4 サムネイル生成ツール動作確認」で方針が確定し、**一部はコミット済み**(`b561d45`)。

**確定した方針 = zrr 方式**: 依存を **ffmpeg 一本**に絞り、指定時刻のフレームを画像として抽出して
**サムネイルキャッシュへ保存**する構成を基本とする。ffmpegthumbnailer は不採用
(Windows の Unicode パス対応を持つ有力な fork が無く、ffmpeg 本体と重複した対応を抱える
合理性が低いため)。ffmpeg の Windows CLI は `GetCommandLineW` / `CommandLineToArgvW` を使うので
日本語パスをそのまま扱える。

| 項目 | 状態 |
|---|---|
| ffmpeg 一本化(ffmpegthumbnailer 廃止) | `[x]` コミット済み (`b561d45`) |
| 失敗理由の表示(`ThumbnailOutcome` で理由を返す) | `[x]` コミット済み (`b561d45`) |
| タイムアウト見直し(4秒 → 20秒、4秒間隔のポーリング) | `[x]` コミット済み (`b561d45`) |
| **ffmpeg の非同期起動**(現在は同期ブロッキング) | `[x]` 6c.1/6c.2 — 専用スロット + キャンセルでプロセスを kill |
| **サムネイルキャッシュ**(現在は毎回再生成) | `[x]` 6c.4 |
| Explorer のサムネイルを ffmpeg より先に(`Thumbs.db` を作らない) | `[x]` 6c.5 |
| シェル呼び出しを専用 STA スレッドへ(1件ずつ・最新優先・1.5秒バジェット・失敗も記憶) | `[x]` 6c.7 |
| ffmpeg と Explorer サムネイルの速度実測(2026-09-12、実ファイル 6本 849MB〜1.4GB) | ffmpeg が 6/6 で速い(205-624ms 対 282-722ms)。「外部ツール無しの方が安い」という 6c.5 の前提は崩れ、**ffmpeg 優先・シェルはフォールバック**に変更(記録 6c-10)|
| PDF / Office 文書のサムネイル | `[x]` 6c.6 — ただしハンドラ(Office・PDF リーダー等)が入っている環境のみ。この開発機には無く未実見 |
| 動画メタ(再生時間・解像度)の自前パース | `[ ]` 未着手(zrr は MP4 box を直接読む)。6c.6 でサムネイルの寸法を解像度として出すのをやめたため、解像度欄は現在空 |

**動作確認の結果**: `where.exe ffmpeg` による検出 OK、正常な動画で PNG サムネイル生成に成功。
「動作しない」と報告された `.mp4` は `moov atom not found`(MP4 のインデックス欠落 = ファイル自体の
破損)で、ffmpeg 側が正しく拒否していた。失敗理由が UI に出ない問題は上表のとおり対応済み。

## 検証済みの事実(2026-07-20)

**WPF は自己完結ビルドを 68MB より小さくできない**。`PublishTrimmed` は WPF 非対応
(`error NETSDK1168`)、NativeAOT も非対応。framework-dependent なら 419KB。
詳細と実測値は [build.txt](../build.txt) を参照。
