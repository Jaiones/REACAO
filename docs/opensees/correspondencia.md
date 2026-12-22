# Tabela de correspondência: Reação → OpenSees

O que o exportador (`OpenSeesExporter`) escreve no script para cada coisa do modelo do Reação. O script sai em Python
(OpenSeesPy, `ops.comando(...)`) ou em Tcl (executável do OpenSees, `comando ...`), com os mesmos comandos e números:
os dois saem do mesmo modelo de comandos, e a escolha segue a instalação localizada (`OpenSeesInstallation.Language`). **O que
não está aqui como exportado bloqueia o modo OpenSees** para o modelo, com a lista do que faltou
(`OPENSEES_MODO_BLOQUEADO` e um `OPENSEES_SEM_EQUIVALENTE` por recurso): nada é aproximado em silêncio (ADR 0017,
item 3). Conferido com o OpenSeesPy 3.8.0.0; cada linha exportada tem teste que compara os dois motores
(`tests/Reacao.OpenSees.Tests`).

## Regras gerais

| Assunto | Regra |
| --- | --- |
| Espaço | O modelo vai sempre como espacial: `model('basic', '-ndm', 3, '-ndf', 6)`; os nós só de sólidos vão com `-ndf 3`. O modelo plano XZ é o caso particular com Uy, Rx e Rz impedidos (`fix`) em todos os nós, como no próprio Reação (aviso `OPENSEES_PLANO_EM_3D`). |
| Eixos globais | Os mesmos: X, Y, Z, com Z para cima. |
| Eixos locais da barra | Os mesmos: o vetor do plano x–z do `geomTransf` é o z local do Reação (`Member.LocalAxes()`, com o giro de seção). |
| Unidades | As do modelo. Nenhuma conversão. |
| Numeração | Nó e barra levam o número do Reação quando todos são ≥ 1; senão, a ordem crescente. Nós e elementos auxiliares (terreno das molas) vêm depois do maior número. |
| Números | Todos os algarismos (ida e volta exata do `double`). Ordem crescente de número: o mesmo modelo dá sempre o mesmo script. |
| Uma análise por vez | Cada análise limpa (`wipe`) e remonta o modelo: os casos de carga não se misturam. |

## Nós, apoios e restrições

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Nó | `node(tag, x, y, z)` | |
| Apoio: grau fixo | `fix(tag, …)` | |
| Apoio: mola | Nó de terreno coincidente, todo fixo, e `zeroLength` com `uniaxialMaterial('Elastic', k)` nas direções com mola (eixos globais) | A reação da mola é a do nó de terreno. |
| Recalque em grau fixo | `sp(nó, grau, valor)` no padrão de carga; o grau não recebe `fix` naquele caso | |
| Recalque sob mola | `sp` no nó de terreno | Recalque em grau sem apoio nem mola é ignorado, como no Reação. |
| Apoio inclinado (eixos próprios) | Nó de terreno coincidente, todo fixo, e `zeroLength(…, '-orient', x, y)` nos eixos do apoio: nos graus fixos, mola de penalidade de 10¹⁰ × a maior rigidez de referência do modelo; nos graus com mola, a mola do Reação | O OpenSees não tem `fix` em eixos inclinados. A reação é recalculada sem a mola de penalidade (`remove` + `reactions()`), pelo equilíbrio, para não perder algarismos; o deslocamento difere do exato na ordem de 10⁻¹⁰ (aviso `OPENSEES_APOIO_INCLINADO_PENALIDADE`). Recalque em grau inclinado vai para o nó de terreno, nos eixos globais. Em nó só de sólidos **bloqueia**. |
| Igualdade de graus de liberdade | `equalDOF(referência, dependente, graus)` | |
| Diafragma rígido | Espacial: `rigidDiaphragm(3, referência, dependentes…)`; plano: `equalDOF` em Ux | |
| Corpo rígido | `rigidLink('beam', referência, dependente)` | Pequenos deslocamentos. |
| Nó dependente de duas restrições (em graus diferentes) | As restrições de sempre, com `constraints('Lagrange')` no lugar de `Transformation` (variável `RESTRICOES` do script) | O tratamento `Transformation` do OpenSees 3.8 aplica a primeira e ignora a segunda, sem aviso (medido com dois `equalDOF` em graus diferentes); com multiplicadores de Lagrange as duas valem, exatas. Estática linear e grandes deslocamentos: iguais ao Reação em 10⁻⁹ (`UnblockedBridgeTests`). Modal, espectro, histórico no tempo e flambagem **bloqueiam** (o `eigen` e a extração de matrizes não aceitam Lagrange); as duas restrições no mesmo grau **bloqueiam**. Restrições encadeadas não chegam à ponte: o verificador do Reação as recusa. |
| Rotação de nó sem rigidez | `fix` nas rotações do nó só com treliças; no plano, do nó em que todas as barras chegam rotuladas; no espaço, nas rotações globais sem componente de nenhum eixo local não liberado das barras que chegam rotuladas (barras nos eixos globais) | O Reação trava sozinho; o script trava os mesmos casos e avisa (`OPENSEES_ROTACOES_TRAVADAS`). Outros casos (direção inclinada) fazem a análise do OpenSees falhar com `OPENSEES_ANALISE_FALHOU`. |

