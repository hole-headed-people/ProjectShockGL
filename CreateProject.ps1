#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Name,
    [Parameter(Mandatory)] [string] $Directory,
    [string] $EngineDirectory = $PSScriptRoot,
    [string] $StarterContentDirectory = '',
    [switch] $SkipBuild
)
$ErrorActionPreference = 'Stop'
$keywords = 'abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while'
if ($Name -notmatch '^[A-Za-z_][A-Za-z0-9_]*$' -or $keywords.Split(' ').Contains($Name) -or
    $Name -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]|Editor|ProjectShockGL|ProjectOxygenGL|ProjectShockGLEditor)$')
{
    throw 'Name must be a valid C# identifier and Windows directory name, for example MyGame.'
}
$EngineDirectory = (Resolve-Path -LiteralPath $EngineDirectory).ProviderPath
$Directory = [IO.Path]::GetFullPath($Directory)
if ([string]::IsNullOrWhiteSpace($StarterContentDirectory))
{
    $StarterContentDirectory = Join-Path $PSScriptRoot 'Templates/StarterContent'
}
$StarterContentDirectory = (Resolve-Path -LiteralPath $StarterContentDirectory).ProviderPath
$destination = Join-Path $Directory $Name
if ($destination.StartsWith([IO.Path]::TrimEndingDirectorySeparator($StarterContentDirectory) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))
    { throw 'The new project must not be created inside StarterContent.' }
