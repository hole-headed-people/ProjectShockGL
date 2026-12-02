#requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $GameProject,
    [Parameter(Mandatory)] [string] $EditorProject
)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$GameProject = (Resolve-Path -LiteralPath $GameProject).ProviderPath
$EditorProject = (Resolve-Path -LiteralPath $EditorProject).ProviderPath
$gameDirectory = Split-Path -Parent $GameProject
$editorDirectory = Split-Path -Parent $EditorProject

function Get-AssemblyName($project)
{
    $name = dotnet msbuild $project -nologo -getProperty:AssemblyName -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
    if ($LASTEXITCODE -ne 0 -or !$name) { throw "Cannot determine AssemblyName for $project." }
    return $name.Trim()
}

$gameAssembly = Get-AssemblyName $GameProject
$editorAssembly = Get-AssemblyName $EditorProject

$stage = Join-Path $projectRoot ('.publish-' + [Guid]::NewGuid().ToString('N'))
$destination = Join-Path $projectRoot 'dist'
$buildCache = Join-Path $projectRoot '.build'
$publishRoot = Join-Path $buildCache ('SingleFilePublish-' + [Guid]::NewGuid().ToString('N'))
$gameOutput = Join-Path $publishRoot 'Game'
$editorOutput = Join-Path $publishRoot 'Editor'

$gameSettings = Get-Content -LiteralPath (Join-Path $gameDirectory 'DefaultSettings.ini') -Raw
$gameSection = [regex]::Match($gameSettings, '(?im)^\s*\[Game\][ \t]*\r?\n(?<body>[\s\S]*?)(?=^[ \t]*\[|\z)')
$gameName = [regex]::Match($gameSection.Groups['body'].Value, '(?im)^[ \t]*Name[ \t]*=([^\r\n]*)').Groups[1].Value.Trim()
if (!$gameName -or $gameName.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
    $gameName.EndsWith('.') -or $gameName -match '^(Editor$|(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$))')
{
    throw 'DefaultSettings.ini must define a valid Windows filename in [Game] Name, distinct from Editor.'
}
$gameExe = "$gameName.exe"
$editorExe = 'Editor.exe'

function Publish-Launcher($project, $output)
{
    dotnet publish $project -c Release -r win-x64 --self-contained true --artifacts-path $buildCache -o $output -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:NuGetAudit=false -m:1
    if ($LASTEXITCODE -ne 0) { throw "Publication failed for $project; previous dist is unchanged." }
}

Push-Location $projectRoot
try
{
    Publish-Launcher $GameProject $gameOutput
    Publish-Launcher $EditorProject $editorOutput
}
finally { Pop-Location }

New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item -LiteralPath (Join-Path $gameOutput "$gameAssembly.exe") -Destination (Join-Path $stage $gameExe)
Copy-Item -LiteralPath (Join-Path $editorOutput "$editorAssembly.exe") -Destination (Join-Path $stage $editorExe)
Copy-Item -LiteralPath (Join-Path $editorOutput 'Icons') -Destination $stage -Recurse

# Silk.NET resolves GLFW from the launcher directory.
$gameProjectName = [IO.Path]::GetFileNameWithoutExtension($GameProject)
Copy-Item -LiteralPath (Join-Path $buildCache "bin/$gameProjectName/release_win-x64/glfw3.dll") -Destination $stage

# The game owns the resource tree and shared default configuration.
$sourceContent = Join-Path $gameDirectory 'Content'
$stagedContent = Join-Path $stage 'Content'
Copy-Item -LiteralPath $sourceContent -Destination $stagedContent -Recurse -Force
foreach ($settingsName in @('DefaultSettings.ini', 'EditorSettings.ini'))
{
    $sourceFolder = if ($settingsName -eq 'DefaultSettings.ini') { $gameDirectory } else { $editorDirectory }
    $text = Get-Content -LiteralPath (Join-Path $sourceFolder $settingsName) -Raw
    $text = [regex]::Replace($text, '(?m)^CustomPath=.*$', 'CustomPath=')
    $text = [regex]::Replace($text, '(?m)^Path=.*$', 'Path=Content')
    if ($settingsName -eq 'EditorSettings.ini')
    {
        $text = [regex]::Replace($text, '(?m)^DefaultPath=.*$', 'DefaultPath=DefaultSettings.ini')
        if ($text -match '(?m)^\[Play\][ \t]*\r?$')
        {
            $text = [regex]::Replace($text, '(?ms)(^\[Play\][ \t]*\r?\n)(.*?)(?=^\[|\z)', {
                param($match)
                $body = $match.Groups[2].Value
                if ($body -match '(?m)^Executable=')
                    { $body = [regex]::Replace($body, '(?m)^Executable=[^\r\n]*', "Executable=$gameExe") }
                else { $body += "Executable=$gameExe`n" }
                return $match.Groups[1].Value + $body
            })
        }
        else { $text += "`n[Play]`nExecutable=$gameExe`n" }
    }
    $text = [regex]::Replace($text, '(?m)^Icon=(?<path>[^\r\n]+)', {
        param($match)
        $iconPath = $match.Groups['path'].Value.Trim()
        if (![IO.Path]::IsPathFullyQualified($iconPath)) { return $match.Value }
        $relativeIcon = [IO.Path]::GetRelativePath($sourceContent, $iconPath)
        if ([IO.Path]::IsPathRooted($relativeIcon) -or $relativeIcon -match '^\.\.(?:[\\/]|$)')
        {
            throw "Absolute window icon must be inside Content: $iconPath"
        }
        return 'Icon=Content/' + $relativeIcon.Replace('\', '/')
    })
    Set-Content -LiteralPath (Join-Path $stage $settingsName) -Value $text
}
# Verify the complete content tree before replacing dist.
foreach ($asset in Get-ChildItem -LiteralPath $sourceContent -Recurse -File -Force)
{
    $relativePath = [IO.Path]::GetRelativePath($sourceContent, $asset.FullName)
    if (-not (Test-Path -LiteralPath (Join-Path $stagedContent $relativePath) -PathType Leaf))
    {
        throw "Missing content file: $relativePath. Previous dist is unchanged."
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $stage $gameExe)) -or
    -not (Test-Path -LiteralPath (Join-Path $stage $editorExe)))
{
    throw 'The game or editor launcher is missing.'
}

# Only move validated directories directly within this project root.
foreach ($directory in @($stage, $destination))
{
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($directory)) -ne $projectRoot)
    {
        throw 'Unexpected publication target.'
    }
}
if (Test-Path -LiteralPath $destination)
{
    $backup = Join-Path $projectRoot ('dist.backup-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,6))
    Move-Item -LiteralPath $destination -Destination $backup
    Write-Host "Previous publication preserved: $backup"
}
Move-Item -LiteralPath $stage -Destination $destination
Write-Host "Published game and editor: $destination"
