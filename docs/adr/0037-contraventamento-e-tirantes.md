# ADR 0037 — Contraventamento com tirantes só de tração

- Situação: aceita
- Data: 05/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0030 e 0034 (janela Tipo de barra), ADR 0035 e 0036 (lotes A e B)

## Contexto

Na segunda avaliação de 05/12 (item 5), o João pediu para rever o lançamento do contraventamento com os critérios do
CYPE 3D, em que as diagonais trabalham como tirantes. A pesquisa (fontes no fim) mostrou o seguinte.

**No CYPE 3D:**
- O tipo "Tirante" só trabalha à tração.
- No método simplificado, o programa confere:
  - cada diagonal num quadro retangular fechado nos quatro lados, ou em três quando chega aos apoios;
  - diagonais do mesmo quadro com a mesma seção e o mesmo aço;
  - área da diagonal bem menor que a das barras do quadro.
- Também há análise não linear das barras só de tração, que usa o OpenSees.
- Na flambagem, as diagonais comprimidas são tiradas. Desde a 2025.c, os "pares" permitem mantê-las com metade da rigidez.

**Na NBR 8800:2008:**
- esbeltez de barra tracionada até 300, com exceção do tirante redondo pré-tensionado (5.2.8);
- esbeltez de barra comprimida até 200 (5.3.4);
- resistência e rigidez das contenções (4.11).

**No Reação:**
- As combinações somavam os casos, o que não vale com barra só de tração. O motor apenas avisava.
- O tipo Tirante não ligava o "Só tração".
- As diagonais do exemplo eram cantoneiras L 50,8 de 8,5 m, que trabalham à tração e à compressão, com esbeltez perto de 860.
- O único vento do exemplo (V0) quase não carregava o contraventamento.

## Decisão

1. **Combinação como caso único.** Quando o modelo tem barra de um só sentido (ou base que descola), cada combinação é
   resolvida com as ações majoradas num caso só (`CombinationAnalysis.RunAsSingleCase`, que o motor já tinha). Não há
   mais superposição. Um caso isolado que não tem solução (as diagonais todas frouxas viram mecanismo) passa a ser
   observação, e não erro, e não impede as combinações.
2. **Tirante liga o "Só tração".** Na janela Tipo de barra, escolher Tirante grava também a treliça só de tração, no mesmo
   passo do desfazer. Contraventamento continua podendo trabalhar à compressão (tubos, cantoneiras robustas), como no CYPE.
3. **Ferramenta Contraventamento** (aba Modelo, ao lado de Barra):
   - dois cliques em cantos opostos de um quadro criam as duas diagonais, só de tração, do tipo Tirante e com a mesma seção;
   - os outros dois cantos são os nós que fecham o paralelogramo;
   - o quadro precisa de pelo menos três lados com barra (o lado entre dois apoios conta); com três, a tela avisa;
   - as diagonais não se ligam no cruzamento: um nó no meio ficaria preso só pela diagonal esticada, que é reta, e daria mecanismo quando a outra afrouxa.
4. **Verificar** avisa:
   - tirante fora de quadro fechado;
   - X com uma diagonal só (só trabalha com o vento num sentido);
   - X com seção ou aço diferente entre as duas diagonais.

   As diagonais frouxas em cada combinação já aparecem na observação do motor ("barras desligadas").
5. **Exemplo:** ganha o caso **V90** (vento longitudinal, nos pilares das empenas) e a combinação ELU 03, que carregam o contraventamento.

## Consequências

- **Exemplo ainda sem tirantes.** As diagonais do exemplo continuam como antes, porque o motor ainda não calcula o galpão
  com tirantes só de tração e bases rotuladas (issue #102):
  - sob só gravidade, as diagonais afrouxam e a direção sem carga vira mecanismo;
  - o encurtamento imposto (esticador) é ignorado ao decidir se a barra está frouxa.

  Quando o #102 for resolvido, o exemplo ganha os tirantes redondos (Redondo 19,05).
- **Pano de vento na parede** carrega também as diagonais no plano dele. O pedido para o pano ignorar treliça e tirante está no issue #101.
- **Verificação normativa** (esbeltez 300 e 200, contenções do 4.11) é da frente de Normas: issue #100.
- **Pares na flambagem e 2ª ordem com tirantes no OpenSees:** issue #101.
- **Custo:** com barra só de tração, cada combinação é uma resolução completa, mais lenta que somar casos.

## Fontes

- CYPE, "Analysis of bracing in CYPE 3D" (info.cype.com, 2025).
- CYPE 3D, manual de cálculo, tirantes.
- CYPE 3D 2025.c, "Defining bracing pairs for buckling analysis".
- CYPE 3D, aba "Properties": barras só de tração e só de compressão.
- CYPE Learning, FAQ "The bar in tension is not associated to a completely braced frame".
- ABNT NBR 8800:2008, itens 4.11, 5.2.8 e 5.3.4 (só citados).

## Revisão de 06/12

A ferramenta Contraventamento saiu da faixa (avaliação de 06/12, item 4): o contravento e o tirante se lançam com a ferramenta Barra, escolhendo o tipo em botões com ícone, e o Verificar (F5) continua conferindo os X. Ver ADR 0038, revisão da tarde de 06/12.
