# ADR 0255 — Formato 31: peça inclinada e barras adicionais na ligação genérica

- Situação: aceita (pedidos da frente Ligações e da frente de contraventamentos e tubos, ADR 0165; faixa da frente Formato 0250–0259)
- Data: 2026-12-21
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0249 (formato 25, posição da peça), ADR 0251 (formato 27, barra como −id)

## Contexto

A posição da peça (`PartPlacement`) só gira no próprio plano local da barra. A chapa de topo de viga inclinada e a
cartela de diagonal fora dos eixos da barra pedem um plano inclinado. A ligação genérica só conhecia duas barras (a que
apoia e a apoiada): a cartela com 2 a 4 diagonais, o X com cartela central e o traspasse de terças têm mais barras no
mesmo nó.

## Decisão

1. **Formato 31.** `PartPlacement.Tilt` (rad, padrão 0): giro do plano da peça em torno do eixo u, depois do giro no
   plano (`Rotation`). Tem de ser finito. No arquivo é `tilt` na posição, omitido quando 0.
2. **Barras adicionais:** `GenericConnection.OtherMembers` (ids positivos, sem repetir as duas principais), passado ao
   construtor. Valem em tudo que aceita barra da ligação: posição de peça, parafusos, soldas, cortes, recortes,
   enrijecedores, prolongamentos e modelo de cálculo por barra. No arquivo é `otherMembers` da ligação `generic`; a
   leitura confere que existem e a gravação descarta a ligação se uma delas sumiu.
3. **Migração:** nada muda do 30 para o 31 (sem `tilt` = 0, sem `otherMembers` = nenhuma).

## Consequências

- A frente Ligações usa `Tilt` no 3D e nos elementos finitos; a frente de contraventamentos gera cartelas com as
  diagonais em `OtherMembers`.
- Testes: `Format31Tests` (Codes).
