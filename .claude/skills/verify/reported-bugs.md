# 報告済み UI バグの確認項目

ユーザーが実機で見つけて報告したものを、1件1項目で並べたもの。日付は報告日。
`手順:` の行は `drive.ps1 check <ID>` がそのまま実行する(書式は SKILL.md)。
`PASS/FAIL` は自動照合、`見る:` はスクリーンショットを開いて判断する点。

## N: 移動とクリック

### N1 シングルクリックでフォルダに入る (2026-07-15)
- 手順: `panes 1` `goto .` `click @1fol` `is 1fol blue` `row tr`

### N2 カーソル行のコントラストとフォルダの右向き三角 (2026-07-15)
- 手順: `goto .` `click @a` `is a blue` `shot N2`
- 見る: カーソル行の文字が黒。フォルダ行の右端だけに `›` がある

### N3 クリックした行と右の列が食い違う (2026-07-18)
- 手順: `goto .` `click @1fol_2` `row second.txt` `norow tr` `click @1fol` `row tr` `norow second.txt` `click @1fol_2` `row second.txt` `norow tr`
- 原因はタッチパッドの物理ボタンが離しイベントを落とすこと。物理ボタンでの確認は手動項目 X1

### N4 長押しクリックでフォーカスが右の列に移る (2026-07-18)
- 手順: `goto .` `down @1fol_2` `wait 600` `up` `is 1fol_2 blue` `row second.txt`

### N5 ← と Backspace で親へ戻らない (2026-07-22)
- 手順: `goto 1fol\tr` `is t.txt blue` `key left` `is tr blue` `key back` `is 1fol blue`

### N6 画面の端で ↓ / ↑ を押してもスクロールしない (2026-07-22)
- 手順: `goto many` `key down*60` `row f061.txt` `is f061.txt blue` `key up*60` `row f001.txt` `is f001.txt blue`

### N7 子を持つ行で次の列が出ない (2026-09-02)
- 手順: `goto .` `click @a` `row memo.txt` `key down` `is b blue` `row sub` `key left*12` `key home` `key down` `shot N7`
- 見る: お気に入りやドライブの行でも、右に中身の列が出ている

### N8 フォルダからファイルへ移ると横スクロール位置が変わる (2026-09-12)
- 手順: `goto deep\l1\l2\l3` `click @l4` `wait 400` `shot N8a` `click @file4.txt` `wait 400` `shot N8b`
- 見る: N8a と N8b で列の横位置が同じ。N8b の右端は空白でよい

### N9 フォルダに乗ったとき右の列が画面の外に出たまま (2026-09-12)
- 手順: `goto deep\l1\l2\l3\l4` `is l5 blue` `wait 400` `shot N9`
- 見る: `l5` の中身の列(空)が右端に見えている

### N10 シングルクリックでファイルが開く (2026-11-20)
- 手順: `goto .` `click @run-me.cmd` `wait 1200` `missing opened.log` `dclick @run-me.cmd` `wait 1500` `exists opened.log`

### N11 パス欄にフォーカスが移ると、ファイルをクリックしても戻らない (2026-12-24)
- 手順: `goto a` `key ctrl+l` `click @memo.txt` `is memo.txt blue` `key down` `is only-a.txt blue`

### N12 プレビューの幅を変えたあとキーが効かない (2026-07-20)
- 手順: `goto a` `click @memo.txt` `drag-preview -60` `key down` `is only-a.txt blue` `drag-preview 60`

### N13 プレビューが重くカーソル移動が遅い (2026-07-19, 2026-08-29)
- 手順: `goto many` `hold down 1500` `wait 300` `moves 25`
- `moves 25` は、押しっぱなしの間にカーソルが25行以上進んだことを照合する

## M: マークと矩形選択

### M1 マークは行の背景色で示す。青い太字にしない (2026-07-17)
- 手順: `goto 256` `ctrlclick @23` `ctrlclick @25` `is 23 mark` `shot M1`
- 見る: マーク行の文字は通常の黒

