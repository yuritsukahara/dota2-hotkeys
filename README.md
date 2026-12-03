# Dota 2 Hotkeys

Copie os atalhos do Dota 2 entre contas Steam no Windows. Escolha a origem e o destino pelo nome, avatar e SteamID. O aplicativo salva uma cópia dos arquivos que vai alterar e permite restaurá-los pela aba **Backups**.

**[Baixar Dota2Hotkeys.exe para Windows](https://github.com/yuritsukahara/dota2-hotkeys/releases/latest/download/Dota2Hotkeys.exe)**

A interface usa as cores e a logo da Tango League. Use **PT / EN** no topo para alternar entre português do Brasil e inglês. A escolha vale imediatamente e fica salva para a próxima abertura.

## Como usar

1. Abra o Dota 2 pelo menos uma vez em cada conta que pretende usar. Feche o jogo e aguarde a sincronização da Steam.
2. Execute `Dota2Hotkeys.exe`. A busca usa o cliente Steam em execução, o Registro do Windows e as unidades locais. Se preferir indicar uma instalação, clique em **Pasta da Steam** e escolha a pasta do cliente ou sua subpasta `userdata`.
3. Escolha as contas de **Origem** e **Destino**. Marque **Atalhos do Dota**, **Binds de console** ou ambos e clique em **Importar hotkeys**.
4. Para desfazer a alteração, abra **Backups**, selecione a conta e o backup anterior à importação e clique em **Restaurar selecionado**.

As contas aparecem quando a Steam já criou a pasta `userdata\<ID da conta>\570`. O avatar vem do cache local da Steam. Quando a foto está indisponível, o aplicativo mostra a inicial do nome.

## Levar as hotkeys para outro PC

Em **Backups**, escolha a conta de origem e clique em **Criar backup**. Use **Abrir pasta dos backups** para localizar o ZIP e copiá-lo. No outro PC, abra **Importar → Usar arquivo**, escolha o ZIP e selecione a conta de destino. Também é possível importar um `dotakeys_personal.lst` diretamente.

Os backups ficam em `%LOCALAPPDATA%\Dota2Hotkeys\Backups`. O aplicativo verifica a integridade dos arquivos do ZIP antes de aplicá-los.

## Compilar e testar

O executável usa WPF e o .NET Framework do Windows. Na pasta do repositório, execute no Windows PowerShell:

```powershell
.\Compilar.ps1
.\tests\SteamLocator.ps1
.\tests\Interface.ps1
```

A compilação gera `Dota2Hotkeys.exe` na própria pasta. Os testes usam contas temporárias para conferir a busca pela Steam, a troca de idioma e os controles da janela.
