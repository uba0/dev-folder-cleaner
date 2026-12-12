param([switch]$Test, [switch]$Package)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.8 or later is required.' }
$output = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu "/win32manifest:$PSScriptRoot\app.manifest" "/out:$output\DevFolderCleaner.exe" /reference:System.dll /reference:System.Core.dll "/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF" "/resource:$PSScriptRoot\src\Main.xaml,Main.xaml" /reference:WindowsBase.dll /reference:PresentationCore.dll /reference:PresentationFramework.dll /reference:System.Xaml.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
Write-Host "Built $output\DevFolderCleaner.exe"
if ($Test) {
    & $compiler /nologo /target:exe "/out:$output\ScannerTests.exe" /reference:System.dll /reference:System.Core.dll "/reference:$output\DevFolderCleaner.exe" "$PSScriptRoot\tests\ScannerTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & "$output\ScannerTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
if ($Package) {
    $portable = Join-Path $output 'DevFolderCleaner-windows.zip'
    Compress-Archive -Path "$output\DevFolderCleaner.exe", "$PSScriptRoot\README.md", "$PSScriptRoot\LICENSE" -DestinationPath $portable -Force
    $sourceZip = Join-Path $output 'DevFolderCleaner-source.zip'
    Compress-Archive -Path "$PSScriptRoot\src", "$PSScriptRoot\tests", "$PSScriptRoot\.github", "$PSScriptRoot\.gitignore", "$PSScriptRoot\app.manifest", "$PSScriptRoot\build.ps1", "$PSScriptRoot\README.md", "$PSScriptRoot\LICENSE" -DestinationPath $sourceZip -Force
    Get-FileHash -Algorithm SHA256 -LiteralPath "$output\DevFolderCleaner.exe", $portable, $sourceZip | ForEach-Object { $_.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_.Path) } | Set-Content -LiteralPath "$output\SHA256SUMS.txt" -Encoding ascii
    Write-Host "Packaged portable app and source archives in $output"
}