### M2 複数選択のあと1つをクリックしても解除されない (2026-07-17)
- 手順: `goto 256` `ctrlclick @23` `ctrlclick @25` `click @27` `is 23 plain` `is 25 plain` `is 27 blue`

### M3 矩形選択で最下行が入らない・開始位置がずれる (2026-07-18)
- 手順: `goto 256` `key esc` `band @28 @26 M3` `is 26 chosen` `is 27 chosen` `is 28 chosen` `is 25 plain`

### M4 下の空欄から始めた矩形選択が残らない (2026-07-18)
- 手順: `goto 256` `key esc` `band @28+0,40 @26` `is 26 chosen` `is 27 chosen` `is 28 chosen`

### M5 選択範囲の最後の行だけ灰色になる (2026-07-18)
- 手順: `goto 256` `key esc` `band @23 @26` `is 23 chosen` `is 24 chosen` `is 25 chosen` `is 26 chosen`

### M6 マーク済みの行から矩形選択を始められない・古いマークが残って見える (2026-07-18)
- 手順: `goto 256` `key esc` `band @22 @25` `is 22 chosen` `band @24 @27 M6` `is 22 plain` `is 23 plain` `is 24 chosen` `is 27 chosen`
- 見る: ドラッグ中(M6)に 22・23 の色がもう消えている

### M7 Ctrl+ドラッグで選択を足せない (2026-07-18)
- 手順: `goto 256` `key esc` `ctrlclick @22` `keydown ctrl` `band @28+0,40 @27` `keyup ctrl` `is 22 chosen` `is 27 chosen` `is 28 chosen` `is 25 plain`

### M8 矩形ドラッグ中に自動スクロールしない・途中経過が見えない (2026-07-17)
- 手順: `goto many` `key esc` `key home` `band @f003.txt @f010.txt M8a` `band @f003.txt 200,740 M8b 1500` `key esc`
- 見る: M8a で範囲の行に色が付いている。M8b で一覧が下へ送られている

### M9 スクロールバーの上から矩形選択が始まる (2026-07-19)
- 手順: `goto many` `key esc` `key home` `drag-scrollbar @f003.txt 200` `shot M9` `norow f001.txt` `nomarks`

## D: ドラッグ＆ドロップ

### D1 同じ列に落とすとエラーが出る (2026-07-16)
- 手順: `goto jobs\1\src` `drag @one.txt @two.txt` `wait 500` `screen D1` `exists jobs\1\src\one.txt` `silent 同じ`
- 見る: エラーのダイアログが出ていない

### D2 同じ列のフォルダに落とすと移動する (2026-07-16)
- 手順: `goto jobs\1\src` `drag @one.txt @box D2` `wait 900` `exists jobs\1\src\box\one.txt` `missing jobs\1\src\one.txt`

### D3 ドラッグ中に右の列が消える (2026-07-16)
- 手順: `goto jobs\2` `click @src` `row one.txt` `down @src` `wait 450` `move @dst` `row one.txt` `shot D3` `move @src` `up`

### D4 落とし先のフォルダが色で分からない (2026-07-18)
- 手順: `goto jobs\2\src` `down @one.txt` `wait 450` `move @box` `is box blue` `shot D4` `move @one.txt` `up`

### D5 移動元の列が更新されずファイルが残って見える (2026-07-16)
- 手順: `goto jobs\2\src` `drag @two.txt @dst` `wait 1200` `exists jobs\2\dst\two.txt` `missing jobs\2\src\two.txt` `norow two.txt`

## J: コピー・移動・削除

### J1 完了しても進捗バーが残る・列が更新されない (2026-07-19)
- 手順: `goto jobs\3\src` `click @one.txt` `key ctrl+c` `goto jobs\3\dst` `key ctrl+v` `wait 1500` `row one.txt` `exists jobs\3\dst\one.txt` `silent ^中止$` `shot J1`
- 見る: 作業パネルに進捗バーが残っていない

