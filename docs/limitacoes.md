# Limitações e pendências do Reação

Registro vivo do que o motor ainda não faz, do que tem limite conhecido e do que falta validar. Toda conversa de
módulo que resolver, achar ou adiar um item atualiza este arquivo (regra 7 do `CLAUDE.md`). As decisões ficam nas
ADRs; os resultados de validação, em [benchmarks.md](benchmarks.md).

**Última revisão:** 3 dez. 2026 (ponte OpenSees: cascas, sólidos, flambagem, apoio inclinado e executável Tcl, ADR 0081; validação com o OpenSees: pórticos SMF e exemplos de Gu e Huang; correções das duas auditorias técnicas de 02/12/2026; escopo do motor congelado, ADR 0016; decisões 66 a 87 da ADR 0012).

## Como ler

O escopo do motor está congelado na v0.1 (ADR 0016). Os itens abertos ficam em duas listas:

- **Pendências:** o que impede o uso em projeto — pode mudar um resultado usado no projeto corrente (análise linear e
  de 2ª ordem de pórticos, lajes e paredes, flechas, flambagem), foi achado pela validação ou é exigido por um módulo
  do roteiro. Resolver antes dos módulos de dimensionamento.
- **Lista de pesquisa:** recursos de análise avançada com limite conhecido (médios) ou que pedem desenvolvimento grande
  (pesados). Não afetam o dimensionamento pela NBR 6118 e pela NBR 8800 e não têm prazo; um item só passa a pendência
  por erro, por necessidade de um módulo do roteiro ou de um projeto real (ADR 0016, decisão 1).

**Uma limitação por linha (combinado em 19/12/2026).** Cada linha das tabelas é um problema só, que some inteiro
quando for resolvido. Uma linha que junta vários problemas é dividida, e o que já funciona vai para o texto da seção,
não para a tabela. Funcionalidade nova é item do `roteiro.md`, não limitação. Cada frente mexe só na própria tabela;
as listas de pesquisa, validação e sem dados são do consolidador.

## Pendências

Nenhuma aberta. As da revisão anterior foram resolvidas ou explicadas (ver "Resolvidas recentemente").

| Item | Situação |
| --- | --- |
| Tipos de laje no cálculo: alveolar e steel deck | Faixas biapoiadas independentes, sem casca: a capa entra só como peso e não distribui carga entre as faixas; contínuas por opção ainda não |
| Tipos de laje no cálculo: faixa na borda | A faixa leva até o meio das vizinhas e a última até o contorno, mas o peso da faixa é o da largura cheia |
| Tipos de laje no cálculo: faixa inclinada | Pressão normal em laje inclinada por faixas não entra no cálculo (sai nota) |
| Tipos de laje no cálculo: grelha | A grelha das unidirecionais pede contorno, aberturas e regiões com lados paralelos ou perpendiculares às nervuras; senão a laje fica maciça, com nota. Treliçada e vigotas precisam do entre-eixo, da nervura e da altura total no `SlabSystem` (a tela copia do catálogo) |
| Tipos de laje no cálculo: tamanho da grelha | As linhas das nervuras entram na grade da malha: numa laje de 30 × 30 m com malha de 0,5 m, 6 161 nós, 6 000 cascas e 3 000 barras contra 3 721 nós da maciça; resolve em 1,7 s contra 1,1 s (Release, máquina de 4 núcleos) |
| Tipos de laje no cálculo: rebaixo | O rebaixo ainda não desloca o plano da laje; sai uma nota |
| Tipos de laje no cálculo: regiões | Região maciça e capitel pegam os elementos pelo centro; a malha não segue o contorno da região |
| Tipos de laje no cálculo: enchimento | O peso da nervurada é só o do concreto (espessura de membrana); o enchimento entra como carga do usuário |
| Estabilidade global em galpão | Os pavimentos são as cotas de qualquer barra horizontal: as terças de uma cobertura inclinada viram pavimentos (os andares sem cortante ficam fora do B2), e o deslocamento do pavimento é a média de todos os nós da cota, inclusive os do mezanino |

## Lista de pesquisa — médios

| Item | Limite |
|---|---|
| Elemento de fibras em forças: cortante só elástico | A lei de cortante pediria a deformação de cortante na compatibilidade da seção, com V(x) não linear sob carga no vão (formulação nova, fica para o roteiro). |
| Elemento de fibras em forças: só deslocamentos pequenos | A análise de grandes deslocamentos continua com o elemento de fibras em deslocamentos. |
| Elemento de fibras em forças: rótula física | A rótula física (`HingeLength`) exige um elemento por barra. |
| Elemento de fibras em forças: cargas no vão | Só a carga uniforme, como no elemento em deslocamentos. |

## Lista de pesquisa — pesados

| Item | Limite |
|---|---|
| Sólidos de superfície fechada livre | A malha automática faz blocos de seis faces e extrusões de contorno plano em tetraedros (`SolidMesher.Extrusion`); falta o sólido limitado por uma superfície fechada qualquer, que exige refazer o contorno com pontos extras. |
| Sólidos por revolução ou varredura | Caminho curvo ainda não gera malha (ADR 00193, item 5). |

## Inerentes à formulação (não são defeitos)

- Fibras formuladas em deslocamentos: a carga de colapso converge por cima com a malha (0,35% com elementos de L/96).
- Amolecimento na flexão com seções planas: o pico e o ramo descendente dependem do comprimento que regulariza as
  fibras (o da faixa de fissura). Por isso a regularização deve usar um comprimento físico (rótula `HingeLength` no
  elemento em forças); com o peso de um ponto de integração, refinar a malha muda a resposta.
- Medida de rotação local dos elementos corrotacionais 3D (barras e cascas): parte antissimétrica de Eᵀ·R com
  arco-seno (Crisfield, Non-linear Finite Element Analysis of Solids and Structures, vol. 2, eq. 17.19). A rotação
  rígida é retirada antes (o exemplo de 120° do relatório de auditoria não se aplica); o erro na rotação de
  deformação de cada elemento cresce com o quadrado dela, e a malha deve manter essa rotação abaixo de ~15°.
- Massa de rotação das cascas: ρ·t³/12 nos três giros, inclusive o do plano (regularização pequena do grau sem
  inércia própria; as frequências de placas e cascas do banco conferem).
- Faixa de fissura dos sólidos com h = ∛volume: adequada a elementos de proporções próximas de 1; em elementos
  alongados a energia dissipada depende da orientação da fissura.
- Fissura girante: a história de cada eixo segue a ordem das tensões principais (prática corrente; teste de Willam
  confere).
- Atrito da protensão avaliado no ponto médio de cada trecho do cabo: precisão que melhora com a discretização.
- Cascas em camadas: a diferença para o material homogêneo é integrada com as funções de forma simples (bilineares no
  quadrilátero, lineares no triângulo).
- Barra dividida nos cruzamentos: cada trecho é verificado com o próprio comprimento (K·L, Lb e flecha) até o usuário
  uni-los numa peça (ADR 00197; peça no arquivo desde o formato 29 e a flecha já mede pela peça; K·L, Lb e o vão L/n pela peça e a tela em
  andamento nas frentes).
- Cascas em camadas com controle de deslocamento: não há comprimento de arco; num patamar em que o fator de carga
  dispara (mecanismo), o passo é rejeitado (tolerância pelo fator do início do passo) e, com `StopAtFailure`, a análise
  devolve a curva até ali. Malhas com elos muito rígidos pedem `PivotPerRow`.
- Flambagem e vibração com partes de um só sentido são lineares em torno do estado do caso informado.
- X de tirantes só de tração com as duas diagonais frouxas (só carga vertical): a 1ª ordem resolve, mas a 2ª ordem, a flambagem e a modal acusam perda de rigidez na direção do contraventamento, a menos que as duas diagonais sejam declaradas como par de contraventamento (`StructuralModel.AddBracingPair`): aí ficam ativas com metade da rigidez axial quando as duas comprimem, e aparecem com uma compressão pequena. Os pares se declaram na tela (Propriedades de duas barras tirante) e são gravados no arquivo (formato 12).
- A barra de um só sentido frouxa aparece com esforços nulos; a carga sobre ela (peso próprio) vai para os nós das pontas.
- Elementos de casca planos: em superfície curva a malha precisa acompanhar a curvatura (Farshad: 24 elementos em 90°
  para erro abaixo de 1% nos esforços de anel).

## Sem dados para resolver

- SAP2000: exemplos 2-011 e 2-016 (as fichas não trazem geometria, vínculos e carregamento suficientes).
- SAP2000: exemplos 19 e 20 do manual antigo (mesmo motivo).
- AFNOR: casos cujo enunciado original não está no acervo (lista em [benchmarks.md](benchmarks.md)).
- Pfeil, problema 7.6.5 (o pórtico não tem geometria nem cargas no texto).
- Farshad, casos (3) a (5) do exemplo 12.7.
- Farshad, problemas só de projeto ou dedução.

## Pendências de validação

- **Hibbeler, Resistência dos Materiais (7ª ed.):** 134 problemas rodados (caps. 4, 5, 6, 12 e 13), praticamente
  todos os que testam o motor de cálculo (reações, esforços, flechas, rotações, hiperestáticas, temperatura, torção,
  flambagem e 2ª ordem). O restante da resolução (cerca de 800 questões) é de tensões e deformações num ponto, círculo
  de Mohr, propriedades de seções e dimensionamento por AISC e NFPA, que não passam pelo solver; alguns problemas
  estruturais ficaram de fora por figura ilegível ou dado faltando. A resolução comentada não é oficial e pode ter
  erros.
- **McKenzie:** os problemas propostos de cada capítulo (com solução no livro).
- **Martha:** exemplo 10.7 (envoltória de trem-tipo).
- **Martha:** apêndice B.
- **Guia da GRAITEC:** 5 casos sem dados no texto.
- **Pórticos SMF do OpenSees:** só a parte elástica foi comparada (78 modos de 10 pórticos, ver benchmarks.md).
- **Pórticos SMF do OpenSees, pushover e tempo:** exigem a mola IMK com degradação (Ibarra–Medina–Krawinkler), que o
  motor não tem (escopo congelado).
- **Pórticos SMF do OpenSees, painel:** exigem a mola do painel de alma, que o motor não tem (escopo congelado).
- **Gu e Huang (A Practical Guide to OpenSees), seções 4.3 e 4.4, tempo:** o motor não faz análise no tempo com
  fibras. Ver benchmarks.md.
- **Gu e Huang, seções 4.3 e 4.4, material:** o motor não tem a lei Concrete01 (Kent–Park sem tração).
- **FM-2D (Elkady), CBF:** falta exportar o .tcl do gerador em MATLAB (ou do aplicativo web) para comparar como nos SMF.
- **FM-2D (Elkady), EBF:** idem.
- **FM-2D (Elkady), concreto:** idem.
- **Ziemian e Ziemian (2021):** pórticos de aço para 2ª ordem; só o Frame 13 está completo no artigo, os demais
  dependem dos dados do Mendeley.

## Resolvidas recentemente

