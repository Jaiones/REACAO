# Convenções do Reação

Estas convenções valem para todo o código. Sinais e nomenclatura seguem *Métodos Básicos da Análise de Estruturas* (Luiz Fernando Martha, PUC-Rio); o elemento espacial segue Logan, *A First Course in the Finite Element Method*, 4ª ed., seção 5.5. Decisão registrada na ADR 0004.

## Unidades

- O núcleo de cálculo **não converte unidades**. Use um sistema consistente.
- Padrão do projeto e dos testes: **kN e m** (E e G em kN/m², I e J em m⁴, Cw em m⁶, γ em kN/m³, momentos em kN·m).
- A conversão para unidades de exibição será responsabilidade da interface (v0.2).

## Modelo único

O modelo é sempre espacial. Pórtico plano e treliça plana são o caso particular **plano XZ**.

## Eixos globais

- Sistema dextrogiro: X e Y horizontais, Z vertical, positivo para cima. A gravidade atua em −Z.
- Graus de liberdade por nó: Ux, Uy, Uz, Rx, Ry, Rz. Rotações e momentos pela regra da mão direita.

### Modelo plano (plano XZ)

- Nós em Y = 0. Uy, Rx e Rz ficam impedidos em todos os nós; restam Ux, Uz e Ry.
- Num desenho com X para a direita e Z para cima, a rotação anti-horária é **−Ry**.
- Na seção bastam A e Iy. Não se exige Iz, J nem G (G só entra se houver área de cisalhamento).

## Eixos locais da barra

- x local: da extremidade inicial (I) para a final (J).
- y local: Z global × x local, normalizado. Fica sempre horizontal.
- z local: x local × y local. Numa viga horizontal, aponta para cima.
- Barra vertical (x paralelo a Z): y local = Y global; z local = x × y.
- Ângulo de giro da seção: gira y e z em torno de x, pela regra da mão direita, em radianos.

Consequência prática: numa viga sem giro, a carga de gravidade flete a barra no plano local x–z, em torno de y. A inércia que trabalha é **Iy** e a área de cisalhamento é **Asz**. Carga lateral flete em torno de z e usa **Iz** e **Asy**.

## Seção e material

- Seção: A, Iy, Iz (eixos locais principais), J (torção de Saint-Venant), Asy e Asz (áreas de cisalhamento) e Cw (empenamento).
- Asy = 0 ou Asz = 0 despreza a deformação por cortante naquele plano.
- O material precisa do módulo transversal G para torção e para cortante. O núcleo não presume coeficiente de Poisson.
- Seção variável: a barra tem a seção da extremidade inicial e, opcionalmente, outra na final. Área, J e áreas de cisalhamento variam linearmente; a inércia varia com expoente 1 (linear), 2 (parabólica: raiz quadrada linear) ou 3 (cúbica: raiz cúbica linear, como numa seção retangular de altura linear). Seções intermediárias (`SectionStations`, ADR 00192) dividem a barra em trechos com a mesma lei: mísulas nas pontas e altura variável por trechos numa barra só.
- Massa específica do material em unidade consistente (força·tempo²/comprimento⁴): em kN e m, t/m³. Só a análise modal usa.

## Ligações das extremidades

- Cada extremidade tem seis rigidezes de ligação, nos eixos locais: Fx, Fy, Fz, Mx, My, Mz.
- Rigidez infinita = ligação rígida. Zero = esforço liberado (rótula, apoio deslizante). Valor positivo = ligação semirrígida.
- As rótulas ficam sempre nas **extremidades das barras**, nunca no nó.
- Barra de treliça: flexão liberada nas duas pontas e sem rigidez à torção.
- Torção liberada numa ponta zera a torção da barra inteira.
- Esforço liberado nas duas pontas (normal, cortante ou torção) é erro de modelo. Combinações que soltam a barra são recusadas no cálculo.
- Direção de rotação de nó sem rigidez nenhuma é travada automaticamente, mesmo quando é inclinada em relação aos eixos globais. O resultado registra isso nas observações.

## Trechos rígidos

