# 計測用 PC の準備と使い方

計測用 PC は、計測だけをする二台目の PC です。いつもの PC でビルドしたプログラムをフォルダごと送ると、計測用 PC が一つずつ動かし、結果がいつもの PC に戻ります。コンパイラーのソースは送りません。ふだん動かすのは Claude ですが、同じコマンドを手でも使えます。

**いまの状態(2026-12-30)**:スクリプトは、いつもの PC の中で、代わりのフォルダを相手に試しただけです。実際の SSH 接続でも、計測用 PC の上でも、まだ一度も動かしていません。

- [準備(一度だけ)](#準備一度だけ)
- [使い方](#使い方)
- [自分のプログラムを計測する](#自分のプログラムを計測する)
- [コンパイル時間を比べる](#コンパイル時間を比べる)
- [困ったとき](#困ったとき)
- [やめるとき](#やめるとき)

## 準備(一度だけ)

二台の PC を行き来します。各手順の頭に、どちらで行うかを書きました。

- **いつもの PC**:いま開発に使っている PC
- **計測用 PC**:GMKtec M5 Ultra。同じ家庭内ネットワークにつなぎ、Windows の初期設定を済ませておきます。

### 1. いつもの PC:鍵を作る

PowerShell で実行します。

```powershell
ssh-keygen -t ed25519 -f "$HOME\.ssh\bench"
```

- パスフレーズを二度聞かれます。**二度とも何も入れずに Enter** を押します。入れると、`bench` が毎回そこで止まります。
- `.ssh\bench`(秘密の鍵)と `.ssh\bench.pub`(渡してよい鍵)ができます。
- 秘密の鍵は、ほかの人や計測用 PC に渡しません。これを持つ人は、計測用 PC でプログラムを動かせます。

### 2. いつもの PC:持っていくものを USB メモリーに集める

リポジトリのフォルダで実行します。`E:` は USB メモリーの文字に合わせます。

```powershell
pwsh -File scripts\bench\pack.ps1 E:\bench-setup
```

PowerShell 7、.NET の実行部分、二つのスクリプト、`bench.pub` が集まります(約 380 MB)。`ready:` と出れば完了です。

### 3. 計測用 PC:`setup.ps1` を読む

USB メモリーの `bench-setup` フォルダを `C:\` の直下に写し(`C:\bench-setup` になります)、中の [`setup.ps1`](setup.ps1) をメモ帳で開いて読みます。変えるのは次の五つだけです。

1. 計測専用のアカウントを一つ作る(管理者の権限なし)
2. `C:\bench` フォルダを作る
3. ファイアウォールの規則を一つ、家庭内ネットワークからの接続だけ通すようにする
4. Windows に付属する SSH サーバーを入れ、Windows と一緒に始まるようにする。鍵だけを受け付け、入れるのは 1 のアカウントだけ
5. 計測の番をする小さなプログラムを、Windows と一緒に始まるように登録する

### 4. 計測用 PC:`setup.ps1` を実行する

スタートボタンを右クリックし、「ターミナル(管理者)」を開いて実行します。`好きな名前` のところに、新しいアカウントの名前を英小文字と数字で書きます(先頭は英字、20 文字まで)。いま使っているアカウントとは別の名前にします。

```powershell
powershell -ExecutionPolicy Bypass -File C:\bench-setup\setup.ps1 -User 好きな名前
```

- 新しいアカウントのパスワードを聞かれます。空にはせず、自由に決めてください。このあと使うのは、`setup.ps1` をもう一度実行するときだけです。
- パスワードを入れたあと、**数分のあいだ何も表示されません**(約 380 MB を写し、そのあと Windows が SSH サーバーを Microsoft から取り寄せます)。ウィンドウを閉じずに待ってください。インターネットへの接続が要ります。
- 最後に次の二行が出れば成功です。
  - `The runner is at work.`
  - `The SSH server is Running.`
- 続けて出る **`HostName`、`User`、`SHA256:` で始まる文字列**を、写真かメモに残します。手順 6 と 7 で使います。
- 赤い文字や `THE RUNNER DOES NOT ANSWER` が出たら、そこで止めて、その文を Claude に伝えてください。`setup.ps1` は何度実行しても構いません(名前は前と同じにします)。
- 二行が出たら、**`C:\bench-setup` を削除します**。計測専用のアカウントも、ここのファイルを書き換えられるからです。もう一度実行するときは、USB メモリーから写し直します。

### 5. 計測用 PC:手で設定するもの

- **眠らせない**。同じ管理者のターミナルで実行します。

  ```powershell
  powercfg /change standby-timeout-ac 0
  powercfg /change hibernate-timeout-ac 0
  ```

- **Windows Update**。設定で「アクティブ時間」を選び、再起動してよい時間帯を決めます。
- **ほかのものを動かさない**。OneDrive などの同期と、自動で始まるアプリを切ります。

### 6. いつもの PC:接続先を書く

PowerShell で次を実行すると、設定ファイルがメモ帳で開きます(なければ作られます)。

```powershell
if (-not (Test-Path "$HOME\.ssh\config")) { New-Item "$HOME\.ssh\config" }; notepad "$HOME\.ssh\config"
```

次を足して、上書き保存します。

```
Host bench
  HostName 手順4で出た名前
  User 手順4で決めた名前
  IdentityFile ~/.ssh/bench
  IdentitiesOnly yes
  HostKeyAlias bench
```

名前でつながらないときは、`HostName` に手順 4 で出た番号(`192.168.` などで始まるもの)を書きます。

### 7. いつもの PC:一度だけ手でつなぎ、鍵を見比べる

```powershell
ssh bench
```

初めてなので、`ED25519 key fingerprint is SHA256:……` と出て、つないでよいかを聞かれます。

- **手順 4 の `SHA256:` の文字列と、最後まで同じか**を見比べます。
- 同じなら `yes` と入れます。計測用 PC の画面に入れたら `exit` で戻ります。
- **違うときは `no`** と入れ、Claude に伝えてください。別の機械につながっているおそれがあります。

この一度を省くと、`bench` はすべて失敗します。

### 8. いつもの PC:確かめる

リポジトリのフォルダで実行します。

```powershell
scripts\bench\bench.cmd list
```

`the runner is at work` と出れば準備は完了です。Claude に「終わりました」と伝えてください。あとの計測は Claude が行います。

### あとで一度お願いすること

最初の 20 回ほどの試し計測のあと、数字が落ち着く設定を一つ選びます。`C:\bench\settings.json` の値と、CPU の最高速度の設定です。どちらも管理者でしか変えられないので、そのときに一行の命令をお渡しします。

## 使い方

いつもの PC の PowerShell で、リポジトリのフォルダから使います。送るもの一つ(フォルダ一つ)を「ジョブ」と呼びます。ジョブは一度に一つだけ動き、残りは順番を待ちます。

| 例 | すること | 画面に出るもの |
| --- | --- | --- |
| `scripts\bench\bench.cmd list` | 様子を見る | `the runner is at work`。続けて、動いているジョブ(`running`)と待っているジョブ(`queue`)が、番号と名前で一行ずつ |
| `scripts\bench\bench.cmd run temp\bench-sample --to temp` | ジョブを送り、終わるまで待つ | 先に番号(`1230-093015-4f2a` の形)、終わると結果(`summary.txt` の中身) |
| `scripts\bench\bench.cmd submit temp\bench-sample` | 送るだけで、待たない | 番号 |
| `scripts\bench\bench.cmd wait 1230-093015-4f2a --to temp` | 送ってあるジョブを待ち、結果を受け取る。終わったあとでも使える | 結果 |
| `scripts\bench\bench.cmd cancel 1230-093015-4f2a` | まだ待っているジョブを取り消す。動き始めたジョブは止められない | `cancelled` |
| `scripts\bench\bench.cmd help` | 短い説明を出す | 英語の説明 |

`run` と `submit` に付けられるもの:

- `--filter "Sort,Jo*"`:ジョブの中の計測を名前で選びます。`*` は何にでも合い、`,` で並べます。
- `--priority`:列の先頭に入れます。dev に変更を取り込むときの計測だけに使う決まりです。

`run` と `wait` に付けられるもの:

- `--to <フォルダ>`:結果の置き場所。すでにあるフォルダを書きます。書かなければ、いまのフォルダです。
- `--minutes <分>`:待つ時間の上限。書かなければ 120 分です。

### 結果の場所

`--to` のフォルダに `out-<番号>` ができます。ジョブのフォルダの中には置かないでください。次に送るとき、一緒に送られてしまいます。

| ファイル | 中身 |
| --- | --- |
| `summary.txt` | 結果。画面に出るものと同じ |
| `output.log` | 計測中に画面へ出た文字のすべて。失敗したときに見る |
| `result.json` | 成功か失敗か、その理由、始まりと終わりの時刻、計測した PC の構成 |
| `job.json` | 送ったジョブの控え |

計測用 PC の側の結果は、14 日を過ぎると消えます。受け取った結果は消えません。

### 終わり方の番号

コマンドのすぐあとに `$LASTEXITCODE` と打つと見られます。

| 番号 | 意味 | すること |
| --- | --- | --- |
| 0 | 計測できた(`list` などでは、用が済んだ) | なし |
| 1 | ジョブが失敗した、または取り消されていた | 画面の理由と `output.log` を見る |
| 2 | 使い方の誤り | 画面の文に従って直す |
| **3** | **まだ計測できていない**。待つ時間が過ぎたか、計測用 PC が答えない。失敗ではない | 番号が出ていれば `wait <番号>`。出ていなければ、同じコマンドをもう一度。届いていたジョブが二重に送られることはない |

`run` で番号が出たあとに 3 で終わったときは、`run` をくり返さず `wait` を使います。`run` をくり返すと、もう一度計測します。

## 自分のプログラムを計測する

ジョブは、`run.ps1` の入ったフォルダです。ここでは `temp\bench-sample` を作り、二つのファイルを入れます。

`temp\bench-sample\run.ps1`:計測のしかた

```powershell
$ErrorActionPreference = 'Stop'
$job = Get-Content job.json -Raw | ConvertFrom-Json
$settings = Get-Content settings.json -Raw | ConvertFrom-Json

# 計測用のコアに移る。ここから起動するプログラムも、同じコアで動く。
[Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr](1L -shl $settings.cpu)

# 計測するもの。名前は job.json の cases と同じにする。
$work = @{
    Sort = { 1..100000 | Sort-Object -Descending }
    Join = { 1..100000 -join ',' }
}

# 選ばれた名前ごとに 5 回測り、真ん中の値を書く。
$job.names | ForEach-Object {
    $case = $work[$_]
    $times = foreach ($round in 1..5) { (Measure-Command { & $case }).TotalMilliseconds }
    '{0}: {1:F1} ms' -f $_, ($times | Sort-Object)[2]
} | Set-Content out/summary.txt
```

`temp\bench-sample\job.json`:一覧に出る名前(英数字)、時間の上限(分)、計測の名前

```json
{
  "title": "sample",
  "minutes": 5,
  "cases": ["Sort", "Join"]
}
```

送って、待ちます。

```powershell
scripts\bench\bench.cmd run temp\bench-sample --to temp
```

次のように出ます(番号と数字は毎回変わります)。

```
1230-112113-cec6
Sort: 325.3 ms
Join: 61.8 ms
```

自分のプログラムに替えるには、ビルド済みのファイルを同じフォルダに入れ、`$work` の中身を次のような行にします。

```powershell
    Sort = { dotnet MyProgram.dll sort; if ($LASTEXITCODE) { throw "exit $LASTEXITCODE" } }
```

決まり:

- フォルダの中身は、下のフォルダも含めてすべて送られます。知られて困るものは入れません。
- `run.ps1` は、自分のフォルダだけを読み、`out/` だけに書きます。伝えたい結果は `out/summary.txt` に書きます。
- 計測用 PC には、コンパイラーも .NET の SDK もありません。先にいつもの PC でビルドします。.NET のプログラムは `dotnet <名前>.dll` で動かします。
- `minutes` は、書かなければ 15、最大で 30 です。過ぎるとジョブは止められ、失敗になります。
- エラーで止まるか、`exit 1` などの 0 でない番号で終わると、失敗になります。

## コンパイル時間を比べる

二つのコミットのコンパイラーで、同じ三つのプログラム(Hello、Milestone26、Interpolation)をコンパイルし、時間を比べます。**A が古いほう、B が新しいほう**です。A は、B の履歴に含まれるコミットにします。[`compile-time.ps1`](compile-time.ps1) は、いつもの PC でだけ動きます。

```powershell
pwsh -File scripts\bench\compile-time.ps1 make origin/dev~1 origin/dev
pwsh -File scripts\bench\compile-time.ps1 measure origin/dev~1 origin/dev
pwsh -File scripts\bench\compile-time.ps1 read origin/dev~1 origin/dev
```

- **`make`**:二つのコンパイラーをいつもの PC でビルドし、ジョブのフォルダ(`temp\bench-jobs\<A>-<B>`)を作って、その場所を出します。送りません。ビルドは重い作業です。
- **`measure`**:すべてを行います。フォルダがなければ作り、送り、待ち、判定します。最初の判定が `BEYOND` なら、自動でもう一度計測します。ふだんはこれだけで足ります。
- **`read`**:すでに受け取った結果から、判定だけをもう一度出します。何も送りません。`read --job <番号>` は、ジョブ一つだけを判定します。

いまの書き方を読めない古いコミットには、そのころの三つの `.kimi` を入れたフォルダを、`make` や `measure` の行の最後に足します。

判定は最後の一行です。判定に使うのは Bind という段階の時間で、ほかの段階の時間は参考として上の行に出ます。

| 最後の行 | 意味 | 終わり方の番号 |
| --- | --- | --- |
| `within` | 3 % を超える遅れは見つからなかった | 0 |
| `BEYOND: ……` | B は A より、3 % も計測のぶれも超えて遅い。どのプログラムが何倍かが続く | 1 |
| `not read: ……` | 判定できなかった。その理由が続く。「遅くなっていない」という意味ではない | 3 |

結果は `artifacts\benchmarks\pairs\<A>-<B>\<番号>\` に残ります。

**いまは、どの判定も数えません。** 計測用 PC を正式に使える機械として登録することと、ぶれの上限を決めることは、同じコンパイラーどうしを比べる 20 回ほどの試し計測のあとになります。それまで `measure` は `not read: no machine is accepted yet` で終わります。`read --job` は `within` や `BEYOND` を出せますが、`machine not accepted` と付き、これも数えません。

## 困ったとき

`……` は、そのときどきで変わる部分です。

| 画面に出る文 | すること |
| --- | --- |
| `bench: the bench PC does not answer……` | 計測用 PC の電源とネットワークを見て、同じコマンドをもう一度。`repeat 'bench wait ……' later` とあれば、その `wait` を使う。続く文は多くが SSH からの理由。初めてなら、準備の手順 6 と 7 を見直す |
| `the runner gives no sign of life`、`the runner on the bench PC gives no sign of life` | 計測用 PC にはつながるが、計測の番をするプログラムが止まっている。5 分ごとに自動で始まり直すので、5 分ほど待って `list`。変わらなければ計測用 PC を再起動する。それでも同じなら Claude に伝える |
| `THE RUNNER DOES NOT ANSWER……`(`setup.ps1`) | 計測用 PC のタスク スケジューラで `bench runner` の「前回の実行結果」を見て、Claude に伝える |
| `bench: not measured yet; repeat 'bench wait ……' later` | まだ順番待ちか計測中。あとで、その `wait` を使う |
| `bench: the files do not arrive whole; nothing is queued` | 同じコマンドをもう一度 |
| `bench: no run.ps1 in ……` | フォルダの場所と、中に `run.ps1` があるかを見る |
| `bench: …… meets none of this job's names: ……` | `--filter` の名前を、続けて出る名前から選び直す |
| `bench: a job may take 30 minutes at most, not ……` | `job.json` の `minutes` を 30 以下にする |
| 番号のあとに、`--to` のフォルダが「存在しない」という文 | ジョブは送られている。フォルダを作り、`wait <番号> --to <フォルダ>` で受け取る |
| `bench: job …… failed: stopped at its limit of …… minutes` | `minutes` を増やす(30 まで)か、`--filter` で計測を減らす |
| `bench: job …… failed: run.ps1 ended with ……` | 上に出ている文(`output.log` の終わり)を見て、`run.ps1` を直す |
| `bench: job …… failed: the stored copy of …… was wrong and is deleted; submit the job again` | 同じコマンドをもう一度 |
| `bench: job …… failed: the PC or the runner stopped twice during this job` | そのジョブの間に計測用 PC が二度止まった。くり返さず、Claude に伝える |
| `bench: job …… is not waiting: ……` | もう動いているか(`running`)、終わっている(`done`)ので、取り消せない |
| `bench: the bench PC knows no job ……` | 番号の打ち間違いか、14 日を過ぎて消えた |
| `not read: rp8_window.sh prepare ended with ……` | ビルドができなかった。上に出ている理由を見る。A が B の履歴にないときもこうなる |
| `not read: VOID……`、`not read: too noisy……` | 計測用 PC が静かでなかった。ほかに動いているものを止め、`measure` をもう一度 |
| `not read: Milestone26 complete/verified/generated: ……` | どちらかのコンパイラーが、そのプログラムをコンパイルできなかった。古いコミットなら、そのころの `.kimi` のフォルダを足す。同じ組のフォルダがあればそのまま使われるので、先に `temp\bench-jobs\<A>-<B>` を消す |

## やめるとき

計測用 PC の管理者のターミナルで実行します。番をするプログラム、SSH サーバー、計測専用のアカウントがなくなり、外からは入れなくなります。

```powershell
Stop-ScheduledTask 'bench runner'
Stop-Service sshd
Unregister-ScheduledTask 'bench runner' -Confirm:$false
Remove-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0
Remove-NetFirewallRule -Name OpenSSH-Server-In-TCP
Remove-LocalUser 手順4で決めた名前
```

`Remove-NetFirewallRule` が「見つからない」という赤い文字を出しても、問題ありません(規則はもうありません)。そのあと PC を再起動し、`C:\bench`、`C:\bench-setup`(残っていれば)、`C:\ProgramData\ssh` の三つのフォルダを消します。
