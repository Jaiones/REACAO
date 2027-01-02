# Referências técnicas

Os livros e as normas **não ficam neste repositório** (ele é público e o material tem direitos autorais). Aqui ficam só as referências bibliográficas e onde cada assunto está, para orientar o desenvolvimento.

Índice detalhado por capítulo e página: [Reação — Dossiê de Referência](https://claude.ai/artifact/Bw72iTUtmPZXTfyUa8NhLV) (privado do mantenedor).

## Análise estrutural (núcleo do solver)

| Obra | Capítulos mais usados | Módulo |
| --- | --- | --- |
| MARTHA, L. F. *Métodos Básicos da Análise de Estruturas*. PUC-Rio. | 2.5 (recalques), 3 (idealização de barras, cortante e torção), 4 (PFV, rigidez local e engastamento perfeito, Figura 4.45), 6 (método dos deslocamentos), 7 (articulações), apêndice A (sinais) | Motores de cálculo |
| LOGAN, D. L. *A First Course in the Finite Element Method*. 4ª ed. Thomson, 2007. | 3.7 (treliça espacial), 3.9 e 5.3 (apoios inclinados), 4.1 (viga de Timoshenko, eq. 4.1.15o, Exemplo 4.5), 4.6 (rótula), 5.4 (grelha), 5.5 (barra no espaço: rigidez 12×12, cossenos diretores, Exemplos 5.7 e 5.8), 16.2, 16.4 e 16.6 (massa de barra e de viga, frequências naturais, Exemplos 16.3, 16.5 e 16.6) | Motores, benchmarks |
| COOK, R. D.; MALKUS, D. S.; PLESHA, M. E. *Concepts and Applications of Finite Element Analysis*. 3ª ed. Wiley, 1989. | 13.3 (massa consistente e concentrada, eqs. 13.3-1 a 13.3-3), 13.5 (frequências e modos), 13.7 (condensação de Guyan), 14.1 e 14.2 (rigidez de tensões, eq. 14.2-9), 14.5 (flambagem, eqs. 14.5-2 a 14.5-10 e exemplo da p. 443–444). PDF digitalizado: lido pelas imagens das páginas | Motores (P-Delta, flambagem, modal) |
| HIBBELER, R. C. *Análise das Estruturas*. 8ª ed. Pearson. | 14 (treliças pela rigidez), 15 (vigas), 16 (pórtico plano), 13 (seção variável) | Motores, benchmarks |
| GERE, J. M. *Mecânica dos Materiais*. Thomson. | 9 (deflexões), 10 (hiperestáticas), 11 (colunas), 12 (propriedades de seções) | Benchmarks, seções |
| TIMOSHENKO, S.; GOODIER, J. N. *Teoria da Elasticidade*. 3ª ed. | 2, 3, 7, 8 | Cascas e túnel (futuro) |
| SILVA CASTILLO, C. *Eficacia del Software Educativo en el Análisis Estructural Clásico*. UNP, 2017. | 10 problemas resolvidos à mão e no Ftool | Benchmarks |

### Validação

| Obra | Uso | Módulo |
| --- | --- | --- |
| AUTODESK. *Robot Structural Analysis Verification Manual — Comparison with AFNOR benchmarks*. 2025. | Casos SSLL01 a SSLL16 (barras, estática linear), p. 6–24, com os valores de referência da AFNOR | Benchmarks |
| AFNOR. *Guide de validation des progiciels de calcul de structures*. 1990. | Enunciado original dos casos SSLL | Benchmarks (não está no acervo) |

Fontes de validação consultadas na internet (não ficam no repositório; URLs em `docs/benchmarks.md`): guia de validação SSLL da ICAB, manual de validação do Code_Aster (EDF), relatório da NRC com exemplos de verificação do SAP2000, artigo da New Steel Construction com as fórmulas de Kleinlogel, Agapaki, Karatzia e Mylonakis (2018) e o exemplo de estaca da Rocscience.

### Manuais de programas (pasta Manuais do acervo)

| Obra | Uso | Módulo |
| --- | --- | --- |
| COMPUTERS AND STRUCTURES. *SAP2000 Basic Analysis Reference Manual*. 2005. | Conferência de critérios do elemento de barra: liberações instáveis, trechos rígidos e liberações na face do apoio, recalques por mola, graus de liberdade sem rigidez | Motores |
| COMPUTERS AND STRUCTURES. *Analysis Verification Examples for SAP2000 and CSiBridge*. 2016. | Exemplos 1-001 a 1-030 (barras), com solução independente | Benchmarks (os 30 exemplos reproduzidos) |
| AUTODESK. *Robot Structural Analysis — Verification Manual for Eurocodes*. 2024. | Exemplos de dimensionamento: EC3 (aço), EC2 (concreto), EC5 (madeira) | Dimensionamento (futuro; o Reação usa as NBR) |
| CYPE INGENIEROS. *CYPE 3D — Memória de cálculo*. 2020. | Hipóteses de análise, tipos de carga e de vinculação, rigidez rotacional de ligações (Sj) | Motores, Ligações (v0.8) |

O manual de referência do SAP2000 e a memória do CYPE 3D não trazem exemplos numéricos; servem para conferir critérios. Os dois manuais de verificação trazem.

### Situação dos PDFs do acervo

- Com texto pesquisável: Logan, Martha, Castillo, McGuire, Gallagher e Ziemian, manual de verificação do Robot.
- Digitalizados, sem texto: Cook, Hibbeler e o manual do SAP2000 (*Análise das Estruturas*). Os exemplos do Hibbeler e os capítulos 13 e 14 do Cook foram lidos das imagens das páginas; o sumário do Cook (cap. 9) também.

### Fontes citadas que ainda não estão no acervo

Citadas nos motores de dinâmica e de não linearidade (fórmulas clássicas, conferidas pelos testes; falta conferir página quando o livro entrar no acervo):

- CHOPRA, A. K. *Dynamics of Structures*. Prentice Hall. Integração exata por trechos (Tabela 5.2.1), osciladores sob El Centro (Figura 6.4.1), análise espectral (cap. 13).
- WILSON, E. L.; DER KIUREGHIAN, A.; BAYO, E. P. A replacement for the SRSS method in seismic analysis. *Earthquake Engineering and Structural Dynamics*, 1981. Combinação CQC.
- CRISFIELD, M. A. *Non-linear Finite Element Analysis of Solids and Structures*, vol. 1. Wiley, 1991. Treliça e viga corrotacionais.
- PAZ, M. *Structural Dynamics: Theory and Computation*. Resposta harmônica.
- LIN, T. Y.; BURNS, N. H. *Design of Prestressed Concrete Structures*. Cargas equivalentes de protensão.
- MACNEAL, R. H.; HARDER, R. L. A proposed standard set of problems to test finite element accuracy. *Finite Elements in Analysis and Design*, 1985. Problemas-padrão de cascas.
- BATHE, K. J.; DVORKIN, E. N. A four-node plate bending element based on Mindlin/Reissner plate theory and a mixed interpolation. *IJNME*, 1985. Elemento MITC4.
- TAYLOR, R. L.; BERESFORD, P. J.; WILSON, E. L. A non-conforming element for stress analysis. *IJNME*, 1976. Modos incompatíveis.
- HUGHES, T. J. R.; BREZZI, F. On drilling degrees of freedom. *CMAME*, 1989.
- TIMOSHENKO, S.; WOINOWSKY-KRIEGER, S. *Theory of Plates and Shells*. Coeficientes de placas retangulares; força concentrada na mesa da nervurada, arts. 35 (p. 143) e 51 (p. 225) e Tabela 37 (falta conferir a página da tabela no exemplar).
- ZIENKIEWICZ, O. C.; ZHU, J. Z. The superconvergent patch recovery and a posteriori error estimates. *IJNME*, 1992. Recuperação de esforços nos nós.
- GEORGE, A.; LIU, J. W. *Computer Solution of Large Sparse Positive Definite Systems*. Prentice-Hall, 1981. Perfil e Cuthill-McKee.
- AMESTOY, P. R.; DAVIS, T. A.; DUFF, I. S. *An Approximate Minimum Degree Ordering Algorithm*. SIAM J. Matrix Anal. Appl., v. 17, n. 4, 1996. Ordem de eliminação.
- DUFF, I. S.; REID, J. K. *The Multifrontal Solution of Indefinite Sparse Symmetric Linear Equations*. ACM TOMS, v. 9, n. 3, 1983. Fatoração esparsa por frentes.
- DAVIS, T. A. *Direct Methods for Sparse Linear Systems*. SIAM, 2006. Árvore de eliminação e fatoração simbólica.
- DLUBAL SOFTWARE. *Verification Example 0073 — Analysis of Plates Subjected to Different Load Types*. 2017 (na pasta Manuais).
- LEE, P. S.; BATHE, K. J. Development of MITC isotropic triangular shell finite elements. *Computers and Structures*, 2004. Elemento MITC3.
- BATHE, K. J.; BOLOURCHI, S. Large displacement analysis of three-dimensional beam structures. *IJNME*, 1979; SIMO, J. C.; VU-QUOC, L., 1986; CRISFIELD, M. A., 1990. Viga curva de 45°.
- COMPUTERS AND STRUCTURES. *SAP2000 Verification Manual* (edição antiga, 20 exemplos; na pasta Manuais). Problemas de MacNeal e Harder com valores teóricos e do programa.
- U.S. NUCLEAR REGULATORY COMMISSION. *SAP2000 Version 8.3.1 — Software Validation Plan and Test Results*. ML063050178, em https://www.nrc.gov/docs/ml0630/ml063050178.pdf. Dados de entrada e resultados dos exemplos de casca 2-008, 2-009, 2-010 e 2-013 do SAP2000.
- COMPUTERS AND STRUCTURES. *SAP2000 Software Verification — Methodology* (revisão 5; na pasta Manuais). Resumo e referência independente de cada exemplo, sem os dados de entrada.
- HARRIS, C. M.; CREDE, C. E. *Shock and Vibration Handbook*. 2ª ed., 1976, tabela 7.7 (via exemplo 2-008 do SAP2000). Períodos da placa em balanço.
- ROARK, R. J.; YOUNG, W. C. *Formulas for Stress and Strain*. 5ª ed., 1975, tabela 29, caso 1b (via exemplo 2-010 do SAP2000). Cilindro com pressão interna.
- JONES, R. M. *Mechanics of Composite Materials*. 2ª ed. Transformação de eixos do material ortotrópico e módulo aparente fora dos eixos (citado de memória: conferir seção e equação).
- BOWLES, J. E. *Foundation Analysis and Design*. 5ª ed. Sapata com carga fora do núcleo central (o resultado sai da estática; citado de memória).
- CLOUGH, R. W.; PENZIEN, J. *Dynamics of Structures*. 2ª ed. Frequência de viga com força axial (citado de memória).
- SZE, K. Y.; LIU, X. H.; LO, S. H. Popular benchmark problems for geometric nonlinear analysis of shells. *Finite Elements in Analysis and Design*, 2004. Faixa em balanço com força na ponta (valores citados de memória e conferidos com a elástica: P·L²/EI = 4 dá 0,670·L e 0,329·L).
- RANKIN, C. C.; BROGAN, F. A. An element independent corotational procedure for the treatment of large rotations. *Journal of Pressure Vessel Technology*, 1986. Formulação corrotacional das cascas (citado de memória).
- LARSA. *LARSA 4D Sample and Verification Problems*, em https://www.larsa4d.com/download/manuals/larsa4d/2025R2/LARSA4D_VerificationProblems.pdf. Problema L28: dados e valores independentes do exemplo 2-014 do SAP2000, com os resultados do SAP2000.
- CRISFIELD, M. A. A fast incremental/iterative solution procedure that handles snap-through. *Computers and Structures*, 1981. Comprimento de arco cilíndrico (citado de memória).
- NEAL, B. G. *The Plastic Methods of Structural Analysis*. 3ª ed. Análise limite com esforço normal (citado de memória; o resultado do teste sai da estática do mecanismo).
- BAŽANT, Z. P.; OH, B. H. "Crack band theory for fracture of concrete". *Matériaux et Constructions*, vol. 16, 1983: regularização do amolecimento pelo tamanho do elemento (citado de memória).
- LEONHARDT, F.; MÖNNIG, E. *Construções de Concreto*, vol. 1: estádio II (citado de memória).
- GHALI, A.; FAVRE, R.; ELBADRY, M. *Concrete Structures: Stresses and Deformations*, 3ª ed., cap. 7: seções fissuradas com fluência (citado de memória; conferir capítulo).
- BARSOUM, R. S.; GALLAGHER, R. H. Finite element analysis of torsional and torsional-flexural stability problems. *IJNME*, 1970. Elemento de viga de parede fina da flambagem lateral (citado de memória).
- TIMOSHENKO, S.; GERE, J. M. *Theory of Elastic Stability*, cap. 6: coeficientes 16,94; 28,3; 4,013; 12,85 e a correção da altura da carga (citados de memória; o programa reproduz os quatro com três algarismos, o que confirma os valores).
- BOWYER, A.; WATSON, D. F. *The Computer Journal*, 1981 (dois artigos). Triangulação de Delaunay por inserção (citado de memória).
- IRVINE, H. M. *Cable Structures*. MIT Press, 1981; PEYROT, A. H.; GOULOIS, A. M. Analysis of cable structures. *Computers and Structures*, 1979. Catenária elástica e estimativa inicial (citados de memória; conferido pela equação da catenária resolvida à parte).
- BAŽANT, Z. P. Prediction of concrete creep effects using age-adjusted effective modulus method. *ACI Journal*, 1972; GHALI, A.; FAVRE, R.; ELBADRY, M. *Concrete Structures: Stresses and Deformations*. Módulo efetivo ajustado (citados de memória).
- BROMS, B. B. Lateral resistance of piles in cohesive soils. *ASCE*, 1964. Mecanismo de estaca curta (citado de memória; o valor do teste sai da estática).
- MATLOCK, H.; REESE, L. C. Generalized solutions for laterally loaded piles. *ASCE*, 1960. Estaca com a reação crescente com a profundidade (coeficientes conferidos com o exemplo do RSPile, `docs/benchmarks.md`).
- WANG, Y. e outros. *Pile Stability Analysis in Soft or Loose Soils*. Purdue, FHWA/IN/JTRP-2022/24, 2022 (fatores de grupo da AASHTO LRFD, 2020, tabela 1.2).
- ARAÚJO, A. G. D. *Provas de carga estática com carregamento lateral em estacas*. UFRN, 2013 (nh de Terzaghi, 1955, tabela 2.2); CINTRA, J. C. A. *Uma análise de provas de carga lateral em estacas*. EESC-USP, 1981 (nh de Davisson, 1970, tabela 4).
- RANDOLPH, M. F.; WROTH, C. P. An analysis of the vertical deformation of pile groups. *Géotechnique*, v. 29, n. 4, 1979. Recalque de uma estaca pela carga da vizinha, ψ = ln(r_m/s)/ln(r_m/r_0).
- MYLONAKIS, G.; GAZETAS, G. Settlement and additional internal forces of grouped piles in layered soil. *Géotechnique*, v. 48, n. 1, 1998. Fator ξ da estaca vizinha.
- ZAYAS, V.; LOW, S. A simple pendulum technique for achieving seismic isolation. *Earthquake Spectra*, 1990 (via manual do SAP2000, Exemplo 20).
- BIGGS, J. M. *Introduction to Structural Dynamics*. Oscilador elastoplástico (citado de memória; o valor do teste sai do balanço de energia).
- WILSON, E. L. et al. Incompatible displacement models, 1973; SAAD, Y. *Iterative Methods for Sparse Linear Systems*. Hexaedro com modos incompatíveis e gradientes conjugados (citados de memória).
- SPACONE, E.; FILIPPOU, F. C.; TAUCER, F. F. Fibre beam-column model. *EESD*, 1996; OWEN, D. R. J.; HINTON, E. *Finite Elements in Plasticity*; SIMO, J. C.; TAYLOR, R. L. *IJNME*, 1986. Fibras, placas em camadas e retorno em estado plano de tensões (citados de memória).
- HODGE, P. G.; BELYTSCHKO, T. Numerical methods for the limit analysis of plates. *Journal of Applied Mechanics*, 1968. Limites 24,86 e 26,54 da placa quadrada apoiada; 25,02 de análises limite posteriores (valores citados de memória: conferir).
- LEISSA, A. W. *Vibration of Plates*. NASA SP-160, 1969. Frequências de placa quadrada em balanço.
- LIVESLEY, R. K.; CHANDLER, D. B. *Stability Functions for Structural Frameworks*. Manchester University Press, 1956 (via manual do SAP2000, Exemplo 18).
- WILKINSON, J. H.; REINSCH, C. *Handbook for Automatic Computation*, vol. II. Springer, 1971. Algoritmos tred2 e tql2.
- Registro de El Centro (1940, N-S): versão de 1559 pontos reproduzida por Chopra, em https://www.vibrationdata.com/elcentro.dat. Os primeiros 8 s estão no projeto de testes (dado público do U.S. Coast and Geodetic Survey).

| Obra | Uso | Situação |
| --- | --- | --- |
| TIMOSHENKO, S.; GERE, J. M. *Theory of Elastic Stability*. McGraw-Hill. | Torção não uniforme (empenamento impedido) | Fórmula deduzida no código e conferida por limites; falta conferir capítulo e página |
| VLASOV, V. Z. *Thin-Walled Elastic Beams*. | Torção não uniforme | Idem |
| HETÉNYI, M. *Beams on Elastic Foundation*. | Base elástica de Winkler | Modelo conferido pelos casos AFNOR SSLL15 e SSLL16; falta conferir capítulo e página |

## Aço

| Obra | Capítulos mais usados | Módulo |
| --- | --- | --- |
| PFEIL, W.; PFEIL, M. *Estruturas de Aço: Dimensionamento Prático*. 8ª ed. LTC (NBR 8800:2008). | 2 a 7 (tração, compressão, flexão, flexocompressão), 3, 4 e 9 (ligações), anexos (perfis) | Dimensionamento aço, Ligações |
| SCI P358. *Joints in Steel Construction: Simple Joints to Eurocode 3*. SCI e BCSA, 2014. | 6.8 e 6.9 (emenda de tubo circular com chapa de topo, exemplo 5), 8 (contraventamento, cartela e sua flambagem) | Ligações (ADR 0165) |
| TAMBOLI, A. R. *Handbook of Structural Steel Connection Design and Details*. 3ª ed. McGraw-Hill. | 2 (ligações axiais, cartela de contraventamento, chapa de cisalhamento longa, alma do apoio) | Ligações (ADR 0165) |

## Catálogos de fabricantes

Os PDFs dos fabricantes não ficam no repositório. Só as cotas dos perfis são transcritas para `src/Reacao.Catalogs/Data`, com a fonte no cabeçalho de cada arquivo (ver `docs/catalogos.md`).

| Catálogo | Conteúdo aproveitado | Arquivo de dados |
| --- | --- | --- |
| GERDAU. *Perfis Estruturais Gerdau: Tabela de Bitolas*. Revisão 11/2018. | Perfis W e HP | `gerdau-w-hp.json` |
| ARCELORMITTAL. *Perfis ArcelorMittal* (catálogo de perfis laminados) e *Guia do Aço*, fev. 2026. | Cantoneiras, perfis U e I | `arcelormittal-perfis.json` |
| ARCELORMITTAL. *Guia do Aço*, fev. 2026, itens 1.2.1 e 1.2.2. | Barras redondas e chatas | `arcelormittal-barras.json` |
| ARCELORMITTAL, Unidade Contagem. *Catálogo de Produtos: Tubos, Perfis e Aços Planos*. | Tubos e perfis formados a frio | `arcelormittal-tubos-dobrados.json` |
| ARCELORMITTAL PROJECTS. *Catálogo Técnico: Tubos Metálicos*. | Tubos com solda helicoidal | `arcelormittal-tubos-helicoidais.json` |
| ISOESTE METÁLICA. *Catálogo Perfis Estruturais* (MKT 03/2013). | U, U enrijecido e L formados a frio | `isoeste.json` |
| VOESTALPINE MEINCOL. *Sistemas Construtivos Metsec* (catálogo Purlins), maio 2022. | Terças Z e C enrijecidas | `meincol.json` |

Conferência de materiais e cotas: GERDAU, *Barras e Perfis* (02/2014) e ARCELORMITTAL, *Perfis e Barras* (2017), tabelas de propriedades mecânicas da NBR 7007; tabelas de dimensões das séries C e S do AISC (ASTM A6).

Torção do perfil I laminado: EL DARWISH, I. A.; JOHNSTON, B. G. Torsion of structural shapes. *Journal of the Structural Division*, ASCE, 1965.

## Concreto (frente paralela)

| Obra | Capítulos mais usados | Módulo |
| --- | --- | --- |
| MACGREGOR, J. G.; WIGHT, J. K. *Reinforced Concrete: Mechanics and Design*. 6ª ed. | 4–7 (flexão, cisalhamento, torção), 9 (ELS), 11–12 (pilares), 17 (bielas e tirantes) | Concreto |
| HSU, T. T. C.; MO, Y. L. *Unified Theory of Concrete Structures*. Wiley. | 2–7 (modelos de treliça, cisalhamento, torção), 9 (MEF) | Concreto, não linear |
| SILVA, R. C.; GIONGO, J. S. *Modelos de Bielas e Tirantes Aplicados a Estruturas de Concreto Armado*. EESC-USP, 2000. | 2–6 | Concreto (regiões D) |
| KIMURA, A. *Informática Aplicada em Estruturas de Concreto Armado*. PINI, 2007. | 2 (combinações), 3 (modelos, nó viga–pilar, efeito construtivo), 6–7 (não linearidade, estabilidade global) | Análise de prédios de concreto |
| SILVA, R. C.; GIONGO, J. S. *Modelos de Bielas e Tirantes Aplicados a Estruturas de Concreto Armado*. EESC-USP, São Carlos, 2000. | 3 (cortante), 4 (vigas-parede), 5 (nós de pórtico), 6 (consolos, dentes Gerber, aberturas) | Regiões D do concreto |
| ALONSO, U. R. *Dimensionamento de Fundações Profundas*. Edgard Blücher, 1989. | 1 (fuste), 2 (blocos), 4 (força horizontal), 5–7 (carga admissível, provas) | Concreto (fundações) |
| PIRES, L. C. C. *Determinação da capacidade de carga do solo: um estudo de caso por meio dos métodos semi-empíricos para fundações por tubulão*. Especialização, UFMG, 2023 (eq. 5 e anexo V, de ALEXANDRE JUNIOR, M. C., AltoQi, 2017). | Tensão admissível pelo SPT e tabela do coeficiente de reação vertical | Concreto (radier) |
| CINTRA, J. C. A.; AOKI, N.; ALBIERO, J. H. *Fundações Diretas: Projeto Geotécnico*. Oficina de Textos, 2011 (citado de memória). | σadm = N/50 MPa, 5 ≤ N ≤ 20 | Concreto (radier) |
| CINTRA, J. C. A.; AOKI, N. *Fundações por Estacas: Projeto Geotécnico*. Oficina de Textos, 2010 (tabelas reproduzidas em SOUSA, D. S., UFMG, 2018). | Aoki-Velloso e Décourt-Quaresma | Concreto (fundações) |
| EL DEBS, M. K. *Concreto Pré-moldado: Fundamentos e Aplicações*. EESC-USP, 2000. | 2–4 (situações transitórias, ligações, seção composta), Anexos | Concreto, Motor |
| ELLIOTT, K. S. *Precast Concrete Structures*. Butterworth-Heinemann, 2002. | 4–9 (lajes, vigas, pilares, paredes, diafragma, ligações) | Concreto |
| ELIGEHAUSEN, R.; MALLÉE, R.; SILVA, J. F. *Anchorage in Concrete Construction*. Ernst & Sohn, 2006. | 4 (modos de ruptura), 14 (dimensionamento) | Ligações |
| BENTUR, A.; MINDESS, S. *Fibre Reinforced Cementitious Composites*. 2ª ed. Taylor & Francis, 2007. | 4 (comportamento), 7 (aço), 14 (dimensionamento, piso sobre o solo) | Concreto com fibras (não há no programa) |

## Referências da rodada de limitações (ADR 0012)

Citadas de memória (autor, obra e assunto); falta conferir edição, capítulo e página no exemplar:

- HETÉNYI, M. *Beams on Elastic Foundation*. University of Michigan Press, 1946: vibração e flambagem de viga sobre base elástica.
- TIMOSHENKO, S.; GOODIER, J. N. *Theory of Elasticity*. 3ª ed. McGraw-Hill: tensões térmicas com deformação impedida; viga em balanço com carga na ponta.
- TIMOSHENKO, S.; GERE, J. M. *Theory of Elastic Stability*. 2ª ed.: viga-coluna em balanço; barra sobre base elástica (art. 2.10); barras rígidas com molas.
- IRVINE, H. M. *Cable Structures*. MIT Press, 1981: catenária e fio pesado pendurado.
- BIGGS, J. M. *Introduction to Structural Dynamics*. McGraw-Hill, 1964: sistema elastoplástico sob carga constante.
- LIN, T. Y.; BURNS, N. H. *Design of Prestressed Concrete Structures*. 3ª ed. Wiley: cargas equivalentes de protensão.

## Fontes da validação de dezembro de 2026

- Planilha "Benchmarks SAP2000 — 3 exemplos completos", montada pelo João a partir das fichas dos exemplos 2-012, 2-015 e 2-020 do *SAP2000 Software Verification* (CSI). Fica fora do repositório; os dados usados estão no comentário de cada teste.
- AUTODESK. *Robot Structural Analysis Verification Manual — Comparison with AFNOR benchmarks*. 2025: casos SSLP, SSLS, SSLV, SDLL e SDLS (p. 26–80). Fica fora do repositório.
- Manual de exemplos do ETABS (apresentação com o exemplo ilustrativo do SP 22, Bureau of Indian Standards): https://www.slideshare.net/slideshow/38226024-etabs-examples-manualpdf/259703649
- DLUBAL. Documentação da API do RFEM 6, exemplos: https://apidocs.dlubal.com/source/rst_examples/rfem_examples.html
- McKENZIE, W. M. C. *Examples in Structural Analysis*. 2. ed. Boca Raton: CRC Press, 2014 (exemplos dos caps. 3 a 9; fica fora do repositório).
- MARTHA, L. F. *Métodos Básicos da Análise de Estruturas*. Rio de Janeiro: PUC-Rio (apostila; exemplos dos caps. 5 a 8; fica fora do repositório).
- PFEIL, W.; PFEIL, M. *Estruturas de Aço: Dimensionamento Prático de Acordo com a NBR 8800:2008*. 8. ed. Rio de Janeiro: LTC, 2009 (problemas 7.6.6, 8.7.1 e 11.4.1; fica fora do repositório).
- BOT, Y.; CAUWELS, F.; WIERINGA, R. *Shell Structure Design*. Grupo 2, minor Bend and Break, TU Delft, 1º fev. 2024 (relatório de alunos com o cálculo no SCIA Engineer; fica fora do repositório).
- FARSHAD, M. *Design and Analysis of Shell Structures*. Dordrecht: Kluwer Academic Publishers (Springer), 1992 (exemplos dos caps. 3, 4, 6, 7, 10, 12 e 13 e problemas P3.4, P4.1, P6.1, P13.1 e P13.2; fica fora do repositório).
- GRAITEC. *Guide de validation Advance Structure*, versão 2.1 beta, 9 jan. 2007: https://www.graitec.info/Common/Downloads/Documentation/AD-Validation%20Guide-2.1-FR.pdf (casos da AFNOR, do NAFEMS FV2, FV5 e T1 e testes internos; fica fora do repositório).
- OpenSees, verificação e validação: https://opensees.berkeley.edu/wiki/index.php/VerificationAndValidation; exemplo PortalFrame2d: https://openseespydoc.readthedocs.io/en/stable/src/PortalFrame2d.html

Citadas de memória (falta conferir edição e página no exemplar): ROARK e YOUNG, *Formulas for Stress and Strain*, 5ª ed., p. 376 (página dada na ficha do SAP2000); UGURAL, *Stresses in Plates and Shells*, 1981, cap. 6; LEISSA, *Vibration of Plates*, NASA SP-160, 1969 (coeficientes da placa em balanço); TIMOSHENKO e WOINOWSKY-KRIEGER, *Theory of Plates and Shells*, 2ª ed., tabela 8 e cap. 11; TIMOSHENKO e GERE, *Theory of Elastic Stability*, tabela 9-6; COOK e YOUNG, *Advanced Mechanics of Materials*, 1985, p. 244 (página dada na ficha).

Citadas de memória na validação com o guia da GRAITEC (falta conferir no exemplar): PRZEMIENIECKI, J. S. *Theory of Matrix Structural Analysis*. McGraw-Hill, 1968, seção 11.6 (massa consistente da viga com cortante e inércia de rotação); FRIEDMAN, Z.; KOSMATKA, J. B. An improved two-node Timoshenko beam finite element. *Computers & Structures*, v. 47, 1993; MACNEAL, R. H.; HARDER, R. L. A proposed standard set of problems to test finite element accuracy. *Finite Elements in Analysis and Design*, v. 1, 1985 (cilindro apertado e hemisfério com furo); COWPER, G. R. The shear coefficient in Timoshenko's beam theory. *Journal of Applied Mechanics*, v. 33, 1966 (k = 10(1 + ν)/(12 + 11ν) da seção retangular).

## Referências de fibras com história e de fluência em etapas

Citadas de memória (falta conferir edição, capítulo e página no exemplar):

- SIMO, J. C.; HUGHES, T. J. R. *Computational Inelasticity*. Springer, 1998, cap. 1: plasticidade unidimensional com encruamento cinemático e algoritmo de retorno.
- CHEN, W. F.; ATSUTA, T. *Theory of Beam-Columns*, vol. 2. McGraw-Hill, 1977: superfícies de interação em flexão oblíqua. A fórmula usada no teste (m1 + 0,75·m2² = 1) foi deduzida no próprio teste pela integração do bloco de tensões.
- GHALI, A.; FAVRE, R.; ELBADRY, M. *Concrete Structures: Stresses and Deformations*. 3ª ed. Spon, 2002, caps. 4 e 5: método passo a passo, módulo efetivo ajustado pela idade e mudança de esquema estático.
- NEAL, B. G. *The Plastic Methods of Structural Analysis*. 3ª ed.: interação N–M da seção retangular e descarga elástica.

## Referências de sólidos em grandes deslocamentos e de isoladores

Citadas de memória (falta conferir no exemplar ou no artigo):

- BATHE, K. J. *Finite Element Procedures*. Prentice Hall, 1996, cap. 6: formulação lagrangiana total.
- MATTIASSON, K. "Numerical results from large deflection beam and frame problems analyzed by means of elliptic integrals". *International Journal for Numerical Methods in Engineering*, vol. 17, p. 145–153, 1981 (dados conferidos em https://research.chalmers.se/en/publication/24306). Os valores 0,49346 e 0,16064 deixaram de depender da memória: o teste os recalcula pela equação da elástica.
- CONSTANTINOU, M. C.; MOKHA, A.; REINHORN, A. M. "Teflon bearings in base isolation II: modeling". *Journal of Structural Engineering*, 1990: atrito variável com a velocidade (citado de memória).
- SIMO, J. C.; ARMERO, F. "Geometrically non-linear enhanced strain mixed methods and the method of incompatible modes". *IJNME*, 1992 (citado de memória).
- NAGARAJAIAH, S.; REINHORN, A. M.; CONSTANTINOU, M. C. "Nonlinear dynamic analysis of 3-D base-isolated structures". *Journal of Structural Engineering*, 1991: atrito bidirecional.
- ZAYAS, V. A.; LOW, S. S. "A simple pendulum technique for achieving seismic isolation". *Earthquake Spectra*, 1990.
- SIMO, J. C.; HUGHES, T. J. R. *Computational Inelasticity*. Springer, 1998, cap. 3: retorno radial e tangente consistente (citado de memória; conferir no exemplar).
- HUGHES, T. J. R. "Generalization of selective integration procedures to anisotropic and nonlinear media". *IJNME*, vol. 15, 1980: B-barra (citado de memória).
- HILL, R. *The Mathematical Theory of Plasticity*. Oxford, 1950, cap. 2 (citado de memória).
- PRZEMIENIECKI, J. S. *Theory of Matrix Structural Analysis*. McGraw-Hill, 1968: viga com deformação por cortante e rigidez geométrica (citado de memória).
- HIBBELER, R. C. *Resistência dos Materiais*, 7ª ed., seção 6.10: flexão inelástica (seção citada de memória; conferir no exemplar).
- CHEN, W. F. *Plasticity in Reinforced Concrete*. McGraw-Hill, 1982, cap. 6: critério de Drucker–Prager ajustado às resistências uniaxiais (citado de memória; conferir no exemplar).
- DE SOUZA NETO, E. A.; PERIĆ, D.; OWEN, D. R. J. *Computational Methods for Plasticity*. Wiley, 2008, cap. 8: retorno ao cone e ao vértice no Drucker–Prager (citado de memória).
- NEAL, B. G. *The Plastic Methods of Structural Analysis*. Chapman and Hall, cap. 5: efeito do esforço normal no momento plástico (citado de memória).

## Softwares de referência

React Structures (handout AU 2015, ES10817-L), Robot Structural Analysis, CYPE 3D, AltoQi Eberick, TQS, Ftool e LESM (PUC-Rio). Ver ADRs e o dossiê.

## Cadastro de bibliografia da trilha

Os livros citados pela trilha de cálculo ficam em `src/Reacao.Codes/Data/bibliografia.json` (ADRs 0019 e 0052), com identificador, autores, título, edição, editora e ano. Cada passo cita pelo identificador; um teste confere que toda citação existe no cadastro. Para citar um livro novo, cadastre-o lá primeiro. Entradas atuais: Pfeil (8. ed., 2009), Darwin (AISC Design Guide 2), Lawson e Hicks (SCI P355), Veríssimo, Fakury e Ribeiro (2006), Kerdal e Nethercot (1984), Timoshenko e Gere (1961), Seaburg e Carter (AISC Design Guide 9), Cheung (1976) e Schafer e Ádány (2006) e o SCI P358 (2014).

Edições usadas no dimensionamento em aço: **NBR 8800:2024** (errata 1, 2025) e **NBR 14762:2010**. Os exemplos de Pfeil seguem a NBR 8800:2008; os testes dizem onde a 2024 muda o resultado.

## Normas (ABNT)

NBR 6118, 6120, 6122, 6123, 7190, 8681, 8800, 9062, 14323, 14762, 15200 e 15421. As normas não são distribuídas; o código cita o item usado.

Banco de seções da Dlubal (https://www.dlubal.com/en/cross-section-properties/): usado só para as séries de norma brasileira (CS, CVS e VS da NBR 5884, como apoio à leitura da norma; CE, CVE e VE da NBR 15279).

TERMOTÉCNICA, catálogo *Laje Fácil* (TTCA-TEC003, rev. 01, 2007): vãos entre linhas de escoras das lajes treliçadas, usados para calibrar e conferir o cálculo.

SARTORTI, A. L.; FONTES, A. C.; PINHEIRO, L. M. *Análise da fase de montagem de lajes treliçadas*. Revista IBRACON de Estruturas e Materiais, v. 6, n. 4, 2013, p. 623-660: sobrecarga de obra e modos de ruptura da treliça na concretagem.

GERDAU, lâmina *Perfil T Gerdau* (Barras e Perfis): bitolas e propriedades do perfil T laminado.

VOESTALPINE MEINCOL, *Catálogo de Tubos* (abril de 2023): tubos redondos, quadrados e retangulares.

Biblioteca de perfis do CYPE 3D: conferência de cotas, séries europeias (EN 10365:2017, EN 10056-1:2017, EN 10058:2003, EN 10059:2003), raios da série Cantoneira Gerdau e complemento de séries brasileiras.

GRUPO AÇO CEARENSE, *Catálogo de Produtos 2026* (digital): perfis U, cantoneiras, barras, tubos e metalons.

FAM Construções Metálicas, *Perfis Soldados* (folder v16, 2015): conferência das séries CS, CVS, VS e VSM da NBR 5884.

Edições conferidas no catálogo de seções e materiais: NBR 6118:2023, NBR 8800:2024, NBR 6355:2012, NBR 15980:2011, NBR 5884:2013 (e 2005), NBR 7007:2022 (e 2002) e NBR 7590:2012. Das normas só entram no repositório as cotas das séries padronizadas e uma amostra de valores para conferência, nunca o texto.

Natural Earth, *Admin 1 – States, Provinces* 1:50m (naturalearthdata.com, domínio público): contorno dos estados no mapa da tela de vento (`src/Reacao.App/Assets/Mapas/brasil-estados.json`, simplificado).
