# Instaladores (roteiro 10.4)

O instalador leva o programa, o servidor do assistente (`Reacao.Mcp`) e o .NET dentro: quem instala não precisa de mais nada. O OpenSees e o OpenFOAM ficam de fora e são instalados pelo usuário (ADR 0017 e 0230).

| Sistema | Arquivo | Onde instala |
| --- | --- | --- |
| Windows 10 ou 11, 64 bits | `Reacao-<versão>-win-x64.exe` | `%LOCALAPPDATA%\Programs\Reacao`, na conta do usuário, sem senha de administrador |
| macOS 14 ou mais novo, Apple Silicon | `Reacao-<versão>-osx-arm64.dmg` | arrastar para Aplicativos |
| macOS 14 ou mais novo, Intel | `Reacao-<versão>-osx-x64.dmg` | arrastar para Aplicativos |

O instalador liga o `.reacao` ao programa: o duplo clique no arquivo abre o Reação.

## Baixar do GitHub

O workflow **Instaladores** gera os três, instala e abre o programa em cada sistema. Ele roda nos PRs que mexem nos instaladores e à mão, em **Actions > Instaladores > Run workflow**. Os arquivos ficam em **Artifacts**, no fim da página da execução. Nada disso cria tag nem release.

## Gerar no computador

```bash
bash scripts/instaladores/gerar.sh win-x64
```

- **Windows:** no Git Bash, com o SDK do .NET 10 e o Inno Setup 6 (`winget install JRSoftware.InnoSetup`).
- **macOS:** troque por `osx-arm64` ou `osx-x64`; só roda num Mac.

O arquivo sai em `saida/instaladores/`. A versão vem do `<Version>` do `Reacao.App.csproj`.

## Ícones

Ficam em `src/Reacao.App/Assets/Icones`: `programa` (o R do logotipo) e `arquivo` (o `.reacao`), cada um com o desenho em `.svg` e as versões `.ico` (Windows) e `.icns` (macOS). Para trocar, substitua os arquivos com os mesmos nomes; o `.ico` leva os tamanhos de 16 a 256 px e o `.icns`, até 1024 px.

## Aviso ao abrir

Os instaladores não têm assinatura digital paga, e o sistema avisa na primeira vez:

- **Windows:** em "O Windows protegeu o computador", clique em **Mais informações** e em **Executar assim mesmo**.
- **macOS:** tente abrir uma vez e depois vá em **Ajustes do Sistema > Privacidade e Segurança > Abrir Mesmo Assim**.

## Assistente de IA

O servidor instalado já serve para o Claude Desktop (ver [mcp.md](mcp.md)); não precisa do `dotnet publish`. O caminho é `%LOCALAPPDATA%\Programs\Reacao\Reacao.Mcp.exe` no Windows (escreva por extenso no JSON) e `/Applications/Reacao.app/Contents/MacOS/Reacao.Mcp` no macOS. Feche o Claude Desktop antes de atualizar o Reação.
