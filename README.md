# もんじゃドライブマップ / Monja Drive Mapper

## 日本語

画面の表示言語は日本語、英語、簡体字中国語、繁体字中国語、韓国語、フランス語、ドイツ語、スペイン語、ブラジルポルトガル語、ロシア語、タイ語、ベトナム語、インドネシア語、マレー語、モンゴル語から選択できます。初回は Windows の表示言語を使用します。追加言語の翻訳は機械翻訳です。

Windows 11 x64 でクラウドやリモートストレージを D:〜Z: に割り当てる、無料の MIT ライセンスの WPF アプリです。rclone と WinFsp を使用します。アプリ独自の登録数や同時接続数の上限はありません。

### インストールと利用

1. `MonjaDriveMapper-Setup-1.3.6-x64.exe` を実行します。更新前にアップロード完了を確認し、ドライブを正常切断して Monja を終了してください。セットアップは既存の Monja と WinFsp をアンインストールして同梱版をインストールします。WinFsp を使うほかのアプリも影響を受けることがあります。ZIP で利用する場合は全体を展開し、必要に応じて `winfsp\winfsp.msi` を実行します。
2. 旧 WinFsp の削除で再起動を求められた場合は、Windows の再起動後にセットアップを再実行します。インストール後は通常のログオンユーザーとして Monja を起動します。
3. 「アカウント管理」→「アカウントを追加」でログイン名と接続サービスを指定します。「次へ」で認証の案内に進み、「ブラウザーで認証」を選んでサービスにログインします。独自の OAuth 設定が必要なときは「詳細設定」を選びます。Monja に戻り、接続先を選んで「接続テスト」→「保存」の順に操作します。同じログイン名でも、サービスや接続先ごとに登録できます。選択欄ではログイン名とサービス名を確認できます。
4. 「ドライブを追加」でアカウント、サブフォルダー、ドライブレター、表示名を選び、「接続」を押します。「エクスプローラーで開く」で参照できます。対象フォルダーは rclone リモートからの相対パスです。接続中でも別のアカウントを追加できます。認証切れの場合は、そのアカウントを使うドライブを切断してから「再認証」を実行します。

アカウント設定には rclone の標準暗号化を使用し、キーは Windows のユーザー単位の DPAPI で保護します。設定フォルダーは `%LocalAppData%\MonjaDriveMapper` です。端末やユーザーを変更すると、DPAPI で保護されたキーを復号できない場合があります。接続設定の変更は保存まで暗号化した仮ファイルに保持します。

新規インストールでは Windows ログオン時の自動起動がオンになります。「設定」で変更できます。×ボタンで通知領域に格納した後は、通知領域のアイコンまたはショートカットから同じ画面に戻れます。通知領域への常時表示は Windows のタスクバー設定で選択できます。OAuth の最初の画面はプロバイダーの HTTPS ログインページです。ログイン後は認証結果を Monja に返すためにローカルアドレスが使われます。

### ドライブ設定を共有する

「設定」から JSON をエクスポートし、社内共有フォルダーなどに配置します。利用者は「設定をインポート」でそのファイルを選び、追加する行を確認して保存します。インポート前の設定はユーザーのアプリデータフォルダーにバックアップされます。

プレビューでは新規、変更なし、設定変更、競合、無効な設定を確認できます。既存行は差分確認用です。変更版を別ドライブとして使う場合は、別のドライブ設定として配布してください。インポート先では端末の既定キャッシュ先を使用します。クラウド接続は、アカウント管理で本人が認証した登録をドライブ設定で選択します。共有の対象には rclone 側に保存されている SharePoint サイト URL、ライブラリ ID、Google 共有ドライブ ID が含まれます。

### 同意画面に Monja Drive Mapper と表示する

サービス側の開発者コンソールで、表示名を **Monja Drive Mapper** として専用 OAuth アプリを登録します。Monja の「アカウント管理」→「アカウントを追加」でサービスを選び、「登録済みの OAuth アプリを使う」から発行されたクライアント ID と、必要に応じてシークレットを設定します。組織の同意ポリシーに従って認証してください。既存ドライブを移行するときは、新しい接続設定で動作を確認し、元のドライブのアップロードが完了してから切り替えます。

