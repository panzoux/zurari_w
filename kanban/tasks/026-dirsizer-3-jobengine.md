---
id: 26
title: 'dirsizer 3: JobEngine の事前走査を並列化'
status: backlog
priority: medium
created: 2026-11-21T20:21:13.0631849+09:00
updated: 2026-11-21T20:21:13.0631849+09:00
tags:
    - dirsizer
depends_on:
    - 24
class: standard
---

現状: ScanSources は逐次再帰で、終わるまで進捗バーが不定表示。詳細: plan/roadmap.md「dirsizer の取り込み」
次アクション: 大きなツリーで事前走査の時間を計測し、効果があれば並列 Walker に置き換え
