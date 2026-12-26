# ADR 0276 — Formato 52: posição do plano da placa na espessura (desenho)

- Status: aceita
- Data: 26/12/2026
- Frente: Formato (pedido da frente Interop, conferência do IFC físico sobre a arquitetura)

## Contexto

A placa do modelo é o plano médio da casca. No IFC físico e no Revit, a peça sai centrada no plano dos nós. A proposta de estrutura sobre a arquitetura põe as lajes na cota do pavimento, que no IFC de arquitetura é o topo da laje. Por isso, no Duplex exportado, a laje ficava meia espessura (6 cm) acima da laje da arquitetura. As vigas já se resolvem pelo ponto de inserção da seção (formato 7, ADR 0050).

## Decisão

- `Plate.Alignment` (`plates[].alignment`): `Middle` (padrão, omitido), `Top` (o plano dos nós é a face de cima e a peça fica abaixo dele) ou `Bottom`.
- Cima e baixo valem pelo lado da normal do contorno. Ao virar a laje para cima (`ModelBridge.SlabsFacingUp`), `Top` e `Bottom` trocam entre si.
- O campo só vale para o desenho. O cálculo segue com a casca no plano dos nós, sem excentricidade entre a laje e a viga, como antes.
- `Plate.MidPlaneOffset` dá o deslocamento do plano médio da peça (−t/2, 0 ou +t/2) no sentido da normal.
- O IFC físico e o Revit (`RevitExchange`) usam esse deslocamento.

## Consequências

- A operação `acrescentar_placa` ganha o campo `alinhamento` (`topo`, `meio` ou `base`). A proposta sobre a arquitetura usa `topo`.
- O IFC analítico, o CSV e o DXF não levam o campo. Não há caixa na tela; se ela vier, é da Interface A.
