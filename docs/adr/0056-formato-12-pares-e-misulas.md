# ADR 0056 — Formato 12: pares de contraventamento e seções intermediárias

- Situação: proposta (aguarda revisão do João e do consolidador)
- Data: 2026-12-08
- Frente: normas (formato do `.reacao`)

## Contexto

O motor já aceitava duas coisas que o arquivo perdia:

- os pares de contraventamento (`StructuralModel.AddBracingPair`, issue #101);
- as seções intermediárias da barra (`Member.SectionStations`, ADR 00192), que são o caminho das mísulas de concreto e da altura variável por trechos.

Gravar e reabrir o modelo apagava os dois. O modelo de análise é montado relendo o próprio JSON, por isso ele recolocava os pares à mão, com um comentário provisório.

## Decisão

1. **Formato 12.** É o próximo número livre depois do 11 (seção composta). Os dois itens vão juntos para gastar um número só.
2. **`bracingPairs`** é uma lista de pares `[barra, barra]`, gravada em ordem crescente. A chave só aparece quando há pares.
   - A leitura usa as regras de `AddBracingPair`: as barras existem e são diferentes, são de treliça, têm o mesmo sentido único e não estão em outro par.
   - Também recusa o par repetido e a entrada sem exatamente duas barras.
   - A recusa vira `InvalidDataException`, com a mensagem do núcleo.
3. **`stations` na barra** é uma lista de `{ position, section }`, com a posição em m a partir do início e o índice na tabela de seções. A chave só aparece quando a barra tem seções intermediárias. A ordem e os limites continuam sendo conferidos pelo `ModelValidator`, como antes.
4. **Migração.** Arquivos até o 11 abrem sem pares e sem seções intermediárias. Não há o que converter.
5. **Editor.** O `ModelDocument` ganha `BracingPairs`, levado nos dois sentidos pelo `ModelBridge`.
   - Um par que fica inválido por edição sai ao montar o modelo, para o motor não recusar o modelo inteiro. É o caso de uma diagonal apagada ou que mudou de tipo.
   - As seções intermediárias já viajavam na própria barra (`CoreCopy`).

## Consequências

- O modelo de análise deixa de recolocar os pares à mão: eles chegam pelo arquivo.
- A tela para declarar pares e mísulas continua com a Interface. As seções do catálogo por cota continuam com o Catálogo.
- O consolidador precisa confirmar o número 12 antes de outro PR usá-lo.
