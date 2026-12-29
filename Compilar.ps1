param([switch]$Autonomo)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\Croma.csproj'
$dest = Join-Path $PSScriptRoot 'src\bin\portable'
$package = 'Croma-Windows-Lite.zip'
$target = $PSScriptRoot
$edition = 'lite'
$options = @('--self-contained','false')
if ($Autonomo) {
    $dest = Join-Path $PSScriptRoot 'src\bin\standalone'
    $package = 'Croma-Windows.zip'
    $target = $dest
    $edition = 'full'
    $options = @('--self-contained','true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true')
}
dotnet publish $project -c Release -r win-x64 @options --output $dest -p:PublishSingleFile=true --nologo
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar Croma.' }
$check = Start-Process -FilePath (Join-Path $dest 'Croma.exe') -ArgumentList @('--comprobar',$edition) -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode -ne 0) { throw "No se pudo iniciar el paquete de Croma ($($check.ExitCode))." }
if (!$Autonomo) {
    Copy-Item -LiteralPath (Join-Path $dest 'Croma.exe') -Destination (Join-Path $target 'Croma.exe') -Force
}
$files = @((Join-Path $target 'Croma.exe'), (Join-Path $PSScriptRoot 'Guia.txt'), (Join-Path $PSScriptRoot 'Instalar.ps1'))
$zip = Join-Path $PSScriptRoot $package
Compress-Archive -LiteralPath $files -DestinationPath $zip -CompressionLevel Optimal -Force
Get-FileHash -LiteralPath $zip -Algorithm SHA256
