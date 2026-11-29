[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$workspaceSdk = Join-Path (Split-Path -Parent $root) '.tools\dotnet\dotnet.exe'
$dotnetCommand = if (Test-Path -LiteralPath $workspaceSdk) { $workspaceSdk } else { 'dotnet' }
$project = Join-Path $root 'src\PomodoroClock\PomodoroClock.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project -Raw
$version = $projectXml.Project.PropertyGroup.Version
$artifacts = Join-Path $root 'artifacts'
$publishDirectory = Join-Path $artifacts ('publish-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

$publishOptions = @(
    'publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true'
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
    '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none', '-p:DebugSymbols=false'
    '-o', $publishDirectory
)
& $dotnetCommand @publishOptions
if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed.' }

$exe = Join-Path $publishDirectory 'PomodoroClock.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Published application is missing.' }
$archive = Join-Path $artifacts "PomodoroClock-v$version-win-x64.zip"
Compress-Archive -LiteralPath $exe -DestinationPath $archive -Force
$sha256 = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$sha256  $(Split-Path -Leaf $archive)" | Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
Get-Item -LiteralPath $archive, "$archive.sha256", $exe | Select-Object FullName, Length
