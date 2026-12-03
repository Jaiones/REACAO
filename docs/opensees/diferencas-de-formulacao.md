# Diferenças de formulação conhecidas: Reação × OpenSees

Catálogo usado pela comparação (`FormulationCatalog`, ADR 0017, item 4): quando o modelo e as análises tocam numa
destas diferenças, a comparação a traz como explicação, com o desvio esperado e onde ler. É a parte didática da
comparação. Os números vêm de [../estudo-opensees.md](../estudo-opensees.md) e de [../benchmarks.md](../benchmarks.md).

Sobre as referências: as que já constam de [../referencias.md](../referencias.md) têm a seção conferida no acervo. As
marcadas "citada de memória; conferir" (campo `Verified = false`) têm autor, título, edição ou periódico e capítulo ou
páginas do artigo dados de memória e **precisam ser conferidas no exemplar**, quando então ganham a página do livro.
Passam ao cadastro único de bibliografia quando ele existir (ADR 0019, item 5).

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
- TIMOSHENKO, S. P.; GERE, J. M. Theory of Elastic Stability, 2ª ed. McGraw-Hill, 1961, cap. 1 (vigas-coluna) (citada de memória; conferir).
- McGUIRE, W.; GALLAGHER, R. H.; ZIEMIAN, R. D. Matrix Structural Analysis, 2ª ed. Wiley, 2000, cap. 9 (análise não linear geométrica e carga crítica elástica) (citada de memória; conferir).
- CRISFIELD, M. A. A consistent co-rotational formulation for non-linear, three-dimensional, beam-elements. Computer Methods in Applied Mechanics and Engineering, v. 81, 1990, p. 131–150 (citada de memória; conferir).

## Flambagem linear: o OpenSees não tem a análise de autovalores

Identificador: `flambagem` (passo da trilha: `opensees.diferenca.flambagem`). *Linear buckling: OpenSees has no eigenvalue buckling analysis.*

| | |
| --- | --- |
| **Reação** | Autovalores de (K + λ·Kg)·φ = 0, com a rigidez geométrica dos esforços do caso de carga em análise linear. |
| **OpenSees** | Não tem a análise. A carga crítica só sai de uma análise não linear incremental, que inclui as deformações anteriores à flambagem. |
| **Desvio esperado** | Sem comparação direta. |
| **Aparece em** | fatores de flambagem |

A flambagem linear é uma análise própria do Reação; por isso o modo OpenSees fica bloqueado quando ela é pedida. A conferência independente possível é a 2ª ordem: perto da carga crítica os deslocamentos crescem sem limite nos dois motores.

*Linear buckling is specific to Reação; OpenSees mode is blocked when it is requested. Second-order analysis is the available cross-check.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seção 14.5 (flambagem, eqs. 14.5-2 a 14.5-5).
- TIMOSHENKO, S. P.; GERE, J. M. Theory of Elastic Stability, 2ª ed. McGraw-Hill, 1961, cap. 1 (vigas-coluna) (citada de memória; conferir).

## Massa das barras: consistente × concentrada

Identificador: `massa` (passo da trilha: `opensees.diferenca.massa`). *Member mass: consistent × lumped.*

| | |
| --- | --- |
| **Reação** | Massa consistente com as funções de forma da barra (padrão) ou concentrada: metade da massa da barra em cada nó, só nas translações. |
| **OpenSees** | Massa concentrada por padrão (-mass); consistente com -cMass. A ponte exporta a mesma opção escolhida no Reação. |
| **Desvio esperado** | Concentrada: nulo. Consistente: nulo nos modos de flexão e axiais e em seção circular; em perfil aberto os modos de torção das barras mudam de lugar (balanço de 4 m do teste da ponte: 1º modo de torção a 75,8 rad/s no Reação, exato 75,3; no OpenSees ele sai da faixa dos primeiros modos). |
| **Aparece em** | períodos, formas dos modos |

A massa consistente acopla translações e rotações e dá frequências por cima; a concentrada dá por baixo. As duas convergem com o refino. Na concentrada os dois motores têm a mesma matriz. Na consistente, as parcelas axial e de flexão são iguais; a inércia de torção da barra não: o Reação usa o momento polar de inércia da seção, ρ·(Iy + Iz), e o OpenSees usa a constante de torção J no lugar dele. Em seção circular (J = Iy + Iz) os dois coincidem; em perfil aberto, em que J é centenas de vezes menor, os modos de torção das barras saem em frequência muito mais alta no OpenSees. A ponte só exporta a massa consistente em barras contínuas, sem rótula, ligação semirrígida, cortante nem trecho rígido.

*Consistent mass couples translations and rotations and overestimates frequencies; lumped mass underestimates them; both converge with refinement. Lumped matrices are identical. In the consistent matrix, axial and bending terms are identical, but torsional inertia is not: Reação uses the polar moment of inertia, OpenSees uses the torsion constant J. They match for circular sections and differ for open sections.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, seção 13.3 (massa consistente e concentrada, eqs. 13.3-1 a 13.3-3).

## Cascas: quadrilátero MITC4 × triângulo e placa fina DKT