## Barras

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Barra de pórtico | `geomTransf('Linear', …)` + `elasticBeamColumn(tag, i, j, A, E, G, J, Iy, Iz, transf)` | No plano, Iz, J e G que faltam recebem Iy, Iy e E: os graus fora do plano estão impedidos e o valor não influi. |
| Fatores de rigidez | Multiplicam A, Iy, Iz, J e as áreas de cisalhamento | A massa usa a área sem fator. |
| Giro de seção | No vetor do plano x–z do `geomTransf` | |
| Trecho rígido | `geomTransf(…, '-jntOffset', dXi, dYi, dZi, dXj, dYj, dZj)` | |
| Deformação por cortante (Asy, Asz) | `ElasticTimoshenkoBeam(tag, i, j, E, G, A, J, Iy, Iz, Asy, Asz, transf)` | Espacial: exige as duas áreas (uma só **bloqueia**). Com rótula ou ligação semirrígida: ligação por nó duplicado (linha abaixo). |
| Rótula de flexão (My ou Mz liberado) | `elasticBeamColumn(…, '-releasez', c, '-releasey', c)`, c = 1 (início), 2 (fim), 3 (as duas) | Com carga concentrada ou em trecho na barra, o OpenSees 3.8 não libera os momentos de engastamento dessas cargas: a ponta rotulada vai então para um nó duplicado, ligado ao nó da estrutura por `equalDOF` em todos os graus menos a rotação liberada (eixos globais; barra inclinada fora dos eixos com rótula num eixo só **bloqueia**). A reação do apoio soma a do nó duplicado. |
| Ligação semirrígida de flexão | `forceBeamColumn` com `beamIntegration('UserDefined', …)`: três pontos de Gauss–Legendre com `section('Elastic', …)` e, em cada ponta com mola, um ponto de peso 1 com `section('Aggregator', …)` só com a mola (rigidez de seção k·L) | Exato: soma a flexibilidade 1/k na ponta. Sem nó duplicado, para não encadear restrições. Rótula e mola na mesma barra **bloqueia**. |
| Liberação ou mola de força normal, cortante ou torção; rótula e mola na mesma barra; rótula ou mola na barra de Timoshenko | A barra vai contínua até um nó duplicado em cada ponta não rígida, preso ao nó do modelo por `equalDOF` nos ternos (translações, rotações) todos rígidos e por `zeroLength(…, '-orient', x local, y local)` nos outros graus: mola com a rigidez do Reação, grau rígido com penalidade (10⁶ × a maior rigidez de referência), grau liberado sem material | Diferença abaixo de 2·10⁻⁸ na estática e na modal, com aviso `OPENSEES_LIGACAO_PENALIDADE` (com 10¹⁰ o autovalor do OpenSees perde algarismos). Translação liberada ou com mola com análise modal **bloqueia** (o nó duplicado levaria massa num grau que o Reação condensa); massa consistente **bloqueia**; ponta em nó dependente de restrição **bloqueia**. |
| Barra de treliça | `uniaxialMaterial('Elastic', E)` + `element('Truss', tag, i, j, A, mat)` | Com carga ao longo da barra (peso próprio incluído) ou em 2ª ordem vai como `elasticBeamColumn` com `-releasez 3 -releasey 3` e J = 0, que é a definição da treliça no Reação. Treliça com trecho rígido **bloqueia**. |
| Barra de treliça só de tração ou só de compressão | `uniaxialMaterial('Elastic', E, 0, Eneg)` com Eneg = 0 (só tração) ou E = 0 e Eneg = E (só compressão) + `Truss` | Bilinear com rigidez nula do lado frouxo; o algoritmo Newton acha o estado das barras como o Reação. Peso próprio e carga uniforme na barra inteira: q·L/2 em cada nó (`load`), e as forças de engastamento (tabela `ENGASTAMENTO`) somadas às pontas da barra que trabalha. Na 2ª ordem, tirante e escora vão como `dispBeamColumn` de `section('Aggregator')` (normal bilinear em E·A, flexão e torção com 10⁻¹² de E·A·L²) e `geomTransf('PDelta')`, com a rigidez geométrica N/L do Reação (a `corotTruss` foi medida e rejeitada: é de grandes deslocamentos e, com pórticos em `PDelta`, tensiona os tirantes 3 a 4 vezes além); modal, flambagem, carga concentrada ou em trecho e barra de pórtico de um só sentido **bloqueiam**. |
| Seção variável (extremidades e seções intermediárias, leis de inércia linear, parabólica e cúbica) | Cadeia de `forceBeamColumn`: cada trecho entre seções dadas vira 8 elementos com `beamIntegration('UserDefined', …)` de 10 pontos e uma `section('Elastic', …)` em cada ponto, com as rigidezes do Reação naquele ponto (cortante pelos fatores α) | São os mesmos 80 pontos (16 subtrechos × Gauss de 5) com que o Reação integra a flexibilidade: a cadeia tem a mesma rigidez. O `forceBeamColumn` do OpenSeesPy 3.8 aceita no máximo 10 pontos. As cargas na barra (peso próprio linear entre as seções, uniformes, concentradas, em trecho e trapezoidais) vão aos nós pelas forças de engastamento calculadas com a mesma quadratura e voltam às pontas (`ENGASTAMENTO`). Massa: ρ·Ā·L/2 em cada nó da barra (Ā média das seções), os nós internos sem massa. Rótula ou mola: ligação por nó duplicado. Em 2ª ordem ou flambagem, com trecho rígido e na treliça **bloqueia**. |
| Empenamento impedido | `elasticBeamColumn` com J multiplicado pelo fator da torção não uniforme de Vlasov, como no Reação: λ = √(GJ/ECw); duas pontas, 1/(1 − tanh(λL/2)/(λL/2)); uma ponta, 1/(1 − tanh(λL)/(λL)) | É o modelo do Reação (torque constante na barra), não um elemento de 7 graus. O OpenSees tem o `dispBeamColumnWarping` (7 graus, seções de fibras, formulado em deslocamentos), que não é usado: aproximado pela malha e com outro número de graus por nó. |
| Base elástica ao longo da barra | A barra em 128 `elasticBeamColumn` iguais e, em cada nó, `zeroLength(…, '-orient', x local, y local)` até um nó de terreno fixo, com a base concentrada (k·h/2 de cada trecho vizinho, base variável em degraus como nos 32 trechos do Reação); a mola do nó da ponta soma ao esforço da ponta | Aproximação: o OpenSees não tem barra sobre base de Winkler. Desvio da discretização de 10⁻⁵ a 5·10⁻⁴ (viga com βL = 5 e estaca inclinada, `UnblockedBridgeTests`; diferença `base-elastica`). Os diagramas ao longo da barra não são comparados. Só estática de 1ª ordem pelo OpenSeesPy; base de um lado só ou com rigidez negativa, barra com rótula, ligação, cortante, trecho rígido ou seção variável **bloqueiam**. |

