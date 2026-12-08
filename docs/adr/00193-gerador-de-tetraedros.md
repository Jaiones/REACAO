# ADR 00193 — Gerador de tetraedros próprio, por extrusão

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: motor, item pesado da lista do consolidador ("gerador de tetraedros: confirmar a licença do TetGen ou escolher outro")

## Contexto

A malha automática de sólidos só fazia blocos de seis faces (`SolidMesher.Block`/`Box`). Faltava um gerador para sólidos de contorno qualquer. O candidato natural era o TetGen (Hang Si, WIAS).

Licença conferida em 08/12/2026, na página do TetGen na WIAS e no arquivo LICENSE da versão 1.6: AGPL-3.0 ou posterior, com licença comercial vendida à parte pela WIAS. É compatível com a AGPL-3.0-or-later do Reação. Mas a ADR 0002 reserva, pelo termo de contribuição (CLA), a opção de uma licença comercial separada do Reação, e um TetGen embutido travaria essa opção, a não ser que se comprasse a licença da WIAS. O Gmsh (GPL) cai no mesmo problema. O TetGen também é C++, o que exigiria um binário nativo para cada plataforma.

Alternativas avaliadas:

- TetGen embutido;
- Gmsh ou TetGen como programa externo, instalado pelo usuário;
- gerador próprio em C#.

O João escolheu o gerador próprio.

## Decisões

1. **Gerador próprio, sem dependência de terceiros.** O código fica no núcleo (`Reacao.Core.Meshing`), em C#, sem binário nativo.

2. **Primeira forma: extrusão.** `SolidMesher.Extrusion(model, contorno, direção, camadas, tamanho, material, tipo, aberturas)`:
   - o contorno plano, com aberturas, é triangulado pelo `PanelMesher.Polygon` já existente (Delaunay de Bowyer e Watson);
   - a triangulação é repetida em camadas ao longo da direção;
   - cada prisma triangular é dividido em três tetraedros (de 4 ou de 10 nós).

   Cobre blocos sobre estacas, sapatas e consolos de planta qualquer, pilares vazados e paredes com aberturas.

3. **Faces que conferem sem troca de mensagens entre prismas.** A divisão do prisma segue a numeração dos nós da base: em cada face lateral, a diagonal liga o nó de número maior embaixo ao de número menor em cima (Dompierre et al., 1999). Como a regra só depende dos dois nós da aresta, os prismas vizinhos escolhem a mesma diagonal.

4. **Reaproveitamento de nós.** Nós que coincidem com nós existentes são reaproveitados, como no `Block`.

5. **Fora desta etapa.** Sólidos de forma totalmente livre (superfície fechada qualquer, com recuperação de contorno e pontos de Steiner) e sólidos por revolução ou varredura ao longo de um caminho curvo. Se a interface pedir, entram como novas formas no mesmo gerador.

## Consequências

- A opção de licença comercial da ADR 0002 continua livre.
- Interface: a ferramenta de sólido pode receber um contorno desenhado em planta e uma altura (`Extrusion`), além do bloco de oito cantos.
- Tetraedros de 10 nós são o padrão; os de 4 nós são rígidos na flexão e ficam para conferência, como no `Block`.
- O teste `SolidTests.Extrusao_em_tetraedros_confere_volume_faces_e_compressao_uniforme` confere três coisas:
  - o volume;
  - a conformidade das faces (toda face interna em exatamente dois tetraedros, e as de fora somando a área do contorno);
  - o teste da malha com compressão uniforme (σz = −p e encurtamento pH/E exatos nos dois tetraedros).
