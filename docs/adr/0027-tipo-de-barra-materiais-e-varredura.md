# ADR 0027 — Tipo de barra, materiais do modelo e varredura do Verificar

- Situação: aceita
- Data: 03/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0024 (avaliação de 03/12), ADR 0049 (formato 6: tipo do material)

## Contexto

Na segunda avaliação de 03/12, o João comparou o Reação com o CYPE 3D. Esta ADR trata dos três itens que só dependem da interface:

- **Item 1, tipo de barra.** Faltavam barras de contraventamento, só tração e só compressão. O núcleo já guarda `AxialLimit` (`TensionOnly`, `CompressionOnly`), e a análise linear estática já itera: a barra cujo esforço troca de sinal sai da rigidez. Só a tela não oferecia.
- **Item 2, materiais repetidos.** As páginas Aço, Concreto e Materiais da Configuração mostravam as mesmas listas de catálogo.
- **Item 5, Verificar.** Só mostrava os problemas. Quando não havia nenhum, não dizia o que tinha sido conferido.

## Decisão

1. **Tipos prontos de barra no editor.** `MemberKinds` junta o comportamento e o limite axial em quatro tipos:
   - Pórtico;
   - Treliça;
   - Contraventamento: treliça só tração;
   - Escora: treliça só compressão.

   A ferramenta Barra ganha "Tipo de barra". O inspetor ganha "Esforço axial", ao lado de Comportamento, para as outras combinações. O painel Projeto agrupa as barras por tipo. Nenhum dado novo no arquivo.
2. **Materiais do modelo.** A página Materiais passa a listar só os materiais em uso: propriedades, quantos elementos usam e o tipo (formato 6), com uma sugestão pelo nome quando o tipo falta. Os catálogos ficam só nas páginas Aço e Concreto. `MaterialEdits.SetKind` troca o material em todas as barras, cascas e sólidos de uma vez, com desfazer.
3. **Varredura do Verificar.** `ModelScan` roda a verificação do núcleo e agrupa as categorias em nove verificações:
   - modelo;
   - nós;
   - barras;
   - liberações;
   - apoios;
   - cascas e sólidos;
   - vínculos;
   - cargas;
   - combinações.

   Cada verificação que passou aparece com ✓ e a contagem do que foi olhado. Os problemas continuam como antes, com os elementos. Entram também observações que só a interface conhece:
   - caso vazio;
   - material sem tipo;
   - barras só tração ou só compressão;
   - camadas escondidas;
   - o lembrete de que mecanismo só se confere no cálculo.

   O painel ordena: erros, avisos, ✓ e observações. Para isso, `MessageSeverity` ganha `Ok`.
4. **A lista das verificações é provisória.** Ela é da interface, montada sobre os códigos atuais do `ModelValidator`. Pedimos à frente do Motor uma lista oficial (`ModelValidator.Checks`). Até lá, uma categoria nova continua aparecendo quando há problema; só não ganha a linha de ✓.

## Consequências

- Propriedades de projeto da barra ficam para o formato 7, pedido à frente de Normas: flambagem, flambagem lateral, flecha limite, tipo para a verificação, "considerar no cálculo" e disposição. O item 3 da avaliação continua aberto.
- Os testes estão em `MemberKindMaterialTests` (Editor) e em `MembersMaterialsScanTests` e `ResultsWorkflowTests` (App). Há também uma captura sem tela, `docs/interface/verificar-varredura.png` e `materiais-do-modelo.png`.
