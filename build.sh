#!/usr/bin/env bash
# Builds dist/Tapeloop-Setup.exe on Linux: needs mono-devel (mcs), nsis, librsvg2-bin, imagemagick.
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${VERSION:-0.0.7}"
rm -rf build dist && mkdir -p build/web build/ico dist

# Icons from the logo
rsvg-convert -w 192 -h 192 assets/logo.svg -o build/web/icon-192.png
rsvg-convert -w 512 -h 512 assets/logo.svg -o build/web/icon-512.png
sed 's/rx="228"/rx="0"/' assets/logo.svg | rsvg-convert -w 180 -h 180 -o build/web/apple-touch-icon.png
for s in 16 20 24 32 40 48 64 256; do rsvg-convert -w $s -h $s assets/logo.svg -o build/ico/$s.png; done
convert build/ico/{16,20,24,32,40,48,64,256}.png build/app.ico
cp web/* assets/logo.svg build/web/

# Exe for the .NET Framework 4.8 that ships with Windows 10/11
res=(); for f in build/web/*; do res+=("-resource:$f,web/$(basename "$f")"); done
printf '[assembly: System.Reflection.AssemblyVersion("%s.0")]\n[assembly: System.Reflection.AssemblyFileVersion("%s.0")]\n' "$VERSION" "$VERSION" > build/Version.cs
mcs -sdk:4.8 -target:winexe -optimize+ -nologo -out:build/Tapeloop.exe -win32icon:build/app.ico \
    -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Web.Extensions.dll \
    "${res[@]}" src/*.cs build/Version.cs
cp src/Tapeloop.exe.config build/

# Installer
makensis -V2 -DVERSION="$VERSION" installer/Tapeloop.nsi
(cd dist && sha256sum Tapeloop-Setup.exe > Tapeloop-Setup.exe.sha256)
ls -l dist
