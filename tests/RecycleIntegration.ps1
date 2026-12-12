# Interactive local integration test. Recycles and restores ONLY its own generated fixture.
# Run with Windows PowerShell (powershell.exe -STA), after build.ps1.
$ErrorActionPreference = 'Stop'
[Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot '..\dist\DevFolderCleaner.exe')) | Out-Null
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('dfc-recycle-test-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $fixture 'project'
$dependencies = Join-Path $project 'node_modules'
New-Item -ItemType Directory -Path $dependencies -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $project 'package.json'), '{}')
[IO.File]::WriteAllText((Join-Path $project 'source.js'), 'source must survive')
[IO.File]::WriteAllText((Join-Path $dependencies 'fixture.txt'), 'recover this exact content')
$candidate = New-Object DevFolderCleaner.Candidate
$candidate.Path = $dependencies
[DevFolderCleaner.Scanner]::ValidateForRecycle($fixture, $candidate)
[DevFolderCleaner.RecycleBin]::Move($dependencies, [IntPtr]::Zero)
if (Test-Path -LiteralPath $dependencies) { throw 'Fixture did not leave its original location.' }
if ([IO.File]::ReadAllText((Join-Path $project 'source.js')) -ne 'source must survive') { throw 'Source changed.' }
$shell = New-Object -ComObject Shell.Application
$bin = $shell.Namespace(10)
$matches = @($bin.Items() | Where-Object { $_.ExtendedProperty('System.Recycle.DeletedFrom') -eq $project -and $_.Name -eq 'node_modules' })
if ($matches.Count -ne 1) { throw "Expected exactly one recoverable test folder. Fixture: $fixture" }
$matches[0].InvokeVerb('undelete')
$deadline = [DateTime]::UtcNow.AddSeconds(15)
while (-not (Test-Path -LiteralPath (Join-Path $dependencies 'fixture.txt')) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
if ([IO.File]::ReadAllText((Join-Path $dependencies 'fixture.txt')) -ne 'recover this exact content') { throw 'Restore content mismatch.' }
Write-Host 'PASS: Actual shell recycling, Recycle Bin presence, source preservation, and exact-content restore.'
# Resolved target must be an immediate child of TEMP, with this test's unique prefix.
$resolved = [IO.Path]::GetFullPath($fixture)
$parent = [IO.Path]::GetDirectoryName($resolved).TrimEnd('\')
if ($parent -ne [IO.Path]::GetTempPath().TrimEnd('\') -or -not [IO.Path]::GetFileName($resolved).StartsWith('dfc-recycle-test-')) { throw 'Unexpected cleanup target.' }
Remove-Item -LiteralPath $resolved -Recurse -Force
