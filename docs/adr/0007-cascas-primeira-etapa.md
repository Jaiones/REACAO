# ADR 0007 — Placas e cascas: primeira etapa

- **Situação:** proposta (pedido do João em 30/11/2026: começar placas e cascas e ir validando); código aguarda revisão no pull request
- **Data:** 30/11/2026
- **Altera o roteiro:** as cascas estavam na v0.7. O motor começa agora; interface, malha automática e dimensionamento de lajes continuam nas versões de origem.

## Decisão

- **Elemento:** quadrilátero plano de quatro nós com 6 graus de liberdade por nó, os mesmos nós das barras. Laje, parede e chapa dobrada usam o mesmo elemento.
- **Membrana:** bilinear com modos incompatíveis (QM6; Taylor, Beresford e Wilson, 1976). Passa no teste da malha e representa flexão no plano.
- **Flexão:** Reissner-Mindlin com interpolação mista das distorções de cortante (MITC4; Bathe e Dvorkin, 1985). Vale para placa fina e espessa, sem travamento por cortante. Fator de cisalhamento 5/6.
- **Rotação em torno da normal:** penalidade que liga a média das rotações dos nós à rotação do contínuo no centro (Hughes e Brezzi, 1989), com rigidez de 0,1·G·t·A, mais rigidez à diferença entre as rotações (Zienkiewicz e Taylor). As duas são nulas em movimento de corpo rígido. Duas lições dos testes: uma parcela absoluta na diagonal quebrava o equilíbrio de momentos na cobertura de Scordelis-Lo e foi retirada; e com fator de 0,001 a viga torcida ficava 30% flexível demais. Entre 0,1 e 1 nenhum problema-padrão muda.
- **Elemento empenado:** o elemento plano fica no plano médio e cada nó se liga à sua projeção por um trecho rígido na direção da normal.
- **Placa fina:** opção por elemento que despreza a deformação por cortante (teoria de Kirchhoff), para comparar com soluções clássicas e para lajes finas.
- **Material:** isotrópico, com ν = E/2G − 1 (o núcleo continua sem presumir o coeficiente de Poisson).
- **Cargas:** uniforme por área (normal ao elemento ou em direção global) e peso próprio. Forças nodais consistentes.
- **Resultados:** esforços por unidade de comprimento no centro do elemento, nos eixos locais (Nx, Ny, Nxy, Mx, My, Mxy, Qx, Qy). Momento positivo traciona a face −z, como nas barras. Nos nós, os esforços são recuperados por ajuste de mínimos quadrados sobre os centros dos elementos vizinhos (2º grau quando possível), num sistema de eixos comum; o valor direto do elemento bilinear no nó erra 23% no momento de engastamento de uma malha 16 × 16, o ajuste erra 3%.
- **Massa:** concentrada nos nós (um quarto por nó), nas três translações.
- **Onde entra:** análise estática linear, modal, espectro de resposta, histórico no tempo, regime harmônico, construção em etapas e rótulas. No P-Delta e na flambagem as cascas entram só com a rigidez elástica (sem rigidez geométrica). A análise de grandes deslocamentos recusa modelos com cascas.

## Validação desta etapa

Ver `docs/benchmarks.md`: teste da malha de membrana e de flexão (exatos), placa quadrada apoiada e engastada, viga reta e cobertura de Scordelis-Lo de MacNeal e Harder, frequência de placa apoiada e laje sobre vigas.

## Etapas seguintes já feitas

- Quadrilátero empenado, elemento triangular (CST + MITC3), esforços recuperados nos nós.
- Base elástica de Winkler por área.
- Temperatura uniforme e gradiente na espessura (material isotrópico).
- Rigidez geométrica da casca: flambagem de placas e de chapas no próprio plano, e P-Delta. Os esforços de membrana são tomados no centro de cada elemento.
- Massa consistente (translações e inércia de rotação), além da concentrada.
- Material ortotrópico no quadrilátero, com as direções principais nos eixos locais do elemento.
- Autovalores por iteração de subespaços a partir de 600 incógnitas (modal e flambagem).

## O que falta

Os itens 1 a 5 e 7 da lista anterior foram feitos e estão na ADR 0008. Continuam abertos:

1. Protensão em área (exemplo 2-020 do SAP2000). Os grandes deslocamentos em casca foram feitos (ADR 0008).
2. Reações de borda por unidade de comprimento (hoje as reações saem por nó).
3. Espessuras diferentes para membrana e flexão (laje nervurada por rigidez equivalente usa hoje a ortotropia).
4. Malha de painéis com lados inclinados ou curvos fora do caso de quatro lados (triangulação geral).
5. Análise harmônica com matrizes esparsas (ainda converte para matriz cheia).

## Limites conhecidos

- **Enunciados do SAP2000:** o manual novo traz só o índice do grupo de cascas (2-001 a 2-020). O manual antigo do SAP2000 (20 exemplos, na pasta Manuais) traz os problemas de MacNeal e Harder com os valores teóricos e os do próprio programa, e confirmou as referências usadas nos testes. Dele foram reproduzidos também a placa 2 × 10 (Exemplo 14), a torção da viga reta (Exemplo 10), a placa em balanço com cinco modos (Exemplo 15) e o pórtico com P-Delta (Exemplo 18). Os Exemplos 7 e 8 (treliça plana e edifício 3D) não têm resultado de comparação no manual ("sample only") e ficaram fora; o 19 e o 20 são de elementos não lineares de ligação (choque e isolador de pêndulo), que o Reação não tem. Os enunciados de 2-008, 2-009, 2-010, 2-013 e 2-017 foram localizados depois em fontes públicas e reproduzidos (ver `docs/benchmarks.md`).
- **Elemento plano:** nós fora do plano médio geram aviso (`CASCA_EMPENADA`) e perda de precisão.
- **Solver:** a fatoração passou a ser em perfil com renumeração de Cuthill-McKee (uma malha de 30 × 30, 5766 graus de liberdade, resolve em 0,6 s; a de 16 × 16 caiu de 4 s para menos de 0,1 s). Em seguida a montagem e a redução passaram a ser esparsas: uma malha de 60 × 60 (22 326 graus de liberdade) resolve em 2 s. A análise modal e a de flambagem passaram depois a usar iteração de subespaços com as matrizes esparsas (placa de 24 × 24 com quatro modos em 0,4 s). O histórico direto passou a ser esparso; a análise harmônica ainda converte para matriz cheia.
- **Viga curva de MacNeal e Harder:** com a malha do artigo (seis trapézios) o elemento fica 12% abaixo no plano e 7% fora do plano. No plano converge com refinamento; fora do plano a seção é quase quadrada e a torção só melhora com vários elementos na largura (3% abaixo com 24 × 4).