## Cascas e sólidos

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Casca quadrilátera isotrópica | `section('ElasticMembranePlateSection', tag, E, ν, t, ρ)` + `element('ASDShellQ4', tag, n1, n2, n3, n4, sec)` | Não é o mesmo elemento: ver "casca" em [diferencas-de-formulacao.md](diferencas-de-formulacao.md) (desvio esperado da ordem de 10⁻⁴; reações no engaste até 2%). |
| Pressão, carga por área em eixos globais ou locais, variação nodal, peso próprio da casca | Cargas nodais equivalentes calculadas pelo Reação (integração exata, as mesmas do Reação) e `load(nó, …)` | |
| Massa da casca (concentrada) | ρ·t·A/4 em cada nó, só nas translações, com `ops.mass` | Massa consistente da casca **bloqueia**. |
| Triângulo; placa fina (Kirchhoff); material ortotrópico; espessuras ou fatores separados; casca sobre base elástica | **Bloqueia** | O OpenSees não tem elemento igual. |
| Temperatura, carga concentrada ou de borda na casca | **Bloqueia** | |
| Tetraedro de 4 nós | `nDMaterial('ElasticIsotropic', tag, E, ν, ρ)` + `element('FourNodeTetrahedron', tag, n1, n2, n3, n4, mat)` | Mesma ordem de nós e o mesmo elemento: coincide em todos os algarismos. Nó só de sólidos tem `-ndf 3`; nó comum a sólido e barra ganha um gêmeo de 3 graus ligado por `equalDOF 1 2 3`. |
| Carga de face e peso próprio do sólido; massa | Cargas nodais equivalentes (V/4 e A/3 por nó) e `ops.mass` com V·ρ/4 | |
| Hexaedro de 8 nós | `element('SSPbrick', tag, n1, …, n8, mat)` com o mesmo `ElasticIsotropic` (densidade nula); massa (HRZ) e peso próprio (∫Nᵢ dV) do Reação levados aos nós por Gauss 2 × 2 × 2 | Aproximação: o hexaedro do Reação tem modos incompatíveis e o SSPbrick é de um ponto, estabilizado (diferença `hexaedro`). Balanço regular e distorcido: deslocamentos e períodos até 10⁻³, reações nodais do engaste até 2% com a mesma resultante (`UnblockedBridgeTests`). `stdBrick` e `bbarBrick` ficam 16% a 22% longe. Carga de face ou pressão em hexaedro **bloqueia**. |
| Tetraedro de 10 nós | **Bloqueia** | O `TenNodeTetrahedron` do OpenSees 3.8 não passa no teste da placa (deformação constante num tetraedro só, em qualquer ordem dos nós de meio de aresta: erro da ordem do próprio deslocamento), difere 1,5% com cargas nodais e falha ao receber massa. |
| Restrição, apoio inclinado ou momento em nó só de sólidos; temperatura no sólido; flambagem ou 2ª ordem com cascas ou sólidos | **Bloqueia** | |

