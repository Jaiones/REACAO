# ADR 0163: Ligações, o que falta para o módulo seguir o CYPE Connect

- Situação: proposta (pedido do João, 20/12/2026 12h15)
- Data: 2026-12-20
- Frente: ligações (v0.8); complementa as ADRs 0100, 0160, 0161 e 0162

## Contexto

Em 20/12 o João mandou o relatório de cálculo do CYPE Connect e as páginas do produto, e pediu que o módulo de Ligações
fique igual: ao abrir, os itens próprios de ligações (agrupamento, modelagem, análises e o resto). Esta ADR compara o
que o módulo já tem com essas fontes e ordena o que falta. Valem as regras da ADR 0161: só ideias de fluxo e de
cálculo, sem texto, imagem, nome de tela ou marca da CYPE no programa.

Fontes (públicas, lidas em 20/12/2026):

- *CYPE Connect, Calculation Report* (CYPE, 2022, 16 p.), em
  <https://downloads2.cype.com/documents_en/manuals/connect_mem09.pdf>: modelo de chapas, soldas, parafusos, contato,
  apoios e cargas.
- Página do produto: <https://info.cype.com/br/software/cype-connect/>; perguntas frequentes:
  <https://learning.cype.com/es/software/cype-connect/>.

## O que as fontes descrevem (resumo nosso)

**Cálculo (relatório).** Chapas e perfis em cascas triangulares de 3 nós, com seção em 5 camadas no regime não linear.
Aço bilinear com encruamento de inclinação E/1000. Solda como elos rígidos dos nós da borda até a projeção na outra
chapa, ligada aos nós vizinhos por restrição de vários pontos (malhas diferentes se ligam). Parafuso com três partes:
- rosca: mola não linear à tração (bilinear até 5% de deformação, rigidez E·A_s/L_b) e mola linear ao cortante
  (EN 1993-1-8, tabela 6.11);
- tração na chapa: elos rígidos do centro do furo ao octógono externo;
- apoio no furo: 8 barras radiais só de compressão, cada uma com metade da rigidez de pressão de contato.
Contato só de compressão, de rigidez alta, com projeção entre malhas diferentes. Uma barra é o apoio (contínua ou
não); as outras recebem a carga num nó fictício no eixo da barra, ligado à ponta por elementos rígidos, com o momento
transportado (M_L = M + V·L).

**Fluxo (página do produto).**
- Ligações geradas nos nós do modelo importado e agrupadas.
- Editor por ligação com operações em ordem: plano de referência, perfil adicional, chapa retangular ou poligonal
  (coordenadas coladas de planilha), ajustar perfil a perfil, plano ou chapa (com solda), recortar perfil (reto, com
  raio, com furo), chapa frontal, recortar chapa, parafusos, solda (filete e sobreposta), abertura em perfil ou chapa,
  bloco de concreto, chumbadores, enrijecedores por assistente.
- Cargas: geradas das combinações com filtro por esforço (fração do máximo e valor mínimo); casos com passos de carga,
  tolerância e iterações; modelo de cálculo por barra (os seis esforços, só no plano XZ, só no plano XY, ou sem
  momentos); distância do nó ao ponto de aplicação; cargas pela resistência da barra (dimensionamento por capacidade,
  com sobrerresistência dos elementos dissipativos).
- Análises: tensão e deformação, rigidez à rotação (curva momento-rotação com passos, momento resistente, rigidez
  inicial e secante, classificação) e flambagem linear.
- Verificação: aproveitamento por peça em cores com escala; perfis e chapas pela deformação plástica de 5%; soldas pela
  norma; parafusos por distâncias, tração, cortante, pressão de contato, interação e deslizamento.
- Listagens: resumo, verificações ponto a ponto, forças em cada chumbador por combinação; imagens da vista no memorial.
- Biblioteca de ligações do usuário (salvar e reaplicar em outros nós e projetos).

## O que o módulo já tem (no main em 20/12 05h35)

Geração e grupos (`ConnectionGenerator`), biblioteca de modelos prontos e escolha pelo mais compatível
(`ConnectionLibrary`), esforços por ponta de barra com filtro de extremos ou fração (`ConnectionForces`), ligação
genérica com chapa poligonal, parafusos, solda, corte, furo, chumbadores e recorte; verificação por componentes da
NBR 8800 nos tipos prontos; elementos finitos no solver do Reação (ADR 0162): tensões, deformação plástica de 5%,
rigidez inicial e classificação, flambagem linear, contato, concreto sob a base, conferência no OpenSees. Janela
própria (Interface A) com abas Modelo, Vista 3D, Operações, Cálculo e Elementos finitos.

## Decisão: o que falta, em ordem

Núcleo (frente Ligações, `Reacao.Connections`), um PR pequeno por item:

1. **8.8a Verificação pelos elementos finitos.** Forças em cada parafuso (tração, cortante) e em cada cordão de solda
   tiradas da malha, verificadas pela NBR 8800 (6.3 parafusos, com pressão de contato e interação; 6.2 soldas);
   chapas e perfis pela deformação plástica de 5%. Resultado por peça no mesmo formato de `PartCheck`, com a
   combinação que governa. É o "Verificar" do editor.
2. **8.8b Parafuso e aço como no relatório.** Mola de tração bilinear (E·A_s/L_b até a ruptura), cortante e pressão de
   contato com as rigidezes da EN 1993-1-8, tabela 6.11, e aço bilinear com encruamento E/1000 na análise plástica.
3. **8.8c Curva momento-rotação.** Passos de carga até o colapso: momento resistente, rigidez inicial e secante,
   classificação pela NBR 8800 6.1.2, pontos da curva para o gráfico.
4. **8.8d Cargas como no fluxo de referência.** Valor mínimo no filtro, modelo de cálculo por barra (liberar esforços),
   distância ao ponto de aplicação, e cargas pela resistência da barra (A·f_y, W·f_y, com sobrerresistência).
5. **8.8e Listagens.** Resumo, verificações ponto a ponto e forças em cada chumbador por combinação, como dado para o
   memorial (sem pranchas).
6. **8.8f Operações novas.** Enrijecedor, perfil adicional (mísula, console), plano de referência e ajustar perfil,
   abertura em perfil, chapa frontal como operação composta, recortar chapa, bloco de concreto. As que pedem campo novo
   no arquivo passam pela frente Formato.

Interface A (janela, ADR 0100): lista de ligações e grupos à esquerda, vista 3D no centro, abas Modelo (operações em
ordem, com assistentes), Cargas (tabela por caso, colar de planilha, modelo por barra), Cálculo (tensão e deformação,
rigidez, flambagem, malha visível), Resultados (cores por aproveitamento com escala, clique na peça mostra as
verificações, tabela de máximos por tipo, von Mises, deformação plástica, deslocamentos, curva momento-rotação) e
Listagens; biblioteca do usuário (salvar, importar).

## Consequências

- O "Verificar" da ligação genérica deixa de depender só dos componentes: passa a valer para qualquer montagem.
- Os itens 8.8a a 8.8e não mudam o formato do arquivo; 8.8f e a biblioteca do usuário esperam a frente Formato.
- Ligações pré-qualificadas sísmicas (AISC 358) ficam fora: o Reação segue a NBR 8800.
