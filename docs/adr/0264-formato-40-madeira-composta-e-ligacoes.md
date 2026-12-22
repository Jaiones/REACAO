# ADR 0264 — Formato 40: peças compostas e ligações de madeira

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Normas (pedido; verificação NBR 7190-1:2022 e memorial)

## Contexto

A verificação de madeira pela NBR 7190-1:2022 precisa de dados que a barra não tem: a composição da viga ou da coluna
de peças afastadas e as ligações nos nós. Sem lugar no arquivo, eles se perdem ao fechar.

## Decisão

Em `Core/Model/Timber.cs`, no molde das armaduras do formato 26 (m, kN, kN/m²):

- `MemberTimberBuiltUp` (lista `timberBuiltUps`, uma por barra): tipo (viga pelo método γ, item 6.7.2, ou coluna de
  peças afastadas, item 6.8.2), camadas (largura e altura; viga com 2 ou 3, de cima para baixo; coluna com 1 e o
  número de peças, 2 ou 3), elemento de ligação (`TimberFastener`: prego, parafuso, pino, parafuso de rosca soberba
  ou cola, com diâmetro e f_u; na cola, zero), espaçamentos mínimo e máximo dos pinos, folga, distância entre
  espaçadores e espaçador interposto ou chapas laterais.
- `TimberJoint` (lista `timberJoints`): número, nó e barras; por pinos (elemento, quantidade, 1 ou 2 planos de corte,
  furação prévia, t1 e t2) ou por entalhe (profundidade e comprimento do dente, com a barra que entra em primeiro; o
  ângulo sai da geometria).

E, ρ e f_c vêm do material da barra. A leitura confere a existência da barra e do nó, a repetição e os valores
(`Validate`). Ao gravar, cai a entrada cuja barra ou nó saiu do modelo.

## Consequências

Arquivo do formato 39 abre sem peças compostas nem ligações de madeira. O programa da v0.3 recusa o formato 40. A
tela para editar esses registros fica com a Interface A, quando for pedida.
