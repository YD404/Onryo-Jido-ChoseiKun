# 音量自動調整くん (OnryoJidoChoseiKun)

指定したアプリ（AviUtl、DaVinci Resolve、YMM4など）から音が出ている間だけ、他アプリの音量を自動で下げるか、再生中のメディアを一時停止するWindows常駐ツールです。

## 主な機能

- 指定したアプリの音出力をWASAPIで検知し、他アプリの音量を自動で下げます
- 除外リストに登録した通話アプリなどは音量を下げません
- 音量低下と再生メディアの一時停止（SMTC）を切り替えられます
- OSのライト・ダークテーマに追従します

## 使い方

1. 配布ZIP（`OnryoJidoChoseiKun-Windows.zip`）を展開します。
2. 展開したフォルダ内の`OnryoJidoChoseiKun.exe`を起動します。
3. タスクトレイのアイコンから設定画面を開き、アプリを登録して「保存」を押します。

右上の「×」で閉じるとバックグラウンドで動作を続けます。終了・設定（`config.json`）・アップデートの詳細は、配布ZIPに同梱している`README_Windows.txt`を参照してください。

## 動作環境

- Windows 10 / 11（64bit）
- .NET 8 Desktop Runtime

## 注意事項

- .NET 8 Desktop Runtimeが入っていない場合はインストールが必要です。
- 多重起動はできません。すでに起動中の場合はタスクトレイを確認してください。

連絡先: https://x.com/404_YD

## 開発者向け（ソースからのビルド）

### 前提環境

- .NET 8 SDK（Windows環境）

### ビルド手順

Windowsでは`scripts\build.bat`またはPowerShellから`.\scripts\build.ps1`を実行してください。`D:\Apps\OnryoJidoChoseiKun`への配置と、配布用ZIP（`build\release\OnryoJidoChoseiKun-Windows.zip`）の生成を一括で行います。