- Cada extremidade pode ter um offset, em componentes globais, do nó até o começo da barra deformável.
- Comprimento, eixos locais, posições de carga e esforços referem-se à barra deformável.
- Peso próprio e cargas da barra atuam só no trecho deformável.

## Disposição da seção (ponto de inserção)

- O ponto de inserção diz qual ponto da seção fica sobre a linha entre os nós. O padrão é o centroide.
- Os pontos 1 a 9 formam uma grade 3 × 3 sobre o retângulo que envolve a seção (`Section.Bounds`, medido a partir do centroide nos eixos locais). A grade é vista do nó inicial para o final, com o z local para cima:
  - 1, 2, 3 embaixo (z mínimo); 4, 5, 6 no meio; 7, 8, 9 em cima (z máximo);
  - 1, 4, 7 à esquerda, que é o lado do y local positivo; 3, 6, 9 à direita.
  - O 5 é o centro do retângulo, que difere do centroide numa seção assimétrica.
  - Perfil de catálogo em pé: o x da seção fica no y local e o y da seção no z local. Deitado, o perfil gira 90° do y para o z local: o x da seção vai para o z local e o y da seção para o −y local.
- Os deslocamentos locais usam os eixos da linha entre os nós, já com o ângulo de giro. Somam-se aos globais e podem ser diferentes em cada ponta.
- Com "considerar no cálculo", a disposição vira trecho rígido no modelo de análise, somado aos trechos rígidos da barra. Sem isso, é só desenho (ADR 0050).

## Base elástica

- Por barra, nos eixos locais: Kx, Ky e Kz, em força por unidade de comprimento por unidade de deslocamento (kN/m²).
- Numa viga horizontal sem giro, a base vertical é Kz.
- Linear, nos dois sentidos. A reação da base sobre a barra é −K·deslocamento.
- A rigidez pode variar linearmente do início ao fim da barra. Numa estaca que desce pelo eixo Z, o x local aponta para baixo e a reação lateral do solo em X é o Kz local.

## Cargas

- Nodais: eixos globais.
- Na barra: direção local (x, y, z) ou global (X, Y, Z). Para momentos, a direção é o eixo em torno do qual o momento atua.
- Posições medidas da extremidade inicial da barra deformável.
- Carga projetada (só direções globais): valor por comprimento projetado no plano perpendicular à carga.
- Recalque: deslocamento imposto nos eixos do apoio, por caso de carga. Em grau de liberdade fixo, o nó assume o valor; em grau de liberdade com mola, o valor é o deslocamento do terreno e chega ao nó pela mola.
- Temperatura: variação uniforme positiva = aquecimento. Gradiente em graus por unidade de comprimento ao longo de y ou z local; positivo = face +y ou +z mais quente. Exige o coeficiente α no material.
- Temperatura variando ao longo do eixo: valor na extremidade inicial e, opcionalmente, outro na final, com variação linear.
- Variação de comprimento imposta: positiva = a barra livre ficaria mais longa.

## Eixos da seção transversal (catálogo)

- x horizontal e y vertical, passando pelo centroide, como nos catálogos de perfis: num perfil I em pé, X-X é o eixo de maior inércia.
- No modelo plano, a barra flete em torno do eixo x da seção por padrão; para deitar o perfil, converta com `BendingAxis.Y`.
- Ângulo dos eixos principais medido do eixo x, positivo no sentido anti-horário.
- Seções paramétricas saem na unidade das dimensões informadas. Os perfis de catálogo guardam as cotas em milímetros e calculam as propriedades em metros.

## Esforços de extremidade (convenção do método da rigidez)

Forças e momentos positivos no sentido dos eixos locais (mão direita), atuando **sobre a barra**. Ordem: Fx, Fy, Fz, Mx, My, Mz na extremidade inicial e depois na final. Com trecho rígido, são os esforços no fim do trecho rígido, não no nó.

