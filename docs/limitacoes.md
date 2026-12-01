# Limitações e pendências do Reação

Registro vivo do que o motor ainda não faz, do que tem limite conhecido e do que falta validar. Toda conversa de
módulo que resolver, achar ou adiar um item atualiza este arquivo (regra 7 do `CLAUDE.md`). As decisões ficam nas
ADRs; os resultados de validação, em [benchmarks.md](benchmarks.md).

**Última revisão:** 1º dez. 2026 (PR #3, após a validação com Farshad, Martha, Pfeil, Bend and Break e Hibbeler).

## Como ler

Os itens abertos estão em três classes, pelo esforço para resolver e pelo efeito no uso:

- **Práticas:** podem mudar um resultado usado em projeto corrente (análise linear e de 2ª ordem de pórticos,
  lajes e paredes, flechas, flambagem) ou exigem cuidado do usuário. Resolver antes dos módulos de dimensionamento.
- **Médias:** recursos de análise avançada com limite conhecido; não afetam o dimensionamento corrente pela
  NBR 6118 e pela NBR 8800, mas restringem estudos não lineares.
- **Pesadas:** desenvolvimento grande (novo gerador, novo modelo constitutivo); ficam para fases futuras.

## Abertas — práticas

| Item | Situação | Efeito no projeto | Como contornar hoje |
|---|---|---|---|
| Flambagem de anel ou arco de barras retas com cargas de direção fixa | O anel de 64 barras dá 3,27·EI/R³; a faixa de casca e a energia exata do anel discretizado (elástica, montagem independente em Python) dão 4·EI/R³. Matriz geométrica usual e só de corda dão o mesmo 3,27 (Farshad P13.1). Causa ainda não achada. | Carga crítica de arcos e anéis modelados com barras fica cerca de 18% abaixo (a favor da segurança). Colunas e pórticos retos não são afetados (Euler, Hibbeler 13.x, AFNOR, Graitec conferem). | Para arcos e anéis sob pressão, usar casca; com barras, o valor é conservador. |
| Punção em casca em camadas | A resistência ao cortante é verificada por ponto de integração; junto ao pilar o resultado depende da malha. | Só na análise não linear de laje em camadas. A verificação de punção pela NBR 6118 (perímetro de controle) não é afetada. | Usar a verificação de punção pela norma; tratar o resultado da casca em camadas como indicativo. |
| Rigidez de carga da pressão seguidora | Simetrizada (ADR 0012, decisão 64): exata em superfície fechada ou de bordas fixas, aproximada em superfície aberta com borda livre. | Flambagem de casca aberta sob pressão de fluido. | Conferir com análise de grandes deslocamentos com a pressão seguidora. |

## Abertas — médias

| Item | Limite |
|---|---|
| Fibras | Cortante e torção elásticos (a ruptura por cortante se verifica pela norma); fluência de 1ª ordem (passos de tempo pequenos). |
| Fluência com grandes deslocamentos | Cascas e sólidos não fluem (só barras e fibras). |
| Cascas em camadas | Deslocamentos pequenos; não entram no histórico no tempo; só quadriláteros. |
| Amolecimento | O cortante frágil das cascas e o concreto das fibras não são regularizados. |
| Ligações não lineares | Sólidos plásticos e cascas em camadas só na análise estática; a tangente não simétrica dos isoladores usa LU denso até 2000 incógnitas. |
| Grandes deslocamentos em barras | Barras de seção variável não se dividem; as estações ficam nos nós dos trechos. |

## Abertas — pesadas

| Item | Limite |
|---|---|
| Sólidos de forma qualquer | A malha automática só faz blocos de seis faces (falta gerador de tetraedros; TetGen com licença a confirmar). |
| Concreto em sólidos | Sem fissura com direção (o Drucker–Prager perde coesão de forma distribuída). |

## Inerentes à formulação (não são defeitos)

- Fibras formuladas em deslocamentos: a carga de colapso converge por cima com a malha (0,35% com elementos de L/96).
- Cascas em camadas: a diferença para o material homogêneo é integrada com as funções de forma simples (bilineares no
  quadrilátero, lineares no triângulo).
- Flambagem e vibração com partes de um só sentido são lineares em torno do estado do caso informado.
- Elementos de casca planos: em superfície curva a malha precisa acompanhar a curvatura (Farshad: 24 elementos em 90°
  para erro abaixo de 1% nos esforços de anel).

## Sem dados para resolver

- SAP2000: exemplos 2-011 e 2-016 e exemplos 19 e 20 do manual antigo (as fichas não trazem geometria, vínculos e
  carregamento suficientes).
- AFNOR: casos cujo enunciado original não está no acervo (lista em [benchmarks.md](benchmarks.md)).
- Pfeil, problema 7.6.5 (o pórtico não tem geometria nem cargas no texto).
- Farshad, casos (3) a (5) do exemplo 12.7 e os problemas só de projeto ou dedução.

## Pendências de validação

- **Hibbeler, Resistência dos Materiais (7ª ed.):** rodada uma amostra de 30 problemas (caps. 4, 12 e 13). Faltam os
  demais problemas de esforços (cap. 1), torção (cap. 5), flexão (cap. 6), deflexão (cap. 12), flambagem (cap. 13) e
  energia (cap. 14), cerca de 900 questões com resposta; a resolução comentada usada não é oficial e pode ter erros.
- **McKenzie:** os problemas propostos de cada capítulo (com solução no livro).
- **Martha:** exemplo 10.7 (envoltória de trem-tipo) e apêndice B.
- **Guia da GRAITEC:** 5 casos sem dados no texto.

## Resolvidas recentemente

| Item | Resolução |
|---|---|
| Deslocamento ao longo da barra com trecho rígido | A ponta da parte deformável passa a se mover com o nó como corpo rígido (u + θ × r); validado contra barras muito rígidas e solução fechada (ADR 0012, decisão 65). Afetava a flecha de vigas de concreto com trecho rígido. |
| Flambagem com pressão de fluido | Rigidez de carga da pressão seguidora (ADR 0012, decisão 64). |
| Mecanismo de colapso na análise com rótulas plásticas | ADR 0012, decisão 63. |
| Rotações travadas em barras pequenas no modelo plano; massa da viga de Timoshenko | ADR 0012, decisões 60 e 61. |
