# ADR 0250 — Formato 26: armaduras editadas das barras de concreto

- Situação: aceita (pedido da frente Concreto, PR #509; a faixa 0240–0249 da frente Formato encheu, ela segue em 0250–0259)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0130 (concreto NBR 6118), ADR 0131 e 0248 (fundações)

## Contexto

A janela do concreto (#509) deixa o usuário trocar as armaduras escolhidas pelo dimensionamento (inferior, superior e
estribos da viga, e depois as barras do pilar), mas a troca ficava só na sessão.

## Decisão

1. **Formato 26.** `Core/Model/Reinforcement.cs` com `MemberReinforcement(Member)` e
   `StructuralModel.Reinforcements`. Campos opcionais: `Bottom`, `Top` e `Longitudinal` como `BarSet(Count,
   Diameter)` e `Stirrups` como `StirrupSet(Diameter, Spacing, Legs = 2)`, tudo em m.
2. **Nulo = automática.** Um campo nulo, ou uma barra sem entrada na lista, fica com a escolha do dimensionamento.
   Camadas, armadura de pele, ganchos e armadura por trecho do vão continuam automáticos.
3. **Validação** em `MemberReinforcement.Validate()`: quantidades e diâmetros positivos, estribo com espaçamento
   positivo e ao menos dois ramos. Na leitura, barra inexistente ou entrada repetida recusam o arquivo. Na gravação, a
   entrada de uma barra apagada fica de fora.
4. **No arquivo:** lista `reinforcements`, omitida quando vazia; nulos omitidos. **Migração:** nada muda do 25 para o 26.

## Consequências

- A frente Concreto liga a edição da janela ao `ModelDocument.Reinforcements` e converte de/para `AdoptedBars` e
  `AdoptedStirrups`.
- Testes: `Format26Tests` (Codes).