### J2 切り取りが薄く表示されない・移動後に列が更新されない (2026-07-19)
- 手順: `goto jobs\3\src` `click @two.txt` `key ctrl+x` `key up` `shot J2` `goto jobs\3\dst` `key ctrl+v` `wait 1500` `row two.txt` `missing jobs\3\src\two.txt` `goto jobs\3\src` `norow two.txt`
- 見る: J2 で two.txt の行が薄い

### J3 同名ファイルがあると何もせず完了になる (2026-07-19)
- 手順: `goto jobs\4\src` `click @memo.txt` `key ctrl+c` `goto jobs\4\dst` `key ctrl+v` `wait 1200` `says 同名` `says 改名` `says 新しければ` `shot J3` `key o` `wait 900` `silent 同名` `same jobs\4\src\memo.txt jobs\4\dst\memo.txt`
- 見る: 両方の日時・サイズ・フォルダが読める。下線付きの文字キーがある

### J4 同名の確認でキャンセルしても閉じない・積み重なる (2026-12-06)
- 手順: `goto jobs\5\src` `click @memo.txt` `key ctrl+c` `goto jobs\5\dst` `key ctrl+v` `wait 1200` `says 同名` `key c` `wait 700` `silent 同名` `silent 閉じる` `differ jobs\5\src\memo.txt jobs\5\dst\memo.txt`

### J5 同名の確認で改名できない (2026-12-06)
- 手順: `goto jobs\5\src` `click @memo.txt` `key ctrl+c` `goto jobs\5\dst` `key ctrl+v` `wait 1200` `key r` `wait 300` `key ctrl+a` `text one.txt` `shot J5a` `key enter` `wait 600` `key esc*2` `goto jobs\6\src` `click @memo.txt` `key ctrl+c` `goto jobs\6\dst` `key ctrl+v` `wait 1200` `key r` `wait 300` `key ctrl+a` `text renamed.txt` `key enter` `wait 900` `exists jobs\6\dst\renamed.txt` `differ jobs\6\src\memo.txt jobs\6\dst\memo.txt`

### J6 確認中に後ろの画面を操作できてしまう (2026-12-06)
- 手順: `goto jobs\7\src` `click @memo.txt` `key ctrl+c` `goto jobs\7\dst` `key ctrl+v` `wait 1200` `says 同名` `key down` `key del` `wait 500` `exists jobs\7\dst\memo.txt` `says 同名` `key esc` `wait 500` `silent 同名`

### J7 中止が効かない・書きかけのファイルが残る (2026-07-19)
- 手順: `bigfile jobs\8\src\big.bin 1500` `goto jobs\8\src` `click @big.bin` `key ctrl+c` `goto jobs\8\dst` `key ctrl+v` `wait 250` `click =中止` `wait 1200` `missing jobs\8\dst\big.bin` `shot J7` `remove jobs\8\src\big.bin`

### J8 作業ログが上に伸びる・何をコピーしたか出ない (2026-12-06)
- 手順: `goto jobs\9\src` `ctrlclick @one.txt` `ctrlclick @two.txt` `key ctrl+c` `goto jobs\9\dst` `key ctrl+v` `wait 1500` `says one\.txt` `says two\.txt` `shot J8`
- 見る: 1件ずつの行のあとに件数のまとめ。新しいものが一番下

### J9 Shift+Delete で完全に削除する (2026-07-19)
- 手順: `goto jobs\13\src` `click @two.txt` `key shift+del` `wait 500` `screen J9` `key y` `wait 900` `missing jobs\13\src\two.txt` `norow two.txt`

### J10 外で変わったファイルが列に出ない・更新キーがない (2026-07-19)
- 手順: `goto a` `touch a\outside.txt` `row outside.txt` `remove a\outside.txt` `norow outside.txt` `key f5` `wait 500` `row memo.txt`

### J11 フォルダを作れない (2026-12-12)
- 手順: `goto .` `click @empty` `key shift+k` `wait 900` `shot J11` `key esc` `has-dir empty`
- 見る: カーソルのあったフォルダの中に作られ、カーソルがそこに乗っている(名前は F2 で付ける)

