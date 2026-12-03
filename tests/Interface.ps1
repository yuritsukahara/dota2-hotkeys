param([string]$Exe = (Join-Path (Split-Path -Parent $PSScriptRoot) 'Dota2Hotkeys.exe'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).ProviderPath)

function Assert-True($ok, $case) {
    if (!$ok) { throw "Failed: $case" }
    Write-Host "OK - $case"
}
function Pump($window) { $window.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::ApplicationIdle) }
function Click-Control($window, $name) {
    $window.FindName($name).RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Pump $window
}

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$fixture = Join-Path $temp ('Dota2Hotkeys.UI.' + [guid]::NewGuid().ToString('N'))
$pref = Join-Path $fixture 'language.txt'
try {
    $cfg = Join-Path $fixture 'userdata\111\570\remote\cfg'
    [void][IO.Directory]::CreateDirectory($cfg)
    [IO.File]::WriteAllText((Join-Path $cfg 'dotakeys_personal.lst'), '"KeyBindings" { "Keys" {} }')
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture 'userdata\222\570'))
    $ui = [Dota2Hotkeys.MainWindow]::new($fixture, $pref)
    $w = $ui.Window
    $w.WindowStartupLocation = 'Manual'
    $w.Left = -3000
    $w.ShowInTaskbar = $false
    $w.ShowActivated = $false
    $w.Show()
    Pump $w
    Assert-True ($w.FindName('LangPT').IsChecked -and $w.FindName('Apply').Content -eq 'Importar hotkeys') 'Portuguese on first launch'
    Assert-True ($null -ne $w.FindName('BrandLogo').Source -and $null -ne [Windows.Shell.WindowChrome]::GetWindowChrome($w)) 'Embedded logo and integrated Windows caption'
    $w.FindName('Target').SelectedIndex = 0
    $account = $w.FindName('Target').SelectedItem
    $w.FindName('GameKeys').IsChecked = $false
    $w.FindName('LangEN').IsChecked = $true
    Pump $w
    Assert-True ($w.FindName('Apply').Content -eq 'Import hotkeys' -and $w.FindName('SteamStatus').Text -eq '2 Dota accounts') 'English static and dynamic labels'
    Assert-True ($account -eq $w.FindName('Target').SelectedItem -and $account.Name -eq 'Account 222' -and !$w.FindName('GameKeys').IsChecked) 'Switch preserves accounts and manually unchecked hotkeys'
    $w.FindName('BackupTab').IsChecked = $true
    $w.FindName('BackupAccount').SelectedItem = $account
    Click-Control $w 'Save'
    Assert-True ($w.FindName('Notice').Text -match 'no hotkeys to save') 'Translated application errors'
    $w.FindName('LangPT').IsChecked = $true
    Pump $w
    Assert-True ($w.FindName('BackupTab').IsChecked -and $w.FindName('Notice').Text -match 'hotkeys para salvar') 'Switch preserves the current tab and translates the active error'
    $w.FindName('LangEN').IsChecked = $true
    Click-Control $w 'MaximizeWindow'
    Assert-True ($w.WindowState -eq 'Maximized' -and $w.FindName('MaximizeWindow').ToolTip -eq 'Restore window') 'Maximize from integrated header'
    Click-Control $w 'MaximizeWindow'
    Assert-True ($w.WindowState -eq 'Normal') 'Restore from integrated header'
    Click-Control $w 'MinimizeWindow'
    Assert-True ($w.WindowState -eq 'Minimized') 'Minimize from integrated header'
    Click-Control $w 'CloseWindow'
    Assert-True (!$w.IsVisible) 'Close from integrated header'
    $reopened = [Dota2Hotkeys.MainWindow]::new($fixture, $pref).Window
    Assert-True ($reopened.FindName('LangEN').IsChecked -and $reopened.FindName('Save').Content -eq 'Create backup') 'Saved language survives a new window'
    $reopened.Close()
} finally {
    if ($w -and $w.IsVisible) { $w.Close() }
    if (Test-Path -LiteralPath $fixture) {
        $resolved = (Resolve-Path -LiteralPath $fixture).ProviderPath
        if ([IO.Path]::GetDirectoryName($resolved) -eq $temp.TrimEnd('\') -and
            [IO.Path]::GetFileName($resolved) -match '^Dota2Hotkeys\.UI\.[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
