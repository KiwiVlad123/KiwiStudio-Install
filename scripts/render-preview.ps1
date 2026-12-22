$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/KiwiStudio'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
$reader = [Xml.XmlReader]::Create((Join-Path $project 'UI/window.xaml'))
try { $window = [Windows.Markup.XamlReader]::Load($reader) } finally { $reader.Dispose() }
function Load-PreviewImage([string]$Name) {
    $image = New-Object Windows.Media.Imaging.BitmapImage
    $image.BeginInit()
    $image.CacheOption = [Windows.Media.Imaging.BitmapCacheOption]::OnLoad
    $image.UriSource = New-Object Uri((Join-Path $project ('Assets/' + $Name)))
    $image.EndInit()
    $image.Freeze()
    return $image
}
$window.FindName('heroArt').Source = Load-PreviewImage 'hero.png'
$logo = Load-PreviewImage 'logo.png'
$window.FindName('brandLogo').Source = $logo
$window.FindName('chromeLogo').Source = $logo
$window.FindName('pageDescription').Text = 'Управление загрузками и установкой файлов.'
$window.FindName('statActive').Text = '2'
$window.FindName('statSpeed').Text = '24,8 МиБ/с'
$window.FindName('statDone').Text = '8'
$window.FindName('countText').Text = '2'
$window.FindName('emptyPanel').Visibility = 'Collapsed'
$window.FindName('navOwn').Background = [Windows.Media.BrushConverter]::new().ConvertFromString('#49316B')
$window.FindName('navOwn').BorderBrush = [Windows.Media.BrushConverter]::new().ConvertFromString('#B68AFF')
$window.FindName('navOwn').Foreground = [Windows.Media.Brushes]::White
Add-Type -Path (Join-Path $project 'UI/RowModel.cs') -ReferencedAssemblies @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll'
)
$rows = New-Object 'System.Collections.ObjectModel.ObservableCollection[DownloadRow]'
$r1 = New-Object DownloadRow
$r1.Name = 'Game files.zip'; $r1.Status = 'Загрузка'; $r1.Subtitle = 'D:\Games'
$r1.Glyph = [string][char]0xE7C3; $r1.Percent = 64; $r1.ShowProgress = $true
$r1.Metrics = '128,0 ГиБ / 200,0 ГиБ · 64,0% · 24,8 МиБ/с'; $r1.Eta = 'Осталось 49 мин'
$r1.CanPause = $true; $r1.CanStop = $true; $rows.Add($r1)
$r2 = New-Object DownloadRow
$r2.Name = 'Textures.zip'; $r2.Status = 'Пауза'; $r2.Subtitle = 'D:\Games'
$r2.Glyph = [string][char]0xE7C3; $r2.Percent = 31; $r2.ShowProgress = $true
$r2.Metrics = '3,1 ГиБ / 10,0 ГиБ · 31,0%'; $r2.CanResume = $true; $r2.CanStop = $true
$rows.Add($r2)
$window.FindName('cards').ItemsSource = $rows
$content = $window.Content
$size = New-Object Windows.Size(1140,900)
$content.Measure($size)
$content.Arrange((New-Object Windows.Rect(0,0,1140,900)))
$content.UpdateLayout()
$frame = New-Object Windows.Threading.DispatcherFrame
[void][Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvoke(
    [Windows.Threading.DispatcherPriority]::ApplicationIdle, [Action]{ $frame.Continue = $false })
[Windows.Threading.Dispatcher]::PushFrame($frame)
$content.UpdateLayout()
$render = New-Object Windows.Media.Imaging.RenderTargetBitmap(1140,900,96,96,[Windows.Media.PixelFormats]::Pbgra32)
$render.Render($content)
$encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($render))
$stream = [IO.File]::Create((Join-Path (Split-Path $PSScriptRoot -Parent) 'docs/images/preview.png'))
try { $encoder.Save($stream) } finally { $stream.Dispose() }
'Preview rendered'
