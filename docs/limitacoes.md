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

## Pendências

Nenhuma aberta. As da revisão anterior foram resolvidas ou explicadas (ver "Resolvidas recentemente").

## Lista de pesquisa — médios

| Item | Limite |
|---|---|
| Elemento de fibras em forças restrito | Só cargas nos nós e cortante elástico; vale na análise de fibras com deslocamentos pequenos (a de grandes deslocamentos continua com o elemento em deslocamentos). A rótula física exige um elemento por barra. |
| Pushover sem carga constante (estudo com o OpenSees, gap 2) | A análise com fibras e a de rótulas aplicam um só padrão de carga multiplicado pelo fator; falta a gravidade constante antes do empurrão com controle de deslocamento. Proposta: carga inicial constante, como a `initialLoad` da análise no tempo com ligações. |
| Solver linear em modelos 3D grandes (estudo com o OpenSees, gap 3) | Cholesky em perfil com Cuthill–McKee: 1,4 a 2,1 vezes mais lento que o UMFPACK nas grelhas 3D; 89 s em 86 700 gl. Proposta: Cholesky esparso supernodal com AMD ou dissecção aninhada (ADR com número combinado com o consolidador). |
| Tolerância abaixo do arredondamento (estudo com o OpenSees, gap 4) | Em grandes deslocamentos com malha fina e tolerância 10⁻¹² o resíduo estaciona e a mensagem manda aumentar os passos; deveria apontar a tolerância. |
| Pico do esmagamento com descarga ambígua | Num prisma longo com entalhe raso, o resto da peça está na parábola quando a faixa passa do pico; se a rigidez de carga e a de descarga dão sinais opostos ao conjunto, o Newton não escolhe a descarga e a análise para (o teste usa entalhe de 20%). Faltaria controle por comprimento de arco ou escolha da descarga. |

## Lista de pesquisa — pesados

| Item | Limite |
|---|---|
| Sólidos de forma qualquer | A malha automática só faz blocos de seis faces (falta gerador de tetraedros; TetGen com licença a confirmar). |
| Interação tração–compressão e confinamento no concreto dos sólidos | A compressão de cada eixo não perde resistência com a fissura transversal (amolecimento de Vecchio e Collins) nem ganha com a compressão lateral (confinamento); o esmagamento só existe na fissura girante. |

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
- Flambagem e vibração com partes de um só sentido são lineares em torno do estado do caso informado.
- X de tirantes só de tração com as duas diagonais frouxas (só carga vertical): a 1ª ordem resolve, mas a 2ª ordem, a flambagem e a modal acusam perda de rigidez na direção do contraventamento, a menos que as duas diagonais sejam declaradas como par de contraventamento (`StructuralModel.AddBracingPair`): aí ficam ativas com metade da rigidez axial quando as duas comprimem, e aparecem com uma compressão pequena. Os pares ainda não são gravados no arquivo nem têm tela.
- A barra de um só sentido frouxa aparece com esforços nulos; a carga sobre ela (peso próprio) vai para os nós das pontas.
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
- **Pórticos SMF do OpenSees:** só a parte elástica (78 modos de 10 pórticos, ver benchmarks.md). Pushover e análise no
  tempo exigem a mola IMK com degradação (Ibarra–Medina–Krawinkler) e a do painel, que o motor não tem (escopo
  congelado).
- **Gu e Huang (A Practical Guide to OpenSees):** seções 4.3 e 4.4 (fibras com Concrete01 sob sismo) não entram: o
  motor não faz análise no tempo com fibras e não tem a lei Concrete01 (Kent–Park sem tração). Ver benchmarks.md.
- **FM-2D (Elkady):** os modelos saem de um gerador em MATLAB (ou do aplicativo web); falta exportar os .tcl dos
  exemplos CBF, EBF e de concreto para comparar como nos SMF.
- **Ziemian e Ziemian (2021):** pórticos de aço para 2ª ordem; só o Frame 13 está completo no artigo, os demais
  dependem dos dados do Mendeley.

## Resolvidas recentemente

