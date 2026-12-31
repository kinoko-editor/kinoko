# 配布用ZIPを作成する。Node.js 24と.NET SDKが必要。
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'src\Kinoko.App'
$publish = Join-Path $app 'bin\publish\win-x64'
# 前回の発行物が混ざらないよう、毎回空の状態から作る。
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $app -p:PublishProfile=win-x64 --nologo
if ($LASTEXITCODE -ne 0) { throw '発行に失敗しました。' }
$required = 'kinoko.exe', 'LICENSE.txt', 'help\help.md', 'licenses\Markdig-LICENSE.txt', 'licenses\Editor-NOTICE.txt',
    'licenses\WebView2-LICENSE.txt', 'licenses\WebView2-NOTICE.txt', 'licenses\Microsoft.NETCore.App-LICENSE.txt',
    'licenses\Microsoft.NETCore.App-THIRD-PARTY-NOTICES.txt', 'licenses\Microsoft.WindowsDesktop.App-LICENSE.txt', 'licenses\WPF-THIRD-PARTY-NOTICES.txt'
$missing = $required | Where-Object { -not (Test-Path (Join-Path $publish $_)) }
if ($missing) { throw "配布に必要なファイルがありません: $($missing -join ', ')" }
$version = (Get-Item (Join-Path $publish 'kinoko.exe')).VersionInfo.ProductVersion -replace '\+.*'
$output = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force $output | Out-Null
$zip = Join-Path $output "KinokoEditor-$version-win-x64.zip"
# 展開先に名前の付いたフォルダーができるようにする。
$stage = Join-Path $output "KinokoEditor-$version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item $publish $stage -Recurse
# Compress-Archiveはパスの区切りが規格と異なるため、Windows付属のtarで作る。
if (Test-Path $zip) { Remove-Item $zip -Force }
& "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C $output (Split-Path $stage -Leaf)
if ($LASTEXITCODE -ne 0) { throw 'ZIPを作成できませんでした。' }
Remove-Item $stage -Recurse -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $(Split-Path $zip -Leaf)`n")
"$zip`n$([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB`nSHA-256 $hash"
