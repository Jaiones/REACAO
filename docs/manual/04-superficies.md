# 4. Lajes, paredes e panos de carga

## Laje

**Modelo > Superfícies > Laje**: clique os cantos do contorno e feche no primeiro ponto. A placa gera a malha
de cascas e se liga às barras. Em Propriedades escolha a espessura, o material e o tamanho da malha.

![Laje como objeto](imagens/laje-objeto.png)
![Laje com a malha](imagens/laje-malha.png)

Com a laje selecionada, o painel Propriedades define o **tipo** (maciça, nervurada, treliçada, vigota, vigota protendida, alveolar, steel deck
ou protendida), a cubeta ou o produto do catálogo, a altura total, a capa e a direção (X, Y ou duas direções). Com várias
lajes selecionadas, a mudança vale para todas num único passo do desfazer.

## Abertura

**Modelo > Superfícies > Abertura** vaza a laje (shaft, escada, furo de passagem):

1. Clique os cantos da abertura, todos dentro da laje e no plano dela.
2. Feche no primeiro canto ou com Enter. A abertura aparece vazada, com o X do desenho de formas.

A malha do cálculo contorna a abertura. Para tirar, selecione a laje e clique em **Tirar** ao lado da abertura,
em Propriedades.

![Laje com abertura](imagens/laje-abertura.png)

## Parede

**Modelo > Superfícies > Parede**: clique a linha de base em planta; a parede sobe na altura indicada na ferramenta,
como placa vertical.

## Pano de carga

**Modelo > Superfícies > Pano** cria um pano: região sem rigidez que leva a carga por área (kN/m²) às barras do seu
plano, em uma ou duas direções. É no pano que entram o vento, a sobrecarga de cobertura e as telhas.

1. Clique os cantos do pano no plano das barras.
2. Em Propriedades, escolha a distribuição (uma ou duas direções) e as cargas de cada caso.

![Panos de carga](imagens/panos-de-carga.png)
![Panos selecionados com as cargas](imagens/panos-selecao-e-cargas.png)
