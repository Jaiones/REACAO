# ADR 0030 — Janela Tipo de barra

- Situação: aceita
- Data: 04/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0027, ADR 0050 (formato 7: projeto da barra e disposição da seção)

## Contexto

Este é o item 3 da segunda avaliação de 03/12. O João sentiu falta das propriedades de barra do CYPE 3D: flambagem, flambagem lateral, flecha limite, tipo de barra, "considerar no cálculo" e disposição da seção.

O formato 7 (#72, ADR 0050) passou a guardar esses dados no núcleo, em `Member.Design` (`MemberDesign`) e `Member.Placement` (`SectionPlacement`), com regras de validação próprias. Faltava a tela.

## Decisão

1. **Janela "Tipo de barra"** como documento. Abre pelo botão da aba Modelo (grupo Atributos) ou pelo botão "Tipo de barra…" do inspetor, e vale para as barras selecionadas. Acompanha a seleção: trocou a seleção, a janela mostra as barras novas. Seções da janela:
   - **Verificação:** tipo da barra (genérica, pilar, viga, diagonal, terça, tirante), "Considerar no dimensionamento" e "Só verificar".
   - **Flambagem:** "Não verificar flambagem", Ky ou Lfl,y e Kz ou Lfl,z.
   - **Flambagem lateral:** Lb ou travamentos (lista "2; 4,5") por mesa, e Cb.
   - **Flecha limite:** total e ativa, relativa (L/n) e absoluta (mm).
   - **Disposição:** ponto de inserção na grade 3 × 3 ou centroide, deslocamentos locais y e z nas duas pontas (mm) e "Considerar no cálculo".
2. **Várias barras:**
   - Cada campo começa com o valor comum. Quando as barras diferem, o campo fica vazio com "vários", e a caixa de opção fica em três estados.
   - Ao aplicar, só os campos mudados são gravados; cada barra mantém o resto.
   - Campo vazio volta ao padrão da norma.
3. **Validação pelo núcleo.** Antes de gravar, `MemberDesign.Validate` confere cada barra, e a mensagem traz o número da barra. Números inválidos são recusados na tela. Tudo é uma edição só, com desfazer. Propriedades no padrão voltam a nulo, como o núcleo grava.
4. **Dimensões da seção para os pontos 1 a 9.**
   - O formato 7 pede `Section.Bounds`, mas o catálogo ainda não as preenche.
   - Enquanto isso, a interface tira as medidas externas do contorno do catálogo usado no desenho, que é centrado no centroide e está nos eixos locais.
   - Ao gravar um ponto 1 a 9, a seção passa a levar essas medidas.
   - Seção sem contorno (paramétrica ou do arquivo) não aceita os pontos 1 a 9.
   - Pedido à frente do Catálogo: preencher `Bounds` no `ToCoreSection`.

## Consequências

- O núcleo já guarda os grupos de flecha (`DeflectionGroup`), mas eles ainda não têm tela; ficam para um próximo passo.
- O desenho em perfil real ainda não mostra a disposição: a barra continua desenhada no centroide.
- A disposição só muda a análise com "Considerar no cálculo", pelo modelo de análise do Motor.
- Testes:
  - `MemberDesignEditsTests` (Editor): ida e volta, padrão vira nulo, regras do núcleo com o número da barra, medidas externas do W 310 × 32,7 pelo contorno e o eixo deslocado meia altura;
  - `MemberDesignWorkflowTests` (App): só os campos mudados, "vários", erros, disposição, desfazer, gravar e reabrir;
  - janela sem tela, com a captura `docs/interface/tipo-de-barra.png`.
