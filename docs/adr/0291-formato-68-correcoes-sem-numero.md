# ADR 0291 — Formato 68: correções contra a segurança sem número

- Status: aceita
- Data: 02/01/2027
- Revisa a ADR 0274 (formato 50)

## Contexto

O nível N da ADR 0274 quer dizer "tem as N primeiras correções da lista". Cada PR com correção escrevia no fim da lista, no CHANGELOG e em `SafetyFixLevel.Current`. Com várias frentes, os PRs disputavam o mesmo número: a cada entrada no main, os outros tinham de renumerar e refazer os testes do GitHub. Em 01/01/2027 onze PRs prontos ficaram parados por isso. O fim de `docs/roteiro.md` causava o mesmo conflito.

## Decisão

- A lista numerada fecha nas 199 primeiras (`SafetyFixLevel.Numbered`). O nível já gravado nos projetos continua valendo com o mesmo sentido.
- Correção nova é um arquivo em `src/Reacao.Editor/Session/Correcoes`, com o nome do PR, e não tem ordem. O texto fica só ali.
- O projeto guarda o nível e os nomes das correções sem número que já tem: `fixLevel` e `fixes` (lista de nomes, omitida quando vazia). Em memória é um valor só, `SafetyFixLevel(Level, Later)`.
- O núcleo, que grava o arquivo, não conhece a lista do Editor: recebe os nomes dos arquivos na compilação (`Reacao.Core.csproj`).
- O que cada PR entrega vai num arquivo em `docs/roteiro/`.

## Alternativas

- Numerar sozinho na entrada do main: o número de uma correção mudaria conforme a ordem de entrada, e um projeto gravado num branch ficaria com o nível errado.
- Guardar a data da última correção: um PR escrito antes e mesclado depois ficaria sem aviso.

## Consequências

- Projeto do formato 50 a 67 abre com o nível dele e avisa todas as correções sem número que se aplicam.
- A lista `fixes` cresce um nome por correção, e o nome de um arquivo que já entrou no main não muda.
- Um teste recusa entrada nova na lista numerada e confere que a propriedade tem o nome do arquivo.
- Programa anterior recusa o formato 68.