if (Test-Path -LiteralPath $destination) { throw "Destination already exists; nothing will be overwritten: $destination" }
$shock = Join-Path $EngineDirectory 'ProjectShockGL/ProjectShockGL.csproj'
$oxygen = Join-Path $EngineDirectory 'ProjectOxygenGL/ProjectOxygenGL.csproj'
$editor = Join-Path $EngineDirectory 'ProjectShockGLEditor/ProjectShockGLEditor.csproj'
$icon = Join-Path $EngineDirectory 'ProjectShockGLEditor/Icons/Editor.ico'
$publish = Join-Path $PSScriptRoot 'Tools/Publish.ps1'
$templates = Join-Path $PSScriptRoot 'Templates'
foreach ($path in @($shock, $oxygen, $editor, $icon, $publish, $templates))
{
    if (!(Test-Path -LiteralPath $path)) { throw "Required project template resource is missing: $path" }
}
foreach ($relative in @('Levels/SampleLevel.level', 'Entities/PlayerStart.json', 'Textures/Default.jpg',
    'Fonts/NotoSans-Regular.ttf', 'PostProcessProfiles/Default.json', 'Shaders/Lit.vert', 'Shaders/Lit.frag',
    'Shaders/Unlit.vert', 'Shaders/Unlit.frag', 'Shaders/PostProcess.vert', 'Shaders/PostProcess.frag'))
{
    if (!(Test-Path -LiteralPath (Join-Path $StarterContentDirectory $relative)))
        { throw "StarterContent is missing $relative" }
}
# Do not pull game-specific entity classes into the new project.
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $StarterContentDirectory 'Entities') -Filter '*.json' -Recurse -File)
{
    $asset = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
    $assembly = ($asset.Class -split ',')[1].Trim()
    if ($assembly -notin @('ProjectShockGL', 'ProjectOxygenGL'))
        { throw "Starter entity depends on a game assembly: $($file.FullName) ($assembly)" }
}
function Invoke-DotNet([string[]] $Arguments)
{
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed: $($Arguments -join ' ')" }
}
function Xml-Path([string] $From, [string] $To)
{
    return [Security.SecurityElement]::Escape([IO.Path]::GetRelativePath($From, $To).Replace('\', '/'))
}
New-Item -ItemType Directory -Path $Directory -Force | Out-Null
$stage = Join-Path $Directory ('.create-' + $Name + '-' + [Guid]::NewGuid().ToString('N'))
$gamePath = Join-Path $stage $Name
$editorPath = Join-Path $stage "$Name.Editor"
New-Item -ItemType Directory -Path $gamePath, $editorPath, (Join-Path $gamePath 'Player') | Out-Null
# Relative references have the same meaning in the sibling staging and final folders.
$replacements = @{
    '__PROJECT__' = $Name
    '__SHOCK__' = (Xml-Path $gamePath $shock)
    '__OXYGEN__' = (Xml-Path $gamePath $oxygen)
    '__EDITOR__' = (Xml-Path $editorPath $editor)
    '__ICON__' = (Xml-Path $editorPath $icon)
}
function Write-Template([string] $Source, [string] $Target)
{
    $text = [IO.File]::ReadAllText((Join-Path $templates $Source))
    foreach ($entry in $replacements.GetEnumerator()) { $text = $text.Replace($entry.Key, $entry.Value) }
    [IO.File]::WriteAllText($Target, $text)
}
Write-Template 'Game/Program.cs.template' (Join-Path $gamePath 'Program.cs')
Write-Template 'Game/Game.cs.template' (Join-Path $gamePath 'Game.cs')
Write-Template 'README.md.template' (Join-Path $stage 'README.md')
Write-Template 'Game/FlyingCharacter.cs.template' (Join-Path $gamePath 'Player/FlyingCharacter.cs')
Write-Template 'Game/FlyingPlayer.cs.template' (Join-Path $gamePath 'Player/FlyingPlayer.cs')
Write-Template 'Game/DefaultSettings.ini.template' (Join-Path $gamePath 'DefaultSettings.ini')
Write-Template 'Game/Game.csproj.template' (Join-Path $gamePath "$Name.csproj")
Write-Template 'Editor/Program.cs.template' (Join-Path $editorPath 'Program.cs')
Write-Template 'Editor/EditorSettings.ini.template' (Join-Path $editorPath 'EditorSettings.ini')
Write-Template 'Editor/Editor.csproj.template' (Join-Path $editorPath "$Name.Editor.csproj")
Copy-Item -LiteralPath $StarterContentDirectory -Destination (Join-Path $gamePath 'Content') -Recurse
$publishText = [IO.File]::ReadAllText($publish)
$publishText = $publishText.Replace('[Parameter(Mandatory)] [string] $GameProject',
    '[string] $GameProject = (Join-Path $PSScriptRoot ''' + $Name + '/' + $Name + '.csproj'')')
$publishText = $publishText.Replace('[Parameter(Mandatory)] [string] $EditorProject',
    '[string] $EditorProject = (Join-Path $PSScriptRoot ''' + $Name + '.Editor/' + $Name + '.Editor.csproj'')')
[IO.File]::WriteAllText((Join-Path $stage 'Publish.ps1'), $publishText)
[IO.File]::WriteAllText((Join-Path $stage '.gitignore'), "**/bin/`n**/obj/`n.build/`ndist/`ndist.backup*/`n.publish-*/`n.idea/`n*.user`nimgui.ini`n")
Invoke-DotNet -Arguments @('new', 'sln', '-n', $Name, '-o', $stage)
$solution = Join-Path $stage "$Name.sln"
if (!(Test-Path -LiteralPath $solution)) { throw "Expected a .sln file. Use the .NET 8 SDK; generated files remain in $stage" }
Invoke-DotNet -Arguments @('sln', $solution, 'add', (Join-Path $gamePath "$Name.csproj"),
    (Join-Path $editorPath "$Name.Editor.csproj"), $shock, $oxygen, $editor)
foreach ($path in @($stage, $destination))
{
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($path)) -ne [IO.Path]::TrimEndingDirectorySeparator($Directory))
        { throw 'Unexpected project creation target.' }
}
Move-Item -LiteralPath $stage -Destination $destination
if (!$SkipBuild)
{
    try { Invoke-DotNet -Arguments @('build', (Join-Path $destination "$Name.sln"), '-v', 'minimal') }
    catch { throw "Project was created at $destination, but the build failed: $($_.Exception.Message)" }
}
Write-Host "Created project: $destination"
Write-Host "Open $Name.sln in Rider. Game: $Name. Editor: $Name.Editor."
Write-Host 'WASD: fly; mouse: look; Space/Ctrl: up/down; Shift: fast; Esc: release/capture cursor.'
Write-Host 'From the project root, run ./Publish.ps1 to publish the game and editor into dist.'
