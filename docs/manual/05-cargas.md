# 5. Cargas e combinações

## Casos de carga

**Cargas > Casos > Casos** abre o gerenciador: crie cada caso já com a natureza (permanente, variável, vento,
sismo…), veja a cor de cada um e escolha o caso ativo. As cargas que você lança vão sempre para o caso ativo,
que aparece também no rodapé do painel Projeto.

![Casos de carga](imagens/casos-de-carga.png)

## Lançar cargas

Em **Cargas > Aplicar**:

- **Nodal**: força nos nós clicados.
- **Na barra**: carga distribuída uniforme nas barras clicadas.
- **Superfície**: pressão em kN/m² em lajes e paredes.

![Carga na barra](imagens/carga-barra.png)

### Biblioteca de cargas (NBR 6120)

**Cargas > Biblioteca** abre, embaixo do desenho, as cargas da NBR 6120:2019 já cadastradas: uso da edificação
(dormitório, sala, escritório, depósito…), paredes, pisos, telhas, forros, enchimentos e armazenagem.

1. Escolha a carga pela lista ou pela busca.
2. Selecione no modelo as lajes, os panos ou as vigas. Em viga, diga a altura da parede ou a largura de influência;
   material por volume pede a espessura.
3. Escolha o caso e clique em **Lançar na seleção**. A carga se soma às que já existem; marque **Trocar a carga que já
   está no caso** para substituir.

Em **Cadastrar carga minha** você guarda as suas, que valem em todos os projetos do computador.

### Conferir as cargas lançadas

**Cargas > Conferir cargas** pinta o modelo com uma cor por carga e escreve o valor em cada laje, pano e viga. A lista
é a legenda: traz a carga, o caso, a quantidade, a área ou o comprimento e o total em kN. Clique numa linha para
selecionar no desenho onde ela está. A coluna Situação aponta:

- **Conferir: sem carga**: laje ou pano sem carga nenhuma dessa natureza. O pano de telhado que só leva vento não é
  apontado quando a carga está nas terças ou vigas do meio dele.
- **Conferir: valor mudado**: veio da biblioteca e alguém mudou o valor.
- **Sem item da biblioteca**: foi digitada. Escolha um item na Biblioteca e use **Identificar como…** para dar nome a
  ela, sem mudar o valor.

Peso próprio e imperfeições ficam de fora. O vento e o sismo aparecem um caso por vez, no fim da lista do filtro: no vento, cada pano é pintado pela pressão normal a ele (positiva no sentido do eixo z local, com a média e, havendo zonas, a menor e a maior) e a linha dá a força normal; no sismo, as forças aparecem nos nós.

![Conferência das cargas](imagens/conferir-cargas.png)

### Peso das paredes, pelo IFC de arquitetura

Com o IFC importado em Máscaras e as vigas e lajes já lançadas, **Propor carga das paredes** (painel Máscaras) leva o
peso de cada parede para a viga embaixo dela ou, sem viga, para a laje. O peso por m² é o da NBR 6120, pelo material de
cada tipo de parede: confira a lista, troque o que for preciso e proponha de novo. As cargas só entram depois de você
aprovar no quadro de propostas, no caso "Paredes".

## Vento (NBR 6123)

**Cargas > Gerar > Vento NBR 6123** abre a tela guiada:

1. Clique no mapa do Brasil para pegar o V0 pelas isopletas (ou digite).
2. Escolha S1, a categoria de rugosidade, a classe (ou automática) e o grupo do S3.
3. Escolha os Cpi e as direções.
4. **Gerar** cria um caso por direção e por Cpi sobre os panos de carga. Telhados de várias águas, beirais,
   vizinhança e atrito entram sozinhos; os avisos aparecem no resumo.

Outras opções da mesma tela:

- **Atrito (6.1.5)**: escolha o acabamento da cobertura e das paredes, ou desligue.
- **Excentricidade (6.1.4)**: gera também os casos com a força de arrasto deslocada (e+ e e−).
- **Abertura dominante**: escolha o pano de parede que fica aberto e a razão de áreas; o Cpi passa a ser calculado
  por direção.
- **Edificações vizinhas (6.4.4)**: acrescente blocos dando o canto (x, y), a largura em X, a profundidade em Y e a
  altura. A base fica no terreno do modelo. O gerador e o túnel virtual levam os blocos em conta; para tirar um bloco,
  use **Tirar** ao lado dele.
- **Vento nas barras**: selecione as barras (treliça, torre ou barras isoladas) e gere os casos pela Seção 8, com a
  área de sombra de cada perfil.
- **Calculadoras**: muros e placas isoladas, mudança de rugosidade, desprendimento de vórtices e cabos, com o vento
  gravado no projeto.

## Choque de veículo em pilar (NBR 6120)

Selecione os pilares ao alcance dos veículos e abra **Cargas > Gerar > Choque de veículo**. Escolha a categoria da
garagem (Tabela 13) ou a situação do pilar ao lado de via (Tabela 14) e a direção do fluxo. Cada pilar ganha quatro casos
de ação excepcional; depois gere as combinações.

## Empuxo de terra ou de água em parede

Selecione as paredes da cortina de subsolo (ou do reservatório) e abra **Cargas > Gerar > Empuxo em parede**. Dê o nível
da terra, o peso específico, o coeficiente K, a sobrecarga no terreno e, se houver, a cota do lençol. O empuxo entra num
caso permanente e empurra para dentro do prédio; se uma parede ficar trocada, inverta na lista de cargas dela. Na parede
segura pelas lajes, use o K em repouso (1 − sen φ). Depois de calcular, a armadura de cada face sai na aba **Paredes** da
tela do concreto e no memorial.

## Sismo (NBR 15421)

**Cargas > Gerar > Sismo NBR 15421**: zona, classe do terreno, I, R e Cd, ou um espectro digitado. Os casos sísmicos
são calculados por espectro de resposta.

## Combinações

**Cargas > Casos > Combinações** abre a tabela: escreva as combinações à mão ou gere pela NBR 8681 com os
coeficientes da aba Configuração.

![Combinações](imagens/tabela-combinacoes.png)