## Cargas

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Caso de carga | `timeSeries('Linear', 1)` + `pattern('Plain', 1, 1)` | |
| Carga nodal | `load(nó, Fx, Fy, Fz, Mx, My, Mz)` | Somadas por nó. |
| Peso próprio | `eleLoad(…, '-beamUniform', wy, wz, wx)` com −γ·A·fator em Z global, decomposto nos eixos locais | |
| Uniforme na barra, local ou global | `eleLoad(…, '-beamUniform', wy, wz, wx)` | Carga projetada: valor × seno do ângulo entre a barra e a carga. As uniformes da barra são somadas. |
| Uniforme num trecho | `eleLoad(…, '-beamUniform', wy, wz, wx, a/L, b/L)` | Na barra de Euler-Bernoulli. Com rótula: nó duplicado. Com cortante (Timoshenko) ou ligação semirrígida: forças de engastamento (linha abaixo). |
| Concentrada na barra | `eleLoad(…, '-beamPoint', Py, Pz, x/L, Px)` | Idem. |
| Trapezoidal ou triangular | Três `eleLoad(…, '-beamPoint', …)` nos pontos de Gauss-Legendre do trecho, com o valor da carga no ponto × peso × metade do trecho | O OpenSeesPy 3.8 aceita os valores finais da `-beamUniform` na barra espacial e os ignora. Na barra elástica a troca é exata nas forças de engastamento (carga linear × influência cúbica = grau 4; Gauss de 3 pontos é exato até o grau 5): nós e esforços nas pontas iguais aos do Reação. Barra de Timoshenko e ligação semirrígida **bloqueiam**. |
| Concentrada, em trecho ou trapezoidal em barra de Timoshenko ou com ligação semirrígida | Forças de engastamento calculadas pela ponte (Timoshenko com as molas das pontas, por condensação das rotações) levadas aos nós com `load`; a tabela `ENGASTAMENTO` as devolve às pontas | O `ElasticTimoshenkoBeam` ignora a concentrada e a parcial; o elemento formulado em forças as integra por pontos de Gauss. Nas forças de engastamento as cargas distribuídas entram pelos 3 pontos de Gauss do trecho (exato). Só na 1ª ordem: em 2ª ordem ou flambagem **bloqueia** (a carga nodal equivalente perde o efeito da carga na barra). |
| Momento concentrado ou distribuído; temperatura; variação de comprimento imposta | Forças nodais de engastamento perfeito (barra biengastada com as rótulas e molas da barra; momento distribuído por Gauss de 3 pontos; curvatura livre −α·g e alongamento livre α·T̄·L + ΔL), somadas às pontas no resultado (`ENGASTAMENTO`) | Só na estática de 1ª ordem e em barra de pórtico contínua entre os nós do modelo; nos demais casos **bloqueia**. Confere com o Reação em 10⁻⁹. |

