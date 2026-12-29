$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\Croma.csproj'
$dest = Join-Path $PSScriptRoot 'src\bin\portable'
dotnet publish $project -c Release -r win-x64 --self-contained false --output $dest -p:PublishSingleFile=true -p:NuGetAudit=false --nologo
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar Croma.' }
Copy-Item -LiteralPath (Join-Path $dest 'Croma.exe') -Destination (Join-Path $PSScriptRoot 'Croma.exe') -Force