Identificador: `casca` (passo da trilha: `opensees.diferenca.casca`). *Shells: MITC4 quadrilateral × DKT triangle and thin plate.*

| | |
| --- | --- |
| **Reação** | Quadrilátero de Mindlin com interpolação mista do cortante (o mesmo princípio do MITC4), triângulo e opção de placa fina (Kirchhoff discreto). |
| **OpenSees** | ShellMITC4 (quadrilátero espesso), ShellDKGQ e ShellDKGT (placa fina de Kirchhoff discreto, quadrilátero e triângulo). |
| **Desvio esperado** | Quadrilátero × ShellMITC4: 10⁻¹³ na placa apoiada do estudo. MITC4 × DKT: depende da relação vão/espessura e da malha. |
| **Aparece em** | deslocamentos, rotações |

O MITC4 inclui a deformação por cortante transversal e evita o travamento por interpolação mista; os elementos DKT impõem a hipótese de Kirchhoff em pontos discretos e desprezam o cortante. Em placa fina os dois convergem para o mesmo resultado; em placa espessa o DKT fica mais rígido. No estudo comparativo o quadrilátero do Reação coincidiu com o ShellMITC4 em 10⁻¹³. Esta versão da ponte ainda não exporta cascas.

*MITC4 includes transverse shear and avoids locking by mixed interpolation; DKT elements impose Kirchhoff's hypothesis at discrete points. They converge for thin plates. Shells are not exported in this version of the bridge.*

Referências:

- BATHE, K.-J.; DVORKIN, E. N. A four-node plate bending element based on Mindlin/Reissner plate theory and a mixed interpolation. International Journal for Numerical Methods in Engineering, v. 21, 1985, p. 367–383 (citada de memória; conferir).
- DVORKIN, E. N.; BATHE, K.-J. A continuum mechanics based four-node shell element for general non-linear analysis. Engineering Computations, v. 1, 1984, p. 77–88 (citada de memória; conferir).
- BATOZ, J.-L.; BATHE, K.-J.; HO, L.-W. A study of three-node triangular plate bending elements. International Journal for Numerical Methods in Engineering, v. 15, 1980, p. 1771–1812 (citada de memória; conferir).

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

- SPACONE, E.; FILIPPOU, F. C.; TAUCER, F. F. Fibre beam–column model for non-linear analysis of R/C frames: Part I. Formulation. Earthquake Engineering and Structural Dynamics, v. 25, 1996, p. 711–725 (citada de memória; conferir).
- NEUENHOFER, A.; FILIPPOU, F. C. Evaluation of nonlinear frame finite-element models. Journal of Structural Engineering (ASCE), v. 123, n. 7, 1997, p. 958–966 (citada de memória; conferir).
- SCOTT, M. H.; FENVES, G. L. Plastic hinge integration methods for force-based beam–column elements. Journal of Structural Engineering (ASCE), v. 132, n. 2, 2006, p. 244–252 (citada de memória; conferir).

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

- NEUENHOFER, A.; FILIPPOU, F. C. Evaluation of nonlinear frame finite-element models. Journal of Structural Engineering (ASCE), v. 123, n. 7, 1997, p. 958–966 (citada de memória; conferir).
- SCOTT, M. H.; FENVES, G. L. Plastic hinge integration methods for force-based beam–column elements. Journal of Structural Engineering (ASCE), v. 132, n. 2, 2006, p. 244–252 (citada de memória; conferir).

## Restrições entre nós: eliminação exata × molas de penalidade

Identificador: `restricoes` (passo da trilha: `opensees.diferenca.restricoes`). *Constraints between nodes: exact elimination × penalty springs.*

| | |
| --- | --- |
| **Reação** | Diafragma, igualdade de graus de liberdade e corpo rígido por eliminação dos graus dependentes (exata). |
| **OpenSees** | A ponte usa equalDOF, rigidDiaphragm e rigidLink com o tratamento Transformation, também exato, que aceita uma restrição por nó dependente e não aceita restrições encadeadas. Muitos modelos publicados ligam nós por molas elásticas muito rígidas (penalidade). |
| **Desvio esperado** | Pela ponte: nulo. Contra os pórticos SMF originais (molas de 10⁹): até 0,02% nos quatro primeiros períodos e 0,05% nos demais (docs/benchmarks.md). |
| **Aparece em** | deslocamentos, períodos, formas dos modos |

A eliminação e a transformação impõem a restrição exatamente. A penalidade troca a restrição por uma mola rígida: sobra uma flexibilidade pequena e a matriz fica mal condicionada se a mola for rígida demais. Ao comparar o Reação com um modelo do OpenSees feito à mão com molas de 10⁹, espera-se desvio pequeno, que some quando a mola é enrijecida.

*Elimination and transformation enforce the constraint exactly. Penalty replaces it with a stiff spring, leaving a small flexibility. Published OpenSees models with 1e9 springs differ slightly from an exact constraint.*

Referências:

- COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. Concepts and Applications of Finite Element Analysis, 3ª ed. Wiley, 1989, cap. 9 (restrições: transformação, multiplicadores de Lagrange e penalidade) (citada de memória; conferir).
