# 動作確認 / Verification

## Windows 11 x64

1. Windows 11 VM で Setup を実行する。新規導入では同梱 MSI が動作し、既存導入では旧 Monja と WinFsp の削除後に同梱 MSI が導入されることを確認する。削除で再起動が必要な場合は新規 MSI の実行前に停止することを確認する。通常ユーザーで各バージョンを確認する。
2. 空のテストフォルダーを用意し、「ローカルフォルダー（検証用）」をオンにして登録する。日本語・中国語・スペースを含む表示名で接続し、エクスプローラー上のラベル、ファイルの一覧、読み取り・上書き・再起動後の設定復元を確認する。読み取り専用登録で書き込み不可を確認する。
3. アップロード待機を `60s` に設定して接続し、テストファイルをドライブに保存する。転送状況に待ちが出ること、切断・終了で警告が出てキャンセルできること、待機または切断後の再接続で同じキャッシュを使用できることを確認する。操作には複製可能なテストファイルだけを使用する。
4. 「設定」で言語を切り替えて保存し、接続が継続することを確認する。ウィンドウを閉じ、通知領域から復帰する。ログの絞り込みとファイルの表示を確認する。
5. Monja が起動した状態で上書きセットアップを実行する。「いいえ」でアプリが動作し続けること、「はい」でアプリが停止しセットアップが続くこと、再起動後に登録が復元されることを確認する。テストドライブを接続した状態でアンインストールし、Monja とその rclone が停止して、LocalAppData、キャッシュ、WinFsp が残ることを確認する。

ローカル10台の再現試験は WinFsp をインストールした状態で、.NET 10 SDK から実行します。テストは Temp 配下に専用データを作成し、結果とパスを表示します。

```powershell
dotnet build tests/MonjaDriveMapper.Tests.csproj -c Release
$testDir = 'tests/bin/Release/net10.0-windows'
New-Item -ItemType Directory -Force "$testDir/rclone"
Copy-Item dist/MonjaDriveMapper-1.3.2-x64/rclone/rclone.exe "$testDir/rclone"
& "$testDir/MonjaDriveMapper.Tests.exe"
```

## Cloud OAuth

Use a test account and folder per provider. In **Manage accounts**, select **Add account**, choose a provider, authorize in the browser, answer destination questions, test the connection and save. Start another setup and cancel during authorization, then check that the existing account remains available. For SharePoint and Teams, select a document library and compare the mounted folder with the SharePoint browser view. Disconnect and test **Reauthorize**.
