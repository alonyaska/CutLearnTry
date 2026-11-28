#!/usr/bin/env sh
# То же самое для Linux/macOS (кросс-компиляция под Windows). Нужен .NET 8 SDK.
"${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet" publish ./ScreenShotTG/ScreenShotTG.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -o ./publish
