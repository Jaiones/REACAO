# ADR 0253 — Formato 29: grupos de barras, peças definidas à mão e corte pela peça

- Situação: aceita (pedidos da Interface A, do Motor e da frente Ligações; faixa da frente Formato 0250–0259)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0050 (grupos de flecha, formato 7), ADR 00197 (peça de barras alinhadas), ADR 0251

## Contexto

O João pediu grupos de barras definidos pelo usuário (mudar uma barra do grupo muda as outras) e escolheu a barra
unificada só por peça definida à mão (ADR 00197). A frente Ligações precisa cortar a viga inclinada pela face do pilar.

## Decisão

1. **Formato 29.** `Core/Model/MemberGroup.cs` com `MemberGroup(Name, Members)` e `StructuralModel.MemberGroups`,
   com `SetMemberGroup`, `RemoveMemberGroup` e `MemberGroupOf` nos moldes dos grupos de flecha: nome único sem
   diferenciar maiúsculas, barras distintas, uma barra num grupo só.
2. **O arquivo guarda só a pertença.** A cópia das propriedades entre as barras do grupo fica no editor (Interface A).
3. **No arquivo:** lista `memberGroups` (nome e barras), omitida quando vazia. Na gravação saem as barras que não
   existem mais, e o grupo que fica vazio. Na leitura, barra inexistente recusa o arquivo.
4. **Peça:** `MemberPiece(Name, Members)` e `StructuralModel.Pieces`, com `SetPiece`, `RemovePiece` e `PieceOf`:
   nome único, duas ou mais barras distintas na ordem da cadeia, uma barra numa peça só. O Core não confere a
   geometria: `MemberPieces.Chain` (Motor) é chamada pelo comando Unir e por quem usa a peça, que volta à barra
   sozinha se a cadeia não valer mais. Arquivo: lista `pieces`; na gravação sai a peça que ficar com menos de duas
   barras.
5. **Corte pela peça:** `CutOperation.Part` opcional (chapa pelo número ou barra como −id, não a própria barra). A barra
   termina na face dessa peça voltada para ela, e `Distance` vira a folga a partir da face. Arquivo: `part` no `cut`.
6. **Migração:** nada muda do 28 para o 29.

## Consequências

- A Interface A liga a tela e a propagação das edições pelo `ModelDocument.MemberGroups`, e os comandos Unir e Separar
  pelo `ModelDocument.Pieces`. Motor e Normas usam `PieceOf` na flecha e na verificação. A frente Ligações usa o corte
  pela peça na geometria e no cálculo.
- Testes: `Format29Tests` (Codes).
