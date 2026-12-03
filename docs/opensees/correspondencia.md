# Tabela de correspondência: Reação → OpenSees

O que o exportador (`OpenSeesExporter`) escreve no script do OpenSeesPy para cada coisa do modelo do Reação. **O que
não está aqui como exportado bloqueia o modo OpenSees** para o modelo, com a lista do que faltou
(`OPENSEES_MODO_BLOQUEADO` e um `OPENSEES_SEM_EQUIVALENTE` por recurso): nada é aproximado em silêncio (ADR 0017,
item 3). Conferido com o OpenSeesPy 3.8.0.0; cada linha exportada tem teste que compara os dois motores
(`tests/Reacao.OpenSees.Tests`).

## Regras gerais

| Assunto | Regra |
| --- | --- |
| Espaço | O modelo vai sempre como espacial: `model('basic', '-ndm', 3, '-ndf', 6)`. O modelo plano XZ é o caso particular com Uy, Rx e Rz impedidos (`fix`) em todos os nós, como no próprio Reação (aviso `OPENSEES_PLANO_EM_3D`). |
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
| Apoio inclinado (eixos próprios) | **Bloqueia** | |
| Igualdade de graus de liberdade | `equalDOF(referência, dependente, graus)` | |
| Diafragma rígido | Espacial: `rigidDiaphragm(3, referência, dependentes…)`; plano: `equalDOF` em Ux | |
| Corpo rígido | `rigidLink('beam', referência, dependente)` | Pequenos deslocamentos. |
| Nó dependente de duas restrições; restrições encadeadas | **Bloqueia** | O tratamento `Transformation` do OpenSees aceita uma restrição por nó dependente e não resolve cadeias com exatidão. |
| Rotação de nó sem rigidez | `fix` nas rotações do nó só com treliças e, no plano, do nó em que todas as barras chegam rotuladas | O Reação trava sozinho; o script trava os mesmos casos e avisa (`OPENSEES_ROTACOES_TRAVADAS`). Outros casos (direção inclinada) fazem a análise do OpenSees falhar com `OPENSEES_ANALISE_FALHOU`. |

## Barras

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Barra de pórtico | `geomTransf('Linear', …)` + `elasticBeamColumn(tag, i, j, A, E, G, J, Iy, Iz, transf)` | No plano, Iz, J e G que faltam recebem Iy, Iy e E: os graus fora do plano estão impedidos e o valor não influi. |
| Fatores de rigidez | Multiplicam A, Iy, Iz, J e as áreas de cisalhamento | A massa usa a área sem fator. |
| Giro de seção | No vetor do plano x–z do `geomTransf` | |
| Trecho rígido | `geomTransf(…, '-jntOffset', dXi, dYi, dZi, dXj, dYj, dZj)` | |
| Deformação por cortante (Asy, Asz) | `ElasticTimoshenkoBeam(tag, i, j, E, G, A, J, Iy, Iz, Asy, Asz, transf)` | Espacial: exige as duas áreas (uma só **bloqueia**). Com rótula ou ligação semirrígida **bloqueia**. |
| Rótula de flexão (My ou Mz liberado) | `elasticBeamColumn(…, '-releasez', c, '-releasey', c)`, c = 1 (início), 2 (fim), 3 (as duas) | |
| Ligação semirrígida de flexão | `forceBeamColumn` com `beamIntegration('UserDefined', …)`: três pontos de Gauss–Legendre com `section('Elastic', …)` e, em cada ponta com mola, um ponto de peso 1 com `section('Aggregator', …)` só com a mola (rigidez de seção k·L) | Exato: soma a flexibilidade 1/k na ponta. Sem nó duplicado, para não encadear restrições. Rótula e mola na mesma barra **bloqueia**. |
| Liberação ou mola de força normal, cortante ou torção | **Bloqueia** | |
| Barra de treliça | `uniaxialMaterial('Elastic', E)` + `element('Truss', tag, i, j, A, mat)` | Com carga ao longo da barra (peso próprio incluído) ou em 2ª ordem vai como `elasticBeamColumn` com `-releasez 3 -releasey 3` e J = 0, que é a definição da treliça no Reação. Treliça com trecho rígido **bloqueia**. |
| Seção variável; base elástica; empenamento impedido; só tração ou só compressão | **Bloqueia** | |
| Cascas e sólidos | **Bloqueia** | Ainda não exportados nesta versão. |

