# ADR 0274 — Formato 50: nível das correções contra a segurança

- Status: aceita; numeração fechada pela ADR 0291
- Data: 26/12/2026
- Frente: Formato (pedido da Interface B, aviso ao abrir projeto)

## Contexto

A Interface B avisa, ao abrir um projeto, quando há correção contra a segurança (defeito que deixava passar peça que não
passa) que obriga a refazer as verificações. No mesmo formato, o arquivo não dizia se foi conferido antes ou depois da
correção.

## Decisão

- `SafetyFixLevel.Current` (Core): número de correções contra a segurança da lista da Interface B (`Reacao.Editor.Session.SafetyFixes`); começa em 26 (do #1029 ao #1322), e o nível N quer dizer "tem as N primeiras".
- `StructuralModel.SavedFixLevel` / `ModelDocument.SavedFixLevel` (`int?`): nível com que o projeto foi conferido. Modelo
  montado no programa (Novo, geradores) nasce no nível atual; arquivo sem o campo abre com nulo.
- Arquivo: `fixLevel` na raiz, omitido quando nulo; negativo é recusado.
- Gravar repete o valor lido, nunca o nível atual: abrir um arquivo antigo e salvar não esconde o aviso. Quem sobe o nível
  é a tela, quando o usuário recalcula e verifica ou dispensa o aviso, num passo do desfazer.
- Subir o nível não invalida resultados (fica fora do que o cálculo lê).

## Consequências

- Cada correção contra a segurança que entrar soma 1 em `SafetyFixLevel.Current`, junto com a entrada na lista e diz o que refazer (lista da Interface B).
- IFC, CSV e DXF não levam o nível.
