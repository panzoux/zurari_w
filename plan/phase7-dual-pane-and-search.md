# Phase 7 — 二画面分割 + 検索・ジャンプ系(要約)

**状態**: `[~]` 7a 完了(ブランチ `phase7a-screen-split`、手動確認済み 2026-11-19)。7b 完了(ブランチ `phase7b-search-leap`、手動確認済み 2026-11-20、v0.7.0)。7c 完了(ブランチ `main`、手動確認済み 2026-12-05)。7d 完了(rwf の Operation Report 方式、取り消しは 7e に分離。手動確認済み 2026-12-24、v0.7.1)
**前提**: Phase 6 完了
**位置づけ**: [roadmap.md](roadmap.md) の Phase 7
**設計**: [2026-09-19-phase7-dual-pane-and-search-design.md](../docs/superpowers/specs/2026-09-19-phase7-dual-pane-and-search-design.md)

このファイルは要約。**サブフェーズごとに計画ファイルを分け**、タスク・Status 表・Records はそちらに置く。

---

## 目的

zrr(TUI版)の操作体験の核 — 二画面分割と、キーボードでの高速な絞り込み・ジャンプ — を GUI に持ち込む。
挙動は原則 zrr に倣い(ユーザーが数週間実使用して評価済み)、変える箇所は設計書に理由付きで明示する。

## サブフェーズ

| | 内容 | 状態 | 計画 |
|---|---|---|---|
| **7a** | **画面分割**: 前段 `Pane` 抽出(`ColumnRef(PaneId, Index)`、見た目の変化なし)→ 後段 分割 UI(Ctrl+W / Tab / Shift+O / `o` / `c`・`m`、ペインごとのプレビューと並べ替え、分割の永続化) | `[x]` 完了 | [phase7a-screen-split.md](phase7a-screen-split.md) |
| **7b** | **インクリメンタル検索 / Leap**: 共通マッチャ(AND セグメント・regex は NonBacktracking)、migemo(cmigemo → 内蔵 rustmigemo 移植 + BSD 辞書)、`/` 検索、Leap(F3) | `[x]` | [phase7b-search-leap.md](phase7b-search-leap.md) |
| 7c | ジャンプ一覧: 履歴、ブックマーク(= 既存のピン)、`ListPicker`、アドレスバー(Ctrl+L)、非分割時の `c`/`m` 宛先ピッカー | `[x]` | [phase7c-jump-lists.md](phase7c-jump-lists.md) |
| 7d | 操作レポート(Shift+L): rwf 7.6 の Operation Report 方式。操作ごとのレポート(行ごとに結果と取り消し可否)、専用ウィンドウ、operations.log | `[~]` 実機確認待ち | [phase7d-operation-log.md](phase7d-operation-log.md) |
| 7e | 取り消し / やり直し: 新しい操作から順に、行を選んで(Space / `a` 全選択)、事前検証してジョブとして実行 | `[~]` 実装済み・実機確認待ち | [phase7e-undo-redo.md](phase7e-undo-redo.md) |

## 主な決定(詳細と理由は設計書)

- 分割は上下。プレビューも並べ替え・隠しファイル設定も**ペインごと**。
- 共有するもの: ジョブ、カーソルメモリ、履歴、migemo、通知、リネーム・並べ替えモード(作用はフォーカスペイン)。
- 永続化は分割の開閉・比率・位置ごとの表示設定まで。場所は復元しない。
- Leap のフィルタは `Column.Derive` の入力。スペース区切りの AND 検索。**Leap 中はプレビューを空にする**
  (zrr で「別ファイルのプレビューが残る」のが紛らわしかったため)。
- ブックマークは既存のピンを使い、別概念を作らない。

## やらないこと

- 検索結果を仮想ディレクトリの列として開く(Phase 8 の基盤の上で後日)。
- 分割方向の切り替え、各ペインの最後の場所の復元、zrr の Shift+Y(列幅の複製)。

## 検証

- 各サブフェーズ: 計画の項目を満たし `scripts/check.ps1` green。
- 手動: 二画面での相互コピー/移動、CJK ファイル名の migemo 検索、Leap の AND 検索とプレビュー消去。
