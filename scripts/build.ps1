param([string]$OutputName = 'KiwiStudio.exe')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'src/KiwiStudio'
$assets = Join-Path $project 'Assets'
$fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework compiler not found.' }
$output = Join-Path $repo 'artifacts'
[IO.Directory]::CreateDirectory($output) | Out-Null
$references = @('System.dll','System.Core.dll','System.Xaml.dll','WindowsBase.dll','PresentationCore.dll',
    'PresentationFramework.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll',
    'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Windows.Forms.dll',
    'System.Drawing.dll','System.Management.dll')
$arguments = @('/nologo','/target:winexe','/optimize+','/codepage:65001',
    ('/win32icon:' + (Join-Path $assets 'logo.ico')), ('/out:' + (Join-Path $output $OutputName)))
foreach ($reference in $references) {
    $path = Join-Path $fx $reference
    if (-not (Test-Path -LiteralPath $path)) { $path = Join-Path (Join-Path $fx 'WPF') $reference }
    $arguments += ('/reference:' + $path)
}
foreach ($name in @('window.xaml','details.xaml','link.xaml','logo.png','hero.png')) {
    $folder = if ($name.EndsWith('.xaml')) { 'UI' } else { 'Assets' }
    $arguments += ('/resource:' + (Join-Path (Join-Path $project $folder) $name) + ',KiwiStudio.' + $name)
}
foreach ($source in @('Core/Transfers.cs','UI/RowModel.cs','UI/Program.cs','AssemblyInfo.cs')) {
    $arguments += (Join-Path $project $source)
}
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Write-Output (Join-Path $output $OutputName)
