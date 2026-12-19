# ADR 0200 — Fachada de dimensionamento por barra e dependência do catálogo

- Situação: proposta (aguarda revisão do João e do consolidador)
- Data: 2026-12-19
- Frente: normas (roteiro 4.1a)

## Contexto

A aba de verificações (4.1b, Interface) precisa de uma chamada só que devolva as verificações de cada barra. As
funções da NBR 8800 pedem as cotas do perfil (d, b_f, t_f, t_w, raio) e o f_y e o f_u do aço. O modelo do núcleo
não guarda nenhum dos dois: a seção tem só as propriedades e a referência ao catálogo (`CatalogReference`), e o
material tem só o nome, E, G e o tipo.

## Decisão

1. **`Reacao.Codes` passa a referenciar `Reacao.Catalogs`.** A fachada acha o perfil pela referência gravada na
   seção e o aço pelo nome do material (`SteelGrades.Find`). O catálogo só depende do núcleo, então não há ciclo, e
   a regra de não copiar dado de fabricante continua: as cotas vêm do catálogo, e as propriedades são calculadas.
2. **Os esforços vêm de fora** (`IDesignForces`): a interface monta a fonte a partir do resultado do motor. A norma
   continua sem depender do `Reacao.Solver`.
3. **Pior caso por verificação.** Para cada verificação, vale o maior esforço entre as combinações últimas e as
   seções que a fonte dá. A interação é calculada em cada seção, e vale a maior.
4. **O que não está coberto volta como "não verificada" com o motivo** (`CriteriaIssue` com id estável), nunca como
   barra aprovada.

## Consequências

- Primeira parte (`SteelMemberDesigner`): I e H de mesas paralelas, laminados ou soldados, em pé. As demais
  seções, o perfil deitado, a seção variável e a NBR 14762 entram em PRs seguintes, um por grupo de seções.
- Atalhos registrados em `docs/limitacoes.md`: área líquida igual à bruta e Cb = 1 quando não informado.
- As propriedades de projeto de cada barra vêm de `StructuralModel.EffectiveDesign` (formato 14, ADR 0058): critério
  do tipo de barra mais os ajustes da própria barra.
