# ADR 0029 — Placas pela tela

- Situação: aceita
- Data: 04/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0027, ADR 0028, ADR 0049 (formato 6)

## Contexto

No item 6 da segunda avaliação de 03/12, o João notou que ainda não dava para lançar placas, cascas nem superfícies, embora o motor já calcule cascas.

O núcleo já tinha tudo o que a interface precisava:

- `ShellElement`;
- a pressão `ShellPressure`;
- o gerador de malha `PanelMesher`, com malha regular de quadriláteros, Delaunay para contorno qualquer e `SplitMembersAtNodes`.

Faltavam a ferramenta e a carga.

## Decisão

1. **Ferramenta Laje** (aba Modelo, grupo Superfícies).
   - O usuário clica os cantos do contorno, num plano qualquer, com snap.
   - Clicar no primeiro canto, ou no botão "Fechar e gerar", fecha o contorno. Esc tira o último canto.
   - A vista mostra o contorno em andamento (`InteractionState.Outline`).
   - Opções: espessura, tamanho máximo do elemento, material e "Dividir as barras sob a placa".
   - Os materiais oferecidos são os concretos em uso e os usuais do catálogo, já com o tipo "moldado no local" (formato 6).
2. **A malha é a do núcleo.**
   - Com 4 cantos, `QuadrilateralBySize` faz uma malha de quadriláteros. Com outro número de cantos, `Polygon` faz triângulos.
   - Nós já existentes sobre a placa são reaproveitados.
   - As barras de pórtico sob a placa são divididas nos nós da malha.
   - O `PlateEdits` passa pela ponte (`ToModel`) só para gerar a malha. Do resultado, ele traz de volta apenas nós, barras e cascas. Casos, combinações, chaves de caso e camadas do documento ficam intactos, e os trechos de uma barra dividida herdam a camada dela.
   - Tudo é uma edição só, com desfazer.
3. **Barras com carga não são divididas.** Essa regra é do núcleo, porque a carga se refere à barra inteira. A mensagem lista essas barras, avisando que a placa só se liga a elas nas pontas. A orientação é lançar a placa antes das cargas. *(Revisto em 04/12: o núcleo passou a dividir as barras com carga, repartindo as cargas pelos trechos; a mensagem fica só para seção variável e empenamento restringido.)*
   - Se a placa não tiver nenhum nó em comum com barras ou apoios, a mensagem passa a ser um alerta de "placa solta", porque o cálculo daria mecanismo. Foi o caso de um mezanino lançado na altura de pilares com carga de vento.
   - Pedido à frente do Motor (dividir também barras com carga, levando cada carga ao trecho certo): atendido no #74. O mezanino do galpão agora se liga aos pilares e calcula (`PlatesWorkflowTests`).
4. **Contorno conferido antes:** pelo menos três cantos, cantos não alinhados, todos no mesmo plano, espessura e malha positivas.
5. **Carga em placa** (aba Cargas, botão Superfície).
   - O usuário escolhe os nós por clique ou janela. A pressão em kN/m² vai para as cascas que têm todos os nós escolhidos, no caso ativo.
   - A direção padrão é vertical (Z global, negativo para baixo); há também a opção normal à placa (z local).
6. **A placa não é um objeto do arquivo.**
   - O que fica no arquivo são os elementos de casca. Editar o contorno e refazer a malha pede a placa como entidade, pedida à frente de Normas (formato 7).
   - `PlateEdits.DeleteShells` existe no editor, mas a seleção da tela ainda não pega cascas. Hoje, para apagar uma placa, seleciona-se os nós dela por janela e apaga-se: os nós levam as cascas junto.

## Consequências

- A seleção da tela pega nós e barras. Cascas ainda não aparecem no inspetor nem na lista de cargas da seleção.
- A pressão em placa não é desenhada na vista.
- As arestas da malha não são desenhadas: a placa aparece como superfície única.
- Os panos (carga de área distribuída às vigas) continuam dependendo do Motor e da frente de Normas.
- Testes:
  - `PlateEditsTests` (Editor): malha de quadriláteros com contagem pela geometria, nós aproveitados, vigas divididas, barra carregada não dividida, triângulos, contorno recusado, pressão e apagar;
  - `PlatesWorkflowTests` (App): lança a placa por cliques e a pressão por janela, e calcula o galpão com a placa;
  - janela sem tela, com as capturas `docs/interface/placa-contorno.png` e `placa-malha.png` (esta trocada por `laje-malha.png` na ADR 0036).