| Item | Resolução |
|---|---|
| Barra dividida no dimensionamento (Motor, #430) | A aba de verificações e o assistente passam o modelo do documento à fachada de normas: a barra que o cálculo dividiu é verificada inteira, com o comprimento real e os esforços de todos os trechos. |
| Rotação travada com massa ou rigidez geométrica na modal e na flambagem (roteiro v0.4, item 4.4c) | A trava automática das rotações sem rigidez já valia nas duas análises, mas a inércia de rotação do nó (ou a rigidez geométrica) continuava na direção travada e virava modo espúrio com a rigidez fictícia da trava (0,50 Hz num nó só com treliças e inércia de 0,1). Agora essas parcelas saem da direção travada (M' = P·M·P), como o momento ignorado da estática, com os avisos `MASSA_ROTACAO_TRAVADA` e `GEOMETRICA_ROTACAO_TRAVADA`. Teste: nó com massa preso por três treliças ortogonais confere ωn = √(EA/(L·m)) (Chopra, 4ª ed., seção 2.1) nos três modos, sem modo extra. Modelos sem inércia em rotação travada não mudam. |
| Elemento de fibras em forças só com cargas nos nós | Carga uniforme no vão (também na carga constante do pushover): os esforços da seção são b(x)·q mais a parcela particular da viga biapoiada, e os nós recebem só as reações dela (Neuenhofer e Filippou, 1997). Exato no regime elástico com um elemento por barra (viga biengastada e balanço em 10⁻⁹); a viga biengastada de aço elastoplástico colapsa em 16·Mp/L² (1%). O cortante além do elástico continua de fora (ver Pendências). |
| Pushover sem carga constante (estudo com o OpenSees, gap 2) | `FiberFrameOptions.ConstantLoad` e `PushoverOptions.ConstantLoad`: a gravidade é aplicada antes e mantida enquanto o padrão lateral cresce, como o `loadConst` do OpenSees; o fator de carga mede só o padrão. Nas fibras a carga constante é uma etapa por controle de carga (pode plastificar); nas rótulas é a resposta elástica inicial, e a análise recusa (`PUSHOVER_CARGA_CONSTANTE_PLASTIFICA`) se ela já passar do escoamento de alguma rótula. Pilar em balanço com compressão fixa P = 0,5·Np: colapso lateral 0,75·Mp0/L pelas fibras (em forças, 0,02%) e M0·(1 − P/Ny)/L pelas rótulas. |
| Tolerância abaixo do arredondamento nos grandes deslocamentos (estudo com o OpenSees, gap 4) | O Newton guarda o menor resíduo alcançado. Quando nem dividindo o passo a análise fecha, e o resíduo parou abaixo de 10⁻⁸ da escala das forças mas acima da tolerância, a mensagem passa a ser `GRANDES_TOLERANCIA_ABAIXO_DO_ARREDONDAMENTO`, com o resíduo alcançado e uma tolerância sugerida (a potência de 10 acima de dez vezes o resíduo), em vez de mandar aumentar os passos; vale também na construção em etapas. Análises que convergiam não mudam (o critério de parada é o mesmo; a mensagem só troca onde a análise já ia desistir). O piso de arredondamento fixo (10⁻¹⁵·EA) segue sem acompanhar o refinamento da malha: mudá-lo alteraria a convergência de análises que hoje passam. |
| Solver linear em modelos 3D grandes, 1,4 a 2,1 vezes mais lento que o UMFPACK (estudo com o OpenSees, gap 3) | O produto escalar do laço interno do Cholesky em perfil passou a usar instruções vetoriais: nas grelhas 3D, 1,46 → 0,65 s em 14 580 gl, 15,5 → 8,0 s em 40 560 gl e 93 → 41 s em 86 700 gl (mesma máquina), abaixo dos tempos do UMFPACK no estudo (8,3 s e 62 s). Avaliado e descartado um Cholesky esparso com grau mínimo aproximado: nessas grelhas altas a ordenação por andares do perfil já é quase ótima (o grau mínimo reduziu o preenchimento só 1,5 vez) e a fatoração escalar ficou três vezes mais lenta; para lajes largas em casca pode valer, com blocos densos (supernós), se aparecer um caso real. Resultados mudam só no arredondamento (11º algarismo). |
| Mísula e altura variável por trechos exigiam dividir a viga em várias barras (pedido do consolidador, 08/12, ADR 00192) | `Member.SectionStations`: seções em pontos intermediários da barra, com a variação da seção variável em cada trecho; a rigidez, os momentos de engastamento e a flecha são integrados parando em cada seção. Balanço com mísula no engaste confere com a solução fechada em 10⁻⁹, e a viga com mísulas numa barra só dá o mesmo que em três barras. Sem seções intermediárias, nada muda. Limites: o arquivo grava (formato 12, ADR 0056), mas não há tela (Interface); sem degrau; recusada em grandes deslocamentos, flambagem lateral, fibras e na ponte OpenSees; massa e rigidez geométrica de uma barra só. |
| Flambagem, 2ª ordem e modal sem rigidez lateral com o X de tirantes todo frouxo (issue #101, item 2) | Pares de contraventamento (`StructuralModel.BracingPairs`): com as duas barras do par no sentido proibido, ficam ativas com metade da rigidez axial; observação `PARES_COM_MEIA_RIGIDEZ`. Sem par, nada muda. Quadro de pilares biarticulados só com gravidade: P_cr = k·h/2, com k a rigidez lateral de uma diagonal. O formato 12 grava os pares (ADR 0056) e a tela declara e desfaz o par nas Propriedades de duas barras tirante. |
| Laje-objeto sempre malhada com triângulos (issue #98) | No modelo de análise, a placa de quatro cantos sem aberturas sai em quadriláteros: o retângulo, numa grade com linhas por todos os nós que estão dentro dela ou sobre o contorno (pilares, nós das vigas de borda); o quadrilátero convexo qualquer, em malha mapeada. Continua em triângulos a placa com aberturas, com outro número de cantos, não convexa, ou o quadrilátero não retangular com nó do modelo dentro ou sobre os lados (a malha mapeada não passa por pontos dados). Muitos nós próximos dentro do retângulo geram faixas estreitas de elementos. |
| Tirantes só de tração: mecanismo em direção sem carga, esticador ignorado e peso da barra frouxa perdido (issue #102) | (1) Quando as barras frouxas deixam uma direção sem rigidez, a análise resolve de novo com elas guardando 10⁻⁹ da rigidez: se a direção não recebe carga (X de tirantes sob carga vertical), sai deslocamento nulo e diagonais sem esforço; se a carga passa pela barra frouxa, o erro de mecanismo é o mesmo de antes. Quem já calculava dá resultados idênticos. (2) O critério de barra frouxa desconta o alongamento imposto (esticador, retração, temperatura): o tirante protendido segue ativo enquanto houver tração. (3) A carga sobre a barra frouxa vai para os nós, e o equilíbrio global fecha (antes faltava o peso dela). O exemplo do galpão com as 8 diagonais só de tração calcula em todas as combinações. |
| Pano de carga carregava diagonais de contraventamento (issue #101, item 1) | Sem lista de barras, `PanelLoadDistribution` ignora treliças e barras de um só sentido; escolhidas à mão em `Members`, continuam recebendo. |
| Flecha no vão imprecisa depois de força ou momento concentrado (achado em 04/12) | `MemberDeflection` integrava as curvaturas por Gauss atravessando o salto ou a quina dos esforços: erro de 1·10⁻⁴ com força concentrada e de 2,7% depois de um momento concentrado. Agora a integração para em cada ponto de carga concentrada ou ponta de carga parcial (`LoadBreakpoints`), no caso simples, nas combinações e na construção por etapas, e a flecha confere com a linha elástica da viga biapoiada. Deslocamentos dos nós, reações e esforços nunca foram afetados. |
| P-Delta com 50 iterações fixas e sem discretização configurável das barras (pedido para o formato 7, 04/12; cabe no escopo congelado, ADR 0016) | `PDeltaAnalysis.Run` e `Combinations.RunSecondOrder` recebem `maxIterations` (padrão 50, resultados iguais); sem convergir no limite, sai `PDELTA_NAO_CONVERGIU`. `PanelMesher.SubdivideMembers` divide as barras de pórtico em n trechos iguais, com as cargas repartidas, para P-Delta, flambagem e modal. Pilar de Euler biarticulado: erro de 21,6% com 1 barra, 0,75% com 2, 0,05% com 4 e 0,003% com 8; a flecha de 2ª ordem da viga-coluna segue os mesmos erros. |
| Laje lançada num pórtico já carregado ficava solta das barras com carga (pedido da interface, 04/12, ADR 0029) | `PanelMesher.SplitMembersAtNodes` passa a dividir também as barras com carga, repartindo as cargas pelos trechos com a mesma rotina do modelo de análise (`LoadCase.ReplaceMember`, ADR 0050). Os trechos também herdam o projeto da barra e a disposição da seção, que antes se perdiam. A interface (`PlateEdits`) traz as cargas repartidas de volta ao documento. Seção variável, treliça e empenamento restringido continuam sem dividir. |
| Revisão de 04/12: pico de esforço fora da malha dos diagramas | Os diagramas e a ferramenta Extremos liam 21 seções igualmente espaçadas; com carga concentrada fora dessas seções o momento máximo saía até 2,5 % abaixo (P a L/3: 39 em vez de 40 kN·m). Agora entram também as seções de mudança do carregamento, antes e logo depois (`LoadBreakpoints`), e o salto do cortante é desenhado na vertical. |
| Revisão de 04/12: deformada sob gradiente de temperatura | `DeflectionAt` integrava só M/EI e ignorava a curvatura livre −α·g: a barra biapoiada aparecia reta (em vez de α·g·L²/8) e a biengastada, curva. A curvatura livre entra agora na linha elástica, também nas combinações. |
| Revisão de 04/12: seta de carga distribuída que troca de sinal | Todas as setas apontavam para o lado do maior valor; o trecho de sinal contrário passa a ser desenhado do outro lado do eixo. |
| Revisão de 04/12: testes que não provavam o que diziam | Disposição da seção conferida com sinal (era em módulo); piso absoluto de 1e-12 tirado do `Check.Near` do catálogo (em Cw e J, da ordem de 1e-9, o piso valia 2·10⁻⁴ relativo); eixos locais da cena conferidos também na componente Y. |
| Carga de laje só lançada barra a barra (pedido da interface, 03/12: "panos" do CYPE) | `AreaLoadDistributor` leva uma carga de área às barras do contorno por áreas de influência (charneiras da NBR 6118, item 14.7.6.1, uniformes ou em triângulos e trapézios), em uma direção ou em duas (Grashof e Rankine), com bordas apoiadas, engastadas ou livres. Limites: áreas de influência só em contorno convexo (divida o pano); duas direções sem o efeito da torção da placa e com o centroide dentro do pano. Guia em `docs/malha-e-panos.md`. |
| Interface sem saber o que a verificação do modelo confere (pedido da interface, 03/12) | `ModelValidator.Checks`: 16 verificações com código, título PT/EN, momento em que rodam e as categorias e códigos de diagnóstico de cada uma, conferidas por teste contra `docs/diagnosticos.md`. Mecanismos da estrutura inteira seguem como erro da análise. |
| Malha de contorno qualquer ignorava os nós já existentes na borda (pedido da interface, 03/12) | `PanelMesher.Polygon` dividia os lados em passos iguais: o nó intermediário de uma viga de borda ficava fora da malha (barra solta da laje) e um ponto de passagem sobre o contorno derrubava a malha. Agora os nós do modelo sobre o contorno e as aberturas e os pontos de passagem sobre eles entram na divisão dos lados e são reaproveitados. Painéis vizinhos ficam ligados nó a nó se forem malhados com o mesmo tamanho ou o mais fino primeiro. O contorno qualquer continua só com triângulos (quadriláteros só em `Quadrilateral` e `Rectilinear`). |
| Resultado de outro motor sem diagramas ao longo da barra (pedido #48, ponte com o OpenSees) | `AnalysisResult.FromEngine` monta o resultado de um caso a partir dos deslocamentos, reações e esforços de extremidade de outro motor; esforços, flechas, extremos e equilíbrio saem das mesmas rotinas, com as cargas das barras do próprio caso. Só modelos de barras sem base elástica; num caso de 2ª ordem o diagrama dentro do vão não tem o P-δ (como a transformação P-Delta do OpenSees); o corte de seção com barras não fica disponível. |
| Mola de ligação muito rígida perdia precisão na condensação (pedido #47, achado da ponte com o OpenSees) | Condensar uma ligação semirrígida com k muitas ordens acima da rigidez da barra somava e subtraía números enormes: num balanço com a ligação no nó do meio, k = 10¹⁴·E·I/L dava a flecha 0,75% errada, e os pórticos SMF (k até 2·10¹⁸) tinham 4·10⁻⁶ de erro no 1º período. Agora a ligação com k acima de 10⁸ vezes a rigidez da barra no mesmo grau vale como rígida (erro ≤ 10⁻⁸ dos dois lados). |
| Análises longas sem cancelamento nem progresso (pedido #16 da interface) | Grandes deslocamentos (passos, etapas, comprimento de arco), fibras, cascas em camadas, ligações não lineares (estática e no tempo), histórico no tempo (modal e direto), construção em etapas (com e sem fluência), modal, flambagem, P-Delta, pushover e plasticidade de sólidos ganharam sobrecargas com `CancellationToken` e `IProgress<AnalysisProgress>`, conferidos entre passos e iterações; as sobrecargas de sempre não mudam. Uma análise chamada por dentro herda o cancelamento, mas não informa progresso. A solução densa de autovalores (modelos pequenos) e as análises de passo único não são interrompidas no meio. |
| Mensagens só em texto português (pedidos #14 e #15 da interface) | Verificação do modelo, observações das análises e erros (modelo inválido, mecanismo, convergência) trazem um diagnóstico com código estável, argumentos e elementos (tipo e número), sem mudar o texto nem as assinaturas. Tabela PT-BR/EN-US em `docs/diagnosticos.md`, conferida por teste. Exceções de argumento e de recurso não suportado ficam com código genérico. |
| Modal com massa concentrada em poucos graus (estudo comparativo com o OpenSees, gap 1) | Quando o subespaço tinha mais vetores que os graus com massa, a rigidez projetada ficava singular e o motor caía na solução densa (750 s contra 3 s do OpenSees em 4320 gl) ou parava com erro acima de 6000 incógnitas. Agora as direções dependentes saem por deflação: os 10 pórticos SMF (até 20 andares, um modo por andar) caem de cerca de 5 min para 2 s; 0,7 s em 4320 gl e 5 s em 14 580 gl (OpenSees 64 s), períodos iguais aos do OpenSees em 10⁻¹¹. |
| Inversão de sólido em grandes deslocamentos (achado 41 da auditoria) | A lei de Saint-Venant–Kirchhoff depende só de FᵀF e não distingue um elemento invertido do espelhado: um cubo comprimido a λ = −0,3 convergia com σ = +36 750 (tração). Agora cada ponto de integração confere det F; abaixo de 10⁻³ a iteração é recusada, o passo é refeito menor e, se não der, a análise para dizendo o sólido, o ponto e o det F. |
| Relatório de auditoria de 02/12/2026 (40 itens) — resultados | Ligação não linear passa a ver o recalque do apoio ligado a ela (item 23); Iz e Iy das duas pontas da seção variável conferidos (39); superfície de influência integra exatamente as partes positiva e negativa que trocam de sinal dentro do elemento (25); caso de carga sem função do tempo é carga constante nas duas análises no tempo (31); equilíbrio com escala de momentos só de momentos (38). |
| Relatório de auditoria — convergência | Newtons locais (modos incompatíveis do sólido, catenária, cortante das fibras) sinalizam quando não convergem e o passo global não é aceito nesse estado (17, 32, 33); escalas de convergência da plasticidade dos sólidos e do histórico com ligações acompanham a solicitação atual, com piso de 10⁻³ do pico (20, 29); fatoração das ligações com LU pivotado quando a tangente simétrica é indefinida (30); falha geométrica de casca deformada e de elemento dividem o passo em vez de propagar NaN (40). |
| Relatório de auditoria — entradas e avisos | Domínios conferidos na criação: material elastoplástico das fibras (r em [0, 1), 24), leis de ligação (22), material plástico dos sólidos com finitude (19), fluência φ ≥ 0 finito e χ em [0, 1] (27), camada de von Mises e busca do retorno com limite (35), casca ortotrópica sem exigir E e G isótropos (16); controle por deslocamento recusa grau que a carga não desloca (37); pushover parado pelo limite de eventos avisa que a curva é parcial (26); duração múltipla do passo também no histórico com ligações. |
| Auditoria técnica de 02/12/2026 — autovalores (achados 01 e 02) | A iteração de subespaços passa a exigir, além da variação dos autovalores, resíduo ‖K⁻¹·B·φ − μ·φ‖/‖μ·φ‖ ≤ 10⁻⁶ em cada par pedido; sem convergência devolve nulo (nunca valores de uma iteração com vetores de outra) e a análise modal ou de flambagem usa a solução completa até 6000 incógnitas, acima disso para com erro. |
| Auditoria — entradas (achados 03, 08, 10 e 11) | ν admissível −1 < ν < 0,5 (auxéticos), com NaN recusado; funções do tempo e espectros conferidos na criação (listas não vazias e iguais, abscissas finitas e estritamente crescentes, valores finitos); NaN e ±∞ em qualquer número das cargas e nas coordenadas dos nós recusados na validação. |
| Auditoria — geometria dos elementos (achados 05 e 06) | Jacobiano conferido nos nós e nos pontos de integração (hexaedro e tetraedro de 10 nós) e nos cantos do quadrilátero de casca (o mínimo do jacobiano bilinear está num canto): elemento degenerado, côncavo ou invertido em parte é recusado mesmo com volume ou área positivos. |
| Auditoria — 2ª ordem (achado 04) | A perda de rigidez nas iterações guarda a exceção do mecanismo (nó e grau) e, com barras de um só sentido ou base que descola, diz que pode ser mecanismo e não só flambagem. |
| Auditoria — dinâmica (achados 07, 09, 15 e 16) | Duração precisa ser múltipla do passo; amortecimento modal e de Rayleigh negativos recusados; graus sem massa partem do equilíbrio estático com a carga inicial (o transiente espúrio de 0,8% sumiu); na harmônica, pivô nulo da fatoração sem pivotamento é confirmado com LU pivotado antes de acusar ressonância, e a escala do pivô usa todos os coeficientes. |
| Auditoria — face curva do tetraedro de 10 nós (achado 12) | Pressão e carga de face integradas na superfície quadrática (6 pontos de grau 4), com a normal ponto a ponto; vale também para a pressão seguidora. |
| Auditoria — recuperação nodal (achados 13 e 14) | Cascas e sólidos não suavizam através de interfaces de espessura, material, ortotropia ou fatores de rigidez: sem escolha do lado a chamada recusa, e o ajuste por trechos só usa elementos do mesmo grupo (o cortante na punção também). |
| Controle por deslocamento dependente da plataforma nos sólidos | Depois que uma faixa de fissura abre por inteiro a tangente é singular e o LU só passava por ruído de arredondamento (pivô 4,5·10⁻¹³ da escala; no runner do CI caía abaixo do limite e a análise parava). O controle passa a resolver o sistema com borda [K −f; c 0], que não é singular; o tirante também confere força nula depois da separação. |
| Amolecimento das fibras dependente da malha | A lei já era a da faixa de fissura (as camadas conferem exato com u = Lσ/E + 2Gf/ft·(1 − σ/ft)); a dependência vinha do elemento em deslocamentos e do comprimento numérico. Novo elemento de fibras formulado em forças com rótula de comprimento físico (Radau, Scott e Fenves 2006): a curva toda confere com a solução da rótula em 0,1% do pico (decisão 85). |
| Fissura girante e esmagamento nos sólidos | Fissura distribuída girante (coaxial) com esmagamento regularizado pela energia Gc: teste de Willam sem travamento (2996 kPa contra 3232 kPa da fixa, ft = 3000) e prisma comprimido conferindo com a faixa de esmagamento em 0,2% em duas malhas (decisão 86). |
| Pico do esmagamento com descarga ambígua | Com entalhe raso o resto do prisma fica perto do topo da parábola quando a faixa passa do pico e o Newton não escolhia a descarga. Quando o passo dividido em 2⁶ ainda não converge, a análise itera com a rigidez inicial (cada ponto carrega ou descarrega pela própria lei) e, daí em diante, tenta essa iteração primeiro. Prisma com entalhe de 5% confere com a faixa de esmagamento em 0,2%; os casos que já convergiam não mudam. |
| Interação tração–compressão e confinamento no concreto dos sólidos | Na fissura girante com esmagamento, duas opções desligadas por padrão: `CompressionSoftening` (fc·β com a tração transversal; Vecchio e Collins, 1986) e `Confinement` (fc + 4,1·σl com a menor compressão lateral; Richart, Brandtzaeg e Brown, 1928, com o pico da parábola em 2·fcc/E). Conferidas na lei do ponto em 10⁻¹²; sem elas os resultados não mudam. O confinamento só por compressão biaxial (σl = 0 num dos eixos) não dá ganho, a favor da segurança (Kupfer daria até ~16%). |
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
| Deslocamento axial dentro da barra com temperatura variando no eixo (issue #156, roteiro v0.4, item 4.5a) | `DeflectionAt` soma a parte variável da deformação livre, Δε·x·(x − L)/(2L) com Δε = α·(T₁ − T₀), também nas combinações (com o fator); ao dividir a barra, cada trecho recebe a integral da deformação livre no seu comprimento. Teste: barra livre com 5 °C a 45 °C confere u(x) = α·∫ΔT em três pontos e na combinação (Gere e Goodno, 7ª ed., seção 2.5). Os nós e os esforços não mudam. |
| Laje-objeto com aberturas ou de contorno em L, T e U malhada com triângulos (roteiro v0.7, item 7.1a, ADR 00195) | Contorno e aberturas com todos os lados paralelos ou perpendiculares ao primeiro saem em quadriláteros pelo `PanelMesher.Rectilinear`, com a grade passando pelos vértices e pelos nós do modelo na laje. Testes: quadrado de 8 vértices confere com Navier (0,00406·q·a⁴/D, Timoshenko e Woinowsky-Krieger, tabela 8) em 1%; laje em L com abertura só com quadriláteros, área exata e equilíbrio. Continuam em triângulos a laje com lado inclinado ou curvo e o quadrilátero não retangular com nó do modelo dentro ou sobre os lados. |
| Momento de 2ª ordem dentro do vão só com a cúbica das pontas (pedido do consolidador, 19/12) | Nos resultados de P-Delta, o termo N·δ ao longo da barra usa a linha elástica da viga-coluna, EI·δ″ − N·δ = M₁ (diferenças finitas em 256 trechos, presa aos deslocamentos das pontas), no lugar da cúbica das funções de forma; os valores nos nós não mudam. Viga-coluna biapoiada a 0,6·Pcr numa barra só: momento em L/8 a L/2 confere com a solução fechada em 10⁻⁴ (antes, 22% abaixo no meio); tirante do SAP2000 1-016 numa barra só dá 11,498 kip·in (Timoshenko e Gere, seção 1.11). Com mais barras, sobra o erro do momento nos nós da rigidez geométrica cúbica (0,7% com duas barras). |
| Parede (formato 17) sem malha própria no cálculo (pedido do consolidador, 19/12) | A parede é malhada como a laje, no plano vertical: quadriláteros quando o contorno e as aberturas são ortogonais, pilares e vigas divididos nos nós da malha. Na base (lados horizontais mais baixos), os nós entre dois apoios vizinhos iguais, sem molas nem eixos inclinados, recebem as mesmas restrições, com observação. Parede de oitão (topo inclinado) continua em triângulos. |
| Nós da malha das placas renumerados a cada cálculo (pedido do consolidador, 19/12) | Os nós novos da malha da placa n ficam com os números n·100 000 + 1 em diante, na ordem da malha, como os elementos; os nós do usuário e os de outra placa que a malha reaproveita ficam como estão. Mudar a malha de uma placa não renumera os nós das outras. Com nó ou casca do usuário a partir de 100 000, fica a numeração da malha, com observação. |
| Barras de treliça, de seção variável ou com empenamento impedido soltas da malha da placa (pedido do consolidador, 19/12) | O modelo de análise divide também essas barras nos nós da malha: a treliça vira trechos de treliça; a de seção variável leva a cada trecho as seções nas pontas dele (`Member.SectionAt`, mesma lei de inércia) e as intermediárias que caem nele; a de empenamento impedido passa o fator de Vlasov da barra inteira para a torção de cada trecho (mesma rigidez à torção sob torque constante). Balanço sob placa fina: ponta igual à da barra inteira sem placa em 10⁻³. |
| Deslocamentos do caso sísmico sem a amplificação Cd/I (pedido do consolidador, 19/12) | `SeismicResult.Displacement` multiplica por Cd/I quando o `Source` do espectro traz `SpectrumKeys.Cd` (e `SpectrumKeys.Importance`, 1 se ausente); sem Cd, nada muda. `SeismicResult.Combine` continua com a resposta elástica. |
| Combinações com tirantes resolvidas do zero, uma por uma (pedido do consolidador, 19/12; os itens 1 e 2 da issue #102 já estavam no #104) | Cada combinação com barra de um só sentido reaproveita as fatorações da anterior (`CombinationAnalysis.RunAsSingleCase(model, c, anterior)`, usado pelo `AnalysisRunner`): a matriz reduzida de um conjunto de barras desligadas já visto (até 8, conferida pela impressão e termo a termo) não é fatorada de novo. As matrizes das barras que não dependem das cargas (rigidez local, ligações condensadas, transformação e rigidez global) ficam guardadas por barra. Partir do conjunto da combinação anterior (#300) foi trocado por partir do zero: no galpão de exemplo com tirantes, as combinações alternam gravidade e vento e a partida da anterior dava mais resoluções (401 contra 350 em 200 combinações). Medido no galpão: montagem das barras pela metade; tempo total da sequência de combinações caiu de 1,2–1,5 s para 0,8–1,0 s (melhor de 5, máquina com carga variável). Num pórtico 3D de 441 nós a diferença ficou dentro do ruído: o custo que sobra está fora da montagem e da fatoração (montagem dos resultados). |

## Interface — modelagem (frente Interface A)

O que já funciona fica neste texto; a tabela tem uma limitação por linha.

- **Seleção:** nós, barras, panos de carga, lajes, apoios e cascas; a janela e a cruzada pegam também panos, lajes e cascas, e o clique pega a barra pela face do perfil (5.4a).
- **Atrações:** nó, cruzamento de eixos, interseção de barras, meio, centro (arco ou círculo da máscara, pano, laje), perpendicular e tangente a partir do ponto anterior, ponto mais próximo sobre a barra, prolongamento da barra, ponta da máscara DWG e grade; o ortogonal vale também em Z.
- **Edição:** mover (funde o nó que cai sobre outro), copiar, matriz linear, polar e retangular e espelhar (com giro, disposição e excentricidades das barras); lajes, panos e cascas vão junto com as cargas deles, e as cópias levam as cargas nodais e de barra do mesmo caso (5.4b). Medir mostra o resultado na barra de status.
- **Cargas pela tela:** carga nodal com forças e momentos, deslocamento prescrito em apoio e, em barra, uniforme, trapezoidal, pontual, momento, momento distribuído, temperatura uniforme, diferença de temperatura entre faces e alongamento, com a prévia no sentido da carga; em cascas, a pressão; no pano, X, Y, Z ou a normal do pano.
- **Perfis na tela:** contorno real do catálogo (raios, mesas inclinadas, furos), em pé ou deitado conforme a seção gravada (ADR 0032).
- **Seção e material:** a ferramenta Barra oferece as seções em uso, perfis comuns e os do usuário; o catálogo inteiro, com a aba de concreto, se escolhe no inspetor.
- **Lajes:** objeto único (formato 7) com a malha gerada só no cálculo (ADR 0036).
- **Tipo de barra:** pórtico, treliça, contraventamento e escora prontos; flambagem, flambagem lateral, flecha, "considerar no cálculo" e disposição na janela Tipo de barra (ADR 0030).
- **Liberações:** janela por grau de liberdade (rígido, livre ou mola).
- **Apoios:** engaste, rótula, apoio móvel e personalizado por grau de liberdade, com molas, em eixos globais.
- **Perfis do usuário:** cadastro pela tela de 18 formatos.
- **Critérios do projeto:** dados gerais no núcleo (formato 4, ADR 0047); critérios da NBR 8681:2025 na tela.
- **Máscara DWG (ADR 0038):** linhas, arcos, círculos, polilinhas, texto e contorno de hachura, em planta.

| Item | Limitação |
| --- | --- |
| Janela pelo eixo das barras | O clique e a pré-seleção acham a barra pelo eixo (6 pixels) e, longe dele, pela face do perfil da frente (5.4a); a janela e a cruzada ainda usam só o eixo. |
| Apoio na planta | Apoios são selecionáveis (5.4a): clique no símbolo, janela e cruzada, com filtro próprio, tipo nas Propriedades e Delete que tira só o apoio. Na planta o símbolo fica sobre o nó e o clique pega o nó; ali o apoio se seleciona pela janela (com o filtro de nós desligado, para não levar o nó junto). Apoio com molas aparece como "Personalizado" e se edita pela ferramenta Apoio. |
| Seleção de cascas e sólidos | Cascas e sólidos são selecionáveis (5.4a: clique na face, janela e cruzada, Delete que tira só o elemento e as cargas dele), com espessura, tipo e material só para leitura nas Propriedades e sem filtro próprio na tela. O sólido só entra na janela com todas as faces externas visíveis dentro; sólido escondido atrás de outro não se pega pelo clique. |
| Seleção de cargas | Cargas do caso mostrado são selecionáveis pela seta (5.4a: clique, janela com todas as setas dentro, cruzada), com o texto nas Propriedades e Delete que tira só a carga. As cargas que os panos mandam às barras, as de casca, de laje e os momentos (sem seta na vista) não se selecionam; editar o valor continua pelo inspetor da barra ou do nó. |
| Seleção no desfazer | A seleção não vai para o desfazer: desfazer volta o modelo, não a seleção. |
| Atração a extremidade de excentricidade | Não há atração às pontas das excentricidades das barras. |
| Centro e tangente só na máscara | O centro (5.4e) pega arcos e círculos da máscara DWG e o centro de panos e lajes (média dos cantos, exata em retângulos); a tangente só existe para arcos e círculos da máscara, no plano horizontal deles. O prolongamento vai até um comprimento da barra além de cada ponta e perde para a grade. Trechos curvos de polilinha (bulge) da máscara não dão centro nem tangente. |
| Ponto mais próximo em perspectiva | Vem da tela e escorrega um pouco na vista em perspectiva. |
| Plano dos nós criados pelo clique | Ficam no plano da vista; na 3D, no plano horizontal da cota mais baixa do modelo. |
| Mover e copiar sólidos | Sólidos não são selecionáveis, então não se movem nem se copiam pela seleção (só pelos nós, sem as cargas deles). Um nó de casca, sólido, diafragma ou vínculo que cai sobre outro ao mover não se funde. |
| Cota do medir | A medida não fica desenhada. |
| Unidade do momento distribuído | Sempre kN·m/m, sem unidade de exibição. |
| Altura no gradiente de temperatura | Seção sem retângulo envolvente usa a altura do retângulo equivalente, √(12·I/A). |
| Cargas em cascas pela tela | Só a pressão. |
| Desenho de momentos nodais | Não são desenhados na vista (aparecem nas cargas da seleção e nas tabelas). |
| Desenho de recalques | Não são desenhados na vista. |
| Desenho de temperatura e alongamento | Não são desenhados na vista. |
| Posições absolutas da carga em barra | Valem só para as barras em que cabem; as outras são puladas. |
| Cargas de vários panos | Com vários panos selecionados, só a carga no caso ativo (a lista e o "acrescentar" pedem um pano só). |
| Unidade da carga do pano | Sempre kN/m², sem unidade de exibição. |
| Perfil de carga desenhado no pano | Usa 25 pontos por barra (o Calcular usa a distribuição completa). |
| Seção digitada fora do catálogo | A designação paramétrica (concreto, PS, PSM, madeira) desenha pela forma; as outras aparecem como o retângulo de mesma área e mesma I_y (h = √(12 I_y / A)), sem marca de que é equivalente na vista. |
| Perfil do usuário sem contorno | Usa o desenho simplificado pelas cotas. |
| Disposição da seção no desenho | Ponto de inserção e deslocamentos não mudam o desenho do perfil (contorno da seção bruta). |
| Perfil deitado pela tela | A janela de seção tem a opção Deitado para perfis do catálogo; a seção composta entra sempre em pé, e reabrir a janela numa barra deitada volta com a opção desmarcada. |
| Editor de seção digitada | Não existe. |
| Editor de material | Materiais fora da lista (aços e concretos usuais) não têm editor. |
| Barra cortada fora do plano | Barra paralela ao plano e fora dele aparece só como fantasma. |
| Vértices e furos da laje | Os cantos da placa (laje ou parede) se editam um a um no inspetor, por coordenada, e o papel troca entre laje e parede (7.1d); não se arrastam cantos na vista, não se incluem nem se tiram cantos e não se abrem furos pela tela. O motivo de um canto recusado vem da validação da placa, só em português. |
| Cascas de arquivos antigos | Aparecem como faces planas. |
| Desenho de sólidos | Sólidos aparecem pelas faces externas, sombreadas como as cascas; a face interna (dividida entre dois sólidos) não se desenha, e o tetraedro de 10 nós é desenhado pelos cantos (sem a curvatura das arestas). Sem camada própria para esconder sólidos. |
| Pórtico só tração | Fica só pelo inspetor, sem tipo pronto. |
| Grupos de flecha | Não têm tela. |
| Lista do Verificar | Usa a lista oficial do Motor (`ModelValidator.Checks`, #70), com os títulos dele e a contagem do que foi olhado; o Verificar roda as etapas do modelo e das cargas de cada caso, e as da análise (cargas no plano do modelo plano) só aparecem ao calcular. |
| Diagonais no cruzamento | A ferramenta de contraventamento não liga as diagonais no cruzamento. |
| Camadas de cascas | Cascas entram em camadas só pelo arquivo. |
| Eixos inclinados só por rotação do conjunto | O gerador gira todos os eixos de um ângulo em torno do cruzamento das duas origens (5.4d); eixos em ângulos diferentes entre si, ou não paralelos, só pelo arquivo. |
| Gerar eixos ou níveis | Troca todos os eixos (ou todos os níveis), com desfazer. |
| Cota de desenho dos eixos | Os eixos são desenhados na cota da planta ou na mais baixa do modelo. |
| Opções de verificação na Configuração | Aço e concreto mostram só os materiais do catálogo; as opções chegam com a NBR 8800 (v0.4) e a frente de concreto. |
| Textos do "?" da Configuração | São da interface até a frente de Normas mandar a ajuda de cada opção com o item da norma. |
| Material da estrutura | Continua no projeto até a frente de Normas decidir. |
| Critérios de aço, vento, formados a frio e sismo | Aparecem como previstos, sem campos. |
| Editor de equações de combinação | As equações são as expressões gerais, sem editor. |
| Grupos de cargas e imperfeições | Não têm tela. |
| Apoio inclinado: só no plano XZ e símbolo sem girar | As Propriedades do apoio inclinam no plano XZ (5.4d), como `Support.AxesInclinedInPlaneXZ`; outras inclinações só pelo arquivo (aparecem com o campo vazio). O símbolo na vista não acompanha a inclinação. |
| Molas em direções fixas | São ignoradas. |
| Enrijecedor do Z | Entra sempre a 90°. |
| Perfis do usuário em outra máquina | O modelo abre, mas a barra fica sem o desenho real e o perfil não aparece na escolha até copiar `perfis-usuario.json`. |
| Excluir perfil do usuário | Não muda os modelos que já o usam. |
| Máscara DWG em outro computador | O `.reacao` guarda o caminho, não o desenho: o DWG vai junto na pasta do projeto (issue #118). |
| Texto da máscara | Só o conteúdo, sem fonte, largura nem formatação do texto múltiplo. |
| Hachura da máscara | Só o contorno, sem padrão nem preenchimento. |
| Tipo e espessura de linha da máscara | Tracejado e espessura não aparecem. |
| Elipse e spline na máscara | Ficam de fora, soltas ou no contorno de hachura. |
| Máscara fora da planta | Não há máscara em elevação ou corte. |
| Máscaras muito grandes | Centenas de milhares de linhas pesam no zoom afastado. |
| Símbolo de liberação | A vista mostra só rígida, rotulada ou semirrígida (flexão); normal, cortante e torção não têm símbolo. |
| Nó no cruzamento | Só vale ao lançar com a ferramenta Barra, para barras de pórtico (as de treliça, como diagonais de um X, não se dividem). A divisão usa a do núcleo, que vale para o modelo inteiro: uma barra de pórtico que já tinha nó solto sobre o eixo também se divide nesse passo. |
| Barra cruzando laje ou parede na reserva em Skia | Na vista OpenGL a profundidade é por pixel e a barra não some. Sem OpenGL, as faces laterais vão em trechos de cerca de 40 pixels (no máximo 32), cada um ordenado pela própria profundidade, e uma laje que passa pelo meio da viga ainda cobre a metade de cima da viga de trás (o pintor não corta faces que se cruzam). |
| Vista 3D da ligação | Barras com perfil I de catálogo e parafusos já têm volume; as demais barras aparecem como eixo e as soldas não são desenhadas. Sem OpenGL, o desenho de reserva ordena faces inteiras e uma aba pode atravessar a outra. |
| Verificação da ligação pelo modelo | Usa só a combinação última de maior cortante na ponta da viga (sem momento nem axial) e o modelo do último resultado: a ligação mudada depois da análise pede rodar de novo. A lista de operações e os esforços nas pontas são só leitura (a verificação ainda usa só a cortante). A caixa da rigidez das ligações vale até fechar o programa, não vai para o arquivo nem para as preferências. |
| Geração e biblioteca de ligações | Os grupos de ligações iguais só aparecem na sessão em que foram gerados (o arquivo não guarda grupo). A biblioteca verifica com a cortante digitada na aba Cálculo, não com a das combinações. |
| Esforços editáveis das ligações | A verificação usa só a cortante na alma da barra apoiada de cada linha; N, T e os momentos ficam na tabela como registro até as verificações de ligação a momento e normal. As linhas editadas não vão para o arquivo e somem ao trocar de ligação ou trazer os esforços de novo. |
| Memorial das ligações | Só texto puro com a trilha da última verificação; sem figura da ligação, sem PDF e sem juntar várias ligações num memorial só (falta um memorial de ligação em Codes/Memorial). |
| Aproveitamento por peça das ligações | A cor da vista 3D vem da última verificação e some ao trocar de ligação; a peça se escolhe na lista da aba Resultados, não clicando na vista; peça sem passo na trilha (como o pilar na chapa de cisalhamento) fica na cor do tipo. Base de pilar e emenda não entram no "Gerar ligações em todo o modelo" nem na biblioteca; a emenda não confere se as duas barras estão alinhadas. |
| Árvore de operações da janela de Ligações | Sem criar operação nova pela faixa (só editar, ligar/desligar, reordenar e excluir); chapa de modelo pronto vem como contorno e não mostra largura e altura; "Encostada a" e face só são gravadas: quem as usa na geometria é o núcleo de Ligações; contato e "Ajustar barra" sem campos na tela. |
| Elementos finitos na janela de Ligações | Rigidez à rotação só no eixo forte da viga; malha padrão de 25 mm, sem opção de refino. Tensões, deformação plástica e flambagem (só os fatores, sem desenhar o modo) rodam uma combinação por vez (a escolhida na tabela) e mostram a malha pintada elemento a elemento; a verificação por peça na aba Resultados é a da última conta (trilha da norma ou elementos finitos), sem juntar as duas; a escala do mapa vai de 0 a 1 (acima de 1 fica na cor do topo) e a deformada usa escala automática (maior deslocamento a 5% do tamanho), sem valor digitado. Na base de pilar a placa apoia no concreto com o E_cs do f_ck da base. A conta não pode ser cancelada. |
| Contraventamento com cartela e tubos (ADR 0165) | Uma linha de parafusos; o rasgo do tubo não aparece na vista 3D; a cartela fica atrás do elemento ligado sem ler o giro da seção; sem verificação local da barra de apoio sob a cartela nem do momento da excentricidade no apoio (SCI P358 8.4); emenda de tubo circular ou retangular (a retangular com duas linhas de parafusos nas faces de altura h, solda conferida só nesse trecho como no P358, chapa de topo sem verificação de escoamento completo fora da faixa de 12 a 26 mm), e a escolha soldada também sai com chapas de topo parafusadas (o formato não tem solda entre duas barras). Placa de base de tubo: f_ck de 25 MPa quando não há bloco de concreto na ligação, concreto sem o ganho do bloco (A₂ = A₁), arrancamento todo nos chumbadores sem flexão da placa nem ancoragem no concreto. Cartela com várias diagonais: cada uma verificada como se chegasse sozinha (Whitmore e flambagem sem a interação entre elas), solda comum com a soma dos máximos de cada diagonal; a cartela não é soldada também no pilar quando a viga é o apoio. Terça na chapa de apoio: terça desenhada no eixo do nó (a chapa fica acima da mesa), tração nos parafusos sem efeito de alavanca, chapa e solda comuns às duas terças conferidas com os esforços de cada uma e não com a soma, só uma linha vertical de parafusos. Emenda de terça: só chapa na alma (sem mesa nem transpasse), momento fora do plano da alma não verificado, chapa sem desconto dos furos. Diagonal direto na mesa: uma linha de furos no eixo da diagonal, sem verificação local da mesa à flexão, mesa de cima quando a normal é vertical. Transpasse de terça: envoltória dos máximos das duas pontas, cortante toda na chapa de apoio, comprimentos de 0,3 a 1,2 m. Longarina no pilar: o lado de fora é o mais longe do centro dos nós do modelo, e a alma da longarina precisa estar na direção da face do pilar. Montante de guarda-corpo: só tubo vertical sobre viga I em pé, momento resultante com o braço entre linhas de parafusos, mesa da viga sem verificação local à flexão. Diagonal I emendada: só barra marcada como contraventamento ou tirante, uma linha de parafusos por lado, sem chapa de enchimento quando a alma é mais fina que a cartela, sem rasgamento da alma. |
| Janela de Fundações | Sapata isolada rígida ou bloco com estacas em polígono regular (4 estacas com lados paralelos a a e b), sempre com pilar centrado. A fundação gravada guarda geometria, materiais e solo ou estacas, mas não os esforços: mudar o modelo pede trazer as reações de novo. O bloco grava as estacas no polígono regular da tela e os lados a e b digitados. A armadura adotada (aba Armadura) é comparada só com a As necessária da última verificação, sem reverificar a peça com ela, sem comprimento de barra, ganchos nem quantitativo. |
| Fundações na vista 3D | Só desenho, em concreto: a sapata ou o bloco como caixa a × b × h com o topo na cota do nó do pilar e as estacas com 1,5 m fixo (o arquivo não guarda o comprimento). Não respondem ao clique, não aparecem ao isolar elementos e não mostram a viga alavanca da sapata de divisa nem as armaduras. |
| Divisa e associada na janela de Fundações | O pré-dimensionamento usa a maior carga de serviço do pilar 1 com N2; a verificação do registro (com o nó do outro pilar) usa N2 em todas as combinações de serviço, sem os momentos do segundo pilar. A armadura da sapata e da viga alavanca não é verificada nesta tela; os momentos dos pilares não entram. |
| Túnel virtual guardado no arquivo | "Gerar casos de vento com estes Cp" usa todas as direções guardadas e refaz o caso pelo modelo atual (panos, Vk(h) e a malha marcada na tela): se os panos mudaram depois da rodada, o Cp guardado fica desatualizado sem aviso. A tela não tem como apagar uma direção guardada. |

## Interface — resultados e ambiente (frente Interface B)

Linhas movidas sem reescrever na divisão de 19/12/2026; a frente de resultados as deixa uma por linha. A cor de camadas fica aqui (item 5.4i do roadmap); a ligação das diagonais no cruzamento passou para a tabela de modelagem.

| Item | Situação |
| --- | --- |
| Modelo de análise no Calcular (ADR 0031) | O Calcular e a ponte OpenSees passam pelo `AnalysisModel` (panos, disposição considerada, placas-objeto). Barras divididas só no cálculo, pela malha das lajes, mostram os resultados lidos pelos trechos (ADR 0036). As cargas nocionais da frente de Normas ainda usam o modelo do usuário. |
| Reações na envoltória | Cada componente de força mostra o máximo e o mínimo (duas setas quando o sinal troca, senão uma seta com os dois valores); os momentos de reação não são desenhados, nem na envoltória nem num estado só. |
| Deformada com temperatura variando ao longo do eixo | Os nós estão certos; dentro da barra o deslocamento axial é interpolado como se a variação fosse uniforme. A conta é do Motor (`MemberDeflection.At` não soma a deformação livre α·ΔT(x) na integral axial), que a frente de Interface não altera: pedido no issue #156. A tela não muda quando o Motor corrigir. |
| Windows e macOS sem teste | A janela foi testada no Linux, em headless (Skia) e numa tela virtual (X11). As vistas desenham em Skia, que o Avalonia acelera na placa de vídeo quando pode; o João testa no Windows. |
| Anotações da vista OpenGL sem profundidade | Os corpos, a grade e as lajes vão pela placa de vídeo; diagramas, deformada, setas de carga e símbolos continuam no Skia, por cima de tudo, e aparecem mesmo atrás de uma parede. É de propósito: a deformada e o eixo dos diagramas passam por dentro do perfil e sumiriam com a profundidade. |
| Linha atrás do olho na perspectiva | Na vista OpenGL, com a câmera dentro do modelo, um segmento de linha que passa por trás do olho pode sair torto (não é recortado no plano próximo). |
| Tabelas | Colar do Excel (Ctrl+V fora da edição da célula) e Preencher (início e passo nas linhas selecionadas) valem só nas colunas numéricas de nós (X, Y, Z), barras (giro) e cargas nodais e uniformes; nomes e termos dos casos e combinações seguem célula a célula. "Só o que está na vista" filtra nós, barras e cargas pela vista ativa quando a tabela é remontada (marcar de novo depois de trocar de vista). Os casos não editam ocorrência, grupos nem imperfeições (dados da frente de Normas); as combinações geradas, quando editadas à mão, passam a ser do usuário. |
| Análise pela interface | Calcular (estática linear: casos, combinações por superposição e envoltória), P-Delta (combinações em 2ª ordem; os casos isolados continuam lineares), Modal e Flambagem têm botão na aba Análise e usam as configurações da aba Configuração. P-Delta, Modal e Flambagem rodam sempre pelo motor do Reação, mesmo com o OpenSees escolhido. Os modos aparecem só como forma (sem esforços), e dentro da barra a forma é cúbica pelas rotações dos nós: a ponta articulada usa a rotação do nó. As massas da modal a partir das cargas e o caso de rigidez valem no cálculo, mas ainda não têm campo na tela. Os casos não lineares (grandes deslocamentos, fibras, etapas) não têm botão. O cálculo pode ser cancelado entre um caso e outro, não no meio de um caso (issue #16). |
| Resultados na tela | O comando "Mapas" (e a lista na barra de resultados) pinta as cascas do modelo de análise (lajes já em malha) por |u| (média dos nós) ou por um esforço por metro nos eixos locais (valor no centro do elemento, sem suavizar entre elementos); a legenda vai do menor ao maior valor do estado, os esforços ficam em kN/m e kN·m/m (sem as unidades de exibição), e a sonda não lê o mapa. Os sólidos entram pelas faces externas, só com |u| ou von Mises (no centro do elemento, em kPa); von Mises só nos resultados de cálculo direto (casos), não nas combinações por superposição. A envoltória ainda não tem mapa. Os diagramas aparecem em todas as barras, ou só nas selecionadas quando há seleção, com um rótulo por barra no maior valor (≥ 5 % do maior do modelo); rótulos que se cobririam na tela ficam só o de maior valor (os outros aparecem com zoom ou pela sonda); a sonda mostra o valor em qualquer ponto, e o deslocamento |u| também na deformada. A deformada pode ser colorida por |u|, mas só nas barras; a escala vai de zero ao maior valor do estado mostrado e não se fixa à mão. As escalas da deformada e dos diagramas são automáticas (a deformada tem ajuste); a envoltória não tem deformada, nem cores, nem sonda de deslocamento. Os resultados não são gravados no `.reacao`. Na barra de resultados, uma combinação do usuário só entra em ELU ou ELS se o nome começar por "ELU" ou "ELS"; senão fica em "Combinações do usuário". |
| Motores pela interface (issue #46) | O motor oficial é do projeto (formato 5); o caminho do Python fica nas preferências da máquina. Os modos OpenSees e Comparação pedem só a análise estática linear dos casos e das combinações (a combinação vai como um caso com as cargas somadas); modal, P-Delta e flambagem pela ponte esperam os botões dessas análises. O OpenSees roda tudo de uma vez: o andamento mostra só "Calculando no OpenSees" e o cancelamento mata o processo. A tela não mostra a saída do processo nem o script gerado. O executável Tcl só informa a versão (ADR 0080, decisão 14). Testado com o OpenSeesPy 3.8.0 no Linux: o galpão de exemplo coincide nos dois motores (maior diferença relativa 3·10⁻¹³). |
| Unidades de exibição | Convertem resultados, sondas, extremos, rótulos das cargas e a barra de status, e também as caixas de entrada de coordenadas (barra de status e entrada dinâmica), das coordenadas dos nós no inspetor e das cargas das ferramentas (nodal e em barra, com as posições em metro). As tabelas (cargas, nós) e a carga dos panos (kN/m²) continuam em kN e m: as tabelas entram com o item de tabelas (colar do Excel, preencher, filtrar). É preferência do usuário, não do projeto. |
| Cor das camadas | Qualquer cor em #RRGGBB, digitada ao lado do nome, ou um dos dez quadrados da paleta; não há seletor de cor visual. A cor por camada vale para as barras; nós, apoios e cascas ficam com as cores do tema. |
| Casos de carga | A cor livre (formato 17) é digitada em #RRGGBB na tela dos casos, sem seletor de cores; sem ela, a cor vem da ordem na lista (dez cores, depois repete). Só as setas do caso ativo usam a cor; a envoltória e os resultados não. |
| Tirantes e contraventamento (ADR 0037) | Com barra só de tração, cada combinação é resolvida como caso único (mais lenta que somar). O mecanismo quando as diagonais afrouxam numa direção sem carga e o esticador ao desligar a barra já são tratados pelo motor (issue #102, PR #104); o galpão de exemplo voltou a ter as oito diagonais como tirantes (só tração), em quatro pares de contraventamento. Pano de vento na parede carrega as diagonais no plano dele (issue #101). Esbeltez de tirante e diagonal e contenções do 4.11 ainda não são verificadas (issue #100). |
| Câmera e abas | A câmera e as abas abertas que não foram salvas voltam ao padrão a cada abertura. As vistas salvas (formato 9, ADR 0039) abrem sozinhas com o arquivo, com plano, câmera e profundidade; as abas do projeto anterior fecham. Ainda não há plano por duas linhas como no CYPE. Planta ou elevação de "todos os planos" não tem profundidade. As marcas dos cortes (planta e 3D) ainda não se arrastam como no Revit: para mover, apague e lance de novo, ou use "Inverter sentido" e a profundidade. |
| Layout dos painéis não é gravado | Tema, idioma e "Recursos futuros" ficam nas preferências do usuário; a posição dos painéis volta ao padrão a cada abertura. |
| Atalhos de teclado | Valem Ctrl+K, Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S, Ctrl+Z, Ctrl+Y, Ctrl+Shift+F (enquadrar), P na vista 3D (perspectiva), Ctrl+A, Esc, Delete, F3 (snap), F7 (grade) e F8 (ortogonal). Ferramentas: N nó, B barra, A apoio, L laje, Shift+P pano, Shift+N carga nodal, Shift+B carga em barra, Shift+L carga em superfície, M mover, C copiar, E espelhar, R arranjo, D medir, X corte; as letras não valem com o cursor num campo de texto. Os atalhos são fixos (não há tela para trocar). |
| Diálogos de arquivo | Abrir e Salvar como usam os seletores do sistema; foram testados só com dublês; falta conferir no Windows, no Linux e no macOS. Os recentes (até 8) ficam nas preferências da máquina e saem da lista quando o arquivo some. A cópia automática grava a cada 5 min, só com alterações, numa pasta ao lado das preferências: o arquivo do usuário não muda, o intervalo só muda no settings.json e a cópia não é oferecida de volta ao abrir depois de uma queda. |
| Barra de título própria | A área de título é do Reação e os botões da janela são do sistema; no Linux o resultado depende do gerenciador de janelas. O título que as decorações do Avalonia 12 desenhavam por cima do logotipo no Windows é escondido por estilo (ADR 0033); a janela sem tela não estende a área do cliente, então a correção só é conferida no Windows. |
| Barra de status | Memória em uso do processo inteiro, a cada 2 s. Tema e idioma só na aba Arquivo. |
| Tabelas e exportação de resultados | As tabelas mostram o estado da barra de resultados nas unidades de exibição (rotações sempre em rad), sem filtro pelo que está na vista nem ordenação por valor. O CSV do comando Exportar traz deslocamentos dos nós, reações e esforços nas seções dos diagramas (L/20 e mudanças de carga) de cada caso e combinação, nas unidades de exibição escritas no título de cada tabela (o relatório CSV do assistente continua nas do núcleo); a envoltória, os modos e as cascas e sólidos ficam fora. |
| Quantitativo na tela (5.3b) | Arquivo > Quantitativo: barras por seção e material (5.3a) com total e ligações por chapa (espessura e aço), parafuso e chumbador (diâmetro e classe) e solda (perna), com CSV. Acompanha o documento aberto, sem cálculo. Lajes, paredes e fundações e a armadura do concreto ficam fora (o aço das barras de concreto está na aba Quantitativo do módulo Concreto). |
| Redução de cargas da NBR 6120 na tela | Só consulta: a força normal reduzida não entra nas combinações nem no dimensionamento. O uso de cada piso é digitado na tela e não é gravado no `.reacao` (precisa de campo no formato). Prumadas só de barras de pórtico verticais; a força normal é a do topo de cada trecho no caso escolhido, pela edição 2019. |
| Verificações por barra na tela (4.1b) | Verifica as combinações últimas calculadas pela fachada de Normas (hoje NBR 8800 em perfis I e H de catálogo; o resto volta "não verificada" com o motivo). O Cb usa os momentos em qualquer ponto do cálculo. A flecha das combinações de serviço é a maior distância à reta entre as pontas da barra, ou do grupo de flecha quando o grupo forma uma cadeia, amostrada em L/20 de cada barra; um grupo que não forma cadeia mede só a barra. A verificação roda ao abrir o painel; depois de calcular de novo, é preciso reabrir. O painel abre na faixa de baixo, na frente das mensagens, esconde a deformada, os diagramas e a barra de resultados e pinta as barras em duas cores, verde até 100 % e vermelho acima (legenda em cima da vista); ao passar o mouse aparece o aproveitamento e a verificação que governa, e clicar a barra mostra a verificação dela embaixo. As cores ficam até "Cores normais" ou até fechar o painel. O critério mostra a conta com os números do "onde:" (módulos; sem a conta quando falta algum símbolo); os passos mostram fórmula e resultado, sem os números de cada símbolo. "Trocar perfil…" (aço) verifica a família do catálogo da barra do mais leve ao mais pesado com os esforços do último cálculo; depois da troca o programa calcula e verifica de novo e mostra a barra trocada. |
| Lajes e punção na tela do concreto | Abas Lajes e Punção da tela "Concreto NBR 6118". Lajes maciças pelas cascas do cálculo; nervuradas, treliçadas e de vigota de concreto armado pela nervura mais solicitada como viga T (13.2.4.2), da grelha do cálculo ou, na nervurada em duas direções, da casca equivalente vezes o entre-eixo; momento negativo da nervura como retângulo bw × h. Vigota protendida, alveolar e steel deck (tabela do fabricante) ficam de fora. Momentos de Wood e Armer nas direções locais dos elementos, envoltória das combinações últimas, com a altura útil para barras de 10 mm e a mínima da Tabela 19.1. A punção só entra em pilar de concreto sem viga chegando no nó, como interno, de borda ou de canto pela posição no contorno; c1 e c2 são a largura e a altura da seção, sem girar para a borda; pilar interno com capitel ou ábaco (região Drop que contém o pilar, ℓc pelo menor balanço nos eixos X e Y, mesma altura útil no capitel) ou com aberturas a menos de 8d (retângulo envolvente de cada abertura); pilar de borda ou de canto sem capitel nem aberturas; ρ das armaduras de topo das cascas em volta do pilar. A laje precisa da numeração estável da malha (sem nó ou casca do usuário a partir de 100 000). |
| Ligações na aba Resultados | Botão "Ligações" do grupo de dimensionamento: abre na faixa de baixo a lista de ConnectionChecks.Run com a combinação que governa, V_Sd, o aproveitamento da pior verificação da trilha e a trilha em texto. Escolher a linha seleciona o nó; o duplo clique abre o módulo Ligações. O 3D não pinta as ligações pelo aproveitamento. |
| Estabilidade global na tela (4.4d) | Pavimentos são as cotas das barras horizontais e das lajes planas acima da base; cada andar é cortado nos nós do pavimento de baixo, de modo que uma diagonal que atravessa um pavimento sem nó nele fica fora do corte. α usa a carga de cálculo da combinação (não a característica) e o pilar equivalente com a força e o deslocamento do topo da combinação (a NBR 6118 pede carga horizontal uniforme); o sistema de contraventamento do α1 é sempre o misto. O R_s do B2 considera pórtico todo andar sem diagonal nascendo no pavimento de baixo. Só resultados do motor do Reação. A imperfeição geométrica (desaprumo, uma direção para todos os casos e combinações) é gravada no projeto (formato 16); a aba escolhe só h/333 em ±X ou ±Y (outra direção ou razão, só pelo arquivo, aparece pela opção mais próxima), a escolha na aba não acompanha o desfazer até reabrir a aba, e não há imperfeição pela forma do modo de flambagem na tela. |
| Sismo na tela (7.2d) | O comando "Sismo NBR 15421" grava casos por espectro de resposta: pela NBR 15421:2006 (a_g/g digitado, classe A a E, categoria I a III e um sistema da Tabela 6) o espectro é amostrado de 0 a 4 s a cada 0,02 s, sem os períodos de canto, com escala I/R; ou pontos do usuário, com escala 1. O gráfico mostra o espectro de projeto (já com a escala) de 0 a 4 s, sem marcar os períodos dos modos nem valores nos eixos. Não há espectro vertical próprio (usar o fator Z), nem escolha de I, R ou C_d fora das tabelas. O amortecimento da tela só entra na CQC; o espectro continua o de 5 %. Os casos são calculados com a análise modal e aparecem no grupo "Casos sísmicos" da barra de resultados, com o fator C_d/I no nome; deformada, diagramas e reações são os máximos da combinação modal (sempre positivos, sem sinal nem fase), e a deformada desenha esses máximos como se fossem simultâneos. A animação (botão "Animar") só existe nos modos de vibração e de flambagem, com ciclo fixo de 1,6 s na tela, e não vai para vídeo nem GIF. |
| Forças horizontais equivalentes na tela (7.2b) | A tela de sismo calcula T, C_s, H, k e a força de cada elevação (NBR 15421, seção 9) e "Gravar como casos de carga" cria quatro casos sísmicos (X e Y, torção acidental ±5 % da largura do pavimento, 9.4.2), com a força de cada pavimento nos nós na proporção do peso e a torção feita por forças na mesma direção (sem diafragma rígido nem momento em torno do eixo vertical). As mesmas forças valem em X e Y (um período só); as combinações não são geradas de novo sozinhas. O C_d/I dos deslocamentos (9.5) fica escrito na descrição do caso e não é aplicado nos resultados. "Preencher pelo modelo" usa as cotas das barras horizontais e lajes como pavimentos (as cotas do telhado inclinado também entram) e soma o peso de cada nó ao pavimento mais próximo, pelas massas da modal (G + ψ·Q configurado) ou, sem elas, pelos casos permanentes, e não pelos 25 % da acidental de armazenamento de 8.7.2; o peso dos nós da malha das cascas passa ao nó do documento mais próximo. O período modal trazido é o do modo 1, sem escolher o modo dominante de cada direção. |
| Importar e exportar na aba Arquivo | IFC, DXF e CSV abrem como projeto novo, não salvo; juntar a um modelo aberto não é oferecido (no assistente, o CSV entra só em modelo vazio). O DXF lê a seção pelo nome da camada no catálogo e põe A572-50 em todas as barras. Avisos aparecem só os três primeiros na barra de mensagens. O que cada formato não leva está nas linhas da frente Interop. |
| Exemplo completo (Abrir exemplo) | O comando abre o galpão com mezanino (`galpao-mezanino.reacao`): aço com tirantes nas paredes e na cobertura, laje, parede, vigas e pilares de concreto, panos com vento da NBR 6123 gerado, sismo da NBR 15421, combinações geradas pela NBR 8681, critérios por tipo de barra, imperfeição, cor por caso, uma ligação de aço, eixos e níveis. Não traz madeira, sólidos, perfis do usuário (ficam nas preferências, fora do projeto) nem estudo OpenFOAM. Ele foi montado uma vez com as telas do programa e gravado; não se refaz sozinho quando entra função nova. O galpão simples (`galpao-20x18.reacao`) continua embutido como modelo dos testes. |
| Tela do concreto em abas | A tela "Verificações de concreto" separa Vigas, Pilares (pelo papel da barra) e Status dos elementos, com os números da trilha do designer. A coluna "Adotada" escolhe as barras pela As da trilha (viga pelo BarChoice na largura b; pilar com 8 barras iguais), com a bitola automática ou uma escolhida por aba, ainda sem escolha por barra nem reverificação com a armadura adotada, sem lajes e punção, sem prumada do pilar e sem croqui; o status lista as notas e as verificações que não atendem, sem link para a explicação de cada código. |
| Memorial na tela (10.2b) | Arquivo > Memorial grava o HTML da apostila (resumo, técnico ou apostila) com as verificações de aço e de concreto recalculadas na hora e abre no navegador; o PDF sai pela impressão do navegador, sem visualização dentro do programa. Ligações, lajes, punção e fundações ainda não entram. A barra de exemplo da análise usa o primeiro caso de carga calculado. Com muitos pilares de concreto e centenas de combinações, a verificação do concreto leva minutos. |

## Normas, critérios e cargas (v0.2)

Linhas da frente de normas (ADR 0015). Decisões nas ADRs 0040 a 0050.

| Item | Tipo | Limite |
|---|---|---|
| NBR 6120: dados só para consulta | Prática | Nenhuma carga da norma entra no modelo sozinha: a interface mostra o valor e o usuário cria a carga. |
| NBR 6120: veículos e helicópteros | Prática | Cargas de veículos, empilhadeiras e helicópteros não viram trem-tipo móvel; a posição mais desfavorável é do usuário. |
| Pontes rolantes: impacto vertical | Prática | O impacto vertical é um só para todo o modelo; para separar pilares e fundações (sem impacto), use um segundo grupo de posições. |
| Pontes rolantes: várias pontes | Prática | Duas ou três pontes juntas (Anexo C, C.3) pedem somar as rodas à mão. |
| Pontes rolantes: para-choque | Prática | A força de impacto no para-choque vem do fabricante. |
| Redução de cargas variáveis | Prática | A NBR 6120 (6.12) reduz só a força normal dos pilares e fundações (`Nbr6120Reduction`); momentos e cortantes do pilar ficam sem redução, a favor da segurança. |
| NBR 8681:2003 | Prática | Só a edição de 2025 está cadastrada; a de 2003 não tem texto disponível para conferência. |
| Permanentes favoráveis | Prática | No padrão (`auto`), acima de 4 ações permanentes independentes elas são geradas em bloco, com observação (2ⁿ conjuntos). |
| Imperfeição nas combinações últimas | Prática | A regra de quando a imperfeição dispensa ou substitui outra força lateral é das normas de dimensionamento; o valor da inclinação é dado de entrada. |
| CSV de cargas: sólidos e cascas | Prática | Cargas em sólidos e cargas em pontos ou lados de casca não entram pela tabela. |
| NBR 8681: fadiga | Prática | A Tabela 7 (ψ1,fad e ciclos) está como dado, sem combinação de fadiga; a verificação é das normas de material. |
| NBR 8681: equilíbrio | Prática | No equilíbrio (5.1.7), a variável estabilizante obrigatória com γqs = 1,0 fica com o usuário. |
| Peso próprio de modelo misto | Média | O peso próprio é um caso só: com aço e concreto no mesmo modelo, vale o maior γg (1,35 em vez de 1,25 no aço), a favor da segurança. Contorno: lançar o peso de cada material num caso permanente próprio. Resolver de vez pede filtro de material no peso próprio (Motor), casos derivados no arquivo (Formato), termos com o γg de cada material (Normas) e a tela (Interface), como proposto na ADR 0049. |
| Ajuda das normas | Prática | Só a NBR 8681 tem textos de ajuda; o teste confere presença e item, não o conteúdo. |
| Pano de carga: degraus | Prática | A distribuição é por grade (200 divisões no maior lado): a força total é exata, mas o diagrama nas barras sai em degraus do tamanho da célula, com pico até cerca de 2 % diferente das linhas a 45°. |
| Pano de carga: duas direções | Prática | Cada ponto vai para a barra mais próxima (bissetrizes), sem a regra de 60° da NBR 6118 entre lado engastado e apoiado. |
| Pano de carga: barras fora do plano | Prática | Só barras no plano do pano recebem carga. |
| Placas: numeração fora da faixa | Prática | Com casca do usuário numerada a partir de 100 000, ou placa acima de 21 473, a numeração dos elementos volta a ser a da malha, com observação. |
| Placas vizinhas | Prática | Só ficam ligadas nó a nó com o mesmo tamanho de malha. |
| Configurações de análise | Prática | Com o formato 13 (PR #199), o máximo de iterações do P-Delta e as divisões por barra vão ao arquivo, ao cálculo (4.3c, PR #234) e à aba Configuração (PR #249). |
| Barra dividida | Prática | Os resultados da barra dividida saem por trecho: quem divide (o modelo de análise) precisa mapear de volta para a barra original. |
| Flambagem por combinação | Prática | Usa o caso único equivalente da combinação. |
| Disposição da seção: raios | Prática | O catálogo preenche `Section.Bounds` pelo retângulo envolvente do contorno, sem raios de laminação ou de dobra. |
| Disposição da seção: fora do catálogo | Prática | Seções digitadas fora do catálogo não têm `Bounds`, e o modelo de análise recusa nelas a disposição considerada no cálculo. |
| Perfil deitado | Prática | O giro do perfil deitado (x da seção no z local, y da seção no −y local) foi escolhido pelo catálogo; a ADR 0046 não fixa o sentido. |
| NBR 8800: cadeias de furos | Prática | A área líquida sai das cadeias de furos informadas (`NetArea`); a escolha das cadeias críticas é do usuário. |
| NBR 8800: pino | Prática | A pressão de contato da chapa com pino (6.6) fica com as ligações. |
| NBR 8800: interações | Prática | As interações recebem esforços já de segunda ordem. |
| NBR 8800: empenamento | Prática | O empenamento por Vlasov (ADR 0054) cobre o I duplamente simétrico em quatro casos de carga e apoio; outras seções e carregamentos pedem as tensões prontas. A soma de máximos em 5.5.2.3 é a favor da segurança. |
| NBR 8800: U de alma esbelta | Prática | Recusa, porque o Anexo E não o trata. |
| NBR 8800: propriedades pelas chapas | Prática | As propriedades do monossimétrico, do T, do caixão e do U em y saem das chapas, sem raios de concordância (nos T cortados de laminados a diferença é pequena). |
| NBR 8800: curvatura reversa | Prática | No monossimétrico com curvatura reversa (D.2.8-j), chama-se a classe para cada mesa comprimida. |
| NBR 8800: raio mínimo da cantoneira | Prática | O raio mínimo principal precisa vir do catálogo (`SectionProperties.Rmin`); sem ele, a esbeltez usa o menor raio dos eixos locais, contra a segurança. |
| NBR 8800: diagonal como contenção | Prática | A força resistente da diagonal como contenção é dado de entrada. |
| NBR 8800: contenção de torção | Prática | A contenção de torção de vigas (4.12.3.6 e 4.12.3.7) dá M_br e S_Tb, mas a rigidez da ligação da contenção fica com o usuário. |
| NBR 8800: comprimento Lq | Prática | O comprimento Lq (4.12.2.3 e 4.12.3.4) é dado de entrada no lugar de Lbc ou Lbb. |
| NBR 8800: presilhas | Prática | A presilha é verificada pela quantidade, pelo espaçamento e pelas ligações de extremidade; nenhuma das normas dá força para dimensioná-la. |
| NBR 8800: barra composta fora de 5.3.6.2 | Prática | A flambagem sai do modelo de cisalhamento de Timoshenko e Gere (ADR 0054), para presilhas e treliçados simples; outros arranjos pedem análise externa (`ResistanceFromNe`). |
| NBR 8800: cantoneira de abas desiguais | Prática | As propriedades principais saem das chapas, sem o raio da raiz. |
| NBR 8800: viga mista, perfil | Prática | Perfil I duplamente simétrico (Anexo L). |
| NBR 8800: viga mista, distorção | Prática | Na região negativa, só o λ_dist simplificado (L.6.5.7), com C_dist das Tabelas L.1 a L.3 e (EI)₂ da laje como dado de entrada. |
| NBR 8800: viga mista, nervuras | Prática | O concreto das nervuras paralelas e da pré-laje é desprezado, a favor da segurança. |
| NBR 8800: viga mista, flecha | Prática | Fórmula fechada só para a viga biapoiada com carga uniforme. |
| NBR 8800: viga mista, lajes alveolares e treliças | Prática | Não incluídas. |
| NBR 8800: ligação mista (Anexo O) | Prática | F_b,Rd dos parafusos e k_r dos conectores são dados de entrada; ε_su da armadura vale 8 % (CA-50) e k_c vale 1,0 (conservador); a contribuição da ligação da alma é desprezada, como O.2.5.1 permite. |
| NBR 8800: numeração dos anexos | Prática | O PDF de 2024 imprime os títulos dos Anexos E, L e O com numeração diferente da que o texto usa; o código cita a impressa. |
| NBR 14762: método da largura efetiva | Prática | Na flexão, o MLE (9.2.2 e 9.2.3) vale só para U e Z simples ou enrijecidos pela linha média, com cantos retos e enrijecedor a 90°; as demais seções vão pelo MSE. |
| NBR 14762: larguras planas | Prática | As larguras planas dos elementos são dado de entrada, sem descontar os raios de dobra. |
| NBR 14762: Anexo F | Prática | As condições de painel, conectores e traspasse são lembradas na trilha, não verificadas. |
| Ficha de verificação | Prática | `CheckSheet` só arruma a trilha: fórmulas com divisão em linha (sem fração empilhada no LaTeX), símbolos repetidos entre subpassos mostrados uma vez, esforços solicitantes só nas verificações de aço (no concreto eles já estão na trilha); o quadro de flambagem é o do aço (K·L, L_b, C_b). |
| Apostila: só barras de aço | Prática | `ApostilaDocument.Build` monta os elementos do resultado da fachada de aço; concreto e ligações entram pelo `ApostilaElement` quando a frente devolver `MemberCheck` com trilha. |
| Apostila: análise explicada | Prática | A barra de exemplo (ADR 0019, item 4.3) mostra a rigidez local, B, os deslocamentos, f = k_c·u + f_0 e o equilíbrio do caso, com os números do motor (`MemberWalkthroughBuilder`, só análise linear); a montagem do sistema global e a solução não são mostradas termo a termo, f_0 sai como diferença do esforço do motor, e a verificação cruzada com o OpenSees (item 4.5) ainda não entra no documento. |
| Apostila: idioma e PDF | Prática | O documento sai só em PT-BR (decisão: português basta) e só em HTML; o PDF fica com a tela (imprimir o HTML). |
| NBR 8800: fadiga, categoria | Prática | A categoria do detalhe é escolhida pelo usuário: os desenhos da Tabela H.2 não estão no programa. |
| NBR 8800: fadiga, faixa de tensões | Prática | A faixa de variação de tensões vem da combinação frequente de fadiga, informada pelo usuário. |
| NBR 8800: forças localizadas | Prática | 5.7 para I e H; k = t_f + raiz é dado de entrada. |
| NBR 8800: seção variável, compressão | Prática | N_ex e N_ez (Anexo G) vêm de análise racional. |
| NBR 8800: seção variável, flexão | Prática | O momento na seção verificada é o da maior seção escalado por W_x (mesma tensão-limite na mesa constante), leitura de G.8 registrada na ADR 0052. |
| Ligações: montagem | Prática | Verificações por componente (ADR 0055): o programa não monta a ligação nem distribui os esforços entre parafusos e soldas (frente de ligações, v0.8). |
| Ligações: centro instantâneo | Prática | O centro instantâneo das soldas (6.2.5.2-b) aceita carga paralela a y e foi conferido só pelos limites (excentricidade pequena e grande), sem tabela de livro. |
| Ligações: combinações excepcionais | Prática | Só mudam γ_e do atrito; γ_w1 e γ_w2 são os das combinações normais. |
| Ligações: bases de pilares | Prática | Só pelo método de 6.7 (perfil I ou H, momento no eixo de maior inércia, A_2/A_1 informado); a armadura do bloco e o arrancamento do cone ficam com a NBR 6118. |
| Ligações: Tabela 18 | Prática | As disposições construtivas da base não estão no programa: a_1 e a_2 são dados de entrada. |
| Ligações: auto-atarraxantes | Prática | Pedem F_ss,Rk e F_ts,Rk do fabricante. |
| Ligações: tubos | Prática | Ligações de tubos (NBR 16239) não estão incluídas. |
| Viga alveolar: conferência | Média | Método próprio (ADR 0053), sem exemplo publicado para conferir: os exemplos do AISC, do SCI e do Eurocode usam métodos próprios. |
| Viga alveolar: seções | Média | Só perfil I duplamente simétrico, sem reforço da abertura e sem laje; os dois pedem escolher um método numa ADR nova. |
| Viga alveolar: simplificações | Prática | Interação linear no tê e montante como escora, a favor da segurança; a flambagem lateral usa a seção líquida (`CastellatedBeam.LateralTorsional`). |
| Dimensionamento por barra: seções | Prática | A fachada (`SteelMemberDesigner`, ADR 0200) verifica pela NBR 8800 I e H de mesas paralelas, U laminado e tubos circulares e retangulares (em pé ou deitados), T laminado em pé (sem M_z nem V_y), dupla cantoneira laminada em T de cantoneiras iguais (soldada contínua, presilhas ou solda intermitente; sem M_z nem V_y), dois U em I (soldados como um I; com presilhas, flexão pela soma dos dois U e compressão por 5.3.6), caixão soldado de dois U ou de I com chapas laterais (a alma do I não entra na flexão), I com platabandas (mesa equivalente de espessura t_f + t_p e largura que conserva a área), dois I em caixão (soma dos dois I, sem o ganho da seção fechada), dois I em cruz (em cada eixo só o I com a alma no plano), vigas alveolares de I laminado (ADR 0053, com o passo adotado porque o arquivo não grava: hexágono regular na castelada, 1,25·D na celular; cada estação verificada como se tivesse abertura), cantoneira simples (flexão pela AISC 360-22, ADR 0201), e pela NBR 14762 o U enrijecido em pé, de catálogo; as demais seções e a seção variável voltam como não verificadas, com o motivo. |
| Dimensionamento por barra: cantoneira simples | Prática | A cantoneira comprimida é tomada como conectada pela aba menor, com o comprimento da barra (5.3.5.4.2). A flexão vai pela AISC 360-22, F10 (ADR 0201), com C_b = 1, β_w com o sinal desfavorável e a aba maior na flambagem local; a interação é a de 5.5.1.2 nos eixos principais. |
| Dimensionamento por barra: perfil pelo nome | Prática | Seção sem referência ao catálogo (arquivos antigos e exemplos) usa o primeiro perfil de catálogo com o mesmo nome e a mesma área (até 1%), com nota na barra. |
| Dimensionamento por barra: I deitado | Prática | No perfil I ou H deitado, a flexão em torno do eixo de maior inércia (M_z) usa L_b igual ao comprimento da barra e C_b = 1, porque os travamentos das mesas se referem ao perfil em pé. |
| Dimensionamento por barra: tubos com costura | Prática | Tubos formados a frio com costura são verificados pela NBR 8800 (Tabela F.1, 5.3.4.3, D.2.6 e D.2.7), não pela NBR 14762; a barra leva uma nota dizendo isso. |
| Dimensionamento por barra: cortante do tubo circular | Prática | L_v de 5.4.3.6 é o comprimento da barra (o maior possível, a favor da segurança), até a fachada achar o trecho entre cortante máxima e nula. |
| Dimensionamento por barra: U enrijecido no eixo y | Prática | Flexão em torno do eixo de menor inércia e cortante nas mesas do U enrijecido não são verificados: a barra volta como não verificada quando há esses esforços. |
| Dimensionamento por barra: k_ℓ do U enrijecido | Prática | k_ℓ das Tabelas 9 e 12 com as cotas nominais do catálogo; N_dist e M_dist pelas faixas finitas da linha média, com meias ondas de 0,02 a 3 m. |
| Dimensionamento por barra: tração | Prática | A área líquida efetiva vem dos furos das ligações pela `INetSections` (frente Ligações) na pior ponta; sem ligação conhecida, A_n = A_g e C_t = 1 com nota. Não há o limite A_n ≤ 0,85·A_g das chapas de emenda nem o C_t de solda só transversal (5.2.5-b). |
| Dimensionamento por barra: Cb | Prática | O Cb sai do diagrama de cada trecho destravado (5.4.2.3) só quando a fonte de esforços dá os pontos do trecho (`IDesignForces.ForcesAt`); sem eles, ou com o Lb informado sem as posições dos travamentos, vale Cb = 1, a favor da segurança. |
| Dimensionamento por barra: flechas | Prática | A fachada verifica só a flecha total, no pior caso das combinações de serviço, com a flecha que a fonte dá. A flecha ativa espera a definição de quais casos entram na parcela depois da construção. |
| Dimensionamento por barra: peça (ADR 00197) | Prática | Numa barra de peça, K·L, L_b padrão e vão da flecha são os da peça inteira, e o C_b lê os momentos nos quartos do trecho nas barras vizinhas; o momento que governa cada barra é o dela mesma. Peça recusada pelo `MemberPieces.Chain` volta para a barra sozinha com a nota PECA_RECUSADA. |
| Estabilidade global: dados de pavimento | Prática | γz, α e B2 (`GlobalStability`) recebem os pavimentos e andares já montados; a tela de estabilidade global (4.4d, PR #262) os monta a partir do modelo e do resultado, por combinação e direção. |
| Estabilidade global: subestrutura de contraventamento | Prática | O R_s do B2 (C.2.3) usa a carga gravitacional dos pórticos rígidos do andar (`FrameAxialLoad`); a tela (4.4d, PR #262) a separa por andar, tomando como pórtico o andar sem diagonal. |
| Sismo: espectro elástico | Prática | `Nbr15421Spectrum` dá o espectro de 6.3 sem os fatores I/R das forças e C_d/R dos deslocamentos (10.2), que ficam com quem combina as respostas. |
| Sismo: classe de terreno F | Prática | A classe F volta recusada: a norma pede estudo específico de amplificação no solo. |
| Sismo: amortecimento diferente de 5% | Prática | O espectro é o de 5%; a correção para outro amortecimento (6.3) não é oferecida. |
| Sismo: zona e categoria | Prática | O a_g/g é informado direto (Tabela 1); a zona sai da Tabela 1 e I, R e C_d das Tabelas 4 e 6 vão nos parâmetros do espectro; o mapa da Figura 1 e a categoria sísmica (7.3) ainda não estão no código. |
| Sismo: forças horizontais equivalentes | Prática | `EquivalentLateralForce` dá T_a, C_s, H e as forças por elevação (9.1 a 9.3) a partir dos pesos e alturas que o chamador monta; a torção acidental (9.4.2), a amplificação A_x e os deslocamentos C_d/I (9.5) ficam com quem aplica as forças no modelo. Nas zonas 0 e 1 a Tabela 10 não dá C_up e o período modal vale sem limite. |
| Laje mista: verificações cobertas | Prática | `Nbr8800CompositeSlab` (Anexo N) dá a flecha da fôrma na fase inicial, o momento positivo sem armadura adicional, o m-k e o cortante vertical por metro; punção (N.3.1.4), momento negativo, armadura adicional (N.3.1.1.3), fissuração (N.3.2.1) e flecha da fase final ainda não. |
| Laje mista: m e k do fabricante | Prática | m, k e γ_sℓ vêm do ensaio do fabricante e são informados por quem verifica; o catálogo não os traz. |
| Laje mista: seção da fôrma | Prática | e_p e Z da fôrma saem da geometria trapezoidal do catálogo na linha média, sem mossas; a área e o centro geométrico são os do fabricante quando o catálogo os traz. A fôrma na fase inicial (N.2.1, NBR 14762) e V_v,F,Rd ficam com quem chama. |
| Laje mista: faixa do modelo | Prática | `Nbr8800CompositeSlabStrip` verifica a faixa de steel deck que o motor gera (formato 21) com a espessura da chapa, f_ck, f_y e m-k informados à parte, porque o arquivo não os guarda; A_v da cortante vertical usa a largura média da nervura de concreto; a faixa é tomada biapoiada (momento e cortante em valor absoluto). |

## Ponte OpenSees

Estado da ponte com o OpenSees (`Reacao.OpenSees`, ADR 0017, 0080 e 0081). O que está na coluna "bloqueia" faz o modo OpenSees recusar o modelo com a lista do que faltou; nada é aproximado em silêncio. Uma limitação por linha; o que já passa está na tabela completa em [opensees/correspondencia.md](opensees/correspondencia.md).

| Item | Situação |
| --- | --- |
| Casca não é o mesmo elemento | Quadrilátero isotrópico exportado como `ASDShellQ4`: em malha distorcida, 10⁻⁴ nos deslocamentos e períodos e até 2% na divisão da reação entre os nós de um engaste (catálogo, "casca"). |
| Casca: triângulo e placa fina | Bloqueiam. |
| Casca ortotrópica ou com espessuras ou fatores separados | Bloqueia. |
| Casca com massa consistente, base elástica ou temperatura | Bloqueia. |
| Casca com carga concentrada ou de borda | Bloqueia. |
| Tetraedro de 10 nós | Bloqueia: o `TenNodeTetrahedron` do OpenSees 3.8 não passa no teste da placa (deformação constante, medido em 19/12 com todas as ordens dos nós de meio de aresta), difere 1,5% com cargas nodais e falha ao receber massa (`Node::setMass`). O tetraedro de 4 nós é igual em todos os algarismos. |
| Hexaedro pela ponte: SSPbrick, outro elemento | O hexaedro do Reação tem modos incompatíveis; a ponte exporta o `SSPbrick` (um ponto, estabilizado), o mais próximo do OpenSees. Num balanço: deslocamentos e períodos até 10⁻³, reações nodais do engaste até 2% com a mesma resultante (diferença `hexaedro`). |
| Hexaedro pela ponte com carga de face ou pressão | Bloqueia: só as cargas de face do tetraedro de 4 nós são levadas aos nós. |
| Sólidos com temperatura, restrição, apoio inclinado ou momento em nó só de sólidos | Bloqueia. |
| Flambagem de barras fletidas antes da flambagem | Rigidez do OpenSees com a carga vezes 0, +1 e −1 (`dispBeamColumnNL`) e Kg = (T(+1) − T(−1))/2, autovalores no Reação. Pilar e treliça iguais (10⁻¹⁰), mas nas barras fletidas sobra o acoplamento axial-flexão do elemento não linear (∝ E·A·v′), que a flambagem linear do Reação não tem: 5·10⁻⁴ a 9·10⁻³ com 4 elementos por barra, alguns por cento com 1 (catálogo, "flambagem"). |
| Flambagem com rótula, mola ou cortante | A barra fica com a Kg só da corda. |
| Flambagem com seção variável, cascas ou sólidos | Bloqueia. |
| Flambagem em modelo grande | Matriz densa, até 3000 equações. |
| Grandes deslocamentos pela ponte: só o esforço normal das barras | `LargeDisplacementRequest` compara deslocamentos, reações e o esforço normal (nas pontas como −N e N); os demais esforços do Reação nessa análise estão nos eixos da barra deformada e não vão à comparação. |
| Grandes deslocamentos pela ponte com carga de barra em barra com nó duplicado, ligação geral ou seção variável | Bloqueia: a carga de barra vai aos nós pelas forças de engastamento na geometria inicial (como no Reação), e nessas barras a ponta está num nó auxiliar. Nas demais barras, peso próprio e cargas de barra passam (galpão do ELU 02 e pórtico com rótula: iguais em 10⁻⁵ e 10⁻⁷). |
| Grandes deslocamentos pela ponte com casca, sólido, barra de Timoshenko ou apoio inclinado | Bloqueia. |
| Grandes deslocamentos pela ponte: Newton em passos iguais | O OpenSees usa `LoadControl` com passos fixos; o Reação divide o passo quando não converge e o OpenSees não. Um caso que só fecha com passo menor falha no OpenSees; aumentar os passos resolve. |
| Espectro de resposta ou histórico no tempo com apoio inclinado | Bloqueia: a reação do apoio inclinado é recalculada tirando as molas de penalidade, o que desfaz o modelo antes do modo seguinte. |
| Histórico no tempo pela ponte com massa consistente das barras | Bloqueia: o esforço de extremidade do OpenSees inclui a inércia da massa consistente do elemento, e o do Reação é K·u. Com massa concentrada passa (a massa vai aos nós), igual ao Reação em 10⁻¹³. |
| Histórico no tempo pela ponte com excitação diferente de zero em t = 0 | Bloqueia (degrau de carga, carga constante sem função, aceleração da base que não parte de zero ou função que começa depois de t = 0): o Newmark do OpenSees parte de aceleração nula, e o Reação calcula a aceleração inicial da força em t = 0. |
| Histórico no tempo pela ponte com recalque, trecho rígido com massa ou apoio inclinado | Bloqueia. |
| Histórico no tempo por superposição modal pela ponte | Não passa: só a integração direta (`RunDirect`). O OpenSees integra os modos por Newmark, e a superposição do Reação é exata entre os pontos; a comparação mostraria o erro de integração. |
| Histórico no tempo pela ponte compara só os picos | O resultado comparado é o maior valor absoluto no tempo de cada grandeza; as séries completas não vão ao relatório. |
| Fibras, etapas e cargas móveis pela ponte | Ficam só no Reação. |
| Momentos, temperatura e variação de comprimento imposta em barra fora da estática de 1ª ordem | Bloqueiam (2ª ordem, flambagem, grandes deslocamentos e histórico no tempo). Na estática de 1ª ordem vão aos nós pelas forças de engastamento e voltam às pontas no resultado; conferem com o Reação em 10⁻⁹. |
| Momentos, temperatura e variação de comprimento imposta em treliça, barra de um só sentido, seção variável, base elástica, ligação semirrígida com rótula ou nó duplicado | Bloqueiam. |
| Rótula num eixo só em barra fora dos eixos globais, com carga concentrada ou parcial | Bloqueia. A rótula com carga concentrada ou parcial vai por nó duplicado e `equalDOF` (o OpenSees 3.8 não libera os momentos de engastamento dessas cargas). |
| Cortante ou ligação semirrígida com carga concentrada ou parcial em 2ª ordem ou flambagem | Bloqueia: a carga nodal equivalente perde o efeito da carga na barra. Na 1ª ordem passa pelas forças de engastamento calculadas pela ponte. |
| Liberação de translação ou mola de translação com análise modal | Bloqueia: o Reação condensa o grau, e o nó duplicado da ponte levaria massa. |
| Massa consistente em barra com liberação ou mola de força normal, cortante ou torção | Bloqueia. |
| Ponta liberada ou com mola em nó dependente de restrição | Bloqueia. |
| Grau rígido de ponta por penalidade | Liberações de força normal, cortante ou torção vão por nó duplicado e `zeroLength`; os graus rígidos usam mola de penalidade, com aviso (diferença abaixo de 2·10⁻⁸). |
| Seção variável em 2ª ordem, flambagem ou com trecho rígido | Bloqueia. Na 1ª ordem e na modal passa (cadeia de elementos formulados em forças com os pontos de integração do Reação, igual em 10⁻⁹). |
| Base elástica em barra pela ponte: molas concentradas | O OpenSees não tem barra sobre base de Winkler; a ponte a leva em 128 trechos com molas nos nós. Difere do Reação de 10⁻⁵ a 5·10⁻⁴ (discretização, explicada na diferença `base-elastica`); os diagramas ao longo da barra não são comparados. |
| Base elástica em barra pela ponte fora da estática de 1ª ordem | Bloqueia: 2ª ordem, grandes deslocamentos, flambagem, modal, espectro e histórico no tempo não foram medidos com as molas. |
| Base elástica pela ponte de um lado só, com rigidez negativa, ou em barra com rótula, ligação, cortante, trecho rígido ou seção variável | Bloqueia. |
| Escora (só compressão) em 2ª ordem | Bloqueia: sem a rigidez geométrica que falta ao OpenSees, desestabiliza. |
| Flambagem com barras de um só sentido | Bloqueia. Modal, espectro e histórico no tempo passam: como no Reação, são lineares e a barra trabalha nos dois sentidos. |
| Carga concentrada ou em trecho no tirante; barra de pórtico de um só sentido | Bloqueiam. |
| Apoio inclinado por penalidade | Molas de penalidade (10¹⁰ × a maior rigidez de referência) nos eixos do apoio; reação recalculada pelo equilíbrio. Desvio da ordem de 10⁻¹⁰, com aviso. |
| Nó dependente de duas restrições: só nas análises estáticas | Passa com multiplicadores de Lagrange (`constraints('Lagrange')`) na estática e nos grandes deslocamentos, igual ao Reação. Modal, espectro, histórico no tempo e flambagem bloqueiam: o `eigen` e a extração de matrizes do OpenSees não aceitam Lagrange. Duas restrições no mesmo grau bloqueiam. A restrição encadeada nem chega à ponte: o verificador do Reação a recusa (`RESTRICAO_ENCADEADA`). |
| Direção inclinada sem rigidez | O script trava as rotações globais sem rigidez do nó: só com treliças; no plano, nó em que todas as barras chegam rotuladas; no espaço, nó em que as barras rotuladas só dão rigidez às rotações dos eixos locais não liberados (barra nos eixos globais). Direção inclinada sem rigidez (barra rotulada fora dos eixos globais), que o Reação trava, faz a análise do OpenSees falhar com diagnóstico. |
| Diagramas na comparação em 2ª ordem | Os diagramas dos dois motores saem dos esforços nas pontas de cada um com as cargas da barra (`AnalysisResult.FromEngine`): nenhum dos dois tem o P-δ dentro do vão. O P-Delta do próprio Reação, fora da comparação, já tem (linha elástica da viga-coluna em cada barra). A tela de comparação ainda não pede os diagramas (falta passar o modelo ao comparador e os textos das duas grandezas novas; Interface). |
| OpenSees.exe oficial (Tcl) não rodado | Todas as análises da ponte rodam pelo Tcl, com espectro, histórico no tempo, grandes deslocamentos e base elástica; testado com um executável simulado (Tcl de verdade com os comandos ligados ao OpenSeesPy), Tcl e Python iguais em 10⁻¹⁰. Precisa da máquina do João no Windows (`REACAO_OPENSEES_TCL` apontando o OpenSees.exe e `dotnet test --filter "FullyQualifiedName~Tcl"`). |
| Ponte não testada no Windows nem no macOS | Testada no Linux (OpenSeesPy 3.8.0.0, Python 3.13). No Windows o localizador também tenta o lançador `py -3`. Precisa da máquina do João (`dotnet test --filter "Category=OpenSees"` com o OpenSeesPy instalado; roteiro 10.4). |

## Vento (NBR 6123)

Frente Vento (`Reacao.Codes/Wind`, ADR 0120), edição 2023 por padrão. Uma limitação por linha.

| Item | Tipo | Limite |
|---|---|---|
| ξ com ℓ1/h > 0 parcial | Média | As curvas tracejadas e pontilhadas (ℓ1/h > 0) das Figuras 20 a 24 entram só nas Categorias I a IV e de V̄p/(fL) = 0,06 a 0,15. Abaixo de 0,06 e na Categoria V elas se cruzam e se sobrepõem no gráfico escaneado e não foram lidas: vale a curva de ℓ1/h = 0 (maior ξ, a favor da segurança), com um degrau em 0,06. |
| Leitura das figuras | Prática | Pontos lidos da imagem escaneada da norma: tolerância de ±0,03 em ξ nas Categorias I a III e de ±0,1 nas IV e V; C2 com ±0,02. |
| Isopletas (Figura 1) | Prática | Curvas digitalizadas da imagem escaneada da de 2023, com erro de posição da ordem de 0,1° a 0,2° (o contorno ajustou com mediana de 0,07°); as ilhas fechadas perto de Brasília e de São Paulo são elipses aproximadas. A leitura entre isopletas é por distância, não pelo gradiente da norma. O mapa da de 1988 não foi digitalizado. |
| Muros e placas (Tabela 23) | Prática | Só o coeficiente (`Nbr6123Coefficients.WallOrPlate`): o gerador de casos não reconhece muro nem placa. Entre ℓ/ha = 10 e 60 sem placas nas extremidades, o oblíquo fica o de ℓ/ha = 10; abaixo de ℓ/ha = 1 recusa. |
| Mudança de rugosidade (5.5) | Prática | Só o S2 (`Nbr6123.S2AfterRoughnessChange`), pelas classes A, B e C; o gerador de casos e a tela usam uma categoria só, e o Anexo A (intervalo de tempo) não combina com a mudança. |
| ξ fora dos gráficos | Prática | h < 25 m, ζ < 1 % (torre de aço, 0,8 %) e V̄p/(fL) fora de 0,01 a 0,15 são recusados: o projetista informa ξ. ζ acima de 2 % usa a curva de 2 %. |
| Gerador de casos | Média | Planta retangular alinhada aos eixos (L, T e U de contorno ortogonal entram por aproximação: Ce do retângulo envolvente em cada parede, sem o abrigo que uma ala dá à outra nem a sucção maior que ela pode criar, de modo que não é a favor da segurança em geral: num galpão em L o túnel virtual deu −0,82 de sucção média na cobertura a 90°, contra −0,67 do gerador; o gerador avisa e sugere conferir pelo túnel; o beiral na quina reentrante não é reconhecido), cobertura plana, de uma água (inclinada na direção do lado menor, θ de 5° a 30°) ou de duas águas com cumeeira paralela ao lado maior; direções só múltiplas de 90°, porque a Tabela 6 (paredes) não traz 45°. O pano recebe a média de q(z)·(Ce − Cpi) na sua área: a resultante está certa, mas o pico de uma zona estreita (A1, EG) se dilui num pano grande; divida o pano nas zonas para ver o pico. Vizinhança (6.4.4) só com os valores indicativos de fv para duas edificações altas e só quando quem chama passa os vizinhos: o formato do arquivo ainda não os guarda, então a tela não os oferece. Telhados múltiplos de tramos iguais pelas Tabelas 10 a 12, sem os Cpe médios das bordas, só com a água íngreme a 60° ou vertical nos assimétricos. Excentricidade (6.1.4) só por opção na chamada (a tela e o arquivo ainda não a oferecem) e só com a fachada dividida em panos na largura. Atrito (6.1.5) sempre com Cf = 0,04 na geração pelo modelo (o arquivo não guarda o acabamento das telhas). Beiral: a face de baixo usa o Ce da parede abaixo, com q do topo; marquise sem telhado em cima não tem coeficiente na norma e não recebe vento. |
| Barras e reticulados (Seção 8) | Média | Só os coeficientes: Tabelas 26 a 28, Figuras 12, 14 e 15. Faltam reticulados e torres de barras circulares (Figuras 13, 16 a 18, gráficos em escala log ainda não lidos), fios e cabos (Tabela 29), a repartição nas faces da torre (Tabela 30) e a carga automática de barra isolada pela Tabela 26 (a forma do perfil ainda não é mapeada). As formas simétricas da Tabela 26 só vão de 0° a 90°. |
| Coberturas isoladas | Média | Panos sem paredes viram cobertura isolada (7.2): uma água (Tabela 24) e duas águas simétricas com cumeeira em cima (Tabela 25), com vento perpendicular à geratriz; paralelo a ela, só o atrito (7.2.2) com o 0,5·q·a·b impresso na de 2023 (a de 1988 trazia 0,05; mantido por decisão do João, 22/12), e nada na cobertura plana. Águas em V, abas (7.2.5) e o caso de obstrução sob a cobertura ficam de fora; o terreno é o nó mais baixo do modelo. A distribuição linear da Tabela 24 vira a média em cada pano: divida a cobertura em faixas para seguir a variação. |
| Vento em barras | Média | Um Ca para todo o conjunto de barras escolhido; a largura vista pelo vento é a do retângulo envolvente da seção (cantoneira e I a 45° ficam com sombra maior que a real, a favor da segurança). Seção sem dimensões (digitada) fica sem vento, com aviso. Não há proteção automática entre faces: quem chama aplica η ou a Tabela 30. |

## Interop: IFC (ADR 0150)

Troca do modelo analítico por IFC4 (`Reacao.Interop`, biblioteca GeometryGymIFC, MIT). Já feito (6.1b e conferência da 6.1c): exportar e ler de volta nós, barras, apoios (travados e de mola), ligações das pontas, casos de carga com peso próprio e as cargas de nó e de barra; a ida e volta dá no motor o mesmo resultado (10⁻¹⁰). Ainda sem tela. Uma limitação por linha.

| Item | Situação |
| --- | --- |
| Arquivo de outro programa | Conferido com um só: o exemplo `structural-curve-member` da buildingSMART (IFC 4.3, polegadas), baixado pelo teste porque o repositório de amostras não declara licença. Falta arquivo de Robot, SAP2000 ou Tekla |
| Eixos do perfil | Inércia Y e Z do `Pset_ProfileMechanical` tomadas nos eixos locais y e z da barra do Reação; no exemplo da buildingSMART a inércia maior cai no plano do pórtico, como esperado |
| Carga em trecho e concentrada na barra | Em trecho: `IfcStructuralCurveAction` POLYGONAL com dois valores e duas posições; concentrada: DISCRETE com uma posição. Outros programas podem usar a topologia da ação para o trecho, o que a leitura ainda não faz |
| Gradiente de temperatura | Não vai: o IFC dá a diferença de temperatura entre as faces (ΔT_Y, ΔT_Z), que pede a altura da seção; vai só a parte uniforme, com aviso. Temperatura variável ao longo da barra também só vai a uniforme |
| Momento distribuído, alongamento imposto e recalque | Não vão; aviso na exportação |
| Combinações | Não vão (só os casos); aviso na exportação |
| Cascas, sólidos, diafragmas e restrições entre nós | Não vão; aviso na exportação |
| Seção variável, trecho rígido, base elástica e modificadores de rigidez | Não vão; a barra vai com a seção inicial, com aviso |
| Apoio inclinado | Vai nos eixos globais, com aviso |
| Peso específico do material | Sem propriedade padrão no IFC4: vai em conjunto próprio `Pset_ReacaoMaterial.UnitWeight`; arquivo de outro programa sai com peso específico nulo |
| Unidades | Comprimento, força e massa lidos em SI com prefixo ou convertidos (polegada, libra-força, libra); as unidades derivadas declaradas no arquivo são ignoradas e saem dessas três |
| Constante de torção | Só lida como `TorsionalConstantX`; sem ela a J fica nula, com aviso, e o motor recusa a barra de pórtico até o usuário preencher |
| Modelo físico | Pilares, vigas e lajes como `IfcColumn`, `IfcBeam`, `IfcSlab` ainda não |

## Revit (ADR 0180)

Troca com o add-in pelo pacote `.rvtreacao` (`Reacao.Interop/Revit`). Já feito (10.1a): barras, perfis, materiais, níveis, eixos retos, apoios pontuais e liberações, nos dois sentidos.

| Assunto | Como está |
| --- | --- |
| Teste dentro do Revit | Pendente: o mapeamento é testado no CI sem o Revit; o add-in depende do computador do João |
| Importar do Revit | Abre como projeto novo; atualizar o modelo aberto sem perder cargas é a 10.1c |
| Ligações | Não vão no pacote ainda (10.1d) |
| Lajes, paredes, fundações e cargas | Não vão no pacote; a exportação avisa |
| Barras de seção variável | Vão para o Revit só com a seção inicial, com aviso |
| Barras curvas | O pacote só leva barras retas |
| Liberações e apoios no Revit | O add-in lê do modelo analítico, mas não escreve: a volta só cria e atualiza as barras físicas |
| Pilar vertical que virou inclinado | O add-in não troca o tipo do pilar existente; avisa para refazer à mão |
| Versão do Revit | Só a 2026 (.NET 8) |
| Ligação semirrígida e mola de apoio | Só solto ou preso; a rigidez não vai |
| Justificação lateral (esquerda e direita) | Só a vertical (topo, centro, base); a lateral fica no centro |
| Seção com o mesmo nome no catálogo | Fica o perfil do catálogo do Reação, mesmo que a família do Revit tenha cotas diferentes |

## Ligações montadas (ADR 0160)

Modelo da ligação viga-pilar (`Reacao.Connections`) e verificação montada à cortante (8.2a). Uma limitação por linha.

| Item | Situação |
| --- | --- |
| Gravação no arquivo | Vai no `.reacao` desde o formato 18 (8.1); ainda sem tela para criar ou editar a ligação (8.4) |
| Furos | Só furos-padrão (Tabela 14); alargados e alongados ainda não |
| Tipos | Viga-pilar e viga-viga (chapa de cisalhamento, cantoneiras de alma, chapa de extremidade), base de pilar e emenda com talas |
| Verificação montada | Cantoneiras de alma, chapa de cisalhamento e chapa de extremidade, só à cortante; ligação genérica ainda não |
| Chapa de cisalhamento: solda | A solda no apoio leva só V (a excentricidade fica com os parafusos); sem a regra de ductilidade da espessura da chapa |
| Chapa de extremidade: momento | Só a cortante, pelos cordões da alma; momento, solda das mesas, tração nos parafusos e efeito alavanca ainda não |
| Chapa de extremidade: borda lateral | A distância do furo à borda lateral sai da largura da chapa; a `EndDistance` do grupo é ignorada |
| Cantoneiras: esforços | Só a cortante; força normal na viga ainda não |
| Cantoneiras: excentricidade | No lado da viga, método elástico (centro instantâneo ainda não); no lado do apoio, cortante dividida igualmente, sem excentricidade |
| Cantoneiras: rasgamento | Medido na direção da cortante; viga recortada (mesa cortada junto ao apoio) ainda não |
| Dados das barras ligadas | Espessuras só de perfil I de catálogo (alma da viga; mesa ou alma do apoio); seção digitada recusa, com motivo |
| Janela de Ligações (8.4, parte 1) | Módulo em janela própria (ADR 0100): lista, nova ligação em duas barras selecionadas num nó, medidas, tipo, apoio e papéis com desfazer, e verificação com V_Sd digitado. Valores iniciais sugeridos pela viga de catálogo (`ConnectionDefaults`), sem vista 3D das peças, sem operações da ligação genérica e sem esforços das combinações na janela. |
| Ligação genérica: operações | Só chapa poligonal, parafusos, solda de filete e corte reto; enrijecedor, chumbador, recorte de mesa e furo ainda não; sem verificação |
| Ligação genérica: modelos prontos | Chapa de cisalhamento, cantoneiras, chapa de extremidade, emenda e base geram as operações supondo as barras em pé e o grupo centrado na altura; a genérica não volta para o tipo pronto |
| Ligação genérica: base de pilar | Placa, chumbadores, solda e dente geram as operações; ancoragem desenhada com 12·d_b e solda de 6 mm em volta do perfil só para a vista, sem verificação |
| Resultado por peça | `ConnectionParts.ByPart` reparte a trilha pelos títulos dos passos; o chumbador da base não tem passo próprio (vai no veredito geral) e a genérica ainda não tem verificação |
| Elementos finitos: plasticidade (8.6b) | Von Mises elastoplástico perfeito só nas cascas (5 camadas, sem encruamento); parafusos, soldas e contato lineares, com o contato da análise linear; sem grandes deslocamentos; mecanismo antes da carga aparece só como falta de convergência |
| Elementos finitos: contato | Contato sem atrito só entre faces paralelas encostadas (barras articuladas por conjunto ativo) |
| Elementos finitos: concreto sob a base | Placa de base em molas só de compressão com rigidez total E_c·√A/1,275 (EN 1993-1-8, tabela 6.11) sobre toda a placa, sem área efetiva do T-stub; E_c informado (padrão 24 GPa), sem graute e sem verificar a pressão no concreto pelos elementos finitos |
| Elementos finitos: flambagem (8.6d) | Flambagem linear (bifurcação) sobre o estado da análise linear, sem imperfeições nem plasticidade; só fatores e modos, sem verificação pela EN 1993-1-5; parafusos, soldas e contato sem rigidez geométrica relevante |
| Elementos finitos: chumbadores | Barra elástica até a ponta presa a 8·d (sem graute, arruela, porca nem aderência); levam compressão junto com o concreto |
| Elementos finitos: conferência no OpenSees | Só a análise linear, no estado final do contato, contra o ASDShellQ4: deslocamentos, reações e forças a 2%, rotações e momentos a 10% (giro no plano da casca); plasticidade e flambagem da ligação não conferidas; roda só com o OpenSeesPy instalado (job semanal do CI) |
| Elementos finitos: verificação (8.8a) | Parafusos e soldas pelas forças da análise linear (sem a redistribuição plástica); solda como um filete por elo, na faixa entre os vizinhos, pelo pior elo (sem média ao longo do cordão nem separação entre os dois lados da chapa); pressão de contato com as distâncias do grupo, sem a borda real de cada furo; sem deslizamento de parafuso protendido |
| Listagens da ligação (8.8e) | Só os dados (resumo, verificações, forças nos chumbadores); o texto do memorial e as imagens da vista ficam com a Interface. A pressão de contato entra no resumo pela peça que esmaga (chapa ou barra), não pelos parafusos |
| Ligação genérica: formato 25 | Chapa encostada noutra peça e em perfil deitado (alma no y local) fica onde os deslocamentos dizem |
| Ligação genérica: enrijecedor | Na malha, sem os chanfros dos cantos (só na vista 3D); no pilar contínuo só na barra que apoia, porque a outra metade do pilar não é barra da ligação |
| Ligação genérica: contato | A operação de contato só muda o contato das chapas (sem contato, soldada); barra encostada em barra não tem contato nos elementos finitos |
| Ligação genérica: soldas no 3D | O cordão sai só onde uma aresta de uma peça encosta inteira numa face da outra; peça atravessando a outra (sem corte) não ganha solda; duas soldas entre as mesmas peças repartem as arestas entre mesas e alma |
| Elementos finitos: chapa de topo | Chapa de topo rente à ponta do pilar (superfície média a até meia espessura da ponta) entra na malha na própria ponta, meia espessura acima do lugar dela |
| Gerador: dimensionamento | Articuladas só pela cortante da combinação que governa; a escada muda espessura e diâmetro, não o número de linhas de parafuso |
| Gerador: chapa estendida | Dimensionada pelos elementos finitos lineares (malha 50 mm) na combinação de maior momento, sem o método dos componentes (P398) e sem a plástica; geometria fixa (quatro linhas, uma fora da viga) |
| Gerador: rígida com solda | Viga soldada direto na mesa do pilar só no pilar contínuo (no topo do pilar sai a chapa estendida parafusada); filete pelos elementos finitos lineares, sem solda de penetração total; enrijecedores com a espessura da mesa da viga |
| Modelos prontos clássicos (Revit) | Chapas e tês nas mesas, assento enrijecido e tê de assento só na mesa do pilar; variantes da placa de base (travessas, canto, recortada) só pelos elementos finitos, porque a verificação da NBR 8800 6.7 supõe a placa centrada e sem travessas; chumbador de aço de catálogo nos elementos finitos verificado como parafuso comum com f_ub = f_u; com geometria fixa (furação e tamanhos padrão) e sem dimensionamento automático: a verificação é a dos elementos finitos da janela; mísulas e chapa de cumeeira esperam chapa em plano inclinado no formato |
| Mísulas (joelho e cumeeira) | Geometria fixa (mísula de altura h e comprimento 2·h no joelho, h/2 e 1,5·h na cumeeira; linhas de parafusos a até 120 mm), dimensionamento só da chapa e do parafuso pelos elementos finitos lineares, sem o método dos componentes do P398; cumeeira só no plano vertical das duas vigas e sem dimensionamento automático |
| Viga quebrada (junta no bissetor) | Sem dimensionamento automático (chapa de 19 mm e parafusos de 20 mm fixos); o gerador só a põe na rígida, com dobra de 1° a 45° entre vigas do mesmo perfil |
| Barras adicionais da ligação (formato 31) | Na vista 3D e nos elementos finitos só as de perfil I de catálogo; cantoneiras e tubos adicionais ficam de fora |
| Chapas ou cantoneiras dos dois lados da alma | Peças e parafusos dos modelos prontos de cada viga, sem dimensionamento pelas duas reações; o gerador ainda não a escolhe |
| Chapa passante e rígida viga–viga | Sem o rasgo na alma da principal na vista (espera a abertura no perfil do formato 32); chapa em duas metades soldadas nas faces da alma nos elementos finitos; vigas da mesma altura e chapas sem dimensionamento automático |
| Gerador: assento e tê | Assento só na mesa do pilar e só quando nada cabe na alma da viga; cantoneiras feitas de duas chapas, sem o raio de laminação; o tê não entra na geração automática (fica para escolher na janela); verificação pelos elementos finitos lineares, sem o método do livro |
| Gerador: emenda e base engastadas | Sobem pela escada até passar na verificação que já existe (emenda pelo método de Pfeil, base pela NBR 8800 6.7); ligações do mesmo grupo podem sair com degraus diferentes; base só tipo 1 muda o número de chumbadores, com a largura da placa fixa |
| Ligação genérica: viga inclinada | Só a chapa de extremidade na mesa do pilar acompanha a inclinação; chapa de cisalhamento, cantoneiras e ligação na alma do pilar seguem retas |
| Ligação genérica: corte pela barra | Corte pela face de uma barra (`CutOperation.Part` negativo) ainda é tratado como corte reto na vista 3D e nos elementos finitos |
| Ligação genérica: curva momento-rotação | Sem o ramo descendente depois do mecanismo (não há comprimento de arco); com o contato chapa-pilar ligado a curva leva minutos na malha de 0,1 m |
| Ligação genérica: bloco de concreto | O bloco só dá o E_cs pelo f_ck (NBR 6118, 8.2.8, α_E = 1); as medidas dele não entram na rigidez nem há verificação do concreto |
| Elementos finitos: parafusos (8.8b) | Molas lineares: tração E·A_s/L_b com L_b = pega + d (cabeça, porca e arruelas aproximadas) e cortante 8·d²·f_ub/d_M16 em série com a pressão de contato 22,5·t·d·f_u/d_M16 de cada peça; sem o trecho plástico da tração (bilinear até 5%), sem folga do furo e sem protensão; chumbadores seguem como barra elástica de 8·d |
| Elementos finitos: tempo | Cada passe do contato refaz a análise linear inteira: com malha de 25 mm (padrão) leva dezenas de segundos; abaixo de 20 mm, minutos |
| Rigidez pelos elementos finitos | S_j,ini pela rotação da ponta da viga menos a flexão do trecho, com o pilar dentro do trecho na ligação; só no eixo forte da viga apoiada; conferida só na ordem de grandeza com o método dos componentes |
| Elementos finitos: malha | Chapa retangular sem furo em quadriláteros; chapa recortada, cartela ou chapa com furo em triângulos de deformação constante (pedem malha mais fina para a mesma precisão de tensão); furo como octógono inscrito; recorte da viga reto (comprimento da ponta da barra, altura da face do perfil); parafuso como molas entre corpos rígidos no anel de nós em volta do furo (8.8b); solda como elos rígidos, sem tensão no cordão; barras só de perfil I de catálogo |
| Cantoneiras soldadas | Lado do apoio só parafusado; soldado (como em Pfeil 9.10.2) pede mudança no modelo |
| Esforços automáticos | Só as barras da ligação que terminam no nó; pilar contínuo pelo nó (esforços por equilíbrio) e carga pela resistência da barra só com perfil I de catálogo, sem torção e com sobrerresistência 1,1·γ_ov (γ_ov = 1,25 por padrão, da EN 1998-1; a NBR 8800 não traz o fator); filtro com valor mínimo único (kN ou kN·m) para os seis esforços; o modelo de cálculo da barra zera os esforços de fora sem prender os graus de liberdade correspondentes; a verificação por componentes ainda usa só a cortante |
| Geração automática | Viga em pilar, viga secundária em principal, base nos apoios com pilar e, se pedido, emenda entre duas barras alinhadas do mesmo perfil; só ligações clássicas (as duas barras em perfil I de catálogo, de pórtico, sem contraventamento, terça ou tirante, a viga cabendo no apoio, o pilar passando pelo nó; no topo do pilar só chapa de extremidade na mesa, com o pilar prolongado até a borda da chapa e chapa de topo, sem mísula; no pé do pilar, nada); o tipo pedido quando cabe na alma da viga, senão o mais leve que cabe; barras inclinadas ainda não; grupos pelo nome da seção, face e tipo (sem conferir ângulos) |
| Biblioteca de modelos prontos | Só os três tipos da casa, com os valores iniciais fixos; sem biblioteca do usuário (precisa de formato) e sem atribuição manual das barras |
| Base de pilar | Momento só no eixo de maior inércia (o de menor fica de fora); cortante como resultante, por atrito; dente de cisalhamento gravado mas ainda não verificado; base tipo 2 pede o braço a |
| Emenda | Só com talas parafusadas (mesas por fora, duas na alma); esforços da barra A no nó; momento no eixo de menor inércia, emenda por contato e tala interna da mesa ainda não |
| Rigidez da ligação: tipos | S_j,ini só da chapa de extremidade rente, na mesa do pilar, com duas colunas de parafusos; alma do pilar, viga-viga, chapa estendida e ligação genérica ainda não |
| Rigidez da ligação: linhas | Só a linha de parafusos de cima tracionada; grupo suposto centrado na altura da chapa (o modelo não guarda a posição) |
| Rigidez da ligação: chapa | Comprimento efetivo da chapa pelo padrão da linha interna (sem o α da Figura 6.11 da EN 1993-1-8), a favor de rigidez menor |
| Rigidez da ligação: parafusos | L_b com arruelas de 4 mm e meia cabeça mais porca ≈ 0,75·d; A_s = 0,75·A_b |
| Rigidez no modelo: grau | A mola da ligação entra só na flexão do eixo forte da barra apoiada; o eixo fraco, a torção e as forças ficam como o usuário deixou |
| Rigidez no modelo: valor | Usa a mesma S_i (rigidez a 2/3 do momento resistente, 6.1.2) em todas as combinações, sem iterar com o esforço da ligação |

## Ponte OpenFOAM

Motor auxiliar e opcional de CFD do vento (`Reacao.OpenFoam`, ADR 0230), com o OpenFOAM instalado pelo usuário. Já feito (F.2): localizar a instalação e gerar o caso de uma direção (malha conferida na OpenCFD v2506 e na Foundation 11; ver [openfoam/README.md](openfoam/README.md)). Já feito (F.3): rodar em processo separado (Linux e WSL) e ler o Cp médio de cada pano pela média das últimas 40% das iterações, com aviso quando ainda varia. Uma limitação por linha.

| Item | Situação |
| --- | --- |
| Só Cp médio | RANS permanente (k-ω SST): sem pico de pressão nem LES. Tende a subestimar a sucção nas zonas de separação (beirais, cantos, cobertura); por isso a ponte avisa quando der carga menor que a tabela da NBR 6123. |
| macOS | Sem suporte: as duas linhas do OpenFOAM só oferecem Docker no Mac. Bloqueia com diagnóstico. |
| blueCFD-Core não testado | Compilação nativa de terceiros (linha Foundation); precisa da máquina do João no Windows (roteiro 10.4). |
| Sem vizinhança nem terreno | Só a edificação isolada em terreno plano, com a rugosidade pela categoria da NBR 6123. |
| Mais iterações recomeçam do zero | Escolher 1000, 2000 ou 4000 iterações refaz a direção inteira (malha e solver). Não há "continuar o cálculo" a partir da última iteração, como no RWIND, porque a pasta de trabalho é apagada no fim. |
| Paralelo só no solver | O `snappyHexMesh` roda num núcleo (na malha média, uns 2,5 min aqui). O paralelo usa o OpenMPI da instalação e só foi conferido na v2506 nativa; a porcentagem é por iteração do solver e não por etapa da malha. |
| Resíduos não caem em RANS permanente | No galpão de teste a pressão para em resíduo ~10⁻² (esteira oscilante); o Cp sai da média das últimas iterações, com o desvio padrão, e o resultado é marcado instável quando o erro da média, por médias de lotes, passa de 0,03. Uma oscilação com período maior que um quinto da janela ainda pode aparecer como instável; aí é preciso rodar mais iterações (escolha na tela). |
| blueCFD-Core não roda pela ponte | Só é localizado; para rodar, usar o WSL ou o `Allrun` do caso no terminal do blueCFD. |
| z0 por categoria | Turbulência de entrada com z0 = 0,005; 0,07; 0,3; 1,0 e 2,5 m nas categorias I a V, correspondência do Reação com a classificação de Wieringa (1992), a conferir na F.4. |
| Perfil não homogêneo no terreno | O terreno usa função de parede lisa (`nutkWallFunction`); o perfil da entrada se deforma até a edificação. Medir e, se preciso, trocar por parede rugosa na F.4. |
| Foundation 12 a 14 não rodadas aqui | A ADR pede ≥ 12, mas só a 11 tem imagem pública. Os dicionários seguem a 11 (`foamRun`, `insidePoint`, `boundaryData` sem cabeçalho) e foram conferidos contra a fonte da 14 (`level` no refinamento por região, `cutPlane`, `surfaceFieldValue`, `timeVaryingMappedFixedValue`). |
| Planta em L só conferida plana | O galpão em L com cobertura plana foi rodado (benchmarks.md); T, U e telhados múltiplos usam o mesmo STL por pano, mas não foram rodados. Pano com furo não existe no modelo. |
| Validação só contra a norma | F.4 parte 1: prisma contra as Tabelas 6 e 7 da NBR 6123:2023 (benchmarks.md). Faltam ensaios de túnel publicados (cubo de Silsoe, base TPU), que pedem os dados dos artigos. |
| Barlavento acima da norma | No prisma, Cp médio a barlavento de 0,15 a 0,4 acima do Ce da Tabela 6 (a favor da segurança); falta saber quanto é malha e quanto é o perfil de turbulência da entrada. |
| Campos do escoamento reduzidos no arquivo | O `.reacao` guarda no máximo 3000 pontos por plano e nas faces da edificação (um a cada k, na ordem das faces). Fica mais denso perto da edificação, mas pode deixar buracos longe dela. O campo completo só existe enquanto a pasta do caso existir. |
| Casos do OpenFOAM só da sessão | O botão que gera os casos com o Cp usa só as direções rodadas desde que a tela abriu (não relê pastas de rodadas antigas) e troca todos os casos de vento gerados, também os das tabelas nas direções não rodadas. |
| Tela sem escolha de panos nem comparação | Usa os panos gravados nos dados de vento (todos, se a lista estiver vazia); escolher os panos externos e comparar o Cp com as tabelas da NBR 6123 ficam para a parte 2. |
| Vista do escoamento em 2D | Mostra só as direções rodadas desde que a tela abriu, em planta ou corte, com setas por face do plano (até 1 500 setas) e o Cp em pontos; sem linhas de corrente, sem vista 3D sobre o modelo e sem escala de cores de Cp com valores. |
| Cp no modelo e linhas de corrente | O Cp de cada triângulo dos panos é o do ponto amostrado mais perto na mesma face, sem interpolar; panos côncavos não são tratados (o leque parte do centro). O mapa só vale para a direção escolhida na tela, some ao fechar e reabrir a tela e não é recalculado se os panos mudarem com ela aberta. As linhas de corrente saem da borda de entrada do corte, numa grade com a média das amostras, e param na edificação; não contornam vórtices nem mostram a esteira em detalhe. |

## Catálogo: seções de concreto (ADR 0060)

| Item | Situação |
| --- | --- |
| Seção bruta | Retangular, circular, T, L, I e vazadas (caixão e tubo) de cantos vivos; caixão com parede única e torção de Bredt pela linha média, aproximada para parede grossa. Sem armadura, homogeneização nem estádios; inércia fissurada e critérios da NBR 6118 ficam para a etapa C1. |
| Caixão celular | Células iguais e almas de espessura única, verticais e igualmente espaçadas; sem balanços de laje, mísulas internas nem almas inclinadas. Torção por Bredt na linha média, aproximada para parede grossa. |
| Mísula por cota | Só a altura cresce, linear, com largura e mesas do vão; mísula de largura (em planta) e circular ficam de fora. A tela da mísula é da Interface (4.6c). |
| Torção de T, L e I | Soma dos retângulos de Saint-Venant, na decomposição de maior rigidez: aproximação usual para seções cheias, sem a contribuição das quinas reentrantes. |

## Catálogo: quantitativos (5.3a)

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Comprimento | Prática | Comprimento deformável da barra, o mesmo do peso próprio: trechos rígidos ficam de fora. Sem perdas nem sobras de corte; as peças de ligação estão em `ConnectionQuantities`. |
| Área de pintura | Prática | Perímetro externo do contorno do catálogo; o interior dos tubos não conta. Nas compostas, as faces encostadas entre as peças contam como pintadas. Seções digitadas e compostas sem o reabridor da Interface ficam sem área de pintura. |
| Concreto | Prática | Volume de concreto bruto; fôrmas e armadura ficam para a frente de Concreto (C5). |
| Ligações | Prática | `ConnectionQuantities.Of(modelo)` (projeto Reacao.Connections, porque as ligações prontas passam pela genérica equivalente) soma chapas e enrijecedores pelo contorno cheio, sem descontar furos nem chanfros dos cantos modificados; solda pela seção perna²/2 do filete com o comprimento gravado no cordão; parafusos e chumbadores em unidades, sem porcas nem arruelas. Ligação que não se lê (barra fora do modelo, perfil sem cotas) fica listada em `Skipped`. A tabela na tela e no MCP é da Interface e da IA. |

## Catálogo: seções compostas

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Parede fina | Prática | Torção, centro de cisalhamento e empenamento das peças que trabalham juntas saem da linha média com cantos vivos (teoria de Vlasov). J das abertas soma o J do catálogo de cada peça (com as concordâncias) e o acréscimo das paredes encostadas; nas fechadas, Bredt pela linha média. Cw = 0 nas seções fechadas. |
| Alveolares | Prática | `Properties` é a seção no centro do furo; J, Cw e o centro de cisalhamento são os da seção cheia. A flexibilidade de Vierendeel e a verificação dos montantes são da frente de Normas (método próprio, sem item na NBR 8800). |
| Laje de concreto | Prática | Seção homogeneizada para momento positivo, interação completa, largura efetiva e n dados pelo usuário. Fissuração no negativo, interação parcial e fase construtiva são da frente de Normas (v0.4). |
| Mísula e altura variável | Prática | O catálogo dá a seção em cada ponto da mísula; a barra de seção variável é do motor (PR #130). |
| Madeira | Prática | Seção bruta. As classes D20 a D60 das folhosas (NBR 7190-1:2022) já dão o material com peso pela densidade a 12 %; a massa linear do perfil no catálogo usa a classe quando a família informa `classe` (perfis do usuário) e 600 kg/m³ sem ela. As coníferas C14 a C50 vêm da Tabela 3 (ensaios de peças estruturais), com a densidade média ρm; as folhosas D18 a D70 dessa tabela não entram, porque os nomes colidem com as D20 a D60 da Tabela 2. A eficiência das peças compostas com espaçadores ou pregadas é da frente de Normas. |
| Verificação de barras de madeira | Prática | `TimberMemberDesigner` (NBR 7190-1:2022, ADR 0202) verifica só seções maciças retangulares e circulares de barra prismática, na área bruta (furos e entalhes das ligações não descontados). Uma classe de carregamento para todas as combinações, pelo critério (padrão longa duração); combinação só com permanentes pede a classe 1 no critério. Sem flecha (k_def), sem compressão normal às fibras nos apoios (6.3.3), sem redução da cortante perto dos apoios (6.4.3), sem entalhes (6.4.4), sem torção (6.4.5), sem peças compostas (6.7, 6.8) e sem ligações. A tela da verificação ainda não chama a madeira (Interface). |
| Presilhas | Prática | Guardadas, mas não entram nas propriedades; a verificação das presilhas e da esbeltez entre elas é da frente de Normas (v0.4). |
| Solda descontínua | Prática | O cordão (trecho, espaçamento e perna) é guardado, mas não entra nas propriedades: as peças trabalham separadas na torção, como na união genérica. Comprimento mínimo, espaçamento máximo e resistência do cordão são da frente de Normas. |
| Segundo perfil | Interface | As disposições que pedem um segundo perfil (por exemplo perfil com outro embaixo) não aparecem na janela de seção. O formato 13 (PR #199) passa a gravar o segundo perfil no `.reacao`; falta a janela oferecê-las. |
| Alumínio | Prática | Séries da Aluminum Association (EUA): não há tabela de fabricante brasileiro na pasta. As disposições compostas valem por formato e já aparecem para as séries de alumínio; ligas, resistências e a verificação do alumínio não existem no catálogo nem em Normas. |
| Eixos principais e βw | Prática | `PrincipalExtremes`, `W1`, `W2` e `BetaW` saem do contorno real (raios discretizados) e do centro de cisalhamento do catálogo; nulos sem contorno ou sem centro de cisalhamento (seções de concreto). O sinal de βw segue o eixo v do catálogo: quem verifica escolhe o lado comprimido. Módulos plásticos nos eixos principais não estão calculados. |
| Eletrossoldados (NBR 15279) | Prática | Séries CE, CVE e VE conferidas com as Tabelas B.1 a B.3 da norma (cancelada). A seção não tem o cordão de solda: a área fica até 0,5 % abaixo da tabela. |
| Z simples Comiaço | Prática | A tabela do fabricante tem uma coluna de enrijecedor (a = 15 mm) e pesos que só fecham com ele; vale o desenho do Z simples (decisão do João), com h e b da tabela e ri = t adotado. A massa calculada não confere com o peso da tabela. |
| Cantoneira enrijecida e cartola inclinada | Sem dados | Formatos prontos no motor, sem série: não há tabela de fabricante brasileiro (buscas em 19/12 e 22/12/2026; a NBR 6355 e os catálogos de terças, como o da Meincol, não têm esses formatos; só aparecem em teses, como corpos de prova). O usuário digita as cotas. |

## Catálogo: componentes de laje (ADR 0132)

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Treliças | Prática | Séries TB (ArcelorMittal, 2013) e TR (Gerdau, TR 08644 a TR 25857), conferidas com o código da designação. A massa é a do fabricante, porque o passo das diagonais e a largura da base não vêm nas tabelas. Não há TR de 30 cm em tabela pública nem no Gibi de Lajes Treliçadas da Gerdau (alturas de 8 a 25 cm). |
| Cubetas | Prática | 18 fôrmas Atex do catálogo de produtos, com nervura e vazio por altura. O entre-eixo vem da designação e confere com o vazio dentro de 4 %, menos na 600U (de 5 a 10 % acima, provavelmente por nervuras transversais), que fica fora da conferência. Na 650, a variante de 21 cm com nervura de 5 cm não entrou. |
| Steel deck | Prática | MF-50 e MF-75 com geometria e as propriedades da chapa do catálogo da Metform (área, inércia, módulo efetivo e centro de gravidade por metro). MBP (site, 22/12/2026): a SD-50 tem massas, área, inércia e módulo, mas não o centro de gravidade nem a geometria (a verificação da Normas pede passo e larguras); a SD-67/900 tem só a geometria do desenho; a SD-75 vem do folder antigo, com largura e espessuras. A SD 73/850 (genérica, sem fabricante) tem só a geometria e as massas. A chapa desenvolvida pela geometria fica 2 % (MF-75) a 8 % (MF-50, mesas com frisos) abaixo da área da tabela. As tabelas de cargas entram pelo usuário (`CapacityTable`). |
| Alveolares | Prática | Painéis TATU e BPM com altura, largura e peso próprio. Só a TATU publica a inércia. Área de concreto e alvéolos ficam de fora. Os pesos da TATU 12 e 16 diferem entre as páginas da fonte (2,10 e 2,45 contra 2,20 e 2,55 kN/m²): ficaram os da tabela geométrica. |
| Vigotas e enchimentos | Prática | Enchimentos genéricos de lajota cerâmica e EPS pelas medidas usuais do Gibi de Lajes Treliçadas (Gerdau): alturas de 7 a 25 cm e três larguras; o EPS entra com 1 m de comprimento. Vigotas de trilho ou protendidas não têm série: o usuário cadastra. |

## Catálogo: conferência das propriedades (22/12/2026)

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| J das cantoneiras | Prática | J da linha média, sem a concordância da raiz: nas cantoneiras AISC fica de 2 % a 10 % abaixo da tabela, mais nas abas finas (L 3 x 2 x 3/16). Falta fórmula fechada para a concordância de cantoneiras e U (roteiro do Catálogo). |
| Inércia mínima das cantoneiras AISC | Prática | Iz pelo contorno com r1 = kdes − t e r2 = 0 fica até 9 % acima da tabela nas abas finas, com A, Ix e Iy dentro de 3 %. As cotas conferem com a base inteira. A diferença vem do raio da ponta, que a AISC não publica. |
| Famílias sem tabela de propriedades no repositório | Prática | Z simples Comiaço, complemento do CYPE (U Midas, Ue ArcelorMittal, Z enrijecido, tubos e cantoneira), T Gerdau (3 de 11 bitolas no teste). Essas famílias são conferidas só pela geometria e pela massa. As tabelas completas estão nos catálogos da pasta do João ou na biblioteca do CYPE. |

## Formato do arquivo (frente Formato)

Linhas da frente Formato, dona do `ModelFile.cs` (roadmap das versões, 0.4). Decisões nas ADRs 0057 e 0058.

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Segundo perfil sem tela | Interface | O formato 13 grava o segundo perfil e reabre a composta com ele, mas a janela de seção ainda não oferece a escolha (4.7c). |
| Segundo perfil pela designação | Prática | O segundo perfil é achado pela designação nos catálogos e nos perfis do usuário, sem o nome do catálogo, como o perfil-base. Se ele sumir, a composta não reabre na janela; a seção gravada continua valendo. |
| Critérios de concreto e madeira sem campos na tela | Interface | A Configuração lista, duplica e exclui os critérios de aço, de concreto (aba Concreto, moldado no local e pré-moldado) e de madeira (aba Madeira, no fim da lista), e liga pelo tipo as barras sem critério de cada material. Os campos próprios do concreto (`ConcreteCriteriaFields`: agressividade, cobrimento, controle rigoroso) e da madeira ainda não aparecem na janela Tipo de barra, que mostra os campos do aço; material sem tipo (como os dos exemplos) não entra no "ligar pelo tipo". |
| Dimensionamento lê a barra, não o critério | Prática | A NBR 8800 ainda lê `Member.Design`, não `StructuralModel.EffectiveDesign` (4.2b, Normas). Nos arquivos migrados dá o mesmo, porque a barra guarda o projeto inteiro; numa barra nova que só herda do critério, não. |
| Critérios só para o aço na migração | Prática | A migração do 13 liga só as barras de aço. Concreto, madeira e material sem tipo ficam sem critério até a frente de Concreto (C1) e as demais definirem os seus. |
| Opções da norma sem conferência | Prática | As `options` do critério e da barra são gravadas como texto; o formato não confere chave nem valor. Quem confere é a norma que as lê. |
| Pisos sem tela gravada | Interface | O formato 15 grava o uso de cada piso da redução, mas a tela da redução ainda guarda os usos só na memória (4.1c). |
| Assistente de vento: panos, V0 e avisos | Interface | O assistente de vento (5.1d, aba Cargas › Vento NBR 6123) grava os dados e gera os casos sobre todos os panos do modelo; escolher só alguns panos (`wind.panels`) ainda é pelo arquivo. O clique no mapa preenche o V0 pelas isopletas digitalizadas (`Nbr6123.BasicSpeedAt`, precisão de cerca de 0,2°), só na edição de 2023; na de 1988 o V0 continua digitado. S1 calculado só no ponto B do talude (entre A e B, digitar). Cpi pronto só para duas faces opostas ou quatro faces permeáveis; abertura dominante é digitada. Os avisos do gerador saem só em português. |
| Pisos que sumiram | Prática | O uso de um piso cuja cota não existe mais no modelo continua gravado em `loadReductionFloors`; quem decide mostrá-lo ou não é a tela da redução. |
| Parede e cor gravadas, sem tela | Interface | O formato 17 grava a parede (placa vertical) e a cor do caso. A ferramenta Parede (7.1d) já lança a parede retangular pela linha de base e altura; parede com contorno qualquer (oitão, aberturas), edição do contorno de uma placa já lançada e a escolha da cor na tela ainda não existem. |
| Imperfeição gravada, tela na sessão | Interface | O formato 16 grava a imperfeição geométrica, mas a tela da estabilidade ainda guarda a escolha só na sessão até a Interface B ligá-la ao documento. |
| Espectro por fórmula vira tabela | Prática | Um espectro por fórmula é gravado por pontos (0 a 4 s, a cada 0,02 s), sem os períodos de canto da norma; ao abrir, vale o tabelado até a Normas refazer o espectro pelos parâmetros de `source`. |
| Peso próprio por material | Decisão | Os casos derivados do peso próprio de cada material (ADR 0049) não estão no formato: esperam a decisão do filtro de material no motor. |
| Arquivo novo em programa antigo | Prática | O programa da v0.3 recusa os formatos 13 a 33 ("versão mais nova"); não há gravação no formato anterior. |

## IA/MCP

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Seleção pela diferença | Interface | O painel de propostas não seleciona na vista os elementos citados na diferença (issue #89, opcional). |
| Console de scripts | Prática | Não há console de scripts dentro do aplicativo; os scripts rodam fora, pelo cliente Python. |
| Pacotes publicados | Sem dados | O cliente Python instala do repositório com pip. Publicar no PyPI (e a API em C# no NuGet) depende de conta e token do João e de a API estabilizar (ADR 0094; roteiro 10.5). |
| Análise antes de aprovar na tela | Interface | A comparação de deslocamento, esforços e reação existe só para o assistente; a tela de propostas ainda não a mostra. |
| Vista da seleção | Prática | Vistas guardadas (formato 9, ADR 0039): a vista 3D da seleção guarda só os elementos escolhidos; os criados depois não entram nela ao reabrir o arquivo. |
| Registro como texto | Prática | O registro gravado (formato 8) guarda a diferença como texto da tela (alvo, antes, depois), não as operações: serve para auditoria, não para refazer a proposta. |
| Registro sem recusadas | Por decisão | Propostas recusadas, desatualizadas ou desfeitas antes de salvar ficam fora do arquivo (ADR 0092, revisão de 08/12): o registro mostra o que mudou no modelo salvo, e o arquivo pode ser compartilhado; elas ficam no registro da sessão. |
| Validação pública parcial | Prática | O pacote `tests/Reacao.Benchmarks` (roteiro 10.3) cobre 10 casos estáticos, modais e de flambagem de barras; os demais casos de `docs/benchmarks.md` (cascas, sólidos, não linear) seguem só nos testes do motor, e a linha do OpenSees só aparece onde ele está instalado. |
| Instaladores sem assinatura digital | Sem dados | O Windows (SmartScreen) e o macOS (Gatekeeper) avisam na primeira abertura; tirar o aviso exige certificado pago em nome do João (roteiro 10.4). |
| Duplo clique abre outra janela | Prática | No Windows, o duplo clique num `.reacao` com o programa já aberto abre uma segunda janela do Reação, sem reaproveitar a primeira; no macOS o arquivo abre na janela que já existe. |
| Instaladores: sem Linux e sem Windows ARM | Prática | Só há instalador para Windows x64 e macOS; no Linux o programa roda pelo código. |
| Texto e voz | Inerente | Dependem do cliente de IA (ADR 0093): a transcrição é a dele, e as regras mandadas ao cliente orientam, mas não garantem; a garantia é a aprovação na tela. |
| Croqui e foto | Inerente | Quem lê é o cliente de IA (ADR 0095), só com cotas escritas e confirmadas; o servidor lê só desenhos que estejam como máscara do modelo (DWG, DXF e PDF vetorial). |
| Escala do PDF | Prática | A escala do PDF vetorial vem da calibração feita pelo usuário na máscara. |
| Camada dentro de XObject | Prática | As camadas do CAD gravadas no PDF viram camadas da máscara, e o resto fica na camada da página; uma camada dentro de XObject ainda não é separada. |
| Contornos que encostam | Prática | Contornos fechados (pilares, furos, círculos) saem com centro e medidas só quando isolados: um contorno que encosta em outra linha da mesma camada fica de fora. |
| CSV do modelo: só o fio | Por decisão | O CSV (6.3, ADR 0151) leva materiais, seções pelas propriedades, nós, barras (tipo e rotação), apoios com molas e cargas. Ficam fora liberações, excentricidades, mísulas, eixos de apoio, critérios, cascas, placas, panos, combinações e o tipo do material; o .reacao guarda tudo. |
| CSV: seção sem catálogo | Prática | A seção volta pelas propriedades e perde a referência ao catálogo, a não ser que quem lê passe a seção pelo nome. |
| CSV: caso sem carga | Prática | Caso de carga sem nenhuma carga não aparece no CSV; as cargas de casca pontual e de borda, de sólido, de placa e de pano ficam fora e são contadas numa linha de comentário. |
| CSV: só leitura de modelo novo | Interface | `ModelCsv.Read` monta um modelo novo, e a proposta `importar_csv` do assistente só entra num modelo sem nós nem casos; juntar a um modelo aberto e os menus Importar/Exportar ficam para a Interface. |
| DXF do modelo: só o fio | Por decisão | O DXF (6.2, ADR 0152) leva só as barras como linhas, com a seção na camada; apoios, cargas, liberações e propriedades ficam fora. |
| DXF: material único e arco no plano XY | Prática | Todas as barras importadas recebem um material só; ARC e arcos de polilinha viram barras retas de até 15° só no plano XY (arco em outro plano é pulado, com aviso). |
| DXF: só modelo novo | Interface | `DxfModel.Import` monta um modelo novo; juntar a um modelo aberto e os menus Importar/Exportar ficam para a Interface. |

## Concreto: NBR 6118 (frente de concreto, ADR 0130)

Já feito (C1, parte 1): agressividade, classe mínima, água/cimento, cobrimento nominal, γc e γs e o diagrama de cálculo do concreto em `Reacao.Codes/Concrete`, sem ligação com a tela nem com o arquivo.

| Item | Situação |
| --- | --- |
| Dados não conferidos com o texto | A NBR 6118:2023 não estava na pasta; o arquivo `nbr6118-2023.json` está `pendente` (Tabelas 6.1, 7.1, 7.2 e 12.1 lançadas pela edição de 2014). |
| Retângulo equivalente de 2023 | αc = 0,85·ηc e λ = 0,8 − (fck − 50)/400 acima de C50 tirados de resumo de terceiros; conferir no item 17.2.2 de 2023. |
| Nota da Tabela 7.2 | O cobrimento menor nas faces superiores com revestimento seco não foi lançado. |
