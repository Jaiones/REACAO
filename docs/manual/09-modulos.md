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

Selecione um nó com apoio e abra **Análise > Módulos > Fundações**: sapata isolada, de divisa, associada ou bloco
sobre estacas. As abas Cargas, Seção, Armadura e Cálculo detalhado mostram a verificação pela NBR 6118. A fundação
gravada aparece no 3D principal.

Na aba de geometria há também a altura e o peso do **aterro** sobre a fundação (entram no peso que estabiliza; 18 kN/m³
quando o peso fica vazio) e o **atrito base–solo μ = tg δ**. Com o μ informado, a sapata também é verificada ao
deslizamento em serviço (fator de segurança 1,5).

A sapata piramidal (altura menor na borda) vem do arquivo `.reacao`: a janela ainda não edita a rampa, mas a mantém
ao mudar as outras medidas, enquanto ela couber. A verificação ainda usa a altura junto ao pilar em toda a sapata.

![Fundações no 3D](imagens/vista-3d-fundacoes.png)

## Concreto

**Resultados > Dimensionamento > Detalhar concreto** abre a viga ou o pilar selecionado: seção com os esforços,
armaduras editáveis, cortes e lista de ferros.

Abas do módulo:

- **Quantitativo**: volume, fôrma e aço por tipo de peça, com a taxa de aço (kg/m³). A taxa fora da faixa usual
  aparece com ⚠.
- **Escada e reservatório**: escada com patamares (lance biapoiado) e parede de reservatório, por metro, com o limite
  de abertura de fissura editável.
- **Muro, consolo e furo**: muro de arrimo (tombamento, deslizamento, tensão no solo, ponta e talão), consolo curto e
  dente Gerber, e furo em viga.

## Túnel virtual (OpenFOAM)

**Análise > Módulos > Túnel virtual** gera o caso de vento sobre os panos, roda no OpenFOAM instalado na máquina
e mostra o Cp médio de cada pano, com o gráfico do resíduo. Os Cp podem virar casos de carga.
