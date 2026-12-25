# ADR 00199 — Alveolar e steel deck com capa: faixas biapoiadas de viga a viga

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-22
- Frente: motor, com Normas (verificação da laje mista) e Concreto (alveolar)

## Contexto

Desde o #695 a laje alveolar ou de steel deck com capa era montada com a capa em casca inteira (flexão, cortante e membrana) e as faixas com I − b·h_f³/12, contínuas sobre os apoios internos. No prédio de aço de 5 pavimentos, mesmo com a inércia mista na secundária (ADR 00198), a viga 156 (9 m, rotulada, 3 kN/m², 2,67 m de área de influência) ficava com 49 kN·m, contra 81 pela área de influência. A investigação mostrou três caminhos de carga que a laje de verdade não tem:

1. A flexão da capa, contínua e não fissurada, levava carga nas duas direções até as vigas dos pilares.
2. A cortante transversal da capa, no último elemento de malha junto à viga principal, segurava o giro da ponta da secundária: um nó a 0,20 m da principal segurava 23 kN da viga.
3. A torção das faixas (GJ) prendia o giro de flexão da viga em que se apoiam.

## Decisões

1. **Faixas biapoiadas de viga a viga.** Com ou sem capa, a faixa é cortada onde cruza uma barra no plano da laje e cada trecho é uma barra própria, rotulada nas duas pontas (a laje mista é dimensionada como biapoiada em cada vão, NBR 8800:2024, Anexo Q).
2. **A faixa leva a flexão inteira.** A inércia da faixa é a do catálogo inteira (I por metro × largura), sem descontar a capa. A verificação da laje mista usa o momento da faixa direto (não há mais o fator da capa).
3. **A capa em casca fica só com a membrana.** Flexão e cortante da capa caem para 1/1000 (`ShellModifiers`), só para não deixar nó solto. A capa continua como diafragma e com o peso próprio.
4. **Com capa, a faixa também solta a torção nas duas pontas.** Sem capa, a torção fica, senão nada segura o giro da faixa em torno do próprio eixo.

## Consequências

- Viga 156 sob a sobrecarga: 49 → 79 kN·m (81 à mão), V 75 → 35 kN (36 à mão), sem momento negativo na rótula.
- A carga concentrada na laje fica na faixa em que cai: a largura efetiva (Anexo Q) fica com o projetista. Antes a capa espalhava a carga pelas vizinhas.
- Atualização (22/12): no steel deck com capa, a carga concentrada de um nó vai às faixas pela largura efetiva da EN 1994-1-1 9.4.3. O núcleo recebe a largura por um delegate em `AnalysisModel.Build` (`DeckLoadWidth`), que o `AnalysisRunner` preenche com `Nbr8800CompositeSlab.LoadWidth` (frente Normas); o núcleo não depende das normas.
- Na borda livre paralela às faixas, a capa que sobra além da última faixa (meio entre-eixo) pendura nela por um binário com a vizinha: a faixa da borda fica cerca de 10% acima da conta e a vizinha 10% abaixo; a soma fecha. A verificação pega a maior.
- Continuidade da laje sobre apoio sem barra (parede, apoio de nó) continua: a faixa só é cortada em barra.