## S: 上下の分割

### S1 分割すると下のペインに親やドライブがない (2026-12-06)
- 手順: `panes 1` `goto a` `panes 2` `wait 500` `row data.bin#2` `shot S1`
- 見る: 下のペインにも親の列が並び、カーソルのある列が見えている
- 2026-12-26 の時点では FAIL する(未修正のバグ)。深いパスで分割すると、下のペインがドライブ列まで戻って表示され、カーソルの列が右の画面外にある。`key tab` で下に移ると見える

### S2 c だけコピーが効かない (2026-11-19)
- 手順: `panes 1` `goto jobs\10\src` `panes 2` `key tab` `goto jobs\10\dst` `key tab` `click @one.txt` `key c` `wait 1200` `exists jobs\10\dst\one.txt` `exists jobs\10\src\one.txt` `click @two.txt` `key m` `wait 1200` `exists jobs\10\dst\two.txt` `missing jobs\10\src\two.txt`

### S3 移動なのに「コピー元が」と出る (2026-12-06)
- 手順: `panes 1` `goto jobs\11\src` `click @one.txt` `panes 2` `key m` `wait 700` `says 移動[先元]` `silent コピー[先元]` `shot S3`

### S4 相手のカーソルがフォルダの上なら、そこを宛先にする (2026-12-12)
- 手順: `panes 1` `goto jobs\12` `click @src` `panes 2` `key tab` `click @dst#2` `key tab` `goto jobs\12\src` `click @one.txt` `key c` `wait 1200` `exists jobs\12\dst\one.txt`

### S5 相手のカーソルがドライブ列にあると青枠が出ない (2026-12-23)
- 手順: `panes 1` `goto a` `panes 2` `key tab` `key left*12` `key end` `key up*3` `key tab` `wait 300` `shot S5`
- 見る: 下のペインのドライブ行に青枠。送れない場所(見出し・ゴミ箱)は枠なしでよい

### S6 プレビューの幅が片方だけ変わる (2026-12-23)
- 手順: `panes 1` `goto a` `panes 2` `drag-preview -80 S6` `drag-preview 80`
- 見る: ボタンを離す前(S6)に、上下のプレビューが同じ幅

### S7 上下のペインの間が空いているだけ (2026-12-23)
- 手順: `panes 1` `goto a` `click @memo.txt` `panes 2` `key tab` `goto b` `shot S7`
- 見る: 間に上のペインのパス、一番下に下のペインのパス。クリックで編集できる

### S8 分割中の Shift+L の一覧がメイン画面と違う色・操作 (2026-12-05, 2026-12-06)
- 手順: `panes 1` `goto jobs\13\src` `click @one.txt` `key ctrl+c` `goto jobs\13\dst` `key ctrl+v` `wait 1200` `key shift+l` `wait 500` `shot S8a` `key left` `wait 200` `shot S8b` `key esc`
- 見る: Shift+L で開く。フォーカスのある列のカーソルが淡い青、もう一方は灰色。青い枠はなし。最下行にキーの説明。←→ で列、↑↓ で行

## P: プレビュー

### P1 バイナリが HEX で出ない・見出しがない (2026-07-19)
- 手順: `panes 1` `goto a` `click @data.bin` `wait 700` `shot P1`
- 見る: `+0 +1 … +F` の見出しとアドレスがある

### P2 ファイル名・日付・サイズ・解像度が出ない (2026-07-19)
- 手順: `goto a` `click @pic.png` `wait 700` `says 64` `shot P2`
- 見る: 画像、ファイル名の全体、更新・作成日時、サイズ、解像度、色数

### P3 動画が「ツールなし」やバイナリ表示になる (2026-08-22)
- 手順: `video a\clip.mp4` `goto a` `click @clip.mp4` `wait 4000` `silent ffmpegthumbnailer` `silent ツールなし` `shot P3`
- 見る: 動画のコマが出ている(ffmpeg が無い PC では SKIP)

