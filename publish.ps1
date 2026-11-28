# Сборка автономного ScreenShotTG.exe (не требует установленного .NET). Запуск: .\publish.ps1
dotnet publish .\ScreenShotTG\ScreenShotTG.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -o .\publish
