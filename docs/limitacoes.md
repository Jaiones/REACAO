# Limitações e pendências do Reação

Registro vivo do que o motor ainda não faz, do que tem limite conhecido e do que falta validar. Toda conversa de
módulo que resolver, achar ou adiar um item atualiza este arquivo (regra 7 do `CLAUDE.md`). As decisões ficam nas
ADRs; os resultados de validação, em [benchmarks.md](benchmarks.md).

**Última revisão:** 1º dez. 2026 (PR #3, quarta rodada: as duas médias e o concreto em sólidos; decisões 66 a 84 da ADR 0012).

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
| Amolecimento das fibras e camadas em deformação total | O amolecimento regularizado (`ConcreteWithFractureEnergy`) conta a queda a partir de εt na deformação total, e não só a deformação de fissura; sobra pequena dependência da malha (1,3% no pilar de fibras com malhas diferentes). Os sólidos já usam a forma da faixa de fissura, sem essa diferença. |

## Abertas — pesadas

| Item | Limite |
|---|---|
| Sólidos de forma qualquer | A malha automática só faz blocos de seis faces (falta gerador de tetraedros; TetGen com licença a confirmar). |
| Fissura girante e fissuras múltiplas nos sólidos | A fissura distribuída é de direção fixa (eixos da primeira fissuração, retenção de cortante constante β); não há fissura girante nem esmagamento do concreto comprimido (compressão elástica). |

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

- **Hibbeler, Resistência dos Materiais (7ª ed.):** 134 problemas rodados (caps. 4, 5, 6, 12 e 13), praticamente
  todos os que testam o motor de cálculo (reações, esforços, flechas, rotações, hiperestáticas, temperatura, torção,
  flambagem e 2ª ordem). O restante da resolução (cerca de 800 questões) é de tensões e deformações num ponto, círculo
  de Mohr, propriedades de seções e dimensionamento por AISC e NFPA, que não passam pelo solver; alguns problemas
  estruturais ficaram de fora por figura ilegível ou dado faltando. A resolução comentada não é oficial e pode ter
  erros.
- **McKenzie:** os problemas propostos de cada capítulo (com solução no livro).
- **Martha:** exemplo 10.7 (envoltória de trem-tipo) e apêndice B.
- **Guia da GRAITEC:** 5 casos sem dados no texto.

## Resolvidas recentemente

| Item | Resolução |
|---|---|
| Concreto em sólidos sem fissura com direção | Fissura distribuída de direção fixa em deformação total (Rots e Blaauwendraad, 1989), amolecimento pela faixa de fissura com h = ∛volume, retenção de cortante β; controle de deslocamento na análise plástica dos sólidos. O tirante com duas malhas dá a mesma curva e confere com u = Lσ/E + 2Gf/ft·(1 − σ/ft) (decisão 84). |
| Cascas em camadas com fluência | Cada camada marcada `Creeps` flui por ponto, com preditor e corretor do ponto médio; o aço não flui. Confere com (1 + φ) na flexão e com duas barras em paralelo na placa com aço (0,002%) (decisão 83). |
| Pressão seguidora em modelos grandes | Acima de 2500 incógnitas a correção não simétrica usa iteração inversa esparsa com GMRES pré-condicionado por Cholesky de K + σ·Gsim; igual à densa na coluna de Ziegler e num modelo de 300 graus (decisão 82). |
| Pressão seguidora em superfície aberta (simetrizada) | A flambagem refaz cada modo com a rigidez de carga completa, não simétrica, por iteração inversa; se não há autovalor real, avisa que a instabilidade é por flutter (decisão 81). Validado com a coluna de Ziegler com força parcialmente seguidora. |
| Ruptura frágil por cortante em triângulos | Com a energia de ruptura (`ShearFractureEnergy`) os triângulos dão o mesmo ramo descendente que os quadriláteros (87,66 contra 87,67 kN/m) (decisão 78). Sem a energia, o amolecimento continua localizando num ponto. |
| Fibras com grandes deslocamentos: torção e cortante elásticos | As leis de torção e de cortante da seção valem também na barra corrotacional (cortante condensado em cada barra) (decisão 79). |
| Cascas em camadas fora das etapas | Entram na análise em etapas com grandes deslocamentos, inclusive com descarga (decisão 80). |
| LU denso dos isoladores acima de 2000 incógnitas | GMRES pré-condicionado pela parte simétrica fatorada resolve a tangente não simétrica completa sem matriz densa (decisão 70). |
| Barras de seção variável em grandes deslocamentos | A barra é dividida em trechos variáveis com a mesma lei de inércia; confere com a análise linear e com o modelo de barras explícitas (decisão 71). |
| Fibras: torção e cortante elásticos | Leis não lineares de torção e de cortante agregadas à seção (decisão 72); soluções fechadas de eixo e viga biengastados. |
| Fibras: fluência de 1ª ordem | Corretor do ponto médio: 2ª ordem, erro de 0,02% com 24 intervalos (antes 0,6% com 60) (decisão 73). |
| Cascas em camadas: só quadriláteros no cortante, sem histórico no tempo e sem grandes deslocamentos | Cortante limitado também em triângulos (patamar); camadas no histórico no tempo (oscilador elastoplástico exato) e na casca corrotacional (arco elastoplástico de 1,9 rad) (decisão 74). |
| Sólidos plásticos só na análise estática | Entram no histórico no tempo como as cascas em camadas (decisão 74). |
| Fluência com grandes deslocamentos só em barras e fibras | Cascas e sólidos fluem e retraem nas etapas com grandes deslocamentos (decisão 75). |
| Punção na análise não linear dependente da malha | O cortante no perímetro de controle também na casca fissurada (`LayeredShellStep.ShearAcrossPerimeter`): fecha com o equilíbrio e muda 3% entre malhas, enquanto o pontual junto ao pilar muda 48% (decisão 76). A análise em camadas divide ao meio o passo que não converge (decisão 77). |
| Flambagem do anel de barras (3,27 contra 4·EI/R³) | Não era erro do motor: com cargas de direção fixa, a rotação rígida do anel gera um binário desestabilizante, e a carga crítica depende dos apoios. Com dupla simetria o anel de barras dá 4·EI/R³; com três apoios tangenciais pontuais, 3,27 (Farshad P13.1, os dois casos no teste). A busca anterior que dava 4 com esses apoios pegava o autovalor errado. |
| Punção em casca (cortante no perímetro de controle) | `AnalysisResult.ShearAcrossPerimeter` integra o cortante que atravessa um contorno a partir dos cortantes nodais recuperados, interpolados dentro do elemento; fecha o equilíbrio com a reação do pilar em 0,5% em três malhas (decisão 69). O valor pontual junto ao pilar continua dependendo da malha (item médio). |
| Aviso da pressão seguidora | A análise mede a parte antissimétrica desprezada nos graus livres e avisa quando passa de 2% (decisão 68). |
| Amolecimento das fibras e do cortante frágil das cascas | Regularizados pela energia de fratura (decisões 66 e 67); testes mostram a mesma resposta pós-pico com malhas diferentes. |
| Deslocamento ao longo da barra com trecho rígido | A ponta da parte deformável passa a se mover com o nó como corpo rígido (u + θ × r); validado contra barras muito rígidas e solução fechada (ADR 0012, decisão 65). Afetava a flecha de vigas de concreto com trecho rígido. |
| Flambagem com pressão de fluido | Rigidez de carga da pressão seguidora (ADR 0012, decisão 64). |
| Mecanismo de colapso na análise com rótulas plásticas | ADR 0012, decisão 63. |
| Rotações travadas em barras pequenas no modelo plano; massa da viga de Timoshenko | ADR 0012, decisões 60 e 61. |
