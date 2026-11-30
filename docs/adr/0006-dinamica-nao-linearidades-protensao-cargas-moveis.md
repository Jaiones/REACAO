# ADR 0006 — Dinâmica, não linearidades, protensão e cargas móveis no núcleo

- **Situação:** proposta (pedido do João em 30/11/2026: fechar o motor antes de partir para a interface); código aguarda revisão no pull request
- **Data:** 30/11/2026
- **Altera o roteiro:** adianta para a v0.1 os motores previstos para a v0.7 (espectro, histórico no tempo) e os que estavam fora do roteiro (rótulas plásticas, etapas, grandes deslocamentos, protensão, cargas móveis). Interface, combinações e verificações de norma continuam nas versões de origem.

## Contexto

A interface, as opções e as configurações dependem do que o motor faz. O João decidiu implementar e validar no motor tudo o que os 30 exemplos de barras do manual de verificação do SAP2000 exigem, em vez de voltar ao motor a cada versão.

## Decisão

| Recurso | Como foi feito | Fonte | Validação |
| --- | --- | --- | --- |
| Diafragma rígido | Restrição por transformação u = T·q (nó de referência + dependentes), aplicada à rigidez, à massa e às cargas | Cook, Malkus e Plesha, 3ª ed., seção 9.1 (restrições por transformação) | SAP2000 1-022, 1-024, 1-025 |
| Massa nodal por direção e inércia de rotação; participação modal | Γ = φᵀ·M·r e fração de massa por direção | Chopra, cap. 13 | 1-020, 1-022 (0,800 e 0,113), 1-025 |
| Espectro de resposta | Resposta máxima por modo e combinação SRSS, CQC, ABS ou 10% | Chopra, cap. 13; Wilson, Der Kiureghian e Bayo (1981) | 1-020, 1-022, 1-024, 1-025 |
| Histórico no tempo modal | Integração exata por trechos lineares da excitação | Chopra, Tabela 5.2.1 | Chopra, Figura 6.4.1; soluções fechadas; 1-022 |
| Histórico no tempo direto | Newmark com aceleração média (HHT com α = 0) e amortecimento de Rayleigh | Cook, 3ª ed., seções 13.6 e 13.11; Logan, seção 16.3 | Igual ao modal no 1-022; soluções fechadas |
| Regime harmônico | (K − Ω²M)·u = F, ou sistema em fase e quadratura com Rayleigh | Paz; Cook, 3ª ed., seção 13.2 | 1-015; solução fechada |
| Construção em etapas | Incrementos lineares na estrutura de cada etapa; barra removida devolve ao resto as forças que recebia dos nós | Superposição (Martha, cap. 4) | 1-027 |
| Rótulas plásticas | Evento a evento, rótula em escoamento como mola com a inclinação da curva; queda brusca por descarga elástica da estrutura inteira | Cálculo manual do exemplo (carga unitária) | 1-026 |
| Grandes deslocamentos | Corrotacional (treliça 3D e pórtico plano), Newton-Raphson com rigidez tangente, controle por deslocamento imposto | Crisfield, vol. 1, caps. 3 e 7 | 1-028, 1-029; treliça abatida |
| Protensão | Cargas equivalentes por trechos do cabo, com perda por atrito exponencial | NBR 6118:2023, item 9.6.3.3.2.2; Lin e Burns | 1-009; cabo reto e parabólico |
| Cargas móveis | Linha de influência por carga unitária em cada estação; eixos nos dois sentidos, carga de faixa só nos trechos desfavoráveis, carga concentrada na ordenada extrema | Hibbeler, cap. 6 e seção 10.10 | 1-030; viga contínua |
| P-Delta com barras de um só sentido | Conjunto de barras desligadas atualizado junto com o esforço normal | ADR 0005 | Pórtico contraventado |
| Máximos dos diagramas | Seções de carga, malha fina e vértice de parábola | — | Gere, cap. 10 |

## Limites conhecidos