## Análises e massa

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Estática linear | `constraints('Transformation')` (`'Lagrange'` com nó dependente de duas restrições), `numberer('RCM')`, `system('UmfPack')`, `test('NormDispIncr', 10⁻¹² × tamanho do modelo, 50)`, `algorithm('Newton')`, `integrator('LoadControl', 1)`, `analysis('Static')`, `analyze(1)` | Newton mesmo no caso linear: o elemento formulado em forças só equilibra a carga de barra na segunda iteração. |
| 2ª ordem (P-Delta) | O mesmo, com `geomTransf('PDelta', …)` | Só o P-Δ da corda: ver "segunda-ordem" em [diferencas-de-formulacao.md](diferencas-de-formulacao.md). |
| Modal | `eigen(n)`; se não entregar n autovalores positivos, `eigen('-fullGenLapack', n)` com o aviso `OPENSEES_AUTOVALORES_SOLVER_COMPLETO` | |
| Massa no nó | `ops.mass(nó, mx, my, mz, Ix, Iy, Iz)` | Somadas por nó. |
| Massa do material, concentrada | `'-mass', ρ·A` na barra; `'-rho', ρ·A, '-cMass', 0` na treliça | |
| Massa do material, consistente | `'-mass', ρ·A, '-cMass'`; treliça `'-cMass', 1`. Inércia de torção: elemento auxiliar em paralelo com a diferença ρ·(Iy + Iz) − ρ·J (rigidez e massa de translação 10⁻¹² das da barra). Trecho rígido: nó no fim do trecho preso por `rigidLink('beam', …)` em vez do `-jntOffset` | O `-cMass` do OpenSees usa J no lugar do momento polar e não acompanha o `-jntOffset`; com as duas trocas a matriz é a do Reação (10⁻⁸, também nos modos de torção de perfil aberto). Barra com rótula, ligação semirrígida, cortante ou seção variável, e trecho rígido em nó dependente de restrição, **bloqueiam**. |
| Inércia de rotação da seção; modal com a rigidez de um caso | **Bloqueia** | |
| Flambagem linear | O mesmo modelo montado três vezes ('PDeltaNL': `geomTransf('PDelta')` e, nas barras contínuas, `dispBeamColumnNL` com `section('Elastic')` e `beamIntegration('Legendre', …, 5)`), um passo linear com a carga vezes 0, +1 e −1, `system('FullGeneral')` e `printA('-ret')`; K = T(0), Kg = (T(+1) − T(−1))/2; os autovalores de (K + λ·Kg)·φ = 0 são resolvidos no Reação (`BucklingEigen`) | O OpenSees não tem a análise de autovalores de flambagem; a ponte só extrai as matrizes dele. O `dispBeamColumnNL` dá o P-δ dentro da barra (Kg consistente); a parte ímpar cancela os termos quadráticos dos deslocamentos antes da flambagem. Ver "flambagem" em [diferencas-de-formulacao.md](diferencas-de-formulacao.md). Até 3000 equações (matriz densa). Executável sem `printA -ret`: matriz gravada com `-file`, Kg só da corda (`elasticBeamColumn`, transformações Linear e PDelta), aviso `OPENSEES_MATRIZ_PRECISAO_REDUZIDA`. |
| Demais análises do Reação | Fora da ponte nesta versão | Fibras, etapas, cargas móveis. |

## Resultados lidos