| Item | Resolução |
|---|---|
| Mísula e altura variável por trechos exigiam dividir a viga em várias barras (pedido do consolidador, 08/12, ADR 00192) | `Member.SectionStations`: seções em pontos intermediários da barra, com a variação da seção variável em cada trecho; a rigidez, os momentos de engastamento e a flecha são integrados parando em cada seção. Balanço com mísula no engaste confere com a solução fechada em 10⁻⁹, e a viga com mísulas numa barra só dá o mesmo que em três barras. Sem seções intermediárias, nada muda. Limites: o arquivo ainda não grava (Normas) e não há tela (Interface); sem degrau; recusada em grandes deslocamentos, flambagem lateral, fibras e na ponte OpenSees; massa e rigidez geométrica de uma barra só. |
| Flambagem, 2ª ordem e modal sem rigidez lateral com o X de tirantes todo frouxo (issue #101, item 2) | Pares de contraventamento (`StructuralModel.BracingPairs`): com as duas barras do par no sentido proibido, ficam ativas com metade da rigidez axial; observação `PARES_COM_MEIA_RIGIDEZ`. Sem par, nada muda. Quadro de pilares biarticulados só com gravidade: P_cr = k·h/2, com k a rigidez lateral de uma diagonal. Falta o formato (Normas) e a tela (Interface). |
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

## Interface (v0.2, frente de interface)

Estado da interface; os itens saem daqui conforme o roteiro avança (seção Interface da v0.2).

| Item | Situação |
| --- | --- |
| Modelo de análise no Calcular (ADR 0031) | O Calcular e a ponte OpenSees passam pelo `AnalysisModel` (panos, disposição considerada, placas-objeto). Barras divididas só no cálculo, pela malha das lajes, mostram os resultados lidos pelos trechos (ADR 0036). As cargas nocionais da frente de Normas ainda usam o modelo do usuário. |
| Reações na envoltória | A seta mostra só o máximo de cada componente; o mínimo (arrancamento, por exemplo) fica na sonda do nó em cada combinação. |
| Deformada com temperatura variando ao longo do eixo | Os nós estão certos; dentro da barra o deslocamento axial é interpolado como se a variação fosse uniforme. |
| Máximo de diagrama sob carga distribuída parcial | O vértice da parábola entre duas seções da malha de L/20 pode ficar até 0,25 % abaixo (q·L²/3200); `AnalysisResult.Extremes` do motor refina, a tela ainda não usa. |
| Windows e macOS sem teste | A janela foi testada no Linux, em headless (Skia) e numa tela virtual (X11). As vistas desenham em Skia, que o Avalonia acelera na placa de vídeo quando pode; o João testa no Windows. |
| Desenho só em Skia | As vistas usam o pintor (faces ordenadas da mais distante para a mais próxima), sem buffer de profundidade. Basta para modelos de algumas centenas de barras; em modelos grandes ou com faces que se cruzam pode haver sobreposição errada e lentidão. O OpenGL (ADR 0020, decisão 2) entra quando isso pesar. |
| Perfis na tela | O desenho usa o contorno real do catálogo (raios, mesas inclinadas, furos), em pé ou deitado conforme a seção gravada (ADR 0032). Seções digitadas fora do catálogo aparecem só como linha; perfis do usuário sem contorno no catálogo usam o desenho simplificado pelas cotas. O contorno é o da seção bruta: a disposição da seção (ponto de inserção, deslocamentos) ainda não muda o desenho. |
| Clique nas barras pelo eixo | O clique e a pré-seleção acham a barra pela distância ao eixo na tela (6 pixels), não pela face do perfil; a janela e a cruzada também usam o eixo. |
| Seleção | Nós, barras e panos de carga (estes por clique ou pelo painel Projeto; a janela não os pega). Apoios, cascas, sólidos e cargas não são selecionáveis: cascas saem com os nós delas. A seleção não vai para o desfazer: desfazer volta o modelo, não a seleção. |
| Snap | Atrai a nós, ao meio das barras, aos cruzamentos dos eixos e à grade do plano da vista; o ortogonal vale também em Z. Interseções de barras, perpendicular e extremidades de excentricidade ainda não. Nós criados pelo clique ficam no plano da vista (na 3D, o plano horizontal na cota mais baixa do modelo). |
| Ferramentas de edição (item 5) | Matriz só linear (sem polar nem retangular). Espelhar não ajusta o ângulo de giro do perfil nem as excentricidades. Mover não funde um nó que caia sobre outro. As cópias levam as cargas nodais e as de barra do mesmo caso, mas não as de cascas e sólidos. Medir mostra o resultado na barra de status; a cota não fica no desenho. |
| Cargas pela tela | A tela lança carga nodal com forças e momentos, deslocamento prescrito em apoio e, em barra, uniforme, trapezoidal, pontual, momento, temperatura uniforme e alongamento. Faltam o gradiente de temperatura e o momento distribuído (só pela tabela); em cascas, só a pressão. Momentos nodais, recalques, temperatura e alongamento não são desenhados na vista; aparecem nas cargas da seleção e nas tabelas. Nas tabelas, cargas nodais e uniformes em barra são editáveis; as outras aparecem só para leitura e podem ser apagadas. |
| Seção e material | A ferramenta Barra oferece as seções em uso, alguns perfis comuns e os perfis do usuário; o catálogo inteiro, com a aba de concreto, se escolhe no inspetor ("…" ao lado da seção). O perfil escolhido pela tela entra sempre em pé (o desenho já gira o deitado que vier do arquivo). Seções digitadas e materiais fora da lista (aços e concretos usuais) ainda não têm editor. |
| Tabelas | A edição é célula a célula, sem colar do Excel nem preencher em sequência. As tabelas mostram tudo, sem filtro pelo que está na vista. Os casos não editam ocorrência, grupos nem imperfeições (dados da frente de Normas); as combinações geradas, quando editadas à mão, passam a ser do usuário. |
| Análise pela interface | Só a análise estática linear: os casos e as combinações por superposição (as combinações resolvem os casos de novo, sem aproveitar o cálculo dos casos) e a envoltória das combinações. Modal, flambagem, P-Delta e casos não lineares existem no núcleo, mas ainda não têm botão. O cálculo pode ser cancelado entre um caso e outro, não no meio de um caso (issue #16). |
| Resultados na tela | Não há mapas de cascas e sólidos, tabelas de resultados nem exportação (comandos "Mapas", "Tabelas" e "Exportar" da aba Resultados). Os diagramas aparecem em todas as barras de uma vez, com um rótulo por barra no maior valor (≥ 5 % do maior do modelo); a sonda mostra o valor em qualquer ponto, e o deslocamento |u| também na deformada. A deformada pode ser colorida por |u|, mas só nas barras; a escala vai de zero ao maior valor do estado mostrado e não se fixa à mão. As escalas da deformada e dos diagramas são automáticas (a deformada tem ajuste); a envoltória não tem deformada, nem cores, nem sonda de deslocamento. Os resultados não são gravados no `.reacao`. Na barra de resultados, uma combinação do usuário só entra em ELU ou ELS se o nome começar por "ELU" ou "ELS"; senão fica em "Combinações do usuário". |
| Motores pela interface (issue #46) | O motor oficial é do projeto (formato 5); o caminho do Python fica nas preferências da máquina. Os modos OpenSees e Comparação pedem só a análise estática linear dos casos e das combinações (a combinação vai como um caso com as cargas somadas); modal, P-Delta e flambagem pela ponte esperam os botões dessas análises. O OpenSees roda tudo de uma vez: o andamento mostra só "Calculando no OpenSees" e o cancelamento mata o processo. A tela não mostra a saída do processo nem o script gerado. O executável Tcl só informa a versão (ADR 0080, decisão 14). Testado com o OpenSeesPy 3.8.0 no Linux: o galpão de exemplo coincide nos dois motores (maior diferença relativa 3·10⁻¹³). |
| Unidades de exibição | Convertem resultados, sondas, extremos, rótulos das cargas e a barra de status. As caixas de entrada (coordenadas, cargas, inspetor, tabelas) continuam em kN e m. É preferência do usuário, não do projeto. |
| Carga em barra visual | A prévia desenha as setas sempre para baixo (o sentido aparece no texto e nos botões de direção). Gradiente de temperatura e momento distribuído só pela tabela de cargas. Posições absolutas valem só para as barras em que cabem (as outras são puladas). |
| Casos de carga | A cor do caso vem da ordem na lista (dez cores, depois repete). |
| Panos de carga | A seleção por janela não pega panos (clique ou painel Projeto). Carga em kN/m², sem unidade de exibição. O perfil desenhado nas barras usa 25 pontos por barra (o Calcular usa a distribuição completa). |
| Lajes | A ferramenta Laje cria a laje como objeto (formato 7) e a malha só existe no cálculo (ADR 0036). O cálculo malha com triângulos mesmo em laje retangular (pedido de quadriláteros à frente do Motor, issue #98). Ainda não há: mover vértices nem abrir furos pela tela (apague e desenhe de novo), mover ou copiar lajes com a seleção, mapa de cores de esforços e deslocamentos na laje. Cascas de arquivos antigos aparecem como faces planas; sólidos não são desenhados. |
| Tipo de barra e Verificar | Os quatro tipos prontos cobrem pórtico, treliça, contraventamento e escora; pórtico só tração fica pelo inspetor. Flambagem, flambagem lateral, flecha limite, "considerar no cálculo" e disposição ficam na janela Tipo de barra (ADR 0030); os grupos de flecha ainda não têm tela. A lista de verificações do Verificar ainda é a da interface, sobre os códigos do núcleo; o Motor já publicou a oficial (#70), que a tela ainda não usa. |
| Tirantes e contraventamento (ADR 0037) | Com barra só de tração, cada combinação é resolvida como caso único (mais lenta que somar). O motor ainda acusa mecanismo quando as diagonais afrouxam numa direção sem carga e ignora o esticador ao desligar a barra (issue #102); por isso o exemplo mantém as diagonais antigas. Pano de vento na parede carrega as diagonais no plano dele (issue #101). Esbeltez de tirante e diagonal e contenções do 4.11 ainda não são verificadas (issue #100). A ferramenta não liga as diagonais no cruzamento. |
| Camadas | A seleção da tela pega nós e barras; cascas entram em camadas só pelo arquivo. A cor vem de uma paleta de dez; outra cor só pelo arquivo. Mostrar e esconder fica gravado no projeto (é dado do formato 6) e conta como edição. A cor por camada vale para as barras; nós, apoios e cascas ficam com as cores do tema. |
| Eixos e níveis | O gerador cria eixos ortogonais (paralelos a X e a Y); eixos inclinados só pelo arquivo. Gerar na tela de eixos troca todos os eixos; na de níveis, todos os níveis (com desfazer). Os eixos são desenhados na cota da planta ou na mais baixa do modelo. |
| Configuração | Aço e concreto mostram só os materiais do catálogo e o que está previsto; as opções de verificação chegam com a NBR 8800 (v0.4) e a frente de concreto (vC1). O balão "?" usa textos da interface até a frente de Normas mandar a ajuda de cada opção com o item da norma. A opção "Material da estrutura" continua no projeto até a frente de Normas decidir. |
| Apoios | A ferramenta tem engaste, rótula, apoio móvel e o personalizado por grau de liberdade, com molas, em eixos globais; apoio inclinado só pelo arquivo. Molas em direções fixas são ignoradas. |
| Perfis do usuário | O cadastro pela tela cobre 18 formatos; o trilho (13 cotas) e as variantes Z45 e de abas desiguais do Z só por arquivo escrito à mão. O enrijecedor do Z entra a 90°. Os perfis são do usuário e da máquina: o modelo guarda as propriedades da seção, então abre em outra máquina, mas lá a barra fica sem o desenho em perfil real e o perfil não aparece na escolha de seção até o arquivo `perfis-usuario.json` ser copiado. Só aço (densidade 7850 kg/m³ na massa por metro); madeira, alumínio e concreto esperam os formatos deles no catálogo. Excluir um perfil não muda os modelos que já o usam. |
| Critérios do projeto | Os dados gerais ficam no núcleo (`StructuralModel.Project`, formato 4, ADR 0047); arquivos gravados com o bloco provisório "projeto" da ADR 0021 são migrados na leitura. Só a norma de ações (NBR 8681:2025) tem critérios na tela; aço, vento, formados a frio e sismo aparecem como previstos. As equações são as expressões gerais das combinações, sem editor; os grupos de cargas e as imperfeições ainda não têm tela. |
| Câmera e abas | A câmera e as abas abertas que não foram salvas voltam ao padrão a cada abertura. As vistas salvas (formato 9, ADR 0039) abrem sozinhas com o arquivo, com plano, câmera e profundidade; as abas do projeto anterior fecham. Ainda não há plano por duas linhas como no CYPE. Planta ou elevação de "todos os planos" não tem profundidade. As marcas dos cortes (planta e 3D) ainda não se arrastam como no Revit: para mover, apague e lance de novo, ou use "Inverter sentido" e a profundidade. |
| Máscara DWG (ADR 0038) | O `.reacao` guarda o caminho do desenho, não o desenho: levado para outro computador, ponha o DWG na pasta do projeto. Do texto, só o conteúdo (sem fonte, largura nem formatação do texto múltiplo); da hachura, só o contorno (sem padrão nem preenchimento); tipo de linha (tracejado) e espessura não aparecem; elipse e spline (soltas ou no contorno de hachura) ficam de fora. Só em planta (nível); não há máscara em elevação ou corte. Desenhos muito grandes (centenas de milhares de linhas) ainda pesam no zoom afastado, quando tudo cai na tela. |
| Layout dos painéis não é gravado | Tema, idioma e "Recursos futuros" ficam nas preferências do usuário; a posição dos painéis volta ao padrão a cada abertura. |
| Atalhos de teclado | Valem Ctrl+K, Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S, Ctrl+Z, Ctrl+Y, Ctrl+Shift+F (enquadrar), P na vista 3D (perspectiva), Ctrl+A, Esc, Delete, F3 (snap), F7 (grade) e F8 (ortogonal). As ferramentas não têm atalho próprio. |
| Diálogos de arquivo | Abrir e Salvar como usam os seletores do sistema; foram testados só com dublês; falta conferir no Windows, no Linux e no macOS. Sem lista de arquivos recentes nem salvamento automático. |
| Barra de título própria | A área de título é do Reação e os botões da janela são do sistema; no Linux o resultado depende do gerenciador de janelas. O título que as decorações do Avalonia 12 desenhavam por cima do logotipo no Windows é escondido por estilo (ADR 0033); a janela sem tela não estende a área do cliente, então a correção só é conferida no Windows. |
| Liberações | Janela por grau de liberdade (rígido, livre ou mola) nas barras selecionadas. A vista mostra o símbolo da ligação só como rígida, rotulada ou semirrígida (flexão); liberações de força normal, cortante ou torção não têm símbolo próprio. A ponte OpenSees bloqueia as liberações que não são de flexão. |
| Barra de status | Memória em uso do processo inteiro, a cada 2 s. Tema e idioma só na aba Arquivo. |
| Cargas do pano | Direção global (X, Y ou Z) com o sinal; a direção normal a um pano inclinado não existe no núcleo. A lista e o "acrescentar" aparecem com um pano selecionado; com vários, só a carga no caso ativo. |
| Atrações | Nó, cruzamento de eixos, interseção de barras, meio, perpendicular a partir do ponto anterior, ponto mais próximo sobre a barra e grade. Sem tangente, extensão nem centro; o ponto mais próximo vem da tela e escorrega um pouco em perspectiva. |
| Barras cortadas pelo plano | Nas vistas de um plano só, a barra que o atravessa aparece com o contorno da seção no corte; sem perfis na tela (botão Perfis), só o nó. Barra paralela ao plano e fora dele continua só como fantasma. |

## Normas, critérios e cargas (v0.2)

Linhas da frente de normas (ADR 0015). Decisões nas ADRs 0040 a 0050.

| Item | Tipo | Limite |
|---|---|---|
| Pontes rolantes | Prática | O Anexo C dá as forças e os fatores de atuação conjunta; montar as posições das pontes e as envoltórias das situações da Tabela C.2 continua com o usuário. A força de impacto no para-choque vem do fabricante. |
| NBR 6120: dados só para consulta | Prática | Nenhuma carga da norma entra no modelo sozinha: a interface mostra o valor e o usuário cria a carga. Cargas de veículos, empilhadeiras e helicópteros não viram trem-tipo móvel; a posição mais desfavorável é do usuário. |
| Redução de cargas variáveis | Prática | Os multiplicadores αn saem por pavimento (6.12, Figuras 12 a 14), mas ainda não são aplicados aos esforços dos pilares e fundações; isso fica para o dimensionamento, que separa os esforços por elemento. |
| NBR 8681:2003 | Prática | Só a edição de 2025 está cadastrada; a de 2003 não tem texto disponível para conferência. |
| Permanentes favoráveis | Prática | O padrão é em bloco (todas favoráveis ou todas desfavoráveis); a opção `por-acao` gera cada permanente favorável ou não, até 10 ações permanentes independentes. |
| Imperfeição em todas as combinações últimas | Prática | A regra de quando a imperfeição dispensa ou substitui outra força lateral é das normas de dimensionamento (v0.4 e frente de concreto); o valor da inclinação é dado de entrada. |
| CSV de cargas | Prática | Cargas em sólidos e cargas em pontos ou lados de casca não entram pela tabela. |
| Fadiga e equilíbrio (NBR 8681) | Prática | A Tabela 7 (ψ1,fad e ciclos) está como dado, sem combinação de fadiga; a verificação é das normas de material. No equilíbrio (5.1.7), a variável estabilizante obrigatória com γqs = 1,0 fica com o usuário. |
| Peso próprio de modelo misto | Média | O peso próprio é um caso só: com aço e concreto no mesmo modelo, vale o maior γg (1,35 em vez de 1,25 no aço), a favor da segurança. Para coeficientes separados, lance o peso de cada material num caso permanente próprio. Resolver de vez pede peso próprio por material no motor (ADR 0049). O catálogo já preenche o tipo (aço; concreto moldado no local ou pré-moldado, PR #68). |
| Ajuda das normas | Prática | Só a NBR 8681 tem textos de ajuda; a NBR 6120 é consulta e não tem opções. Os textos são redação própria e o teste confere presença e item, não o conteúdo. |
| Pano de carga | Prática | A distribuição é por grade (200 divisões no maior lado). A força total é exata, mas o diagrama nas barras sai em degraus do tamanho da célula, com pico até cerca de 2% diferente das linhas a 45°. Em duas direções, cada ponto vai para a barra mais próxima (bissetrizes), sem a regra de 60° da NBR 6118 entre lado engastado e apoiado. Em uma direção, cada faixa vai para a barra mais próxima ao longo do vão. Só barras no plano do pano recebem carga. |
| Placas no modelo de análise | Média | A malha é refeita a cada cálculo, então os números dos elementos podem mudar; leia os resultados pela placa (`AnalysisModel.PlateShells`). Barras de treliça, de seção variável ou com empenamento impedido sob a placa não são divididas e ficam soltas da malha no meio do vão, com observação. Placas vizinhas só ficam ligadas nó a nó com o mesmo tamanho de malha. |
| Configurações de análise | Prática | O motor já aceita o máximo de iterações do P-Delta (`maxIterations`, padrão 50) e a discretização das barras (`PanelMesher.SubdivideMembers`: divisões iguais por barra de pórtico; treliça, seção variável e empenamento restringido ficam inteiros), mas os dois ainda não estão no formato 7 nem na tela. Os resultados da barra dividida saem por trecho: quem divide (o modelo de análise) precisa mapear de volta para a barra original. A flambagem por combinação usa o caso único equivalente da combinação. |
| Disposição da seção | Prática | O catálogo preenche `Section.Bounds` pelo retângulo envolvente do contorno, sem raios de laminação ou de dobra. Seções digitadas fora do catálogo não têm `Bounds`, e o modelo de análise recusa nelas a disposição considerada no cálculo. O giro do perfil deitado (x da seção no z local, y da seção no −y local) foi escolhido pelo catálogo; ADR 0046 não fixa o sentido. |
| NBR 8800: esbeltez e contenções | Prática | Na cantoneira, o raio mínimo principal precisa vir do catálogo (`SectionProperties.Rmin`). Sem ele, a esbeltez usa o menor raio dos eixos locais, que fica do lado contra a segurança. A força resistente da diagonal como contenção é dado de entrada até a v0.4. A contenção de torção de vigas (4.11.3.6 a 4.11.3.8) e o comprimento Lq (4.11.2.4 e 4.11.3.5) ainda não entram (ADR 0051). |

## Ponte OpenSees (v0.2)

Estado da ponte com o OpenSees (`Reacao.OpenSees`, ADR 0017, 0080 e 0081). O que está na coluna "bloqueia" faz o modo OpenSees recusar o modelo com a lista do que faltou; nada é aproximado em silêncio. Tabela completa em [opensees/correspondencia.md](opensees/correspondencia.md).

| Item | Situação |
| --- | --- |
| Cascas | Quadrilátero isotrópico exportado como `ASDShellQ4`. Não é o mesmo elemento: em malha distorcida, 10⁻⁴ nos deslocamentos e períodos e até 2% na divisão da reação entre os nós de um engaste (catálogo, "casca"). Bloqueiam: triângulo, placa fina, ortotrópico, espessuras ou fatores separados, massa consistente, base elástica, temperatura e cargas concentrada e de borda. |
| Sólidos | Tetraedro de 4 nós igual em todos os algarismos. Bloqueiam: tetraedro de 10 nós (o do OpenSees 3.8 difere 1,5% e não aceita massa), hexaedro, temperatura, restrição, apoio inclinado ou momento em nó só de sólidos. |
| Flambagem linear | K e K + Kg extraídos do OpenSees e autovalores no Reação. A Kg do OpenSees só tem o P-Δ da corda: com um elemento por pilar a carga crítica dele sai 21,6% acima (catálogo, "flambagem"); divida os pilares. Matriz densa, até 3000 equações. Com cascas ou sólidos bloqueia. |
| Demais análises | Só estática linear, P-Delta, modal e flambagem passam pela ponte. Espectro, histórico no tempo, grandes deslocamentos, fibras, etapas e cargas móveis ficam só no Reação. |
| Cargas de barra | Passam: uniforme (com projetada), uniforme em trecho, concentrada e peso próprio. Bloqueiam: trapezoidal e triangular, momentos na barra, temperatura e variação de comprimento imposta. |
| Rótula com carga concentrada ou parcial | Exportada com nó duplicado e `equalDOF` (o OpenSees 3.8 não libera os momentos de engastamento dessas cargas). Barra fora dos eixos globais com rótula num eixo só bloqueia. |
| Cortante ou ligação semirrígida com carga concentrada ou parcial | Bloqueia. A barra de Timoshenko do OpenSeesPy 3.8 ignora a concentrada e o elemento formulado em forças não as integra com exatidão. A carga uniforme na barra inteira passa. |
| Liberação ou mola de força normal, cortante ou torção; rótula e mola na mesma barra | Bloqueia. |
| Seção variável, base elástica, empenamento impedido | Bloqueia. |
| Barra de um só sentido | Treliça só de tração ou só de compressão exportada como material bilinear (`Truss`), com a carga uniforme e o peso próprio levados aos nós e as forças de engastamento devolvidas às pontas. Na 2ª ordem passa o tirante (só tração), sem a rigidez geométrica do próprio tirante (catálogo, "tirante-segunda-ordem"; galpão de exemplo: 2,2·10⁻³ × 1,3·10⁻³ com treliça comum); a escora (só compressão) em 2ª ordem, a modal e a flambagem com barras de um só sentido, a carga concentrada ou em trecho no tirante e a barra de pórtico de um só sentido bloqueiam. |
| Apoio inclinado | Molas de penalidade (10¹⁰ × a maior rigidez de referência) nos eixos do apoio; reação recalculada pelo equilíbrio. Desvio da ordem de 10⁻¹⁰, com aviso. |
| Restrições | Um nó dependente só pode ter uma restrição, e não há restrição encadeada (limite do tratamento por transformação do OpenSees). |
| Rotações sem rigidez | O script trava as do nó só com treliças e, no plano, as do nó em que todas as barras chegam rotuladas. Direção inclinada sem rigidez, que o Reação trava, faz a análise do OpenSees falhar com diagnóstico. |
| Massa consistente | Só em barra contínua sem trecho rígido. A inércia de torção da barra é diferente no OpenSees (constante J no lugar do momento polar): em perfil aberto os modos de torção das barras não coincidem (catálogo, "massa"). |
| Esforços ao longo da barra | A comparação cobre os esforços nas pontas. Diagramas do OpenSees pedem um tipo público de resultados no motor (issue). |
| Executável do OpenSees (Tcl) | Os modelos rodam pelo Tcl, com o mesmo script em outra linguagem. Testado com um executável simulado (Tcl de verdade com os comandos ligados ao OpenSeesPy): Tcl e Python iguais em 10⁻¹⁰. O OpenSees.exe oficial não foi rodado; falta o teste do João no Windows. |
| Referências do catálogo | Todas conferidas (os dois cap. 9, de Cook e de McGuire, nos exemplares em 03/12/2026; PR #58). |
| Windows e macOS | A ponte foi testada no Linux (OpenSeesPy 3.8.0.0, Python 3.13). No Windows o localizador também tenta o lançador `py -3`; falta o teste do João. |
| Mola de ponta muito rígida (motor) | Achado da comparação: mola dez ordens de grandeza acima de E·I/L perde precisão na condensação do Reação (4·10⁻⁶ no 1º período do SMF2CG). Issue para a frente do motor; não afeta ligações de rigidez usual. |

## Catálogo: seções de concreto (ADR 0060)

| Item | Situação |
| --- | --- |
| Seção bruta | Retangular, circular, T, L, I e vazadas (caixão e tubo) de cantos vivos; caixão com parede única e torção de Bredt pela linha média, aproximada para parede grossa. Sem armadura, homogeneização nem estádios; inércia fissurada e critérios da NBR 6118 ficam para a etapa C1. |
| Formas que faltam | Mísulas (o motor já aceita seções intermediárias na barra, ADR 00192; faltam o formato do arquivo, a tela e as seções do catálogo por cota), seções celulares e caixão de paredes diferentes. |
| Torção de T, L e I | Soma dos retângulos de Saint-Venant, na decomposição de maior rigidez: aproximação usual para seções cheias, sem a contribuição das quinas reentrantes. |
| Desenho em perfil real | O contorno já vem em `SectionProperties.Contour`, mas o desenho da tela (`ProfileOutline.FromCatalog`) ainda não tem os formatos de concreto: até a interface ligá-los, a barra de concreto aparece como linha. |

## Catálogo: seções compostas

| Limitação | Peso | Detalhe |
| --- | --- | --- |
| Parede fina | Prática | Torção, centro de cisalhamento e empenamento das peças que trabalham juntas saem da linha média com cantos vivos (teoria de Vlasov). J das abertas soma o J do catálogo de cada peça (com as concordâncias) e o acréscimo das paredes encostadas; nas fechadas, Bredt pela linha média. Cw = 0 nas seções fechadas. |
| Alveolares | Prática | `Properties` é a seção no centro do furo; J, Cw e o centro de cisalhamento são os da seção cheia. A flexibilidade de Vierendeel e a verificação dos montantes são da frente de Normas (método próprio, sem item na NBR 8800). |
| Laje de concreto | Prática | Seção homogeneizada para momento positivo, interação completa, largura efetiva e n dados pelo usuário. Fissuração no negativo, interação parcial e fase construtiva são da frente de Normas (v0.4). |
| Mísula e altura variável | Prática | O catálogo dá a seção em cada ponto da mísula; a barra de seção variável é do motor (PR #130). |
| Madeira | Prática | Seção bruta; massa linear com 600 kg/m³ até o catálogo ter as classes da NBR 7190. A eficiência das peças compostas com espaçadores ou pregadas é da frente de Normas. |
| Presilhas | Prática | Guardadas, mas não entram nas propriedades; a verificação das presilhas e da esbeltez entre elas é da frente de Normas (v0.4). |
| Alumínio | Sem dados | Não há perfis de alumínio no catálogo. As disposições valem por formato: quando houver séries de alumínio (I, U, L, tubos), elas aparecem sozinhas. |

## IA (v0.3)

- [ ] Um App por usuário atende o canal: o segundo Reação aberto segue sem assistente, com aviso na barra de status. O painel de propostas não seleciona na vista os elementos citados na diferença (issue #89, opcional).
- [ ] Propostas com oito tipos de operação (nó novo, mover nó, trocar seção, carga nodal, barra e apoio por coordenadas, pórtico plano, alterar barras), sem limite de tamanho; a tela de propostas com milhares de itens ainda não foi medida. Material novo só do catálogo: aço e concreto moldado no local (pré-moldado e madeira só se já estiverem no modelo).
- [ ] Scripts: o cliente Python no Windows (named pipe) não é testado na integração contínua; sem console de scripts dentro do aplicativo nem pacote publicado (ADR 0094). A análise antes de aprovar compara só o maior deslocamento de cada estado; a tela de propostas ainda não a mostra.
- [ ] Vistas guardadas (formato 9, ADR 0039): a vista 3D da seleção guarda só os elementos escolhidos; os criados depois não entram nela ao reabrir o arquivo.
- [ ] O registro gravado (formato 8) guarda a diferença como texto da tela (alvo, antes, depois), não as operações: serve para auditoria, não para refazer a proposta. Propostas recusadas, desatualizadas ou desfeitas antes de salvar não aparecem (ADR 0092).
- [ ] Texto e voz dependem do cliente de IA (ADR 0093): a qualidade da transcrição é a dele, e as regras mandadas ao cliente orientam, mas não garantem; a garantia é a aprovação na tela.
- [ ] Croqui ou planta (ADR 0095): o servidor lê só DWG e DXF que estejam como máscara do modelo; PDF vetorial precisa ser convertido para DWG ou DXF; croqui e foto dependem da leitura do cliente (só cotas escritas, confirmadas). Pilares e círculos chegam como segmentos, sem centro pronto, até o PR 2.
| Nó no cruzamento | Só vale ao lançar com a ferramenta Barra, para barras de pórtico (as de treliça, como diagonais de um X, não se dividem). A divisão usa a do núcleo, que vale para o modelo inteiro: uma barra de pórtico que já tinha nó solto sobre o eixo também se divide nesse passo. |