- **Histórico no tempo contra o SAP2000:** sem o arquivo de registro do programa, a comparação de valores absolutos do Exemplo 1-022 não é possível (detalhes em `docs/benchmarks.md`).
- **Grandes deslocamentos:** treliças e pórticos, no plano e no espaço, com barras prismáticas de ligações rígidas e cargas só nos nós. Sem comprimento de arco: a análise para num ponto limite (use deslocamento imposto para passar por ele). O pórtico espacial entrou depois, com rotações finitas guardadas como matriz por nó e a matriz cinemática e a rigidez tangente da barra por diferenças centrais (mais lento que o plano: 16 barras e 40 passos levam cerca de 3 s). Validação: pilar dobrado em semicírculo nos dois eixos (momento exato) e viga curva de 45° de Bathe e Bolourchi (dentro de 0,2% dos valores corrotacionais de Crisfield e de 1,5% dos de Simo e Vu-Quoc).
- **Rótulas plásticas:** deslocamentos pequenos, carregamento monotônico, sem interação entre normal e momento, sem amolecimento gradual (só queda brusca).
- **Construção em etapas:** linear, sem fluência nem retração. O peso próprio pedido numa etapa vale para todas as barras ativas nela: peça-o só na etapa em que a barra entra, ou aplique-o como carga.
- **Protensão:** um cabo por barra (num cabo que passa por várias barras, a força do fim de uma é a força inicial da seguinte), excentricidade só em z local, sem perdas ao longo do tempo. Os efeitos hiperestáticos saem da análise.
- **Cargas móveis:** uma linha de carga, forças verticais, sem coeficiente de impacto nem faixas múltiplas. Os veículos da NBR 7188 precisam ser montados pelo usuário (a interface trará os prontos).
- **Diafragma:** só horizontal; nó com apoio inclinado não entra.
- **Base elástica sem tração:** resolvida depois (contato de um só lado por trecho, com iteração do conjunto em contato).
- **Continuam abertos da ADR 0004 e da 0005:** 7º grau de liberdade (empenamento), flambagem lateral com torção, solver esparso e autovalores para modelos grandes, arquivo `.reacao`.

## Consequências

- A interface de casos de carga (v0.2) precisa distinguir análises que somam (linear, espectral) das que não somam (P-Delta, barras de um só sentido, rótulas, grandes deslocamentos, etapas).
- A v0.7 fica com cascas e com a aplicação da NBR 15421 sobre os motores já existentes.

## Complementos (2026-11-30)

- **Comprimento de arco** (`LargeDisplacementAnalysis.RunArcLength`): método cilíndrico de Crisfield, com a raiz escolhida pelo menor ângulo com o incremento anterior, comprimento de arco ajustado pelo número de iterações e corte do passo pela metade quando não converge. Só cargas nos nós. O laço de Newton foi separado do estado do problema, de modo que o controle de carga e o de arco usam a mesma montagem (barras e cascas).
- **Interação N–M na rótula plástica** (`PlasticHinge.Interaction`): diagrama (N, fator) linear por trechos que multiplica o momento de escoamento. Enquanto a rótula escoa, o momento acompanha o diagrama: a rótula fica liberada e recebe um par de momentos cuja taxa sai da condição ṁ = sinal·M0·f′(N)·Ṅ, resolvida por superposição entre as rótulas. A deformação plástica é só de rotação (escoamento não associado: a rótula não se alonga), que é a hipótese usual de rótula concentrada em pórticos. Limites: curva de um ponto só (plástica perfeita), flexão em um eixo por rótula (sem interação biaxial), e o esforço na ligação informado pelo resultado combinado não inclui o par aplicado (o momento da rótula está no estado da rótula e no diagrama da barra).
- **Cargas móveis em várias faixas** (`MovingLoadAnalysis.Extremes` e `ExtremesWithSingleVehicle`): cada faixa entra com a linha de influência da mesma grandeza; uma faixa só é carregada quando piora o resultado; fatores de presença simultânea opcionais, dados pelo usuário (o motor não fixa valores de norma).
