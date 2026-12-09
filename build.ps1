[CmdletBinding()]
param([switch]$Test)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'This application builds on Windows.'
}

$sdks = @(dotnet --list-sdks)
if ($LASTEXITCODE -ne 0) { throw 'Install the .NET SDK and run this script again.' }
$compiler = $null
foreach ($entry in $sdks) {
    if ($entry -match '^([^ ]+) \[(.+)\]$') {
        $candidate = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
        if (Test-Path -LiteralPath $candidate) { $compiler = $candidate }
    }
}
if (!$compiler) { throw 'The .NET SDK with Roslyn was not found.' }

$programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
$references = Join-Path $programFilesX86 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
if (!(Test-Path -LiteralPath (Join-Path $references 'mscorlib.dll'))) {
    throw 'Install the .NET Framework 4.7.2 Developer Pack.'
}

$metadataRoot = Join-Path $programFilesX86 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem -LiteralPath $metadataRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' -and [version]$_.Name -ge [version]'10.0.19041.0' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName 'Windows.winmd' } |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1
if (!$metadata) { throw 'Install Windows SDK 10.0.19041.0 or later with Windows.winmd.' }

$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET'
$winRt = Join-Path $frameworkRoot 'Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll'
if (!(Test-Path -LiteralPath $winRt)) {
    $winRt = Join-Path $frameworkRoot 'Framework\v4.0.30319\System.Runtime.WindowsRuntime.dll'
}
$runtime = Join-Path $frameworkRoot 'assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'
$frameworkAssemblies = @(
    'mscorlib', 'System', 'System.Core', 'System.Windows.Forms', 'System.Drawing', 'System.Xml',
    'System.Runtime.Serialization', 'System.Net.Http', 'System.Management', 'WindowsBase',
    'PresentationCore', 'UIAutomationClient', 'UIAutomationTypes',
    'Facades\System.Runtime.InteropServices.WindowsRuntime', 'Facades\System.Threading.Tasks'
)
$paths = @($frameworkAssemblies | ForEach-Object { Join-Path $references "$_.dll" })
$paths += $winRt, $runtime, $metadata
$referenceArgs = foreach ($path in $paths) {
    if (!(Test-Path -LiteralPath $path)) { throw "Missing build reference $path" }
    "/reference:$path"
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot src) -Filter '*.cs' -File |
    Sort-Object Name | Select-Object -ExpandProperty FullName)
$output = Join-Path $PSScriptRoot build
$null = New-Item -Path $output -ItemType Directory -Force
$icon = Join-Path $PSScriptRoot 'assets\TramNoiV11.ico'
$binary = Join-Path $output 'TramNoi.exe'
$options = @('/nologo', '/noconfig', '/nostdlib+', '/warnaserror+', '/utf8output', '/deterministic+')

& dotnet $compiler @options /target:winexe /optimize+ "/win32icon:$icon" "/out:$binary" @referenceArgs @sources
if ($LASTEXITCODE -ne 0) { throw 'Tram Noi build failed.' }
Write-Output $binary

if ($Test) {
    $testOutput = Join-Path $output tests
    $null = New-Item -Path $testOutput -ItemType Directory -Force
    foreach ($suite in 'VerifyModes', 'VerifyEffects', 'VerifyPalette', 'VerifyMenu', 'VerifySignals') {
        $testSource = Join-Path $PSScriptRoot "tests\$suite.cs"
        $testBinary = Join-Path $testOutput "$suite.exe"
        $testData = Join-Path $testOutput $suite
        $null = New-Item -Path $testData -ItemType Directory -Force
        & dotnet $compiler @options /target:exe "/main:TramNoi.$suite" "/out:$testBinary" @referenceArgs @sources $testSource
        if ($LASTEXITCODE -ne 0) { throw "Could not build $suite." }
        & $testBinary $testData
        if ($LASTEXITCODE -ne 0) { throw "$suite failed." }
    }
}
