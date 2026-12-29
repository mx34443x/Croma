param([string]$Origen = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$local = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$destino = [IO.Path]::GetFullPath((Join-Path $local 'Programs\Croma'))
$enlace = Join-Path $programs 'Croma.lnk'
$origenExe = (Get-Item -LiteralPath (Join-Path $Origen 'Croma.exe') -ErrorAction Stop).FullName
if ((Get-Item -LiteralPath $origenExe).VersionInfo.ProductName -ne 'Croma') { throw 'El ejecutable no es Croma.' }
$guia = Join-Path $PSScriptRoot 'Guia.txt'
if (!(Test-Path -LiteralPath $guia -PathType Leaf)) { throw 'Falta Guia.txt.' }
$null = New-Item -Path $destino -ItemType Directory -Force
$dir = Get-Item -LiteralPath $destino
if ($dir.FullName -ne $destino -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'La carpeta de destino es un enlace o no es valida.'
}

function Get-CromaInstallPath([string]$nombre) {
    $ruta = [IO.Path]::GetFullPath((Join-Path $destino $nombre))
    if ([IO.Path]::GetDirectoryName($ruta) -ne $destino) { throw 'Ruta de destino incorrecta.' }
    if (Test-Path -LiteralPath $ruta) {
        $item = Get-Item -LiteralPath $ruta -Force
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'El destino debe ser un archivo normal.'
        }
    }
    return $ruta
}

$exe = Get-CromaInstallPath 'Croma.exe'
$manual = Get-CromaInstallPath 'Guia.txt'
if ((Test-Path -LiteralPath $exe) -and (Get-Item -LiteralPath $exe).VersionInfo.ProductName -ne 'Croma') {
    throw 'El destino esta ocupado por otro programa.'
}
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($enlace)
if ((Test-Path -LiteralPath $enlace) -and $lnk.TargetPath -ne $exe) {
    throw 'Ya existe un acceso directo a otro programa.'
}
$hash = (Get-FileHash -LiteralPath $origenExe).Hash
$actualizar = Test-Path -LiteralPath $exe
if (!$actualizar -or (Get-FileHash -LiteralPath $exe).Hash -ne $hash) {
    $id = [Guid]::NewGuid().ToString('N')
    $nuevo = Get-CromaInstallPath "Croma-$id.tmp"
    $anterior = Get-CromaInstallPath "Croma-$id.exe.bak"
    [IO.File]::Copy($origenExe, $nuevo, $false)
    if ((Get-FileHash -LiteralPath $nuevo).Hash -ne $hash) { throw 'Copia incompleta.' }
    if ($actualizar) {
        [IO.File]::Move($exe, $anterior)
        Write-Output "Copia de la version anterior guardada en $anterior"
    }
    try {
        [IO.File]::Move($nuevo, $exe)
    } catch {
        if ($actualizar -and !(Test-Path -LiteralPath $exe)) { [IO.File]::Move($anterior, $exe) }
        throw
    }
}
if ((Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw 'No se pudo comprobar el ejecutable.' }
if ((Get-Item -LiteralPath $guia).FullName -ne $manual) { Copy-Item -LiteralPath $guia -Destination $manual -Force }
$lnk.TargetPath = $exe
$lnk.IconLocation = "$exe,0"
$lnk.Arguments = ''
$lnk.WorkingDirectory = $destino
$lnk.Description = 'Croma - Color, rendimiento, perfiles de juego y monitor'
$lnk.Save()
if ($shell.CreateShortcut($enlace).TargetPath -ne $exe) { throw 'No se pudo verificar el acceso directo.' }
Write-Output $enlace
if (Get-Process -Name Croma -ErrorAction SilentlyContinue) {
    Write-Output 'Cierra Croma y vuelve a abrirla desde Inicio para cargar la nueva version.'
}
