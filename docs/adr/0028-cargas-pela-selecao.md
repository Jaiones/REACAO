# ADR 0028 — Cargas pela seleção, entre casos e os tipos que faltavam

- Situação: aceita
- Data: 03/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0024 (carga em barra visual), ADR 0027, ADR 0049 (descrição do caso, formato 6)

## Contexto

No item 4 da segunda avaliação de 03/12, o João achou o lançamento de cargas pobre perto do CYPE 3D. O menu Cargas do CYPE tem, por tipo de elemento:

- introduzir, editar e eliminar cargas;
- copiar cargas;
- deslocamentos prescritos.

O núcleo do Reação já tinha esses dados: momento nodal (`NodalLoad.Mx`, `My` e `Mz`), `SupportDisplacement`, `MemberElongation` e a descrição do caso. A tela não os lançava. Também faltava ver e apagar as cargas de uma barra sem abrir a tabela.

## Decisão

1. **`LoadEdits` no editor:**
   - cargas tocadas por uma seleção (`On`);
   - apagar as cargas da seleção num caso ou em todos (`DeleteOn`);
   - copiar as cargas de um caso para outro, todas ou só as da seleção (`CopyTo`); as cargas do destino ficam, e as copiadas se somam;
   - duplicar um caso com tudo (`Duplicate`);
   - carga nodal com momentos;
   - deslocamento prescrito, só em nós com apoio.

   Cada uma é uma edição com desfazer. Nenhum tipo de carga novo.
2. **Ferramenta Carga nodal com dois modos.**
   - **Força e momento:** Fx, Fy, Fz em kN e Mx, My, Mz em kN·m.
   - **Deslocamento prescrito:** Ux, Uy, Uz em mm (o núcleo recebe m) e Rx, Ry, Rz em rad, nos eixos do apoio. Nós sem apoio ficam de fora, e a mensagem diz quantos.

   Os dois modos ficam na mesma ferramenta, para não abrir outro botão com o mesmo jeito de usar (clicar nos nós).
3. **Alongamento imposto** entra como sexto tipo da carga em barra, em mm na tela.
4. **Sinal de temperatura e alongamento.** Esses tipos não têm botão de sentido. O sinal vem do valor digitado: +20 °C aquece e −3 mm encurta.

   Corrige um defeito anterior: o sentido escondido ("para baixo", o padrão) invertia a temperatura.
5. **Cargas na seleção (inspetor).** Com nós ou barras selecionados, o painel Propriedades lista as cargas deles em todos os casos, cada uma com o caso (cor), o texto (`LoadText`) e um botão para apagar. Embaixo ficam três ações:
   - apagar do caso ativo;
   - apagar de todos os casos;
   - copiar as do caso ativo para outro caso.

   É o "editar e eliminar cargas" do CYPE, sem janela à parte.
6. **Gerenciador de casos:** "Duplicar caso" e a descrição do caso (formato 6), que antes estava desligada.
7. **Força concentrada em barra** passa a ser desenhada na vista, como seta com o valor.

## Consequências

- Momentos nodais, recalques, temperatura e alongamento ainda não têm desenho na vista; aparecem na lista da seleção e nas tabelas.
- Cargas sobre placas ficam para o lote 3, com a ferramenta Placa. Os panos (carga de área distribuída às vigas) dependem do Motor e da frente de Normas.
- As caixas de entrada continuam em kN e m. As exceções são os mm do recalque e do alongamento, indicados no rótulo.
- Testes:
  - `LoadEditsTests`, no Editor;
  - `LoadsWorkflowTests`, na App;
  - janela sem tela, com as capturas `docs/interface/cargas-na-selecao.png` e `deslocamento-prescrito.png`;
  - `LoadsVisualTests` e o teste de opções da janela, ajustados aos novos campos.