| Grandeza do Reação | De onde vem no OpenSees |
| --- | --- |
| Deslocamentos e rotações dos nós (eixos globais) | `nodeDisp(nó)` |
| Reações (eixos globais; força do apoio sobre a estrutura, molas incluídas) | `reactions()` e `nodeReaction(nó)` nos graus fixos do apoio, mais `nodeReaction` do nó de terreno das molas |
| Esforços nas pontas da barra (eixos locais, convenção do método da rigidez, no fim do trecho rígido) | `eleResponse(tag, 'globalForce')`, levado do nó ao fim do trecho rígido e projetado nos eixos locais da barra indeformada. Em 2ª ordem isso dá a mesma convenção do Reação (força nos eixos da barra indeformada, com o P-Δ). Treliça: `eleResponse(tag, 'axialForce')`. |
| Esforços ao longo da barra (diagramas) | `AnalysisResult.FromEngine` (motor) com os deslocamentos, reações e esforços nas pontas do OpenSees e as cargas da barra do próprio caso | Mesmas rotinas dos diagramas do Reação: na 1ª ordem coincidem em toda a barra (`DiagramsBridgeTests`, 41 pontos por barra, 5·10⁻⁸ da escala). Na 2ª ordem o diagrama dentro do vão não tem o P-δ (como a transformação P-Delta do OpenSees). O comparador põe os diagramas no relatório quando recebe o modelo e as análises (`OpenSeesBridge.CompareAsync` já passa): forças e momentos em `DiagramDivisions` + 1 pontos por barra, os dois motores pela mesma rotina. |
| Períodos e formas dos modos | `eigen` (T = 2π/√λ) e `nodeEigenvector(nó, modo)`; a comparação das formas usa o MAC, que não depende de sinal nem de normalização |
| Espectro de resposta (`SpectrumRequest`) | A modal do mesmo pedido, `modalProperties()`, o espectro como `timeSeries('Path', …, '-factor', escala)` com o primeiro valor repetido em T = 0 e o último repetido 10⁶ s depois (constante fora dos pontos, como no Reação; o OpenSees 3.8 ignora o `-useLast` na série com `-time` e `-values`) e `responseSpectrumAnalysis(série, direção, '-mode', k)` modo a modo; deslocamentos, reações e esforços de cada modo lidos como na estática | A combinação (SRSS, CQC, soma absoluta, 10%) é feita no Reação, com as frequências de cada motor (`SpectrumCombination`, as mesmas regras do `ResponseSpectrumResult`). Com apoio inclinado **bloqueia**. Pórticos plano e espacial: iguais em 10⁻¹³ (`SpectrumBridgeTests`) |
| Histórico no tempo por integração direta (`TimeHistoryRequest`) | `integrator('Newmark', 0.5, 0.25)`, `algorithm('Linear')`, `analysis('Transient')`, `rayleigh(a, 0, b, 0)` (C = a·M + b·K inicial); aceleração da base por `pattern('UniformExcitation', …, '-accel', série)` e caso de carga em `pattern('Plain', …)`, com as funções do tempo como `timeSeries('Path', …)` (o último valor repetido 10⁻⁶ de passo depois, porque o tempo do OpenSees, somado passo a passo, passa do último ponto por arredondamento) ou `Constant`. A massa das barras vai toda aos nós (`ops.mass`, ρ·A·L/2), sem massa nos elementos nem nos graus fixos | Resultado: o maior valor absoluto no tempo de cada deslocamento, reação e esforço nas pontas. Pórticos plano (base) e espacial (carga em rampa): iguais em 10⁻¹³ (`TimeHistoryBridgeTests`). Com massa nos elementos o esforço de extremidade do OpenSees inclui a inércia da massa do elemento (consistente) ou a carga efetiva da excitação da base (concentrada), e o do Reação é K·u. **Bloqueiam:** massa consistente das barras, massa de barra com trecho rígido, excitação diferente de zero em t = 0 (o Newmark do OpenSees parte de aceleração nula), função que começa depois de t = 0, recalque no caso de carga e apoio inclinado. A superposição modal (`RunModal`) não passa pela ponte |
| Grandes deslocamentos (`LargeDisplacementRequest`) | `geomTransf('Corotational')` nas barras, `corotTruss` nas treliças, `algorithm('Newton')`, `integrator('LoadControl', 1/passos)` e `analyze(passos)`; esforço normal pela `basicForce` (pórticos) ou `axialForce` (treliças) | Compara o último passo: deslocamentos, reações e o esforço normal das barras. Balanço plano com flecha de 27% do vão: iguais em 10⁻⁸; galpão com tirantes só de tração: 10⁻⁶ (a tolerância de convergência dos dois Newton) (`LargeDisplacementBridgeTests`). Carga de barra e peso próprio vão aos nós pelas forças de engastamento na geometria inicial (`load`, sem `eleLoad`, que acompanharia a barra deformada), como o Reação; rótula como mola nula na ponta. **Bloqueiam:** carga de barra em barra com nó duplicado, ligação geral ou seção variável, cascas, sólidos, Timoshenko, apoio inclinado e passos < 1 |
| Fatores de flambagem | Autovalores calculados no Reação com as matrizes K e K + Kg do OpenSees (`printA`) |
| Versão do motor | `ops.version()`, versão do pacote `openseespy` e do Python (ou do Tcl, no executável), gravadas em todo arquivo de resultados (formato 2) |
