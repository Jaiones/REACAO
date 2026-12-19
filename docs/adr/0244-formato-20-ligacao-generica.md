# ADR 0244 — Formato 20: ligação genérica por operações

- Situação: aceita (combinada com a frente Ligações; faixa da frente Formato 0240–0249)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0160 revisada (ligações no jeito do CYPE Connect, #368), ADR 0242 (formato 18)

## Contexto

A ligação genérica (8.5, #373) descreve a ligação como uma lista ordenada de operações sobre as barras do nó: chapa,
grupo de parafusos, solda e corte. Ela ficava em `Reacao.Connections` e o arquivo recusava gravá-la.

## Decisão

1. **Formato 20.**
2. **Os tipos vão para o Core** (`Core/Model/GenericConnection.cs`, namespace `Reacao.Core.Model`):
   `GenericConnection`, `ConnectionOperation` (`PlateOperation`, `BoltOperation`, `WeldOperation`, `CutOperation`),
   `PartPlacement` e `PartPlane`, com os mesmos nomes e a validação do construtor. `ConnectionGeometry` fica no
   `Reacao.Connections`.
3. **No arquivo:** `type` "generic" com `operations`, na ordem, cada uma com `id` e `op`:
   - `plate`: `outline` (pares `[u, v]`), `thickness`, `steel`, `at`;
   - `bolts`: `layout` (o grupo de parafusos do formato 18), `at`, `parts`;
   - `weld`: `part`, `target`, `targetIsMember` (omitido quando falso), `weld`;
   - `cut`: `member`, `distance`.
   - `at` = `{ member, x, y, z, plane, rotation }`, com `rotation` omitido quando é 0.
   - A leitura recusa operação desconhecida, campo que falta, vértice que não é par e o que o construtor recusa.
4. **Migração.** Nada muda do 19 para o 20.

## Consequências

- A janela de ligações grava o que o usuário monta. Os modelos prontos continuam com o tipo próprio do formato 18.
- Testes: `Format20Tests` (Codes); `GenericConnectionTests` (Connections) seguem com os tipos do Core.
