param([string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$exe = Join-Path $OutputDirectory 'Dota2Hotkeys.exe'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path "$framework\csc.exe")) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.IO.Compression.dll',
    'System.Xaml.dll','System.Windows.Forms.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$arguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/codepage:65001','/utf8output')
foreach ($name in $refs) { $arguments += "/reference:$(Join-Path $framework $name)" }
$arguments += "/win32manifest:$PSScriptRoot\app.manifest","/resource:$PSScriptRoot\Main.xaml,Main.xaml",
    "/resource:$PSScriptRoot\assets\tangoleague-logo.png,tangoleague-logo.png","/resource:$PSScriptRoot\Messages.xml,Messages.xml",
    "/win32icon:$PSScriptRoot\app.ico","/resource:$PSScriptRoot\app.ico,app.ico","/out:$exe"
$arguments += @('Steam.cs','SteamLocator.cs','Hotkeys.cs','Language.cs','Program.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
& "$framework\csc.exe" @arguments
if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao ($LASTEXITCODE)." }
Get-Item -LiteralPath $exe | Select-Object FullName,Length
