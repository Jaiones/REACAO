# ADR 00192 — Seção variável por trechos (mísulas)

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: motor, a pedido do consolidador (mísulas nas pontas e altura variável; pedido do catálogo para a etapa C1)

## Contexto

A barra de seção variável já existia (ADR 0005): seção inicial, seção final e uma lei para a inércia, com a variação ao longo da barra inteira. Não cobria a mísula, em que a seção varia só num trecho junto ao apoio e o resto da viga é prismático, nem a altura variável em mais de um trecho. A saída era dividir a viga em várias barras, e a viga deixava de ser uma barra só para diagramas, flechas e dimensionamento.

O catálogo perguntou três coisas (C1): se a seção variável aceita seção de concreto dada nas pontas e com que variação; se a mísula fica numa barra só ou se a interface divide a barra; e qual tipo do núcleo recebe isso. Esta ADR responde. Cabe no escopo congelado do motor (ADR 0016): a formulação é a mesma da seção variável, integrada por trechos.

## Decisões

1. **Como a barra recebe a seção.** `Member.SectionStations` é uma lista de `SectionStation(Position, Section)`: seções completas em pontos intermediários da barra deformável, em ordem, com a posição medida do início (mesma medida das cargas). A seção inicial continua em `Section` e a final em `SectionAtEnd`; com seções intermediárias e `SectionAtEnd` nulo, a final é igual à inicial (mísulas iguais nas duas pontas). `Member.SectionProfile()` devolve a lista completa, de 0 a L, e `Member.IsPrismatic` diz se a seção é uma só.
   - Mísula no início, de comprimento a: `Section` = seção alta, seção baixa em a, `SectionAtEnd` = seção baixa.
   - Mísulas nas duas pontas: `Section` = seção alta, seção baixa em a e em L − b, `SectionAtEnd` nulo.
   - Duas seções vizinhas iguais dão um trecho prismático.

2. **Variação entre duas seções vizinhas.** A mesma da ADR 0005, agora em cada trecho: área, constante de torção e áreas de cisalhamento lineares; nos momentos de inércia, a raiz de ordem n linear, com n dado por `InertiaVariation` (1 linear, 2 para I, T e caixão de altura variável, 3 para retângulo de altura variável). A lei é uma só para a barra. A variação é nas propriedades, não nas cotas: quem dá as cotas (catálogo) entrega a `Section` de cada ponto e escolhe a lei.

3. **Como a rigidez é integrada.** Pelo método da flexibilidade que a seção variável já usava (Princípio das Forças Virtuais, com a barra engastada numa ponta): a flexibilidade da ponta livre é a integral de 1/EA, 1/EI, 1/GJ e 1/GA ao longo da barra, e a rigidez é a inversa. A novidade é que a integração para em cada seção intermediária, onde a lei muda, e usa em cada trecho a regra de Gauss de 5 pontos em 16 subintervalos. Os momentos de engastamento perfeito e a flecha no vão param nos mesmos pontos. Uma barra só, sem nós internos: nenhum grau de liberdade a mais.

4. **Peso próprio e massa.** O peso próprio é linear entre seções vizinhas. A massa usa a média das propriedades ao longo da barra (trapézios entre as seções).

5. **Sem seções intermediárias, nada muda.** A barra prismática segue pelo caminho fechado de sempre, e a barra com seção inicial e final integra nos mesmos pontos de antes.

6. **Validação.** As posições precisam estar em ordem, distintas e dentro da barra (`BARRA_VARIAVEL_POSICAO`); área e inércias positivas valem para todas as seções.

## Respostas ao catálogo

1. Aceita qualquer `Section`, de concreto ou não, em cada ponto. A variação é a da decisão 2.
2. A mísula fica numa barra só. A interface não precisa dividir a barra.
3. O tipo é `Section` por ponto, em `SectionStation`. O catálogo entrega as seções das pontas e do fim de cada mísula.

## Consequências e limites

- **Arquivo e tela.** O `ModelFile` não foi alterado: gravar `SectionStations` fica com a frente de Normas (formato), e a tela de mísulas com a Interface. Até lá o dado só entra pela API, e o modelo de análise, que copia o modelo pelo arquivo, não o recebe.
- **Degrau.** Duas seções na mesma posição (mudança brusca de altura) não são aceitas; use uma mísula curta ou divida a barra.
- **Mísula parabólica.** A lei é por trecho reto nas propriedades; a mísula curva entra com mais seções intermediárias.
- **Onde não vale.** Como a seção variável de antes, a barra com trechos não é dividida na discretização (nos nós da malha das placas passou a ser, em 19/12, com as seções de cada trecho), e é recusada na flambagem lateral, nas fibras e na exportação para o OpenSees. Nos grandes deslocamentos, as seções intermediárias são recusadas (a divisão interna usa só as duas extremidades). Com base elástica, continua não suportada.
- **Massa e rigidez geométrica.** Continuam as de uma barra só (massa média, rigidez geométrica cúbica): para modal e flambagem de viga com mísula longa, dividir a barra dá mais precisão.
