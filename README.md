# Carina

日本のテレビ放送の録画システムの API です。
番組表の収集、予約とルール、録画、ライブと録画の配信、エンコードを受け持ちます。
チューナーは [Puppis](https://github.com/NewWorldOrg/Puppis) が、画面は [Vela](https://github.com/NewWorldOrg/Vela) が動かします。

録画システムとして立てるなら、[Pyxis](https://github.com/NewWorldOrg/Pyxis) を使ってください。

## 動かす

イメージは `ghcr.io/newworldorg/carina:v2.13.0` です。
driver とは同じボリュームのソケット(`/run/carina/driver.sock`)でつながり、app を入れ替えても録画は止まりません。

### イメージの役割

| 役割 | 起動するもの |
| --- | --- |
| `app` | API のサーバー。既定 |
| `migrate` | データベースのスキーマを当てて終わる |

役割は `CARINA_ROLE` か第 1 引数で選びます。

ブラウザには、同じオリジンで `/api/*` を app に、それ以外を Vela に送るリバースプロキシを挟みます。
`/api/live/ws` と `/api/events` はバッファしないでください。

## 設定

環境変数で渡します。

| 変数 | 内容 |
| --- | --- |
| `ConnectionStrings__Carina` | PostgreSQL の接続文字列。必須 |
| `CARINA_DATA_PROTECTION_KEYS` | 暗号化の鍵を置くディレクトリ。必須。データベースとは別に控える |
| `CARINA_DRIVER_SOCKET` | driver のソケット。既定は `/run/carina/driver.sock` |
| `CARINA_PUBLIC_ORIGIN` | ブラウザから見たアドレス(`https://host`)。OIDC と Web Push、通知のリンクに要る |
| `CARINA_KNOWN_NETWORKS` | 信頼するリバースプロキシのネットワーク(`10.42.0.0/16` など)。無いと Cookie に Secure が付かない |
| `Integrity__OutputRoots` | app から見た録画の置き場(`primary=/srv/recordings`) |
| `Recording__DisksFolder` | 録画用に足したディスクをマウントしてある親のフォルダ。既定は `/srv/disks` |
| `Encodings__OutputRoots` | エンコードの置き場(`encodes=/srv/encodes`) |
| `Thumbnails__WrittenTo` / `Captions__WrittenTo` | サムネイルと字幕の置き場。空なら作らない |
| `Encodings__Prefer` / `Transcoding__Prefer` | エンコードとライブの変換に使うもの。`Software`・`Vaapi`・`Nvenc`。既定は `Software` |
| `Machine__RenderNode` | VAAPI で使う GPU。既定は `/dev/dri/renderD128` |
| `Encodings__Automatically` | 録り終えたら自動でエンコードするか。既定は `true` |
| `Encodings__MostCores` | 1 本のエンコードが使うコアの上限。既定は 2 |
| `Hearing__Programme` | CM の前後の音声を文字にする whisper.cpp。既定はイメージに入っているもの。無ければ文字にせずに CM を検出する |
| `Hearing__Models` | 音声認識モデルを置くディレクトリ。既定は `/var/lib/carina/models`。使うモデル(約 574 MB)は app がここにダウンロードする。ボリュームを置かなくても動くが、コンテナを作り直すたびにダウンロードし直す |

番組表の収集や録画のやり直しなどの細かい値は `Collection:`・`Recording:`・`RecordingRetry:`・`Auth:` にあり、既定のままで動きます。

app がインターネットに出られないときは、音声認識モデルのファイルを `Hearing__Models` のディレクトリに手で置きます。
置くのは [`ggml-large-v3-turbo-q5_0.bin`](https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-large-v3-turbo-q5_0.bin) です。
名前は変えずに、app の利用者(イメージでは uid 10001)が読めるようにします。
配布されているものと 1 バイトでも違うファイルは使いません。
最後の書き込みから 2 分たつと、app が消します。

GPU は、Intel なら `/dev/dri` を、NVIDIA なら NVIDIA Container Toolkit でカードを渡します。
NVIDIA のドライバーは 530.41.03 以上が要ります。
使えないときはソフトウェアで変換します。

## 移行

既存の録画システムから、録画とルールを引き継げます。
移行元のデータベースは `CARINA_MIGRATION_SOURCE_CONNECTION` で渡します。
`--for-real` を付けなければ、何も変えずに確かめるだけです。

```bash
docker compose run --rm --no-deps -v /srv:/srv/carry \
  -e Integrity__OutputRoots=primary=/srv/carry/tv/recordings \
  app dotnet run --project src/Carina.Db -- --carry --from /srv/carry/epgstation/recorded --into /srv/carry/tv/recordings
```

## 開発

```bash
task up       # driver・app・PostgreSQL
task migrate  # スキーマを当てる
task run:app  # API を起こす(ホストの 8081 番)
```

チューナーとカードが無くても、擬似チューナーで動きます。
ビルド、テスト、lint のコマンドは `CLAUDE.md` にあります。

## ライセンス

AGPL-3.0-only です。
同梱したソフトウェアのライセンスは `THIRD-PARTY-NOTICES.md` にあります。
