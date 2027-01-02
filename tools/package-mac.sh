#!/bin/zsh
# Mac版の配布用ZIPを作成する。Apple シリコンのMacと、Node.js 24、.NET SDKが必要。
set -euo pipefail
root=${0:A:h:h}
app=$root/src/Kinoko.Mac
publish=$app/bin/publish/osx-arm64
output=$root/artifacts
bundle="$output/Kinoko Editor.app"
# 画面部品のAvaloniaが、ビルド時に利用情報を送らないようにする。
export AVALONIA_TELEMETRY_OPTOUT=1

# 前回の発行物が混ざらないよう、毎回空の状態から作る。
rm -rf $publish $bundle $root/src/Kinoko.{Core,Markdown,Mac}/obj/Release
# 共通部品にもデバッグ情報を付けず、作った人のフォルダー名が配布物に残らないようにする。
dotnet publish $app -p:PublishProfile=osx-arm64 -p:DebugType=none --nologo
version=$(dotnet msbuild $app -getProperty:Version)

mkdir -p $bundle/Contents/{MacOS,Resources}
# 署名の対象になる実行ファイルと部品だけをMacOSに置き、文書はResourcesに置く。
mv $publish/{LICENSE.txt,help,licenses} $bundle/Contents/Resources/
cp $publish/* $bundle/Contents/MacOS/
cp $app/kinoko.icns $bundle/Contents/Resources/
cp $app/Info.plist $bundle/Contents/
plutil -insert CFBundleShortVersionString -string $version $bundle/Contents/Info.plist
plutil -insert CFBundleVersion -string $version $bundle/Contents/Info.plist

required=(MacOS/{kinoko,libAvaloniaNative.dylib,libHarfBuzzSharp.dylib,libSkiaSharp.dylib}
    Resources/{LICENSE.txt,kinoko.icns,help/help.md}
    Resources/licenses/{Markdig-LICENSE,Editor-NOTICE,Avalonia-LICENSE,Avalonia-NOTICE,MicroCom-LICENSE,SkiaSharp-LICENSE,SkiaSharp-NOTICE,Microsoft.NETCore.App-LICENSE,Microsoft.NETCore.App-THIRD-PARTY-NOTICES}.txt)
for file in $required; do
    [[ -s $bundle/Contents/$file ]] || { print -u2 "配布に必要なファイルがありません: $file"; exit 1 }
done

xattr -cr $bundle
# アプリの中の説明書を書き換えると署名が壊れるため、読み取り専用にする。
find $bundle -type f -exec chmod 644 {} +
chmod 755 $bundle/Contents/MacOS/*
chmod 444 $bundle/Contents/Resources/help/help.md
# Apple シリコンで動かすために必要な簡易署名。配布元は証明しない。
codesign --force --deep --sign - $bundle
codesign --verify --deep --strict $bundle

zip=$output/KinokoEditor-$version-mac-arm64.zip
rm -f $zip
ditto -c -k --norsrc --keepParent $bundle $zip
rm -rf $bundle
(cd $output && shasum -a 256 ${zip:t} > ${zip:t}.sha256)
print "$zip\n$(( $(stat -f %z $zip) / 1048576 )) MB\n$(<$zip.sha256)"
