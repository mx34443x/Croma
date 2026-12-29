#requires -Version 7.2
# Compila y verifica de forma local. Solo -Publicar crea una entrega en GitHub.
param([switch]$Publicar)
$ErrorActionPreference = 'Stop'
$project = 'mx34443x/Croma'
$keyName = 'Croma.Updates.mx34443x.v1'

function Get-CromaPackage([string]$name, [string]$program) {
    $package = Get-Item -LiteralPath $name
    $exe = Get-Item -LiteralPath $program
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $contents = ($archive.Entries | Select-Object -ExpandProperty FullName | Sort-Object) -join ','
        if ($contents -ne 'Croma.exe,Guia.txt,Instalar.ps1') { throw "Contenido inesperado en $name." }
        $entry = $archive.GetEntry('Croma.exe').Open()
        try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($entry)) }
        finally { $entry.Dispose() }
    } finally { $archive.Dispose() }
    if ($hash -ne (Get-FileHash -LiteralPath $exe.FullName).Hash -or $exe.VersionInfo.ProductName -ne 'Croma' -or
        $exe.VersionInfo.ProductVersion.Split('+')[0] -ne $version) { throw "Ejecutable de $name no verificado." }
    return [ordered]@{ Size=$package.Length; Sha256=(Get-FileHash -LiteralPath $name).Hash; ExeSha256=$hash }
}

function Assert-CromaSource {
    if ((git remote get-url origin) -ne "https://github.com/$project.git" -or
        (git branch --show-current) -ne 'main' -or (git status --porcelain) -or
        (git rev-parse HEAD) -ne $revision) { throw 'Revisa el origen y guarda todos los cambios en main antes de publicar.' }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $version = ([xml](Get-Content -Raw -LiteralPath .\src\Croma.csproj)).Project.PropertyGroup.Version
    if ($version -notmatch '^[1-9][0-9]*\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Se requiere una versión estable X.Y.Z.' }
    $tag = "v$version"
    $revision = git rev-parse HEAD
    if ($Publicar) {
        Assert-CromaSource
        $gh = Join-Path $env:LOCALAPPDATA 'Programs\GitHub CLI\gh.exe'
        if (!(Test-Path -LiteralPath $gh)) { $gh = (Get-Command gh.exe -CommandType Application).Source }
        if ((& $gh api user --hostname github.com --jq '.login') -ne 'mx34443x') { throw 'Comprueba la cuenta de GitHub CLI.' }
        $latest = & $gh api "repos/$project/releases/latest" --hostname github.com --jq '.tag_name'
        if ($LASTEXITCODE -ne 0 -or $latest -notmatch '^v\d+\.\d+\.\d+$' -or [version]$version -le [version]$latest.Substring(1)) {
            throw 'Comprueba GitHub. La nueva versión debe ser posterior a la última publicada.'
        }
        if (git ls-remote --tags origin "refs/tags/$tag") { throw "La etiqueta $tag ya está publicada." }
        if ($LASTEXITCODE -ne 0) { throw 'No se pudieron leer las etiquetas.' }
        if ((git tag --list $tag) -and (git rev-list -n 1 $tag) -ne $revision) { throw "La etiqueta local $tag apunta a otro commit." }
    }
    $notes = ((Get-Content -Raw -LiteralPath .\CAMBIOS.md) -split '(?m)^# Croma ', 3)[1]
    if (!$notes -or !$notes.StartsWith("$version" + [char]10) -and !$notes.StartsWith("$version" + [char]13)) {
        throw 'Añade la versión al principio de CAMBIOS.md.'
    }
    if (![Security.Cryptography.CngKey]::Exists($keyName)) { throw 'Falta la clave de firma de Croma en este usuario de Windows.' }
    $work = New-Item -ItemType Directory -Force -Path .\artifacts
    $releaseNotes = Join-Path $work.FullName 'Notas.md'
    Set-Content -LiteralPath $releaseNotes -Value $notes.Substring($version.Length).Trim() -Encoding utf8NoBOM
    dotnet build .\tests\Pruebas.csproj -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'No se pudieron compilar las pruebas.' }
    $test = (Resolve-Path .\tests\bin\Release\net10.0-windows\win-x64\Pruebas.exe).Path
    Push-Location -LiteralPath $work.FullName
    try {
        & $test
        if ($LASTEXITCODE -ne 0) { throw 'Revisa las pruebas.' }
        & $test --pc
        if ($LASTEXITCODE -ne 0) { throw 'Revisa la recuperación del modo FPS.' }
    } finally { Pop-Location }

    & .\Compilar.ps1
    & .\Compilar.ps1 -Autonomo
    $lite = Get-CromaPackage 'Croma-Windows-Lite.zip' '.\Croma.exe'
    $full = Get-CromaPackage 'Croma-Windows.zip' '.\src\bin\standalone\Croma.exe'
    $document = [ordered]@{ Project=$project; Version=$version; Lite=$lite; Full=$full }
    $data = [Text.Encoding]::UTF8.GetBytes(($document | ConvertTo-Json -Compress -Depth 4))
    $key = [Security.Cryptography.CngKey]::Open($keyName)
    $signer = [Security.Cryptography.ECDsaCng]::new($key)
    try {
        $pub = [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
        if (!(Get-Content -Raw -LiteralPath .\src\Updates.cs).Contains('PublicKey = "' + $pub + '"')) {
            throw 'La clave de firma de Windows no corresponde a esta versión de Croma.'
        }
        $sig = $signer.SignData($data, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
        $manifest = [ordered]@{ Data=[Convert]::ToBase64String($data); Signature=[Convert]::ToBase64String($sig) }
        $manifest | ConvertTo-Json -Compress | Set-Content -LiteralPath .\Croma-update.json -Encoding utf8NoBOM
    } finally { $signer.Dispose(); $key.Dispose() }
    $files = @('Croma-Windows.zip','Croma-Windows-Lite.zip','Croma-update.json')
    $files | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant() + '  ' + $_ } |
        Set-Content -LiteralPath .\SHA256SUMS.txt -Encoding ascii
    & $test --paquetes
    if ($LASTEXITCODE -ne 0) { throw 'La actualización de prueba ha fallado.' }
    if (!$Publicar) { Write-Output "Paquetes firmados y verificados localmente para $tag."; return }

    Assert-CromaSource
    if (!(git tag --list $tag)) { git tag $tag $revision; if ($LASTEXITCODE -ne 0) { throw 'No se pudo crear la etiqueta local.' } }
    git push --atomic origin main "refs/tags/$tag"
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo subir el código. Revisa la rama remota.' }
    & $gh release create $tag @files SHA256SUMS.txt --repo "github.com/$project" --verify-tag --latest --notes-file $releaseNotes --title "Croma $version para Windows"
    if ($LASTEXITCODE -ne 0) { throw 'Revisa el estado de la publicación en GitHub antes de repetirla.' }
    & $test --canal
    if ($LASTEXITCODE -ne 0) { throw 'La publicación existe. Comprueba el canal de descargas de GitHub.' }
} finally { Pop-Location }
