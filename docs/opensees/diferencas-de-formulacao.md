# Diferenças de formulação conhecidas: Reação × OpenSees

Catálogo usado pela comparação (`FormulationCatalog`, ADR 0017, item 4): quando o modelo e as análises tocam numa
destas diferenças, a comparação a traz como explicação, com o desvio esperado e onde ler. É a parte didática da
comparação. Os números vêm de [../estudo-opensees.md](../estudo-opensees.md) e de [../benchmarks.md](../benchmarks.md).

Sobre as referências: todas foram conferidas. As que já constavam de [../referencias.md](../referencias.md) têm a seção
conferida no acervo. Os sete artigos (periódico, volume, número e páginas) e o capítulo 1 de Timoshenko e Gere foram
conferidos em 02/12/2026 nas bases das editoras e nos sumários publicados. Em 03/12/2026, os capítulos 9 de Cook, Malkus
e Plesha (3ª ed.) e de McGuire, Gallagher e Ziemian (2ª ed.) foram conferidos nos sumários dos exemplares do acervo
(issue #49). Passam ao cadastro único de bibliografia quando ele existir (ADR 0019, item 5, previsto para a v0.4).

## Deformação por cortante: Timoshenko × Euler-Bernoulli

Identificador: `cortante` (passo da trilha: `opensees.diferenca.cortante`). *Shear deformation: Timoshenko × Euler-Bernoulli.*

| | |
| --- | --- |
| **Reação** | Barra de Timoshenko quando a seção tem área de cisalhamento (Asy, Asz); sem ela, Euler-Bernoulli. |
| **OpenSees** | O elasticBeamColumn é de Euler-Bernoulli; a ponte exporta ElasticTimoshenkoBeam para as barras com área de cisalhamento, que tem a mesma rigidez exata. |
| **Desvio esperado** | Nulo entre os motores (mesma formulação). Entre as duas teorias, a parcela do cortante é da ordem de Φ = 12·E·I/(G·As·L²) da flecha de flexão. |
| **Aparece em** | deslocamentos, rotações, forças nas pontas das barras, momentos nas pontas das barras, períodos |

A viga de Euler-Bernoulli supõe que a seção continua perpendicular ao eixo; a de Timoshenko acrescenta a distorção do cortante, que aumenta as flechas e redistribui esforços nas barras curtas e altas. Com a mesma área de cisalhamento os dois motores usam a mesma matriz e devem coincidir; desvio aqui indica área de cisalhamento ou módulo G diferente, não erro de um dos motores.

*Euler-Bernoulli beams keep sections normal to the axis; Timoshenko beams add shear distortion, which increases deflections and redistributes forces in short, deep members. With the same shear area both engines use the same matrix and should match.*

Referências:

- LOGAN, D. L. A First Course in the Finite Element Method, 4ª ed. Thomson, 2007, seção 4.1 (viga de Timoshenko, eq. 4.1.15o, Exemplo 4.5).

## 2ª ordem: P-Delta com P-δ × transformação P-Delta × corrotacional

Identificador: `segunda-ordem` (passo da trilha: `opensees.diferenca.segunda-ordem`). *Second order: P-Delta with P-δ × P-Delta transformation × corotational.*

| | |
| --- | --- |
| **Reação** | Rigidez geométrica consistente da barra, com o esforço normal iterado: inclui o efeito global (P-Δ, deslocamento relativo das pontas) e o local (P-δ, curvatura da barra entre os nós). Deslocamentos pequenos. |
| **OpenSees** | A ponte exporta a transformação geométrica PDelta, que só tem o P-Δ da corda. A transformação Corotational é não linear completa (grandes deslocamentos) e também não tem o P-δ dentro de um elemento elástico. |
| **Desvio esperado** | Pilar em balanço com P = 0,5·Pcr (docs/estudo-opensees.md): com 1 elemento, o OpenSees erra −14,5% no deslocamento do topo e o Reação −0,35%; com 4, −1,3% e −0,002%; com 8, −0,3% e −0,0001%. |
| **Aparece em** | deslocamentos, rotações, momentos de reação, momentos nas pontas das barras, forças nas pontas das barras |

Com uma barra por pilar, o OpenSees despreza a perda de rigidez à flexão da barra comprimida entre os nós, e o Reação não. Os dois convergem para a mesma solução quando as barras comprimidas são divididas: o P-δ de uma barra vira P-Δ das barras menores. É a diferença esperada, não erro; para comparar, divida os pilares em 4 ou mais.

*With one element per column OpenSees ignores the loss of bending stiffness of the compressed member between nodes (P-δ); Reação includes it. Both converge to the same solution as compressed members are subdivided.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seções 14.1 e 14.2 (rigidez de tensões, eq. 14.2-9).
- TIMOSHENKO, S. P.; GERE, J. M. Theory of Elastic Stability, 2ª ed. McGraw-Hill, 1961, cap. 1, Beam-columns (vigas-coluna), a partir da p. 1.
- McGUIRE, W.; GALLAGHER, R. H.; ZIEMIAN, R. D. Matrix Structural Analysis, 2ª ed. Wiley, 2000, cap. 9, Geometric Nonlinear and Elastic Critical Load Analysis, p. 242–268.
- CRISFIELD, M. A. A consistent co-rotational formulation for non-linear, three-dimensional, beam-elements. Computer Methods in Applied Mechanics and Engineering, v. 81, n. 2, 1990, p. 131–150.

## Tirante em 2ª ordem: rigidez geométrica N/L × treliça bilinear sem rigidez geométrica

Identificador: `tirante-segunda-ordem` (passo da trilha: `opensees.diferenca.tirante-segunda-ordem`). *Tension tie in second order: geometric stiffness N/L × bilinear truss without geometric stiffness.*

| | |
| --- | --- |
| **Reação** | A barra só de tração que trabalha entra no P-Delta como as outras, com a rigidez geométrica N/L da corda; a frouxa sai da estrutura e a carga dela vai aos nós. |
| **OpenSees** | A ponte exporta o tirante como treliça (Truss) de material bilinear, resolvida por Newton junto com as barras de transformação PDelta. A Truss do OpenSees não tem rigidez geométrica. A treliça corrotacional (corotTruss), que tem, é de grandes deslocamentos: junto com pórticos de transformação PDelta (linearizados) a análise fica inconsistente e, no galpão de exemplo, a força nos tirantes sai 3 a 4 vezes maior; por isso não é usada. Com tudo corrotacional (pórticos Corotational e tirantes corotTruss), o OpenSees coincide com a análise de grandes deslocamentos do Reação (força nos tirantes igual em 4 algarismos). |
| **Desvio esperado** | Galpão de exemplo, ELU 02 em 2ª ordem: deslocamentos 2,2·10⁻³ (1,3·10⁻³ com treliça comum); forças nos tirantes 10⁻⁴. |
| **Aparece em** | deslocamentos, rotações, forças de reação, forças nas pontas das barras, momentos nas pontas das barras |

Falta ao OpenSees só o P-Δ do próprio tirante, que é pequeno e enrijece (tração): os deslocamentos dele saem um pouco maiores. No galpão de exemplo (ELU 02 em 2ª ordem, os oito tirantes trabalhando) a diferença entre os motores sobe de 1,3·10⁻³ (diagonais como treliça comum, só a diferença da 2ª ordem dos pórticos) para 2,2·10⁻³ nos deslocamentos; a força nos tirantes difere 10⁻⁴. A barra só de compressão em 2ª ordem fica bloqueada: nela a rigidez geométrica que falta desestabiliza.

*Only the tie's own P-Δ is missing in OpenSees; it is small and stiffening (tension). In the example shed (ULS 02, second order, all eight ties working) the engine difference grows from 1.3e-3 (plain truss diagonals, frame second-order difference only) to 2.2e-3 in displacements; tie forces differ 1e-4. Compression-only members stay blocked in second order.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seções 14.1 e 14.2 (rigidez de tensões, eq. 14.2-9).
- CRISFIELD, M. A. A consistent co-rotational formulation for non-linear, three-dimensional, beam-elements. Computer Methods in Applied Mechanics and Engineering, v. 81, n. 2, 1990, p. 131–150.

## Flambagem linear: rigidez geométrica consistente × elemento com P-δ do OpenSees

Identificador: `flambagem` (passo da trilha: `opensees.diferenca.flambagem`). *Linear buckling: consistent geometric stiffness × OpenSees element with P-δ.*

| | |
| --- | --- |
| **Reação** | Autovalores de (K + λ·Kg)·φ = 0, com a rigidez geométrica consistente da barra (P-Δ e P-δ, funções de forma cúbicas) feita com os esforços normais do caso de carga em análise linear. |
| **OpenSees** | Não tem a análise de autovalores de flambagem. A ponte extrai do OpenSees a rigidez do modelo com a carga vezes 0, +1 e −1 (printA), nas barras contínuas com o dispBeamColumnNL (P-δ dentro da barra, funções de forma cúbicas) e transformação PDelta, e toma Kg = (T(+1) − T(−1))/2; o Reação resolve os autovalores. A parte ímpar cancela os termos quadráticos dos deslocamentos antes da flambagem. Barras com rótula, mola, cortante ou seção variável ficam com o elasticBeamColumn (Kg só da corda). |
| **Desvio esperado** | Pilar e treliça: 10⁻¹⁰. Pórtico com 4 elementos por barra: 5·10⁻⁴ a 9·10⁻³; com 1 elemento por barra, alguns por cento nos modos superiores. |
| **Aparece em** | fatores de flambagem |

Em barra sem flexão antes da flambagem (pilar, treliça) as duas Kg são a mesma: pilar em balanço com 1 elemento, +0,7522% nos dois. Na barra fletida antes da flambagem, o elemento não linear tem ainda um termo de acoplamento axial-flexão proporcional a E·A·v′ dos deslocamentos de 1ª ordem, que também é linear na carga e a flambagem linear do Reação não tem: com uma barra por lado o desvio chega a alguns por cento nos modos superiores; com 4 elementos por barra, 5·10⁻⁴ a 9·10⁻³. Divida as barras fletidas para comparar. Executável sem printA -ret: Kg só da corda. A extração é densa e vale até 3000 equações.

*Members without bending before buckling (columns, trusses): identical geometric stiffness (cantilever, 1 element: +0.7522% in both). Bent members: the OpenSees nonlinear element adds an axial-bending coupling term proportional to E·A·v′, also linear in the load, absent from Reação's linear buckling; a few percent in higher modes with one element per member, 5e-4 to 9e-3 with 4 elements.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seção 14.5 (flambagem, eqs. 14.5-2 a 14.5-5).
- McGUIRE, W.; GALLAGHER, R. H.; ZIEMIAN, R. D. Matrix Structural Analysis, 2ª ed. Wiley, 2000, cap. 9, Geometric Nonlinear and Elastic Critical Load Analysis, p. 242–268.
- TIMOSHENKO, S. P.; GERE, J. M. Theory of Elastic Stability, 2ª ed. McGraw-Hill, 1961, cap. 1, Beam-columns (vigas-coluna), a partir da p. 1.

## Massa das barras: consistente × concentrada

Identificador: `massa` (passo da trilha: `opensees.diferenca.massa`). *Member mass: consistent × lumped.*

| | |
| --- | --- |
| **Reação** | Massa consistente com as funções de forma da barra (padrão) ou concentrada: metade da massa da barra em cada nó, só nas translações. |
| **OpenSees** | Massa concentrada por padrão (-mass); consistente com -cMass, que usa a constante de torção J no lugar do momento polar na inércia de torção. A ponte exporta a mesma opção escolhida no Reação e, na consistente, põe a diferença da inércia de torção, ρ·(Iy + Iz − A·J/A), num elemento auxiliar em paralelo (rigidez e massa de translação 10⁻¹² das da barra); o trecho rígido vai por nó e rigidLink, porque a massa do OpenSees não acompanha o -jntOffset. |
| **Desvio esperado** | Nulo (10⁻⁸), na concentrada e na consistente, também nos modos de torção de perfil aberto (balanço de 4 m do teste da ponte: 75,8 rad/s nos dois motores, exato 75,3). |
| **Aparece em** | períodos, formas dos modos |

A massa consistente acopla translações e rotações e dá frequências por cima; a concentrada dá por baixo. As duas convergem com o refino. Com o elemento auxiliar da torção e o trecho rígido por nó, as matrizes dos dois motores são iguais, também em perfil aberto (em que J é centenas de vezes menor que Iy + Iz e, sem a correção, os modos de torção das barras sairiam em frequência muito mais alta no OpenSees). A massa consistente em barra com rótula, ligação semirrígida, cortante ou seção variável continua bloqueada.

*Consistent mass couples translations and rotations and overestimates frequencies; lumped mass underestimates them; both converge with refinement. OpenSees uses the torsion constant J for torsional inertia; the bridge adds the difference up to the polar moment in a parallel auxiliary element and models rigid offsets with nodes and rigidLink, so both matrices are identical.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seção 13.3 (massa consistente e concentrada, eqs. 13.3-1 a 13.3-3).

## Cascas: membrana com modos incompatíveis e flexão MITC4 × ASDShellQ4

Identificador: `casca` (passo da trilha: `opensees.diferenca.casca`). *Shells: incompatible-mode membrane and MITC4 bending × ASDShellQ4.*

| | |
| --- | --- |
| **Reação** | Quadrilátero plano: membrana com modos incompatíveis (QM6), flexão de Mindlin com interpolação mista do cortante (MITC4) e rigidez de rotação em torno da normal (drilling, Hughes–Brezzi). Massa concentrada ρ·t·A/4 nas translações. |
| **OpenSees** | A ponte exporta o ASDShellQ4 (padrão, linear) com a seção ElasticMembranePlateSection: membrana com deformação assumida (EAS) e drilling próprio, flexão de Mindlin com cortante assumido. Das cascas do OpenSees 3.8 é a mais próxima do Reação; o ShellMITC4 tem membrana bilinear sem enriquecimento e fica mais longe nas chapas dobradas; o ShellDKGQ é de placa fina. |
| **Desvio esperado** | Testes da ponte (malha distorcida): deslocamentos e períodos até 3·10⁻⁴; reações nodais no engaste da chapa dobrada até 2% (resultante igual). |
| **Aparece em** | deslocamentos, rotações, reações, períodos, formas dos modos |

Os dois elementos convergem para a mesma solução com o refino, mas não são iguais elemento a elemento. Em malha distorcida, deslocamentos, rotações e períodos diferem na quarta casa (placa plana e chapa dobrada dos testes da ponte: até 3·10⁻⁴). Em chapa dobrada engastada, a divisão da reação entre os nós do engaste difere até 2%, com a mesma resultante: o elemento junto ao apoio distribui a força de modo diferente. A diferença é de formulação, não erro. Triângulo e placa fina (DKT) do Reação não são exportados.

*Both elements converge with refinement but differ element by element. On distorted meshes displacements, rotations and periods differ in the fourth digit (up to 3e-4 in the bridge tests). On a clamped folded plate the split of the reaction among the clamped nodes differs up to 2%, with the same resultant.*

Referências:

- BATHE, K.-J.; DVORKIN, E. N. A four-node plate bending element based on Mindlin/Reissner plate theory and a mixed interpolation. International Journal for Numerical Methods in Engineering, v. 21, n. 2, 1985, p. 367–383.
- DVORKIN, E. N.; BATHE, K.-J. A continuum mechanics based four-node shell element for general non-linear analysis. Engineering Computations, v. 1, n. 1, 1984, p. 77–88.

## Seções de fibras: integração ao longo da barra, discretização da seção e lei do material

Identificador: `fibras` (passo da trilha: `opensees.diferenca.fibras`). *Fiber sections: integration along the member, section discretization and material law.*

| | |
| --- | --- |
| **Reação** | Elemento formulado em forças com pontos de Gauss–Lobatto; concreto com a parábola-retângulo da NBR 6118. |
| **OpenSees** | forceBeamColumn com a regra de integração escolhida; materiais Concrete01, Steel01 e muitos outros. |
| **Desvio esperado** | Aço bilinear: igual em todos os algarismos. Concreto armado: igual até o esmagamento; depois, até 2,4% no pushover do estudo. |
| **Aparece em** | deslocamentos, forças nas pontas das barras, momentos nas pontas das barras |

A resposta de um elemento de fibras depende do número de pontos de integração ao longo da barra, do número de fibras da seção e da lei tensão–deformação. Com os mesmos pontos, as mesmas fibras e a mesma lei, os motores coincidem; a diferença vista no estudo veio só da lei do concreto depois do esmagamento (o Concrete01 mantém a tensão residual; a parábola-retângulo zera). Esta versão da ponte não exporta fibras.

*A fiber element's response depends on the integration points along the member, the number of fibers and the stress–strain law. With the same choices the engines match. Fibers are not exported in this version of the bridge.*

Referências:

- SPACONE, E.; FILIPPOU, F. C.; TAUCER, F. F. Fibre beam–column model for non-linear analysis of R/C frames: Part I. Formulation. Earthquake Engineering and Structural Dynamics, v. 25, n. 7, 1996, p. 711–725.
- NEUENHOFER, A.; FILIPPOU, F. C. Evaluation of nonlinear frame finite-element models. Journal of Structural Engineering (ASCE), v. 123, n. 7, 1997, p. 958–966.
- SCOTT, M. H.; FENVES, G. L. Plastic hinge integration methods for force-based beam–column elements. Journal of Structural Engineering (ASCE), v. 132, n. 2, 2006, p. 244–252.

## Ligação semirrígida: condensação estática × elemento formulado em forças

Identificador: `ligacao-semirrigida` (passo da trilha: `opensees.diferenca.ligacao-semirrigida`). *Semi-rigid connection: static condensation × force-based element.*

| | |
| --- | --- |
| **Reação** | A mola de rotação da ponta entra em série com a barra por condensação estática da matriz de rigidez. |
| **OpenSees** | A ponte exporta um forceBeamColumn com integração definida ponto a ponto: três pontos de Gauss–Legendre com a seção elástica e, em cada ponta com mola, um ponto que só tem a flexibilidade da mola (rigidez de seção k·L, peso 1). |
| **Desvio esperado** | Nulo (arredondamento). |
| **Aparece em** | deslocamentos, rotações, momentos nas pontas das barras, períodos |

As duas formas são exatas para a barra elástica com molas nas pontas: somar flexibilidades (formulação em forças) é o mesmo que condensar a rigidez. A carga uniforme na barra inteira também é integrada exatamente pelos três pontos de Gauss; carga concentrada ou parcial não seria, e por isso bloqueia a exportação. A alternativa usual no OpenSees, um nó duplicado com mola zeroLength e equalDOF, não foi usada porque encadeia restrições quando o nó já depende de outro.

*Both are exact for an elastic member with end springs: adding flexibilities equals condensing stiffness. Uniform load on the whole member is integrated exactly; point or partial loads would not be, so they block the export.*

Referências:

- NEUENHOFER, A.; FILIPPOU, F. C. Evaluation of nonlinear frame finite-element models. Journal of Structural Engineering (ASCE), v. 123, n. 7, 1997, p. 958–966.
- SCOTT, M. H.; FENVES, G. L. Plastic hinge integration methods for force-based beam–column elements. Journal of Structural Engineering (ASCE), v. 132, n. 2, 2006, p. 244–252.

## Restrições entre nós: eliminação exata × molas de penalidade

Identificador: `restricoes` (passo da trilha: `opensees.diferenca.restricoes`). *Constraints between nodes: exact elimination × penalty springs.*

| | |
| --- | --- |
| **Reação** | Diafragma, igualdade de graus de liberdade e corpo rígido por eliminação dos graus dependentes (exata). |
| **OpenSees** | A ponte usa equalDOF, rigidDiaphragm e rigidLink com o tratamento Transformation, também exato, que aceita uma restrição por nó dependente e não aceita restrições encadeadas; com um nó dependente de duas restrições (graus diferentes), as análises estáticas vão com multiplicadores de Lagrange, também exatos. Muitos modelos publicados ligam nós por molas elásticas muito rígidas (penalidade). |
| **Desvio esperado** | Pela ponte: nulo. Contra os pórticos SMF originais (molas de 10⁹): até 0,02% nos quatro primeiros períodos e 0,05% nos demais (docs/benchmarks.md). |
| **Aparece em** | deslocamentos, períodos, formas dos modos |

A eliminação e a transformação impõem a restrição exatamente. A penalidade troca a restrição por uma mola rígida: sobra uma flexibilidade pequena e a matriz fica mal condicionada se a mola for rígida demais. Ao comparar o Reação com um modelo do OpenSees feito à mão com molas de 10⁹, espera-se desvio pequeno, que some quando a mola é enrijecida.

*Elimination and transformation enforce the constraint exactly. Penalty replaces it with a stiff spring, leaving a small flexibility. Published OpenSees models with 1e9 springs differ slightly from an exact constraint.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, cap. 9, Constraints (9.1 transformações, 9.2 multiplicadores de Lagrange, 9.3 penalidade), p. 272–292.

## Base elástica: matriz consistente × molas concentradas

Identificador: `base-elastica` (passo da trilha: `opensees.diferenca.base-elastica`). *Elastic foundation: consistent matrix × lumped springs.*

| | |
| --- | --- |
| **Reação** | A barra sobre base de Winkler é um superelemento de 32 trechos, cada um com a matriz consistente da base (funções de forma cúbicas na flexão, lineares no eixo), condensado nas pontas; confere com as soluções de Hetényi em 10⁻⁴. |
| **OpenSees** | O OpenSees não tem barra sobre base elástica. A ponte divide a barra em 128 elementos elásticos iguais e põe em cada nó uma mola zeroLength nos eixos locais com a base concentrada (k·h/2 de cada trecho vizinho; base variável em degraus, como nos 32 trechos do Reação). A mola do nó da ponta conta no esforço da ponta da barra. |
| **Desvio esperado** | Com 128 trechos: viga com βL = 5 até 10⁻⁴; estaca inclinada com base crescente até 5·10⁻⁴ (testes da ponte). |
| **Aparece em** | deslocamentos, rotações, esforços nas pontas |

As molas concentradas convergem para a base contínua com o quadrado do trecho (h²); a matriz consistente também, mais depressa. Com 128 trechos, deslocamentos, reações e esforços nas pontas diferem de 10⁻⁵ a 5·10⁻⁴ da escala de cada grandeza (mais na estaca de solo rígido); a diferença é da discretização, não erro de um dos motores. Só a estática de 1ª ordem e a base que age nos dois sentidos passam pela ponte.

*Lumped springs converge to the continuous foundation with h²; the consistent matrix converges faster. With 128 segments, displacements, reactions and end forces differ by 1e-5 to 5e-4 of each quantity's scale.*

Referências:

- HETÉNYI, M. Beams on Elastic Foundation. University of Michigan Press, 1946, cap. II (viga de comprimento infinito) e cap. III (viga de comprimento finito) (citada de memória; conferir).


## Hexaedros: modos incompatíveis × um ponto estabilizado (SSPbrick)

Identificador: `hexaedro` (passo da trilha: `opensees.diferenca.hexaedro`). *Hexahedra: incompatible modes × stabilized single point (SSPbrick).*

| | |
| --- | --- |
| **Reação** | Hexaedro de 8 nós com modos incompatíveis (Wilson, Taylor, Doherty e Ghaboussi, com a correção de Taylor, Beresford e Wilson), Gauss 2 × 2 × 2; massa concentrada HRZ. |
| **OpenSees** | A ponte exporta o SSPbrick: um ponto de integração com estabilização de modos espúrios baseada em deformação assumida, que imita a resposta à flexão dos modos incompatíveis. Massa e peso próprio vão aos nós com as parcelas do Reação. Dos hexaedros do OpenSees 3.8 é o mais próximo; stdBrick e bbarBrick travam na flexão (16% a 22% num balanço). |
| **Desvio esperado** | Balanço de 8 × 2 × 3 hexaedros: deslocamentos e períodos até 10⁻³; reações nodais no engaste até 2% (resultante igual). |
| **Aparece em** | deslocamentos, reações, períodos, formas dos modos |

Os dois elementos passam no teste da placa e convergem para a mesma solução, mas não são iguais elemento a elemento. Num balanço de 8 × 2 × 3 blocos, os deslocamentos diferem em 7·10⁻⁴ e a divisão da reação entre os nós do engaste até 2%, com a mesma resultante, como nas cascas. A diferença é de formulação, não erro.

*Both elements pass the patch test and converge to the same solution but differ element by element. On an 8 × 2 × 3 cantilever displacements differ by 7e-4 and the split of the reaction among clamped nodes by up to 2%, with the same resultant.*

Referências:

- WILSON, E. L.; TAYLOR, R. L.; DOHERTY, W. P.; GHABOUSSI, J. Incompatible displacement models. Numerical and Computer Methods in Structural Mechanics, Academic Press, 1973, p. 43–57 (citada de memória; conferir).
- McGANN, C. R.; ARDUINO, P.; MACKENZIE-HELNWEIN, P. A stabilized single-point finite element formulation for three-dimensional dynamic analysis of saturated soils. Computers and Geotechnics, v. 66, 2015, p. 126–141 (citada de memória; conferir).
