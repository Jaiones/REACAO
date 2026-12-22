# ADR 0258 — Formato 34: armaduras adotadas das lajes

- Situação: aceita (pedido da frente Concreto, detalhamento de lajes; faixa da frente Formato 0250–0259)
- Data: 2026-12-22
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0250 (formato 26, armaduras das barras)

## Contexto

O formato 26 grava a armadura adotada das vigas e dos pilares. O detalhamento das lajes pede o mesmo: a malha escolhida
na tela precisa ficar no arquivo.

## Decisão

1. **Formato 34.** `SlabReinforcement(Plate)` em `Core/Model/Reinforcement.cs`, com `BottomX`, `BottomY`, `TopX` e
   `TopY` = `SlabBars(Diameter, Spacing)` (m), nos eixos locais x e y da placa. Nulo = automático; placa sem entrada fica
   toda automática.
2. `StructuralModel.SlabReinforcements` e `ModelDocument.SlabReinforcements`; no arquivo, a lista `slabReinforcements`.
   Como no formato 26, a leitura recusa placa inexistente, repetida ou valor inválido, e a gravação descarta a entrada
   de placa que sumiu.
3. **Migração:** nada muda do 33 para o 34.

## Consequências

- A frente Concreto liga a edição e o cálculo.
- Testes: `Format34Tests` (Codes).
