$ErrorActionPreference = 'Stop'
$exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'Dota2Hotkeys.exe'
[void][Reflection.Assembly]::LoadFrom($exe)

function Assert-Equal($expected, $actual, $case) {
    if ($expected -ne $actual) { throw "Falhou: $case" }
    Write-Host "OK - $case"
}

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$fixture = Join-Path $temp ('Dota2Hotkeys.Tests.' + [guid]::NewGuid().ToString('N'))
$first = Join-Path $fixture 'volume-1'
$second = Join-Path $fixture 'volume-2'
$client = Join-Path $second 'Biblioteca local\Apps\Cliente personalizado'
$cancel = [Threading.CancellationTokenSource]::new()
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $first 'SteamLibrary\steamapps\common\dota 2 beta'))
    [void][IO.Directory]::CreateDirectory((Join-Path $first 'outro app\userdata'))
    [void][IO.Directory]::CreateDirectory((Join-Path $client 'userdata\123\570'))
    [IO.File]::WriteAllBytes((Join-Path $client 'steam.exe'), [byte[]]@())

    Assert-Equal $null ([Dota2Hotkeys.Steam]::SearchDirectories([string[]]@($first), $cancel.Token)) 'Ignora biblioteca de jogos e userdata de outro aplicativo'
    Assert-Equal $client ([Dota2Hotkeys.Steam]::SearchDirectories([string[]]@($first, $second), $cancel.Token)) 'Encontra o cliente em outra unidade e pasta personalizada'
    Assert-Equal $client ([Dota2Hotkeys.Steam]::Normalize((Join-Path $client 'userdata'))) 'Aceita a subpasta userdata'
    Assert-Equal $client ([Dota2Hotkeys.Steam]::Normalize(('"' + (Join-Path $client 'steam.exe') + '"'))) 'Aceita o caminho do executavel entre aspas'
    Assert-Equal $null ([Dota2Hotkeys.Steam]::Normalize((Join-Path $second 'removido'))) 'Ignora caminhos que deixaram de existir'
    $cancel.Cancel()
    $stopped = $false
    try { [void][Dota2Hotkeys.Steam]::SearchDirectories([string[]]@($first), $cancel.Token) }
    catch { $stopped = $_.Exception.GetBaseException() -is [OperationCanceledException] }
    Assert-Equal $true $stopped 'Interrompe a busca quando a janela fecha ou a pasta e escolhida'
} finally {
    $cancel.Dispose()
    if (Test-Path -LiteralPath $fixture) {
        $resolved = (Resolve-Path -LiteralPath $fixture).ProviderPath
        if ([IO.Path]::GetDirectoryName($resolved) -eq $temp.TrimEnd('\') -and
            [IO.Path]::GetFileName($resolved) -match '^Dota2Hotkeys\.Tests\.[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
