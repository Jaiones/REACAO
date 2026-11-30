# Referências técnicas

Os livros e as normas **não ficam neste repositório** (ele é público e o material tem direitos autorais). Aqui ficam só as referências bibliográficas e onde cada assunto está, para orientar o desenvolvimento.

Índice detalhado por capítulo e página: [Reação — Dossiê de Referência](https://claude.ai/artifact/Bw72iTUtmPZXTfyUa8NhLV) (privado do mantenedor).

## Análise estrutural (núcleo do solver)

| Obra | Capítulos mais usados | Módulo |
| --- | --- | --- |
| MARTHA, L. F. *Métodos Básicos da Análise de Estruturas*. PUC-Rio. | 3 (idealização de barras), 4 (rigidez local e engastamento perfeito), 6 (método dos deslocamentos), 7 (articulações), apêndice A (sinais) | Motores de cálculo |
| HIBBELER, R. C. *Análise das Estruturas*. 8ª ed. Pearson. | 14 (treliças pela rigidez), 15 (vigas), 16 (pórtico plano), 13 (seção variável) | Motores, benchmarks |
| GERE, J. M. *Mecânica dos Materiais*. Thomson. | 9 (deflexões), 10 (hiperestáticas), 11 (colunas), 12 (propriedades de seções) | Benchmarks, seções |
| TIMOSHENKO, S.; GOODIER, J. N. *Teoria da Elasticidade*. 3ª ed. | 2, 3, 7, 8 | Cascas e túnel (futuro) |
| SILVA CASTILLO, C. *Eficacia del Software Educativo en el Análisis Estructural Clásico*. UNP, 2017. | 10 problemas resolvidos à mão e no Ftool | Benchmarks |

## Aço

| Obra | Capítulos mais usados | Módulo |
| --- | --- | --- |
| PFEIL, W.; PFEIL, M. *Estruturas de Aço: Dimensionamento Prático*. 8ª ed. LTC (NBR 8800:2008). | 2 a 7 (tração, compressão, flexão, flexocompressão), 3, 4 e 9 (ligações), anexos (perfis) | Dimensionamento aço, Ligações |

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

## Softwares de referência

React Structures (handout AU 2015, ES10817-L), Robot Structural Analysis, CYPE 3D, AltoQi Eberick, TQS, Ftool e LESM (PUC-Rio). Ver ADRs e o dossiê.

## Normas (ABNT)

NBR 6118, 6120, 6122, 6123, 7190, 8681, 8800, 9062, 14323, 14762, 15200 e 15421. As normas não são distribuídas; o código cita o item usado.

Banco de seções da Dlubal (https://www.dlubal.com/en/cross-section-properties/): usado só para as séries de norma brasileira (CS, CVS e VS da NBR 5884, como apoio à leitura da norma; CE, CVE e VE da NBR 15279).

GERDAU, lâmina *Perfil T Gerdau* (Barras e Perfis): bitolas e propriedades do perfil T laminado.

VOESTALPINE MEINCOL, *Catálogo de Tubos* (abril de 2023): tubos redondos, quadrados e retangulares.

Biblioteca de perfis do CYPE 3D: conferência de cotas, séries europeias (EN 10365:2017, EN 10056-1:2017, EN 10058:2003, EN 10059:2003), raios da série Cantoneira Gerdau e complemento de séries brasileiras.

GRUPO AÇO CEARENSE, *Catálogo de Produtos 2026* (digital): perfis U, cantoneiras, barras, tubos e metalons.

FAM Construções Metálicas, *Perfis Soldados* (folder v16, 2015): conferência das séries CS, CVS, VS e VSM da NBR 5884.

Edições conferidas no catálogo de seções e materiais: NBR 6118:2023, NBR 8800:2024, NBR 6355:2012, NBR 15980:2011, NBR 5884:2013 (e 2005), NBR 7007:2022 (e 2002) e NBR 7590:2012. Das normas só entram no repositório as cotas das séries padronizadas e uma amostra de valores para conferência, nunca o texto.