Barra fora do plano dos nós (trecho rígido transversal, como nervura sob laje ou duas barras coladas): o esforço normal é constante em cada elemento e não acompanha o momento variável. A flecha sai exagerada e o normal, baixo; o erro cai com o quadrado do número de elementos. Use pelo menos 8 elementos por vão; abaixo disso o verificador avisa (Cook, 3. ed., p. 221; `Pag_221_barras_excentricas_pedem_malha`), e o modelo de análise divide sozinho as barras coladas entre os mesmos nós (`Modelo_de_analise_divide_as_barras_excentricas_em_8`).

## Esforços internos (convenção de engenharia, Martha apêndice A)

Obtidos pelo equilíbrio do trecho entre a extremidade inicial e a seção.

- N: positivo = tração.
- Vy e Vz: resultante das forças à esquerda da seção, nas direções y e z locais.
- T: positivo quando o momento de torção na face de normal +x aponta para +x.
- My: positivo quando traciona a face do lado −z local. Numa viga horizontal, traciona a face de baixo.
- Mz: positivo quando traciona a face do lado −y local.

## Apoios e reações

- Reação: força ou momento que o apoio exerce sobre a estrutura, nos eixos **globais**. Molas entram como reação (−k·u).
- Apoio inclinado: restrições, molas e recalques valem nos eixos próprios do apoio; as reações são devolvidas nos eixos globais.

## Análises não lineares e de autovalores

