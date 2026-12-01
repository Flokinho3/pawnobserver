# Builds the downloadable packages, each with its own SHA-256 file:
#   dist\PawnObserver-mod-<version>.zip      + .sha256
#   dist\PawnObserver-server-<version>.zip   + .sha256
# Usage:  powershell -ExecutionPolicy Bypass -File scripts\package.ps1 [-Version 0.1.0]
param(
    [string]$Version = '0.1.0',
    [string]$RimWorldManaged
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'dist'
$staging = Join-Path $dist 'staging'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }

function Invoke-Dotnet {
    & $dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') falhou" }
}

# Zip entries are written with "/" so the packages open correctly on any system.
function New-Package($folder, $zipPath) {
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        $base = (Resolve-Path $folder).Path.Length + 1
        Get-ChildItem $folder -Recurse -File | Sort-Object FullName | ForEach-Object {
            $name = $_.FullName.Substring($base).Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $name)
        }
    }
    finally { $zip.Dispose() }

    $hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLower()
    [System.IO.File]::WriteAllText("$zipPath.sha256", "$hash  $(Split-Path $zipPath -Leaf)`n")
    "$hash  $(Split-Path $zipPath -Leaf)"
}

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $dist | Out-Null

# Mod: extract into the RimWorld "Mods" folder.
$modArgs = @('build', (Join-Path $root 'PawnObserver\Source'), '-c', 'Release', '--no-incremental', "-p:Version=$Version")
if ($RimWorldManaged) { $modArgs += "-p:RimWorldManaged=$RimWorldManaged" }
Invoke-Dotnet @modArgs | Out-Host
$mod = Join-Path $staging 'mod\PawnObserver'
New-Item -ItemType Directory -Force "$mod\About", "$mod\Assemblies" | Out-Null
Copy-Item (Join-Path $root 'PawnObserver\About\About.xml') "$mod\About\"
Copy-Item (Join-Path $root 'PawnObserver\Assemblies\PawnObserver.dll') "$mod\Assemblies\"

# Server: the program and the web page side by side.
$server = Join-Path $staging 'server'
Invoke-Dotnet publish (Join-Path $root 'Server') -c Release -o "$server\Server" "-p:Version=$Version" | Out-Host
Remove-Item "$server\Server\web.config" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$server\Web" | Out-Null
foreach ($file in 'index.html', 'styles.css', 'app.js', 'camera.js', 'tasks.js') {
    Copy-Item (Join-Path $root "Web\$file") "$server\Web\"
}
Copy-Item (Join-Path $PSScriptRoot 'package-files\Iniciar servidor.cmd') $server
Copy-Item (Join-Path $PSScriptRoot 'package-files\LEIA-ME.txt') $server

$license = Join-Path $root 'LICENSE'
if (Test-Path $license) {
    Copy-Item $license $mod
    Copy-Item $license $server
}

New-Package (Join-Path $staging 'mod') (Join-Path $dist "PawnObserver-mod-$Version.zip")
New-Package $server (Join-Path $dist "PawnObserver-server-$Version.zip")
Remove-Item $staging -Recurse -Force
