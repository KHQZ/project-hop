# Builds ProjectHop.exe with the C# compiler that ships with Windows (.NET Framework 4). Nothing to install.
#   .\build.ps1                      -> dist\ProjectHop.exe with the built-in pixel buddy icon
#   .\build.ps1 -Image my-pic.png    -> same, but your own picture becomes the icon and the logo
param(
  [string]$Image,
  [string]$Out = (Join-Path $PSScriptRoot 'dist')
)
$ErrorActionPreference = 'Stop'
$fw  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$src = Join-Path $PSScriptRoot 'src'
$lib = Join-Path $PSScriptRoot 'lib'
New-Item -ItemType Directory -Force $Out | Out-Null
$exe = Join-Path $Out 'ProjectHop.exe'
$ico = Join-Path $Out 'icon.ico'
$common = @('/nologo', '/target:winexe', '/optimize+',
  "/resource:$src\Main.xaml,Main.xaml", '/r:System.Web.Extensions.dll', '/r:System.dll', '/r:System.Drawing.dll', '/platform:x64',
  "/r:$lib\Microsoft.Web.WebView2.Core.dll", "/r:$lib\Microsoft.Web.WebView2.Wpf.dll",
  "/resource:$lib\Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll", "/resource:$lib\Microsoft.Web.WebView2.Wpf.dll,Microsoft.Web.WebView2.Wpf.dll", "/resource:$lib\WebView2Loader.dll,WebView2Loader.dll",
  "/r:$fw\WPF\PresentationFramework.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\WindowsBase.dll",
  "/r:$fw\System.Xaml.dll", '/r:Microsoft.CSharp.dll', '/r:System.Core.dll')

function Invoke-Csc([string[]]$extra) {
  & $csc @common @extra "/out:$exe" "$src\ProjectHop.cs" "$src\PhoneLink.cs"
  if ($LASTEXITCODE) { throw 'compile failed' }
}

# 1) build once without an icon
Invoke-Csc @()

# 2) make the icon
Remove-Item (Join-Path $Out 'custom.png') -ErrorAction SilentlyContinue
if ($Image) {
  Add-Type -AssemblyName System.Drawing
  $pic = [Drawing.Image]::FromFile((Resolve-Path $Image))
  $side = [Math]::Min($pic.Width, $pic.Height)
  $crop = New-Object Drawing.Rectangle ([int](($pic.Width - $side) / 2)), ([int](($pic.Height - $side) / 2)), $side, $side
  $sizes = 16, 24, 32, 48, 64, 128, 256
  $pngs = New-Object 'System.Collections.Generic.List[byte[]]'
  foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = if ($side -lt $s) { 'NearestNeighbor' } else { 'HighQualityBicubic' }
    $g.PixelOffsetMode = 'Half'
    $g.DrawImage($pic, (New-Object Drawing.Rectangle 0, 0, $s, $s), $crop, 'Pixel'); $g.Dispose()
    $ms = New-Object IO.MemoryStream; $bmp.Save($ms, 'Png'); $pngs.Add($ms.ToArray())
    if ($s -eq 256) { $bmp.Save((Join-Path $Out 'custom.png'), 'Png') }
    $bmp.Dispose()
  }
  $pic.Dispose()
  $w = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
  $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
  $off = 6 + 16 * $sizes.Count
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $v = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$v); $w.Write([byte]$v); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$pngs[$i].Length); $w.Write([int]$off); $off += $pngs[$i].Length
  }
  foreach ($p in $pngs) { $w.Write($p) }
  $w.Close()
} else {
  Start-Process -Wait -FilePath $exe -ArgumentList '--make-icon', "`"$ico`""
}

# 3) build again with the icon inside the exe
Invoke-Csc @("/win32icon:$ico")
"built $exe"
