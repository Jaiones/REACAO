# ADR 0035 — Pano no Modelo, cargas do pano, atrações do AutoCAD, tipos e liberações com desenho

- Situação: aceita
- Data: 05/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0031 (panos de carga), ADR 0033, ADR 0034 (janela Tipo de barra)

## Contexto

Na segunda avaliação de 05/12, o João pediu dez itens. Este registro decide o lote A, que é só de tela. Ficam para depois:

- o lote B, a laje como objeto único com a malha gerada no cálculo;
- o lote C, os critérios de contraventamento.

## Decisão

1. **Pano no Modelo.**
   - O comando Pano sai da aba Cargas e vai para a aba Modelo, ao lado de Laje.
   - O pano mostra uma seta de duas pontas no meio, para cada direção em que leva a carga (uma ou as duas). As cargas do caso ativo aparecem como setas com direção e sentido: no centro e a meio caminho de cada canto.
2. **Botão direito como Enter.** Nas ferramentas de pontos, soltar o botão direito sem arrastar conclui:
   - na laje e no pano, fecha o contorno com três cantos ou mais;
   - nas outras ferramentas, encerra a etapa, como o Esc.

   O CYPE 3D faz o mesmo ao lançar vigas.
3. **Cargas do pano nas propriedades.**
   - Com um pano selecionado, o inspetor lista as cargas dele em todos os casos e permite inverter o sentido e apagar cada uma.
   - Uma linha acrescenta carga num caso, com o valor e a direção: gravidade (−Z), +Z, ±X ou ±Y, por exemplo vento numa parede.
   - O núcleo já tinha a direção global em `PanelLoad`.
4. **Atrações como no AutoCAD.** Além de nó, meio de barra, cruzamento de eixos e grade, entram:
   - interseção de duas barras;
   - perpendicular a partir do ponto anterior;
   - ponto mais próximo sobre a barra (projeção do cursor).

   Cada uma tem o símbolo do AutoCAD.
5. **Camada sempre no inspetor**, com "(sem camada)" quando for o caso. As linhas só de leitura do inspetor deixam de ter altura fixa, o que causava a sobreposição de "Comprimento" com "Seção" no Windows.
6. **Tipo de barra:**
   - Na aba Verificação, cada tipo é um cartão com desenho, o que muda na verificação e as limitações. Os textos citam a NBR 8800 pelo número do item; a verificação entra na v0.4 e o tipo não muda a análise.
   - Na Flambagem, cada eixo tem os casos prontos com o desenho dos vínculos: K = 0,5, 0,7, 1 e 2. Também se pode digitar K ou o comprimento.
   - Cada aba tem o próprio botão **Aplicar esta aba**, que grava só aquela aba. O que foi mudado nas outras continua esperando, mesmo depois de a janela se refazer com o modelo novo.
   - As abas e os tipos ganharam ícones.
7. **Liberações com desenho:**
   - a barra com o símbolo de cada ponta: quadrado = rígida, bolinha = rótula, zigue-zague = mola, meia bolinha = outra liberação;
   - um ícone para cada grau de liberdade;
   - botões com desenho (rígido, livre, mola) no lugar da lista;
   - atalhos: engastada, rótula no início, rótula no fim e rótula nas duas pontas.

## Consequências

- A carga do pano só aceita direção global (X, Y ou Z). A direção normal ao pano inclinado exigiria mudar o núcleo.
- O ponto "mais próximo" usa o parâmetro da tela. Em perspectiva, ele escorrega um pouco ao longo da barra (anotado no código).
- A força crítica no lugar do comprimento de flambagem, que o CYPE aceita, exige campo novo no formato 7. Não entrou.
