---
id: 28
title: 'kbddnd 連携: マークしたファイルをキーで別ウィンドウへ送る'
status: in-progress
priority: medium
created: 2026-12-03T00:37:47.8760182+09:00
updated: 2026-12-03T00:54:19.3711276+09:00
tags:
    - kbddnd
class: standard
---

現状: '-' キーで kbddnd に渡す実装を commit 済み(b385180, f1ec420)。check.ps1 green
次アクション: 実機確認(kbddnd を exe の隣の kbddnd\ か PATH に置き、マークして - → 送信/Esc)
完了条件: 実機で送信・取り消し・未配置時の表示を確認
