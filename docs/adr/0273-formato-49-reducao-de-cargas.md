# ADR 0273 — Formato 49: redução das cargas de uso nos pilares

- Status: aceita
- Data: 26/12/2026
- Frente: Formato (pedido da frente Motor, PR #1167)

## Contexto

O Motor (#1167) passou a reduzir a força normal de dimensionamento dos trechos de pilar pelos casos variáveis de uso,
pela NBR 6120:2019 (item 6.12), quando `AnalysisSettings.LoadReduction` está ligado. A opção só vivia na sessão: salvar
e abrir o projeto a desligava.

## Decisão

- `analysis.loadReduction` (bool), gravado só quando é verdadeiro, no molde de `analysis.constructionSequence`
  (formato 39, ADR 0263).
- Nenhum outro dado: os pisos e os usos continuam em `loadReductionFloors` (formato 15, ADR 0059).
- Arquivo do formato 48 ou anterior abre com a redução desligada: nenhum resultado muda.

## Consequências

- A caixa na tela é da Interface A; o arquivo já guarda a escolha.
- IFC, CSV e DXF não levam a opção (configuração de análise, como o efeito construtivo).
