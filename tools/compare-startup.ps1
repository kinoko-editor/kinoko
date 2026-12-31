# 2つのkinoko.exeの起動時間とメモリ使用量を交互に測り、中央値を比べる。
# 起動時間は、起動の指示から画面が表示されるまで。文書の表示までは含まない。
param(
    [string]$Current = (Join-Path $PSScriptRoot 'KinokoEditor-trial-A-current\kinoko.exe'),
    [string]$Separate = (Join-Path $PSScriptRoot 'KinokoEditor-trial-B-separate\kinoko.exe'),
    [int]$Count = 10
)
$ErrorActionPreference = 'Stop'
$targets = [ordered]@{ 'A 今の方式' = $Current; 'B 個別方式' = $Separate }
foreach ($path in $targets.Values) { if (-not (Test-Path $path)) { throw "見つかりません: $path" } }
# 使用中の画面を巻き込まないよう、起動中なら測らない。
if (Get-Process kinoko -ErrorAction SilentlyContinue) { throw 'Kinoko Editorを終了してから実行してください。' }

function Measure-Start([string]$path) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $app = Start-Process $path -PassThru
    while ($true) {
        $app.Refresh()
        if ($app.HasExited) { throw "起動直後に終了しました: $path" }
        if ($app.MainWindowHandle -ne [IntPtr]::Zero) { break }
        if ($watch.Elapsed.TotalSeconds -gt 60) { throw "60秒待っても画面が表示されません: $path" }
        Start-Sleep -Milliseconds 5
    }
    $time = $watch.Elapsed.TotalMilliseconds
    Start-Sleep -Seconds 2
    $app.Refresh()
    $memory = $app.PrivateMemorySize64 / 1MB
    $app.CloseMainWindow() | Out-Null
    # 未保存の文書などの確認が出ている場合があるため、強制終了はしない。
    if (-not $app.WaitForExit(15000)) { throw '画面が閉じません。表示中の確認に答えて終了してから、やり直してください。' }
    [pscustomobject]@{ Time = $time; Memory = $memory }
}

function Get-Median([double[]]$values) {
    $sorted = @($values | Sort-Object)
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { $sorted[$middle] } else { ($sorted[$middle - 1] + $sorted[$middle]) / 2 }
}

$results = @{}
foreach ($name in $targets.Keys) {
    $results[$name] = @()
    # 1回目はウイルス検査や読み込みの影響が大きいため、中央値に含めない。
    '{0}: 初回 {1:N0} ms' -f $name, (Measure-Start $targets[$name]).Time
}
foreach ($i in 1..$Count) {
    # 順番による有利不利をなくすため、1回ごとに入れ替える。
    $names = @($targets.Keys)
    if ($i % 2 -eq 0) { [array]::Reverse($names) }
    foreach ($name in $names) { $results[$name] += Measure-Start $targets[$name] }
}
foreach ($name in $targets.Keys) {
    $times = [double[]]$results[$name].Time
    $range = $times | Measure-Object -Minimum -Maximum
    '{0}: 起動 {1:N0} ms（{2:N0}～{3:N0}）、メモリ {4:N0} MB（{5}回の中央値）' -f $name, (Get-Median $times), $range.Minimum, $range.Maximum, (Get-Median ([double[]]$results[$name].Memory)), $Count
}
