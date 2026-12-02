#requires -Version 7.0
param([string] $StarterContentDirectory = '', [switch] $Publish)
$ErrorActionPreference = 'Stop'
$engine = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$directory = Join-Path $engine ('artifacts/ProjectTemplateChecks-' + [Guid]::NewGuid().ToString('N') + '/Path With Spaces')
$arguments = @{ Name = 'TemplateSmoke'; Directory = $directory }
if ($StarterContentDirectory) { $arguments.StarterContentDirectory = $StarterContentDirectory }
& (Join-Path $engine 'CreateProject.ps1') @arguments
$root = Join-Path $directory 'TemplateSmoke'
$program = Join-Path $root 'TemplateSmoke/Program.cs'
$before = (Get-FileHash -LiteralPath $program).Hash
$rejected = $false
try { & (Join-Path $engine 'CreateProject.ps1') @arguments } catch { $rejected = $true }
if (!$rejected -or (Get-FileHash -LiteralPath $program).Hash -ne $before) { throw 'Existing destination was not protected.' }
Get-ChildItem -LiteralPath $root -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in '.cs','.csproj','.ini','.level','.json','.ps1' } | ForEach-Object {
    if ((Get-Content -LiteralPath $_.FullName -Raw) -match 'ProjectA(?:[.,/\\]|$)') { throw "Unexpected ProjectA dependency: $($_.FullName)" }
}
function Smoke([string] $Exe, [string] $Label)
{
    $output = Join-Path $directory ($Label + '.out.log')
    $errors = Join-Path $directory ($Label + '.err.log')
    $process = Start-Process -FilePath $Exe -ArgumentList '--smoke-test' -WorkingDirectory $env:TEMP -WindowStyle Hidden -PassThru -RedirectStandardOutput $output -RedirectStandardError $errors
    if (!$process.WaitForExit(30000)) { Stop-Process -Id $process.Id; throw "$Label timed out." }
    if ($process.ExitCode -ne 0) { throw "$Label failed: $(Get-Content -LiteralPath $errors -Raw)" }
    if ((Get-Content -LiteralPath $output -Raw) -notmatch 'rendered four frames') { throw "$Label did not confirm rendering." }
    Write-Host "PASS: $Label starts from a different working directory."
}
Smoke (Join-Path $root 'TemplateSmoke/bin/Debug/net8.0/TemplateSmoke.exe') 'Game'
Smoke (Join-Path $root 'TemplateSmoke.Editor/bin/Debug/net8.0/TemplateSmokeEditor.exe') 'Editor'
# A second editor launch must restore a different saved level instead of StartupLevel.
$content = [IO.Path]::GetFullPath((Join-Path $root 'TemplateSmoke/Content'))
$identity = $content.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
if ([OperatingSystem]::IsWindows()) { $identity = $identity.ToUpperInvariant() }
$id = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($identity)))
$session = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) ('ProjectShockGL/Editor/' + $id + '.json')
$remembered = Join-Path $content 'Levels/Remembered.level'
Copy-Item -LiteralPath (Join-Path $content 'Levels/SampleLevel.level') -Destination $remembered
[IO.File]::WriteAllText($session, (ConvertTo-Json $remembered))
Smoke (Join-Path $root 'TemplateSmoke.Editor/bin/Debug/net8.0/TemplateSmokeEditor.exe') 'RestoredEditor'
if ((Get-Content -LiteralPath $session -Raw | ConvertFrom-Json) -ne $remembered) { throw 'Editor did not preserve the restored level.' }
Write-Host 'PASS: editor restores the last saved level before the starter-level fallback.'
$checks = Join-Path $directory 'FlightChecks'
New-Item -ItemType Directory -Path $checks | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FlightChecks.csproj.template') -Destination (Join-Path $checks 'FlightChecks.csproj')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FlightProgram.cs.template') -Destination (Join-Path $checks 'Program.cs')
& dotnet run --project (Join-Path $checks 'FlightChecks.csproj') -- (Join-Path $root 'TemplateSmoke/Content')
if ($LASTEXITCODE -ne 0) { throw 'Flight checks failed.' }
if ($Publish)
{
    & (Join-Path $root 'Publish.ps1')
    if (!(Test-Path -LiteralPath (Join-Path $root 'dist/DefaultSettings.ini'))) { throw 'Missing published settings.' }
    if ((Get-Content (Join-Path $root 'dist/DefaultSettings.ini') -Raw) -match '(?m)^CustomPath=\S') { throw 'Published Content still points to development files.' }
    Smoke (Join-Path $root 'dist/TemplateSmoke.exe') 'PublishedGame'
    Smoke (Join-Path $root 'dist/Editor.exe') 'PublishedEditor'
}
Write-Host "All project template checks passed. Generated files: $root"