## Cargas

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Caso de carga | `timeSeries('Linear', 1)` + `pattern('Plain', 1, 1)` | |
| Carga nodal | `load(nó, Fx, Fy, Fz, Mx, My, Mz)` | Somadas por nó. |
| Peso próprio | `eleLoad(…, '-beamUniform', wy, wz, wx)` com −γ·A·fator em Z global, decomposto nos eixos locais | |
| Uniforme na barra, local ou global | `eleLoad(…, '-beamUniform', wy, wz, wx)` | Carga projetada: valor × seno do ângulo entre a barra e a carga. As uniformes da barra são somadas. |
| Uniforme num trecho | `eleLoad(…, '-beamUniform', wy, wz, wx, a/L, b/L)` | Só em barra contínua de Euler-Bernoulli; com rótula, cortante ou ligação semirrígida **bloqueia**. |
| Concentrada na barra | `eleLoad(…, '-beamPoint', Py, Pz, x/L, Px)` | Idem. |
| Trapezoidal ou triangular | **Bloqueia** | O OpenSeesPy 3.8 aceita os valores finais na barra espacial e os ignora. |
| Momento concentrado ou distribuído; temperatura; variação de comprimento imposta | **Bloqueia** | |

## Análises e massa

| Reação | OpenSees | Observações |
| --- | --- | --- |
| Estática linear | `constraints('Transformation')`, `numberer('RCM')`, `system('UmfPack')`, `test('NormDispIncr', 10⁻¹² × tamanho do modelo, 50)`, `algorithm('Newton')`, `integrator('LoadControl', 1)`, `analysis('Static')`, `analyze(1)` | Newton mesmo no caso linear: o elemento formulado em forças só equilibra a carga de barra na segunda iteração. |
| 2ª ordem (P-Delta) | O mesmo, com `geomTransf('PDelta', …)` | Só o P-Δ da corda: ver "segunda-ordem" em [diferencas-de-formulacao.md](diferencas-de-formulacao.md). |
| Modal | `eigen(n)`; se não entregar n autovalores positivos, `eigen('-fullGenLapack', n)` com o aviso `OPENSEES_AUTOVALORES_SOLVER_COMPLETO` | |
| Massa no nó | `ops.mass(nó, mx, my, mz, Ix, Iy, Iz)` | Somadas por nó. |
| Massa do material, concentrada | `'-mass', ρ·A` na barra; `'-rho', ρ·A, '-cMass', 0` na treliça | |
| Massa do material, consistente | `'-mass', ρ·A, '-cMass'`; treliça `'-cMass', 1` | Só em barra contínua de Euler-Bernoulli sem trecho rígido; nas demais **bloqueia**. |
| Inércia de rotação da seção; modal com a rigidez de um caso | **Bloqueia** | |
| Flambagem linear | **Bloqueia** | O OpenSees não tem a análise de autovalores K + λ·Kg. |
| Demais análises do Reação | Fora da ponte nesta versão | Espectro, histórico no tempo, grandes deslocamentos, fibras, etapas, cargas móveis. |

## Resultados lidos

| Grandeza do Reação | De onde vem no OpenSees |
| --- | --- |
| Deslocamentos e rotações dos nós (eixos globais) | `nodeDisp(nó)` |
| Reações (eixos globais; força do apoio sobre a estrutura, molas incluídas) | `reactions()` e `nodeReaction(nó)` nos graus fixos do apoio, mais `nodeReaction` do nó de terreno das molas |
| Esforços nas pontas da barra (eixos locais, convenção do método da rigidez, no fim do trecho rígido) | `eleResponse(tag, 'globalForce')`, levado do nó ao fim do trecho rígido e projetado nos eixos locais da barra indeformada. Em 2ª ordem isso dá a mesma convenção do Reação (força nos eixos da barra indeformada, com o P-Δ). Treliça: `eleResponse(tag, 'axialForce')`. |
| Períodos e formas dos modos | `eigen` (T = 2π/√λ) e `nodeEigenvector(nó, modo)`; a comparação das formas usa o MAC, que não depende de sinal nem de normalização |
| Versão do motor | `ops.version()`, versão do pacote `openseespy` e do Python, gravadas em todo arquivo de resultados |
