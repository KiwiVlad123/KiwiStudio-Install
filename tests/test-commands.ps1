$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/KiwiStudio'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
Add-Type -Path (Join-Path $project 'UI/RowModel.cs') -ReferencedAssemblies @(
    "$fx\System.dll", "$fx\WPF\WindowsBase.dll", "$fx\WPF\PresentationCore.dll"
)
$reader = [Xml.XmlReader]::Create((Join-Path $project 'UI/window.xaml'))
try { $window = [Windows.Markup.XamlReader]::Load($reader) } finally { $reader.Dispose() }
$row = New-Object DownloadRow
$row.Key = 'test-id'
$row.CanPause = $true
$row.CanStop = $true
$row.CanResume = $true
$script:seen = @()
[DownloadRow]::ExecuteAction = [Action[string,string]]{ param($action,$key) $script:seen += ($action + ':' + $key) }
$card = $window.FindResource('DownloadCard').LoadContent()
$card.DataContext = $row
$frame = New-Object Windows.Threading.DispatcherFrame
[void][Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvoke(
    [Windows.Threading.DispatcherPriority]::ApplicationIdle, [Action]{ $frame.Continue = $false })
[Windows.Threading.Dispatcher]::PushFrame($frame)
function Find-TestButtons($item) {
    if ($item -is [Windows.Controls.Button]) { $item }
    if ($item -is [Windows.DependencyObject]) {
        foreach ($child in [Windows.LogicalTreeHelper]::GetChildren($item)) {
            if ($child -is [Windows.DependencyObject]) { Find-TestButtons $child }
        }
    }
}
$buttons = @(Find-TestButtons $card)
foreach ($button in $buttons) {
    if ($null -eq $button.Command) { throw ('Missing command: ' + $button.Content) }
    $button.Command.Execute($null)
}
if ($script:seen.Count -ne 4) { throw ('Expected four commands, got ' + $script:seen.Count) }
'Commands tested: ' + ($script:seen -join ', ')
$reader = [Xml.XmlReader]::Create((Join-Path $project 'UI/details.xaml'))
try {
    $details = [Windows.Markup.XamlReader]::Load($reader)
    if (-not $details.FindName('detailText')) { throw 'Missing details control' }
    'Details XAML OK'
} finally { $reader.Dispose() }
