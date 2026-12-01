# Limitações e pendências do Reação

Registro vivo do que o motor ainda não faz, do que tem limite conhecido e do que falta validar. Toda conversa de
módulo que resolver, achar ou adiar um item atualiza este arquivo (regra 7 do `CLAUDE.md`). As decisões ficam nas
ADRs; os resultados de validação, em [benchmarks.md](benchmarks.md).

**Última revisão:** 1º dez. 2026 (PR #3, após atacar as pendências práticas e médias; decisões 66 a 69 da ADR 0012).

## Como ler

Os itens abertos estão em três classes, pelo esforço para resolver e pelo efeito no uso:

- **Práticas:** podem mudar um resultado usado em projeto corrente (análise linear e de 2ª ordem de pórticos,
  lajes e paredes, flechas, flambagem) ou exigem cuidado do usuário. Resolver antes dos módulos de dimensionamento.
- **Médias:** recursos de análise avançada com limite conhecido; não afetam o dimensionamento corrente pela
  NBR 6118 e pela NBR 8800, mas restringem estudos não lineares.
- **Pesadas:** desenvolvimento grande (novo gerador, novo modelo constitutivo); ficam para fases futuras.

## Abertas — práticas

Nenhuma aberta. As três da revisão anterior foram resolvidas ou explicadas (ver "Resolvidas recentemente").

## Abertas — médias

| Item | Limite |
|---|---|
| Fibras | Cortante e torção elásticos (a ruptura por cortante se verifica pela norma); fluência de 1ª ordem (passos de tempo pequenos). |
| Fluência com grandes deslocamentos | Cascas e sólidos não fluem (só barras e fibras). |
| Cascas em camadas | Deslocamentos pequenos; não entram no histórico no tempo; só quadriláteros. A resistência ao cortante é verificada por ponto, e junto a pilares o pico do cortante cresce com o refino (ver punção em "Resolvidas"). |
| Ligações não lineares | Sólidos plásticos e cascas em camadas só na análise estática; a tangente não simétrica dos isoladores usa LU denso até 2000 incógnitas. |
| Grandes deslocamentos em barras | Barras de seção variável não se dividem; as estações ficam nos nós dos trechos. |
| Pressão seguidora em superfície aberta | A rigidez de carga simetrizada é aproximada quando há borda livre; a análise agora avisa e informa a parcela desprezada (decisão 68). Conferir com grandes deslocamentos. |

Os itens acima, exceto o último, exigem novo desenvolvimento de formulação (cortante não linear nas fibras, fluência
em cascas, casca em camadas com grandes deslocamentos e dinâmica); ficam para a fase de análise avançada e não
afetam o dimensionamento corrente.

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
| Flambagem do anel de barras (3,27 contra 4·EI/R³) | Não era erro do motor: com cargas de direção fixa, a rotação rígida do anel gera um binário desestabilizante, e a carga crítica depende dos apoios. Com dupla simetria o anel de barras dá 4·EI/R³; com três apoios tangenciais pontuais, 3,27 (Farshad P13.1, os dois casos no teste). A busca anterior que dava 4 com esses apoios pegava o autovalor errado. |
| Punção em casca (cortante no perímetro de controle) | `AnalysisResult.ShearAcrossPerimeter` integra o cortante que atravessa um contorno a partir dos cortantes nodais recuperados, interpolados dentro do elemento; fecha o equilíbrio com a reação do pilar em 0,5% em três malhas (decisão 69). O valor pontual junto ao pilar continua dependendo da malha (item médio). |
| Aviso da pressão seguidora | A análise mede a parte antissimétrica desprezada nos graus livres e avisa quando passa de 2% (decisão 68). |
| Amolecimento das fibras e do cortante frágil das cascas | Regularizados pela energia de fratura (decisões 66 e 67); testes mostram a mesma resposta pós-pico com malhas diferentes. |
| Deslocamento ao longo da barra com trecho rígido | A ponta da parte deformável passa a se mover com o nó como corpo rígido (u + θ × r); validado contra barras muito rígidas e solução fechada (ADR 0012, decisão 65). Afetava a flecha de vigas de concreto com trecho rígido. |
| Flambagem com pressão de fluido | Rigidez de carga da pressão seguidora (ADR 0012, decisão 64). |
| Mecanismo de colapso na análise com rótulas plásticas | ADR 0012, decisão 63. |
| Rotações travadas em barras pequenas no modelo plano; massa da viga de Timoshenko | ADR 0012, decisões 60 e 61. |
