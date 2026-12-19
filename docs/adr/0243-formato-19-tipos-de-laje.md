# ADR 0243 — Formato 19: tipo de laje e regiões da laje

- Situação: aceita (liberada pelo consolidador; plano na ADR 0132 da frente Concreto)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0132 (tipos de laje), ADR 0036 (laje como objeto único), ADR 0241 (formato 17)

## Contexto

A ADR 0132 dá a cada laje um tipo (maciça, nervurada, treliçada, vigotas, alveolar, steel deck, pós-tração) e
regiões dentro dela, e deixa a gravação para a frente Formato. O contrato entre as frentes é o `SlabSystem`.

## Decisão

1. **Formato 19.**
2. **`Plate.System`** (`SlabSystem`, em `Core/Model/Slabs.cs`), gravado em `plates[].slabSystem`:
   - `type` (`SlabType`: Solid, Ribbed, Lattice, PrecastJoist, PrestressedJoist, HollowCore, SteelDeck, PostTensioned);
   - `direction` (vetor no plano da placa), obrigatória nos unidirecionais (`IsOneWay`); `twoWay` só na nervurada e
     na treliçada;
   - nervurada: `ribSpacing`, `ribWidth`, `totalHeight`, `topping` (mesa) e `filler`;
   - treliçada e vigotas: `product` (treliça ou vigota), `filler` e `topping` (capa);
   - alveolar: `product` (painel) e `topping` opcional; steel deck: `product` (chapa), `topping` (concreto) e
     `composite` (colaborante ou fôrma perdida).
   - Só números (m) e nomes de catálogo, sem tipos do `Reacao.Codes`. Campos que o tipo não usa ficam nulos.
3. **`Plate.Regions`** (`SlabRegion`), gravadas em `plates[].regions`: `kind` (Solid = região maciça, Drop = capitel
   ou ábaco, Recess = rebaixo), `outline` no plano da laje e `thickness` (maciça, capitel) ou `offset` (rebaixo, na
   normal da placa).
4. **Validação** na própria placa: só laje tem tipo e regiões; campos do tipo positivos e coerentes (nervura mais
   estreita que o entre-eixo, mesa mais fina que a altura); direção no plano; região plana no plano da laje, com
   espessura ou deslocamento. A leitura recusa o que a validação recusa.
5. **Migração.** Placa sem `slabSystem` é maciça; arquivos até o 18 abrem iguais.

## Consequências

- O Motor decide a análise pelo tipo (ADR 0132, item 3); a placa gravada não muda de forma. Para a espessura de flexão
  da nervurada bidirecional, o Codes tem `SlabGeometry.EquivalentBendingThickness`.
- Não se confere se a região cabe dentro do contorno da laje; fica para quando a tela desenhar regiões.
- `PlateEdits.SetPlates` passou a copiar a placa com `with`, para não perder o papel, o tipo e as regiões ao trocar a
  espessura.
- Testes: `Format19Tests` (Codes) e `WallAndCaseColorFileTests` (Editor).
