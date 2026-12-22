param([string]$OutputName = 'KiwiStudio.exe')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$bitmap = New-Object Drawing.Bitmap(256,256)
$g = [Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([Drawing.Color]::Transparent)
function Make-Brush($Hex) { return (New-Object Drawing.SolidBrush([Drawing.ColorTranslator]::FromHtml($Hex))) }
$outline = New-Object Drawing.Drawing2D.GraphicsPath
$outline.AddArc(8,8,54,54,180,90)
$outline.AddArc(194,8,54,54,270,90)
$outline.AddArc(194,194,54,54,0,90)
$outline.AddArc(8,194,54,54,90,90)
$outline.CloseFigure()
$back = New-Object Drawing.Drawing2D.LinearGradientBrush((New-Object Drawing.Point(0,0)),(New-Object Drawing.Point(256,256)),[Drawing.ColorTranslator]::FromHtml('#493475'),[Drawing.ColorTranslator]::FromHtml('#151125'))
$g.FillPath($back,$outline)
$g.TranslateTransform(128,128)
$g.RotateTransform(-24)
$skin = Make-Brush '#6745A2'
$g.FillEllipse($skin,-91,-75,182,156)
$fleshPath = New-Object Drawing.Drawing2D.GraphicsPath
$fleshPath.AddEllipse(-85,-72,170,140)
$flesh = New-Object Drawing.Drawing2D.PathGradientBrush($fleshPath)
$flesh.CenterColor = [Drawing.ColorTranslator]::FromHtml('#E6C6FF')
$flesh.SurroundColors = @([Drawing.ColorTranslator]::FromHtml('#9859F5'))
$g.FillPath($flesh,$fleshPath)
$seed = Make-Brush '#38205F'
for ($i=0; $i -lt 24; $i++) {
    $a = 2 * [Math]::PI * $i / 24
    $state = $g.Save()
    $g.TranslateTransform([single](48*[Math]::Cos($a)),[single](39*[Math]::Sin($a)))
    $g.RotateTransform([single]($i*15+90))
    $g.FillEllipse($seed,-2.6,-6,5.2,12)
    $g.Restore($state)
}
$core = Make-Brush '#EAD5FF'
$g.FillEllipse($core,-27,-18,54,36)
$png = Join-Path $root 'logo.png'
$bitmap.Save($png,[Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bitmap.Dispose(); $outline.Dispose(); $back.Dispose()
$skin.Dispose(); $flesh.Dispose(); $fleshPath.Dispose(); $seed.Dispose(); $core.Dispose()
$image = [IO.File]::ReadAllBytes($png)
$ico = Join-Path $root 'logo.ico'
$stream = [IO.File]::Create($ico)
$writer = New-Object IO.BinaryWriter($stream)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]1)
$writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0)
$writer.Write([uint16]1); $writer.Write([uint16]32)
$writer.Write([uint32]$image.Length); $writer.Write([uint32]22); $writer.Write($image)
$writer.Dispose()
Add-Type -Path (Join-Path $root 'Artwork.cs') -ReferencedAssemblies 'System.Drawing.dll'
[LauncherArtwork]::Save((Join-Path $root 'hero.png'))
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
$references = @('System.dll','System.Core.dll','System.Xaml.dll','WindowsBase.dll','PresentationCore.dll',
    'PresentationFramework.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll',
    'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Windows.Forms.dll',
    'System.Drawing.dll','System.Management.dll')
$argsList = @('/nologo','/target:winexe','/optimize+','/codepage:65001',("/win32icon:"+$ico),
    ("/out:"+(Join-Path $root $OutputName)))
foreach ($ref in $references) {
    $path = Join-Path $fx $ref
    if (-not (Test-Path -LiteralPath $path)) { $path = Join-Path (Join-Path $fx 'WPF') $ref }
    $argsList += ("/reference:"+$path)
}
foreach ($name in @('window.xaml','details.xaml','link.xaml','logo.png','hero.png')) {
    $argsList += ("/resource:"+(Join-Path $root $name)+",KiwiStudio."+$name)
}
foreach ($source in @('Core.cs','RowModel.cs','Program.cs')) { $argsList += (Join-Path $root $source) }
& $compiler @argsList
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