### P4 Leap 中に別のファイルのプレビューが残る (2026-09-19)
- 手順: `goto a` `click @memo.txt` `wait 500` `key f3` `text pic` `wait 500` `silent memo in a` `shot P4` `key esc`
- 見る: プレビューが空

### P5 ゴミ箱の中身がどれか分からない (2026-08-30)
- 手順: `goto jobs\14\src` `click @one.txt` `key del` `wait 500` `key y` `wait 1500` `missing jobs\14\src\one.txt` `key left*12` `key end` `wait 1200` `key right` `wait 600` `key /` `text one.txt` `wait 500` `key enter` `wait 1200` `says jobs.14.src` `shot P5` `key esc` `key left`
- 見る: プレビューに元のパスと名前。長いものは途中が省略される。アイコンがドライブ・ゴミ箱のもの

### P6 プレビューの表示・非表示 (2026-12-23)
- 手順: `goto a` `click @memo.txt` `wait 500` `key ctrl+shift+v` `shot P6` `key ctrl+shift+v`
- 見る: P6 でプレビューの枠がない

## V: ドライブ列

### V1 見出しがない・カーソルが乗らず畳めない (2026-08-30)
- 手順: `goto .` `key left*12` `key home` `row お気に入り` `row ドライブ` `shot V1a` `key space` `wait 300` `shot V1b` `norow ドキュメント` `key space` `wait 300`
- 見る: V1a で見出しにカーソルがある。V1b でその節だけ畳まれている

### V2 Ctrl+B でお気に入りに入らない (2026-08-30)
- 手順: `goto .` `click @1fol_2` `key ctrl+b` `wait 700` `key left*12` `row 1fol_2` `shot V2`

### V3 お気に入りと折りたたみが次の起動で戻らない (2026-08-30)
- 手順: `goto .` `key left*12` `key home` `key space` `wait 500` `restart` `key home` `wait 300` `shot V3` `norow 1fol_2` `key space` `wait 300` `row 1fol_2`
- V2 の続き。V2 のあとに実行する

### V4 ドライブのアイコンがフォルダになる・種類の名前が出ない (2026-08-30, 2026-09-04)
- 手順: `goto .` `key left*12` `key home` `wait 500` `shot V4`
- 見る: ドライブ・ゴミ箱のアイコン。`ローカル ディスク (C:)` のように種類かラベルが付く。ディスクのない光学ドライブも種類が出る

### V5 ゴミ箱でコンテキストメニューが出ない (2026-08-30)
- 手順: `goto .` `key left*12` `key end` `key apps` `wait 900` `screen V5` `key esc`
- 見る: 「ゴミ箱を空にする」を含むメニュー。**項目は選ばない**

### V6 見出しへのドロップでお気に入りに入らない (2026-08-30)
- 手順: `goto .` `key left*12` `shot V6`
- 列が画面に並ばない深さではドラッグできない。広い画面で手動(X4)

### V7 タイトルバーにパスを出さない (2026-09-04)
- 手順: `goto a` `title ^zurari for Windows [0-9.]+$`

## K: キー・並べ替え・メッセージ

### K1 並べ替えが効かない (2026-09-13)
- 手順: `goto a` `key s` `key n` `wait 300` `key s` `key shift+n` `wait 400` `order only-a.txt memo.txt` `key s` `key n` `wait 400` `order memo.txt only-a.txt`

### K2 並べ替えのキーを押してもモードが終わらない (2026-09-18)
- 手順: `goto a` `click @memo.txt` `key s` `key n` `key o` `wait 300` `lastmode Normal`

### K3 AppData などの隠しフォルダが見えない (2026-09-18)
- 手順: `goto .` `show-hidden 0` `norow hidden-dir` `key ctrl+shift+.` `wait 400` `row hidden-dir` `key ctrl+shift+.` `wait 400` `norow hidden-dir`