- Barra só de tração ou só de compressão: a análise repete o cálculo desligando as barras com esforço proibido até o conjunto de barras ativas não mudar. O resultado traz a lista das barras desligadas.
- P-Delta (2ª ordem): rigidez geométrica com o esforço normal de cada barra, iterada até o esforço normal estabilizar. Deslocamentos pequenos; o equilíbrio é conferido com o momento de 2ª ordem das cargas.
- Resultados de análise não linear não podem ser somados: o caso de carga já precisa conter a combinação com os coeficientes.
- Flambagem: o fator multiplica todo o carregamento do caso. Só fatores positivos são devolvidos. Forma do modo com a maior translação igual a 1. Entram flexão, torção, flexo-torção e flambagem lateral das barras; momento aplicado num nó livre para girar vale como semitangencial, e a força atua na altura do nó (use o trecho rígido transversal para a carga na mesa).
- Modal: modos em ordem crescente de frequência, normalizados pela massa. Massa das barras consistente (padrão) ou concentrada; massas nos nós valem nas três translações.
- Diafragma rígido: horizontal; o primeiro nó é o de referência e só ele pode ter apoio em Ux, Uy ou Rz.
- Massa no nó: um valor para as três translações, com troca por direção (zero tira a massa da direção) e inércias de rotação opcionais.
- Espectro de resposta: pares (período, aceleração) na unidade do modelo; resultados combinados são sempre positivos e não guardam equilíbrio entre si.
- Histórico no tempo com movimento da base: deslocamentos relativos à base. Amortecimento modal constante ou de Rayleigh (a·M + b·K).
- Rótula plástica: curva esforço × deformação plástica, igual nos dois sentidos; dois pontos com a mesma deformação são uma queda brusca.
- Grandes deslocamentos: as cargas têm direção fixa (não acompanham a estrutura). Cargas nas barras, peso próprio e cargas em cascas entram como cargas nodais equivalentes da geometria inicial; variação uniforme de temperatura e alongamento imposto mudam o comprimento natural da barra. Deslocamento imposto num apoio fixo serve de controle de deslocamento. Corpo rígido e diafragma giram com rotação finita (ADR 0012). O gradiente de temperatura entra como curvatura natural; a base elástica, como molas presas ao terreno nos nós da barra.
- Combinação em análise não linear: resolver como caso único com as ações já majoradas (`LoadCase.FromCombination`), nunca somando resultados de casos.
- Cabo de protensão em barra: excentricidade positiva para o lado +z (e +y) local; o momento equivalente é e × F.
- Protensão: excentricidade do cabo no eixo z local (positiva para +z); a força informada é a do macaco.
- Cargas móveis: forças do veículo positivas para baixo; a linha de influência é da grandeza escolhida, com o sinal dela.
- Base elástica de um só lado: `BelowOnly` (base do lado −z local) ou `AboveOnly`; vale para a rigidez em z e torna o caso não linear.
- Casca: nós em sequência ao redor do elemento; x local do nó 1 para o nó 2, z normal (regra da mão direita), y = z × x. Esforços por unidade de comprimento no centro do elemento; momento positivo traciona a face −z. Carga por área positiva no sentido do eixo escolhido.
- Temperatura em casca: variação média positiva = aquece; gradiente por unidade de espessura positivo = face +z mais quente.
- Casca ortotrópica: a direção principal 1 é o eixo x local girado do ângulo do material (em torno de z local), ou a projeção, no plano do elemento, de uma direção global informada (a das nervuras, por exemplo). A direção global não depende da numeração dos nós e é a forma indicada para painéis malhados.
- Tensões em casca: face de cima = +z local, face de baixo = −z local; σ = N/t ± 6·M/t², com momento positivo tracionando a face de baixo. Cortante transversal: τ máxima no plano médio, 1,5·Q/t.
- Carga variável em casca: um valor por nó, na ordem dos nós. Empuxo hidrostático: γ × profundidade abaixo da cota da superfície, positivo no sentido de +z local.
- Carga no lado da casca: lado i vai do nó de índice i ao seguinte; força por comprimento em eixos globais.
- Base elástica de casca de um só sentido: "abaixo" é o lado −z local (radier com z para cima); o elemento descola quando o seu centro sobe.
- Viga sob a laje: a barra liga os nós da laje e leva trechos rígidos iguais nas duas pontas, com o vetor do plano médio da laje ao eixo da viga (para baixo, negativo em Z). Os esforços da barra referem-se ao eixo da viga; o esforço normal que aparece é o da seção T.
- Casca com espessura de flexão própria: a espessura de membrana vale para a rigidez no plano, o peso e a massa; a de flexão, para a flexão, o cortante transversal e o gradiente de temperatura.
- Ligação não linear: deformação = deslocamento do segundo nó menos o do primeiro, projetado na direção (alongamento positivo); com o terreno, o deslocamento do nó. Folga reage ao encurtamento, gancho ao alongamento.
- Sólido: hexaedro com os nós 1 a 4 numa face e 5 a 8 na oposta, (2−1)×(4−1) apontando para a face 5-6-7-8; tensões em eixos globais.
- Fibras: z da fibra positivo no z local; curvatura positiva comprime o lado +z; M = −Σσ·A·z.
- Camadas de casca: z da camada a partir do plano médio, positivo no z local; armadura = camada com espessura igual à área de aço por largura.
- Fluência: retração negativa encurta; χ = 0,8 por padrão.
- Corte: o resultado é a força que o resto da estrutura exerce sobre o grupo de elementos através dos nós do corte, em eixos globais, com momentos em torno do ponto dado (padrão: centro dos nós do corte).
- Restrições: o primeiro nó da lista é a referência; os demais dependem dele. Apoios vão no nó de referência.
- Flambagem lateral: deslocamento lateral no y local, torção em torno de x; altura da carga positiva no sentido de +z local a partir do centro de cisalhamento; posição das contenções medida ao longo da linha de barras.
- Cabo de protensão em laje: excentricidade ao longo da normal informada (negativa abaixo do plano médio quando a normal é +Z); a ancoragem ativa é o primeiro nó do caminho.
- Arquivo `.reacao`: JSON, chaves em inglês como no código, ligação rígida = `null`. Exceções com nomes em português, fixados nas ADRs: o registro do assistente `assistente` (formato 8, ADR 0092) as vistas `vistas` (formato 9, ADR 0039) e as máscaras `mascaras` (formato 10, ADR 0038). No formato 11 o `profile` da seção pode ter `arrangement`, `connection` e `data` (seção composta, ADR 0038). O formato 12 acrescenta `bracingPairs` (pares de barras) e, na barra, `stations` (posição e seção das seções intermediárias) (ADR 0056).
- Malha de painel: cantos em sequência; i corre do canto 1 ao 2 e j do canto 1 ao 4; a normal dos elementos segue a regra da mão direita na ordem dos cantos.
- Flambagem e P-Delta com cascas: usam os esforços de membrana do centro de cada elemento.