- OneDrive、SharePoint、Teams は Microsoft Entra で登録します。OneDrive バックエンドの Web リダイレクト URI は `http://localhost:53682/` です。 [Microsoft Entra アプリ登録](https://learn.microsoft.com/azure/active-directory/develop/quickstart-register-app) · [OneDrive のクライアント設定](https://rclone.org/onedrive/#getting-your-own-client-id-and-key)
- Google Drive、Box、Dropbox は各サービスで個別に登録し、サービスに合ったアプリ種別、リダイレクト URI、アクセス許可を設定します。 [Google Drive](https://rclone.org/drive/#making-your-own-client-id) · [Box](https://rclone.org/box/) · [Dropbox](https://rclone.org/dropbox/)

専用クライアントを指定しない場合は、rclone に同梱されている OAuth アプリの名前が表示されます。

### 対応ストレージ

rclone の標準リモートを利用できます。OneDrive 個人版・法人版、SharePoint Online、Teams の SharePoint ファイル保存先、Azure Blob／Files、Google Drive／Workspace／共有ドライブ、Box、Dropbox、Amazon S3、Google Cloud Storage、B2、R2、Wasabi、MEGA、pCloud、iCloud Drive、SFTP、FTP／FTPS、SMB、S3 互換を設定できます。クラウド側の制限や rclone バックエンドの仕様に従います。WebDAV 系と他リモートを束ねるラッパーバックエンドは本版の対象外です。

SharePoint／Teams は rclone の OneDrive 設定でサイト、ドキュメントライブラリ、URL またはドライブ ID を指定し、Monja で必要なサブフォルダーを指定します。Teams は対象フォルダーの SharePoint 保存先を確認してください。プライベート／共有チャネルは対応サイトへのアクセス権が必要です。サービス別の実アカウント検証は未実施です。 [rclone OneDrive 設定](https://rclone.org/onedrive/)

### キャッシュ・転送・ログ

- 一覧を取得し、ファイルを開いたときにデータを取得します。エクスプローラーのプレビュー、サムネイル、ウイルス対策ソフトの読み込みでもダウンロードが発生します。
- 初期値は VFS `full`、10 GiB、30日、一覧4分、最低空き10 GiB、アップロード待機5秒、並列アップロード・読み込みストリーム各4、帯域無制限です。rclone の VFS サイズは一時的に上限を超えることがあります。帯域は `2M:8M` など上り・下りの順で指定します。並列読み込みはファイル数の制限ではありません。
- キャッシュはドライブ設定の ID ごとに分離されます。レター変更で引き継がれます。初回接続後は接続先、保存場所、VFS モードを固定します。変更する場合は別の登録を作成します。登録削除、更新、アンインストールではキャッシュが保持されます。
- 切断・終了前に編集中のファイルを閉じてください。アップロード待ちや確認不能を検出すると、待機、キャッシュを保持して切断、キャンセルを選べます。RC の空キューはクラウド全体の同期完了を意味しません。rclone 異常終了後は同じ登録で再接続してキャッシュを再利用します。前のプロセスが生きている場合は、キャッシュが使用中なので先にそのプロセスで安全に切断してください。
- ログは初期状態でインストール先の `log\log.txt`、30日、100 MiB、INFO。書き込みに失敗した場合は LocalAppData を試します。rclone のログは安全なイベント分類を保存します。認証エラーと再試行の案内は GUI に表示します。ログファイルとローテーション1世代を対象に容量を管理します。

キャッシュ削除、自動更新、サービス専用ウィザード、追加12言語は本版の対象外です。rclone を手動更新するときは全ドライブのアップロードを完了してアプリを終了し、公式の SHA256 を照合してください。

### 利用上の注意事項・免責事項

本ソフトウェアはMITライセンスに基づき無償で提供され、動作およびデータの完全性を保証するものではありません。

ファイルの消失、破損、意図しない上書き等に備え、重要なデータは別途バックアップしてください。

本ソフトウェアでは、ファイルの保存操作が完了していても、クラウドへのアップロード（書き戻し）が完了していない場合があります。

アップロード完了前に、ローカルキャッシュの破損・削除、ストレージの故障、PCの強制終了等が発生した場合、未アップロードのデータが失われる可能性があります。

ドライブの切断、PCのシャットダウン、キャッシュの削除、設定変更、ソフトウェアの更新およびアンインストールを行う際は、事前にアップロードが完了していることを確認してください。

本ソフトウェアはバックアップ製品ではなく、データの保全および復旧を保証するものではありません。

本ソフトウェアの利用に伴うデータの消失・破損その他の損害については、適用法令で認められる範囲において、MITライセンスに定める免責条項が適用されます。

## English

Monja Drive Mapper maps a remote folder to a drive letter from D: through Z: on Windows 11 x64 using rclone and WinFsp. The app is free and MIT-licensed. It adds no drive-count limit.

1. Run the Setup EXE. It stops Monja and its rclone processes, uninstalls existing Monja and WinFsp releases, and installs the bundled versions. Other apps that use WinFsp may be affected. If removal requires a reboot, restart Windows and run Setup again. The portable ZIP also includes the official WinFsp 2.2.26323 MSI.
2. Open **Manage accounts**, select **Add account**, choose a provider, and follow the on-screen questions. For OAuth, select **Authorize in browser**, sign in, and return to Monja to select the destination. Test the connection and select **Save**. You can reuse the same login name across providers and destinations. The account picker shows the login and service.
3. Use **Add drive** to select an account, relative remote folder, drive letter and display name. Select **Connect**, then **Open in Explorer**. You can add another account while drives are connected. For expired OAuth, disconnect the drives using that account and select **Reauthorize**.

Supported configuration includes OneDrive Personal and Business, SharePoint, Teams files in SharePoint, Azure Blob and Files, Google Drive and shared drives, Box, Dropbox, Amazon S3, Google Cloud Storage, B2, R2, Wasabi, MEGA, pCloud, iCloud Drive, SFTP, FTP/FTPS, SMB, and S3-compatible storage. WebDAV and backends that wrap other remotes are excluded. Configure a SharePoint library using rclone’s OneDrive setup and its site, URL or drive ID choices. Choose the channel’s SharePoint folder for Teams. Private and shared channels require access to their sites. Cloud accounts have not been tested. [rclone OneDrive backend](https://rclone.org/onedrive/)

The VFS cache defaults to full mode, 10 GiB, 30 days’ retention, a 4-minute listing cache, 10 GiB minimum free space and 5 seconds’ upload delay. The defaults are four concurrent uploads, four parallel read streams and unlimited bandwidth. Enter limits as upload:download, for example `2M:8M`. File content is fetched when read. Explorer previews, thumbnails and antivirus can trigger reads. Cache sizes can temporarily exceed the configured limit.

Close open files before disconnecting. If uploads are pending or their status cannot be read, the app offers to wait, disconnect while keeping the cache, or cancel. A blank queue confirms only that rclone reports no queued uploads. Cache directories are keyed by drive registration and survive drive-letter changes, disconnects, updates and uninstall. After first use, the target, cache location and cache mode are fixed for that registration. Authentication is held in rclone’s encrypted config under `%LocalAppData%\MonjaDriveMapper`. Its password is protected with current-user DPAPI.

The default log is `log\log.txt` in the application directory, with 30-day retention, a total size limit of 100 MiB and INFO level. Logs fall back to LocalAppData if needed. rclone messages are stored as event categories to avoid capturing credentials. Cache deletion, automatic updates, provider-specific wizards and languages beyond Japanese, English and Simplified Chinese are outside this release.

### Usage warnings and disclaimer

This software is provided free under the MIT License and does not guarantee operation or data integrity.

Back up important data separately against loss, corruption or unintended overwriting.

A file save may be complete while its upload (write-back) to the cloud is still pending.

Before upload completes, corruption or deletion of the local cache, storage failure or forced PC shutdown may cause loss of unuploaded data.

Before disconnecting drives, shutting down the PC, deleting cache, changing settings, updating or uninstalling the software, verify that uploads have completed.

This software is not a backup product and does not guarantee data preservation or recovery.

For data loss, corruption or other damage arising from use of this software, the disclaimer in the MIT License applies to the extent permitted by applicable law.



## ビルド / Build

Use the x64 .NET 10 SDK, Inno Setup 7, PowerShell and the official Windows amd64 rclone 1.76.1 ZIP. Verify its SHA256 using the release checksum file and extract it. Collect the bundled rclone licenses with Python 3, then publish, compile Setup and create the ZIP:

```powershell
python scripts/collect-rclone-notices.py .tools/rclone-v1.76.1-windows-amd64/rclone.exe .tools/rclone-notices
.\scripts\build.ps1 -RcloneDirectory .tools/rclone-v1.76.1-windows-amd64 -RcloneNotices .tools/rclone-notices
```

See [動作確認 / Verification](docs/Verification.md), [MIT License](LICENSE) and [Third-party notices](THIRD-PARTY-NOTICES.txt). [rclone](https://rclone.org/downloads/) · [WinFsp](https://winfsp.dev/rel/)

The build expects `.tools/winfsp/winfsp.msi`, `License.txt` and `winfsp-v2.2-source.zip` from the WinFsp v2.2 tag and release. The build checks the MSI signature and the published SHA-256. [WinFsp release](https://github.com/winfsp/winfsp/releases/tag/v2.2)

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos. The distribution includes the GPLv3 text, FLOSS exception and matching v2.2 source. [WinFsp repository](https://github.com/winfsp/winfsp)

アンインストール時はインストール先の Monja と rclone を停止します。設定、認証情報、未送信の VFS キャッシュ、WinFsp は保持します。アンインストール前に編集中のファイルを閉じてください。
