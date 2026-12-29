param([string]$Origen = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$destino = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'Programs\Croma'
$exe = Join-Path $destino 'Croma.exe'
$origenExe = Join-Path $Origen 'Croma.exe'
$enlace = Join-Path $programs 'Croma.lnk'
if (!(Test-Path -LiteralPath $origenExe -PathType Leaf)) { throw 'Falta Croma.exe.' }
if ((Test-Path -LiteralPath $exe) -and (Get-Item -LiteralPath $exe).VersionInfo.ProductName -ne 'Croma') {
    throw 'El destino está ocupado por otro programa.'
}
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($enlace)
if ((Test-Path -LiteralPath $enlace) -and $lnk.TargetPath -ne $exe) {
    throw 'Hay un acceso directo con ese nombre que apunta a otro programa.'
}
$null = New-Item -Path $destino -ItemType Directory -Force
if ([IO.Path]::GetFullPath($origenExe) -ne $exe) {
    Copy-Item -LiteralPath $origenExe -Destination $exe -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Guia.txt') -Destination (Join-Path $destino 'Guia.txt') -Force
$lnk.TargetPath = $exe
$lnk.IconLocation = "$exe,0"
$lnk.WorkingDirectory = $destino
$lnk.Description = 'Croma - Rendimiento del PC, FPS y color de pantalla'
$lnk.Save()
if ($shell.CreateShortcut($enlace).TargetPath -ne $exe) { throw 'No se pudo verificar el acceso directo.' }
Write-Output $enlace
