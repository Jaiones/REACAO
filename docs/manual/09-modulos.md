# 9. Módulos auxiliares

Os módulos abrem em janela própria, pela aba **Análise > Módulos**, e gravam no mesmo arquivo `.reacao`.

## Ligações

1. Abra **Análise > Módulos > Ligações**. A janela mostra a estrutura inteira.
2. Selecione os nós e clique em **Gerar ligações**: o programa escolhe as ligações clássicas que cabem em cada nó.
   Marque **Soldada** ou **Rígida** para dar preferência. Também dá para escolher um modelo pronto na biblioteca,
   agrupada por classe (viga–pilar, viga–viga, emendas, bases, contraventamentos, terças, tubos), cada um com desenho.
3. No modo **Modelo**, a árvore à esquerda lista as operações (chapas, parafusos, soldas, cortes, enrijecedores);
   clique numa para editar as propriedades.
4. No modo **Cálculo**, escolha os esforços (combinação, filtro, valor mínimo) e rode a verificação e a análise por
   elementos finitos (tensões, deformação plástica, flambagem, rigidez). O 3D pinta cada peça pelo aproveitamento.

![Janela de Ligações](imagens/ligacoes.png)
![Vista 3D da ligação](imagens/ligacoes-3d.png)
![Edição de uma operação](imagens/ligacoes-operacao.png)
![Tipos de ligação](imagens/ligacoes-tipos.png)

## Fundações

Abra **Análise > Módulos > Fundações**. A janela mostra a edificação inteira em 3D e só os apoios respondem ao clique.
A cor de cada um diz a situação da fundação gravada: verde atende, vermelho não atende, amarelo sem verificar, cinza sem
fundação. O apoio escolhido aparece à direita, já verificado pela NBR 6118 com as reações do último cálculo.

- **Tipo e medidas**: clique na imagem para trocar o tipo (sapata isolada, piramidal, de divisa com viga alavanca,
  associada ou bloco sobre 2, 3 ou 4 estacas). As medidas de partida entram nos campos e a fundação já sai verificada.
  Os outros campos, como altura do aterro, atrito base–solo e altura na borda da piramidal, ficam logo abaixo.
- **Detalhamento**: planta e corte com as barras, a lista de ferros e a armadura adotada, que você pode editar.
  Na sapata de divisa, preencha a largura e a altura da viga alavanca e use **Sugerir pela As necessária**: as barras dela
  entram na tabela nas posições que começam com "viga" (nos estribos, a quantidade é a de ramos) e no desenho.
  Na associada, o mesmo botão preenche as barras de cima ("superior") e os estribos ("estribo").
- **Otimizar as sapatas**: dimensiona as gravadas pelas reações do último cálculo, inclusive a de divisa, com a viga
  alavanca, e a associada. As propostas aparecem em lista e só valem depois de **Aplicar o ajuste**.
- **Cálculo**: cada verificação com a trilha das contas.
- **Cargas**: as reações trazidas do modelo ou digitadas.

O modelo só muda com **Gravar no arquivo**; antes disso, tudo fica na tela. Depois de mudar uma medida, use **Verificar**
para refazer as contas e o desenho.

![Janela de Fundações](imagens/fundacoes-janela.png)

![Fundações no 3D](imagens/vista-3d-fundacoes.png)

## Concreto

**Resultados > Dimensionamento > Detalhar concreto** abre a viga ou o pilar selecionado: seção com os esforços,
armaduras editáveis, cortes e lista de ferros.

Abas do módulo:

- **Pilares**, com duas vistas. **Por lance**: a seção, a envoltória com os esforços e a armadura para editar.
  **Prumada**: o pilar inteiro, da fundação ao topo, um lance sobre o outro, com as barras, os estribos e o traspasse
  desenhados no lugar. Cada lance mostra seção, armadura, As necessária e adotada, quanto usa da resistência, a
  envoltória pequena com a pior combinação e o que muda na emenda com o lance de cima. **Editar este lance** e **Ver a
  prumada inteira** passam de uma vista à outra.

  ![Prumada de um pilar](imagens/concreto-prumada.png)
- **Quantitativo**: volume, fôrma e aço por tipo de peça, com a taxa de aço (kg/m³). A taxa fora da faixa usual
  aparece com ⚠.
- **Vigas**: a seção, a elevação com as barras e a As ao longo do vão, com a armadura para editar.
- **Lajes**: malhas, flecha e punção.
- **Reservatórios**: parede por metro, com o limite de abertura de fissura editável.
- **Escadas**: escada com patamares (lance biapoiado), por metro. **Lançar no modelo** põe a escada entre duas vigas paralelas (selecione as duas antes
  de abrir a janela, ou digite os números): as reações dela passam a carregar as vigas, e a lista mostra quanto vai para
  cada uma.
- **Muros**: muro de arrimo (tombamento, deslizamento, tensão no solo, ponta e talão).
- **Consolos, cálice e furos**: consolo curto e dente Gerber, com a força horizontal mínima do tipo de apoio, as barras e as medidas
  mínimas que elas pedem; cálice de fundação com colarinho (NBR 9062, 7.7), com as barras e a punção da sapata; e furo em viga.

Para um galpão pré-moldado lançado no modelo, o caminho é:

1. Use um material "pré-moldado" da lista (C40 pré-moldado, por exemplo) nos pilares e nas vigas.
2. Nas opções de norma da viga, preencha os campos **Consolo** (altura, distância da face ao apoio, comprimento e tipo do apoio).
3. Com as vigas selecionadas, em **Liberações**, clique em **Apoiar em consolo**: as pontas ficam rotuladas no eixo do apoio, e o pilar
   recebe o momento da excentricidade.
4. Em **Fundações**, preencha o embutimento em **Cálice do pilar pré-moldado** antes de gerar as sapatas. A altura da sapata passa a ser a
   espessura sob o pilar.

O consolo sai na verificação da viga, e o cálice, na da fundação; os dois entram no memorial. A viga e o pilar também são verificados soltos,
no saque, no transporte e na montagem. Informe nas opções de norma da peça a distância da ponta à alça e o f_ck no saque; sem a distância, o
programa usa a que menos exige da peça e a escreve no resultado. Essa posição tem de ir ao projeto.
Informe também o ângulo do cabo com a peça: a alça de aço A36 sai dimensionada, com o comprimento dentro do concreto. A torção que a viga
leva ao apoio entra no consolo.

## Túnel virtual (OpenFOAM)

**Análise > Módulos > Túnel virtual** gera o caso de vento sobre os panos, roda no OpenFOAM instalado na máquina
e mostra o Cp médio de cada pano, com o gráfico do resíduo. Os Cp podem virar casos de carga.
