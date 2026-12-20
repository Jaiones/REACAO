# ADR 0248 — Formato 24: fundações do módulo Fundações

- Situação: aceita (pedido do Consolidador; faixa da frente Formato 0240–0249)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0131 (Fundações como módulo auxiliar), ADR 0100 (módulos auxiliares na interface)

## Contexto

A janela do módulo Fundações (Interface A) e o cálculo em `Codes/Concrete/Foundations` (sapata rígida, de divisa,
associada, blocos por Blévot e bloco geral) não tinham onde guardar o que o usuário escolhe: a fundação sumia ao
fechar o arquivo.

## Decisão

1. **Formato 24.** `Core/Model/Foundations.cs` com `Foundation` (registro só de números e nomes) e
   `StructuralModel.Foundations`. O cálculo continua em Codes; o arquivo guarda os dados de entrada e as armaduras
   adotadas, não os resultados.
2. **Tipos** (`FoundationKind`): `Footing` (sapata isolada), `EdgeFooting` (de divisa, com `LeverNode` = nó do pilar
   interno da viga alavanca), `CombinedFooting` (associada, dois pilares) e `PileCap` (bloco).
3. **Campos:** id, tipo, pilares (`FoundationColumn`: nó de apoio, ap, bp), a, b, h, cobrimento, f_ck (kN/m², como
   o resto do Core; a tela converte de MPa), giro do eixo a, deslocamento do centro em relação ao primeiro pilar
   (excentricidade na de divisa), tensão admissível do solo (sapatas), estacas em (x, y) a partir do centro com
   diâmetro e carga admissível (bloco; o arranjo regular vira lista de posições), aço e armaduras adotadas
   (`FoundationBars`: posição livre, diâmetro, quantidade, espaçamento opcional).
4. **Validação** em `Foundation.Validate()`, usada na leitura e disponível para a tela: valores positivos, cobrimento
   menor que a altura, um pilar (dois na associada), solo só nas sapatas, estacas só no bloco, viga alavanca só na de
   divisa e para outro pilar. Na leitura, nó inexistente ou id repetido recusam o arquivo; na gravação, a fundação
   cujo nó sumiu é deixada de fora.
5. **No arquivo:** lista `foundations`, omitida quando vazia; nulos omitidos.
6. **Ligação genérica sobre a fundação** (pedido da frente Ligações, 8.5 parte 2b): `GenericConnection` passa a
   aceitar a barra que apoia = 0, como a `ColumnBaseConnection`, para a base de pilar virar genérica; a barra 0 não
   conta como peça das operações.
7. **Migração.** Nada muda do 23 para o 24.

## Consequências

- A Interface A grava e lê a janela de Fundações pelo `ModelDocument.Foundations`; o Concreto monta `FootingData`,
  `PileCapData` e os demais a partir do registro.
- Testes: `Format24Tests` (Codes).
