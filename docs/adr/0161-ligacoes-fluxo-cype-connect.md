# ADR 0161 — Ligações: fluxo de trabalho inspirado no CYPE Connect

- Situação: proposta (pedido do João, 20/12/2026)
- Data: 2026-12-20
- Frente: ligações (v0.8, roteiro 8.x); complementa as ADRs 0160 e 0100

## Contexto

Em 19 e 20/12/2026 o João pediu que o módulo de Ligações siga o CYPE Connect como inspiração em tudo: na interface, no
processo de cálculo, na leitura automática dos esforços e nas ligações pré-configuradas. Esta ADR registra o que se
aprendeu na documentação pública da CYPE e o que o Reação vai seguir. Só ideias de fluxo e de cálculo: nenhum texto,
imagem, nome de tela ou marca da CYPE entra no programa.

Fontes consultadas em 20/12/2026 (páginas públicas da CYPE):

- Visão geral e importação: <https://info.cype.com/en/product/cype-connect-home/> e
  <https://learning.cype.com/en/faq/how-to-export-from-cypecad-and-cype-3d-to-cype-connect/>
- Aba de modelo e operações: <https://info.cype.com/en/product/cype-connect-model-tab/> e
  <https://info.cype.com/en/product/cype-connect-strubim-steel-options/>
- Aba de análise (cargas, cálculo, resultados): <https://info.cype.com/en/product/cype-connect-editing-connections-analysis-tab/>
- Biblioteca de ligações prontas e geração automática:
  <https://info.cype.com/en/subject/cype-connect-predefined-connection-library/>,
  <https://info.cype.com/en/new-feature/predefined-connection-library-in-cype-connect/> e
  <https://info.cype.com/en/new-feature/automated-generation-of-connections-in-cype-connect/>
- Motor de cálculo: <https://info.cype.com/en/blog/cype-connect-steel-the-new-application-for-analysing-complex-connections-in-steel-structures-using-the-finite-element-method/>

## O que o programa de referência faz (resumo nosso)

1. **Ligações nascem do modelo.** Um comando gera os nós e, neles, as ligações; nós com as mesmas características
   podem ser agrupados para compartilhar uma definição (e separados depois).
2. **Cada ligação abre num editor próprio**, com vista 3D no centro, abas de modelo e de análise, e a lista das
   ligações ao lado.
3. **A ligação é uma lista de operações** sobre as barras que chegam ao nó: chapas (poligonais, com furos e cortes),
   parafusos (grade de linhas e colunas, por mesa, em perímetro), chumbadores, soldas desenhadas entre duas peças,
   cortes e recortes da barra. Posição pelos eixos da barra; operações podem ser agrupadas.
4. **Biblioteca de ligações prontas, parametrizadas.** Escolha automática (o programa acha a que melhor serve, na
   biblioteca da casa, na do usuário ou nas duas) ou manual, com a lista ordenada pela compatibilidade com as barras do
   nó; uma etapa de atribuição casa as barras do modelo pronto com as do nó, e a ligação se adapta aos perfis.
5. **Esforços vêm da análise, por combinação**, na ponta de cada barra no nó, nos eixos da barra (N, Vy, Vz, T, My,
   Mz). Um filtro reduz as combinações (as que dão o máximo de cada esforço, ou as acima de uma fração do máximo). A
   barra contínua que passa pelo nó tem os esforços fechados por equilíbrio. Também há entrada manual e entrada como
   fração da resistência da barra (A·fy, W·fy).
6. **Cálculo por elementos finitos** (OpenSees), incremental e não linear: chapas e perfis em elementos de casca
   triangulares (tamanho sugerido de 30 a 50 mm), contato, parafusos e soldas verificados pelas fórmulas da norma.
   Resultado: maior aproveitamento por tipo de peça (perfis, chapas, parafusos, soldas) com a combinação que governa,
   tensão de von Mises, deformação plástica equivalente com limite de 5%, deslocamentos, rigidez à rotação com a curva
   momento-rotação e a classificação (rígida, semirrígida, rótula) e flambagem linear opcional.
7. **Configurações do módulo**: coeficientes da norma, distâncias de furos, limite de deformação, tamanho de elemento,
   número de processos do motor, bibliotecas de materiais e de elementos.

## Decisão

1. **Mesmo fluxo, no nosso jeito.** Modelo → "gerar ligações" → janela de Ligações (ADR 0100: abas Modelo, Cálculo,
   Memorial) → esforços automáticos → verificação → memorial. Sem pranchas nem modo de fabricação (CLAUDE.md).
2. **Esforços automáticos (8.7a, frente Ligações).** `ConnectionForces` tira, de todas as combinações últimas, os seis
   esforços na ponta de cada barra da ligação, nos eixos locais, e reduz a lista com o filtro de máximos e mínimos de
   cada esforço (padrão) ou da fração do máximo. A verificação por componentes (NBR 8800, ADR 0055) e o elemento
   finito (8.6) recebem essa lista; a janela mostra e deixa editar (entrada manual por caso continua valendo).
3. **Geração automática (8.7b).** `ConnectionGenerator` acha os nós com barras de aço que se ligam (viga em pilar, viga
   em viga, emenda, base) e cria uma ligação por nó com o modelo pronto escolhido; nós com os mesmos perfis, papéis e
   ângulos formam um grupo, verificado pelo pior esforço do grupo.
4. **Biblioteca de modelos prontos (8.7c).** Cada modelo pronto declara as barras que pede (papéis e faces) e gera as
   operações a partir dos perfis (`ConnectionDefaults` e `ConnectionTemplates`, já no main). A escolha automática usa
   a compatibilidade com o nó; a manual mostra a lista ordenada. A biblioteca do usuário (ligações genéricas salvas
   como modelo) depende de formato próprio, com a frente Formato.
5. **Operações que faltam (8.5 parte 2b, formato novo pela frente Formato):** enrijecedor, chumbador, furo e recorte;
   grupos de operações; padrões de parafusos por mesa e em perímetro.
6. **Dois níveis de cálculo.** Tipos prontos: componentes da NBR 8800 (já no main). Ligação genérica e conferência dos
   prontos: elementos finitos de casca pela ponte OpenSees (8.6), com aproveitamento por peça, von Mises, deformação
   plástica limite de 5% (critério da EN 1993-1-5, anexo C), rigidez à rotação e classificação (NBR 8800, 6.1.2), e
   flambagem linear depois.
7. **Divisão.** Ligações: núcleo (`Reacao.Connections`). Interface A: janela (8.4). Frente OpenGL: vista 3D das peças e
   dos resultados por cor. Formato: tipos e operações novos no arquivo. Motor: mola de rigidez na análise (8.3).

## Consequências

- Ordem: 8.7a (esforços automáticos), 8.7b (geração), 8.7c (biblioteca), 8.2b (emendas), 8.2c (bases), 8.5 parte 2b,
  8.6 (elementos finitos). Cada item é um PR pequeno contra o main.
- A janela pode começar a mostrar esforços e ligações geradas antes do elemento finito existir.
- Ligações com momento (chapa estendida, emenda rígida) só ficam completas com o 8.6 ou com a verificação de tração
  e efeito alavanca por componentes.
