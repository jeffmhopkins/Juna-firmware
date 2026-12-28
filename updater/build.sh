#!/bin/sh
# Builds JunaUpdater.exe. It runs on the .NET Framework that is part of Windows 10 and 11, so there is nothing to install.
# Needs the .NET SDK (for its compiler) and mono-devel (for the .NET Framework reference assemblies).
# The same compiler gives the same file, byte for byte.
set -e
cd "$(dirname "$0")"
API=${API:-/usr/lib/mono/4.7.2-api}
CSC=${CSC:-$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll /usr/share/dotnet/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1)}
R=; for a in mscorlib System System.Core System.Drawing System.Windows.Forms; do R="$R -r:$API/$a.dll"; done
for f in juna juna-babble yuna-1.0.0-rebuilt; do R="$R -resource:firmware/$f.bin,$f.bin"; done
for f in lights display scope; do R="$R -resource:art/$f.png,$f.png"; done
dotnet "$CSC" -nologo -noconfig -nostdlib+ -langversion:5 -warnaserror -optimize+ -deterministic+ -pathmap:"$PWD"=/ -debug- \
  -target:winexe -platform:anycpu -win32manifest:app.manifest -win32icon:icon.ico $R -out:JunaUpdater.exe src/*.cs
sha256sum JunaUpdater.exe
