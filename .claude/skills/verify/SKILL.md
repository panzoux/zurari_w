---
name: verify
description: Use when a change in zurari_w touches the UI, keys, mouse, drag and drop, preview, panes or tabs and must be confirmed in the real app, before calling a UI fix done, or when asked to 実機確認 / 動作確認 / スクリーンショットで確認 / 過去のバグが再発していないか.
---

# verify: 実機で動かして確かめる

本物の Zurari.App を起動し、キーとマウスで操作し、自動照合とスクリーンショットで確かめる。
ユーザーが過去に報告した UI バグは、全部 [reported-bugs.md](reported-bugs.md) に確認項目として入っている。

`check.ps1` の代わりではない。UI の変更は両方を通す。

## 手順

```powershell
pwsh -NoProfile -File .claude/skills/verify/drive.ps1 start -Build
pwsh -NoProfile -File .claude/skills/verify/drive.ps1 check N1 N2 N3
pwsh -NoProfile -File .claude/skills/verify/drive.ps1 do 'goto a' 'click @memo.txt' 'is memo.txt blue' 'shot after-click'
pwsh -NoProfile -File .claude/skills/verify/drive.ps1 stop
```

1. `start -Build`。Debug をビルドし、作り物のフォルダを開いて起動する。
2. 今回の変更そのものを `do` で操作して撮る。
3. 下の表から関係する項目を `check` で流す。大きな変更とリリース前は全部。
4. **出力された `shot` の PNG を Read で開き、`見る:` の点を1つずつ判断する。** `PASS` は照合した点だけの合格で、`見る:` は含まない。
5. `stop`。
6. 報告する: 流した ID、FAIL、画像で見た結果、流していない手動項目(X)は「未確認」。

不合格なら画像と `do 'log 40'` を見て、アプリの不具合か手順の不具合かを切り分けてから報告する。

| 変えた所 | 流す項目 |
|---|---|
| 移動・クリック・列の横スクロール | N、S1 |
| マーク・矩形選択 | M |
| ドラッグ＆ドロップ | D、M(押し始めの判定を共有) |
| コピー・移動・削除・作業パネル | J |
| 上下の分割 | S、T |
| プレビュー | P、N12、N13 |
| ドライブ列・お気に入り・ゴミ箱 | V、P5 |
| キー割り当て・モード・メッセージ | K、N |
| タブ・一覧 | T、S8 |

`check` は ID か1文字の組を取る(`check J3 J4`、`check M`)。1項目 3〜15 秒。組ごとに分けて呼ぶ。
画面とキーボードは1つなので、並列には流せない。

## 始める前に

- マウスとキーボードを使う。ユーザーが操作していると `not in the foreground` で止まる(何も送られない)。間をおいてやり直す。
- クリップボードは上書きされる。
- J は作り物のファイルを完全に削除し、P5 は1つを**本物のごみ箱**へ送る。ごみ箱は空にしない。
- 撮った画像にはユーザーのフォルダ名が写る。外へ送らない。
- 操作するのは `%TEMP%\zurari-verify\work` の中だけ。`goto` の相対パスはここから。`..` や絶対パスで外へ出てファイル操作をしない。
- 設定・お気に入り・ログは隔離してある(`%TEMP%\zurari-verify\profile`、`tmp`)。ユーザーの設定は変わらない。

## 操作 (`do`)

| 書き方 | 動き |
|---|---|
| `key ctrl+x` / `key down*5 enter` | キー。`*n` は回数、空白で続けて押す |
| `text abc` | 文字を打つ |
| `goto jobs\1\src` | Ctrl+L で移動(`.` は work) |
| `click` `dclick` `rclick` `mclick` `ctrlclick` `<点>` | クリック |
| `band <点> <点> [画像名\|-] [ms]` | すぐ動かす = 矩形選択。画像は離す前に撮る |
| `drag <点> <点> [画像名\|-] [ms]` | 450 ms 押してから動かす = ファイルのドラッグ |
| `down <点>` `move <点>` `up` | ドラッグの途中を確かめる |
| `keydown ctrl` `keyup ctrl` / `hold down 1500` | 押したまま / 押しっぱなし |
| `wheel <点> -3` | ホイール |
| `drag-preview -60 [画像名]` `drag-scrollbar @行 200` | 仕切り・スクロールバー |
| `panes 1\|2` `show-hidden 0\|1` | その状態でなければ切り替える |
| `wait ms` / `restart` | 待つ / 設定を残して起動し直す |
| `touch` `remove` `bigfile <path> <MB>` `video <path>` | アプリの外でファイルを作る・消す |

点: `@行の名前`、`@名前#2`(2つ目)、`@名前+dx,dy`、`=ボタンの名前`、`x,y`(画像の座標)。

## 照合と記録

| 書き方 | 合格の条件 |
|---|---|
| `is 行 blue\|grey\|mark\|plain\|chosen` | 行の色。blue=カーソル、grey=弱いカーソル、chosen=選択(カーソル行を含む) |
| `row 名前` `norow 名前` | 画面に見えている / いない(`#2` 可) |
| `says 正規表現` `silent 正規表現` | 画面の文字にある / ない |
| `exists` `missing` `has-dir` `same a b` `differ a b` | ファイルの結果 |
| `order a b` `nomarks` `moves n` `lastmode Normal` `title 正規表現` | 並び・マーク・進み・モード・題名 |

`shot 名前` は窓だけを撮る。メニューやダイアログなど別の窓は `screen 名前`。
`rows` `texts` `files 場所` `log 40` は、いまの様子を文字で出す。

## よくある失敗

| 症状 | 原因 |
|---|---|
| `band` のつもりがファイルのドラッグになる | 300 ms 以上押すとドラッグ。`down`+`move` ではなく `band` を使う |
| `No row '@x'` | 画面外か別の場所。`rows` で確かめる |
| `A message box is open` | 削除の確認が出たまま。`key y` か `key n` |
| `Delete refused` | カーソルが work の外。意図どおり止まっている |
| `Already running` | 前回の `stop` 忘れ |

## ユーザーが新しい UI バグを報告したら

直す前に `reported-bugs.md` へ項目を足し、`check` で FAIL することを見る。直したあと PASS にする。
自動で再現できないものは X の表へ入れる。