### K4 Ctrl+L の c: が思わぬ場所へ飛ぶ・~ が使えない (2026-12-05)
- 手順: `key ctrl+l` `key ctrl+a` `text c:` `key enter` `wait 900` `row Windows` `row Users` `key ctrl+l` `key ctrl+a` `text ~` `key enter` `wait 900` `row AppData` `shot K4`
- 見る: `c:` は C ドライブの直下、`~` はユーザーフォルダ

### K5 メッセージが目立たない・キーを押しても消えない (2026-12-05)
- 手順: `goto a` `key ctrl+l` `key ctrl+a` `text C:\no-such-folder-zv` `key enter` `wait 700` `says no-such-folder-zv` `shot K5` `key down` `wait 300` `silent no-such-folder-zv`
- 見る: 赤い文字で、パス欄とステータスバーの間にある

## T: タブ

### T1 Ctrl+Shift+T でタブ一覧を開閉する (2026-12-24)
- 手順: `panes 1` `goto a` `key ctrl+t` `goto b` `key ctrl+shift+t` `wait 400` `row 1  a` `shot T1` `key ctrl+shift+t` `wait 300` `norow 1  a` `key ctrl+f4`
- 見る: T1 の一覧にタブが2つ並ぶ

### T2 タブ一覧の色が逆 (2026-12-24)
- 手順: `panes 1` `goto a` `key ctrl+t` `goto b` `key ctrl+shift+t` `wait 400` `key up` `wait 300` `is 1  a blue` `is 2  b grey` `shot T2` `key esc` `key ctrl+f4`
- 見る: 選択している行が青、今いるタブが灰色

### T3 タブ一覧はクリック1回で移動する (2026-12-24)
- 手順: `panes 1` `goto a` `key ctrl+t` `goto b` `key ctrl+shift+t` `wait 400` `click @1  a` `wait 600` `norow 1  a` `row data.bin` `shot T3` `key ctrl+f4`
- 見る: 一覧が閉じ、クリックしたタブに替わっている

## X: 手で確かめる項目

自動では再現できない。関係する変更をしたときは、報告に「未確認」と書いてユーザーに頼む。

| ID | 報告 | 確かめ方 |
|---|---|---|
| X1 | 2026-07-18 タッチパッドの物理ボタンで、行は選ばれるのに右の列が変わらない | 物理ボタンでフォルダを10回ほど交互にクリック。ログに `synthesizing release` が出ても、右の列が毎回変わればよい |
| X2 | 2026-07-19 Explorer へ切り取り→貼り付けしたあと列が更新されない | Ctrl+X → Explorer で貼り付け → F5 なしで列から消える(J10 は同じ監視を別の方法で確かめる) |
| X3 | 2026-07-16 Explorer との相互のドラッグ＆ドロップ | 両方向に1件ずつ |
| X4 | 2026-08-30 お気に入りの見出しへのドロップ | 浅い階層のフォルダを見出しに落とす |
| X5 | 2026-09-18 プレビューのタイムアウトと再試行のリンク | 遅いドライブの動画。リンクで 10 → 20 → 30 秒、3回であきらめる |
| X6 | 2026-08-29, 2026-09-02 空の光学ドライブにカーソルが乗る・種類が出る | 光学ドライブのある PC で |
| X7 | 2026-08-30 節の見出しにマウスを乗せたときだけ「非表示」が出る | マウスを見出しに乗せ、押して畳む |
| X8 | 2026-12-24 日本語変換を Enter で確定するとタブが切り替わる | Ctrl+Shift+T の一覧で「かんじ」を変換して Enter。一覧が開いたまま文字が確定すればよい。検索・パス欄・改名でも同じ。`drive.ps1` で起動した環境では、かなが打った瞬間に確定して変換にならないので、普段の起動で確かめる |

不具合ではなかった報告: 2026-11-19「ゴミ箱アイコンへのドラッグで完全に消える」は、USB ドライブにゴミ箱が無いため(Explorer も同じ)。
