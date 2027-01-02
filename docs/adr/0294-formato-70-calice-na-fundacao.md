# ADR 0294 — Formato 70: cálice do pilar pré-moldado na fundação

- Status: aceita
- Data: 02/01/2027

## Contexto

O cálice com colarinho (NBR 9062:2017, 7.7) só existia na janela Concreto, com os esforços digitados. Num galpão pré-moldado lançado no modelo, a sapata saía com o pilar engastado por esperas, que não existem nessa obra: nem o embutimento, nem as paredes, nem a punção do fundo entravam na verificação ou no memorial.

## Decisão

- A fundação ganha `socket` (`FoundationSocket`): `embedment`, `wall` e `gap`, em m, e `interface` (`Smooth`, `Rough` ou `Keyed`). Omitido sem cálice. Vale na sapata isolada de altura constante e no bloco.
- O nó do pilar fica no topo do colarinho, como no pilarete: os esforços descem até a sapata com H·Lemb e o peso do colarinho, e a altura gravada da fundação é a espessura sob o pilar (20 cm ou mais, 7.7.5.1). A norma dá os esforços do cálice nesse ponto.
- A sapata é verificada com o contorno de fora do colarinho no lugar do pilar. Na interface lisa ou rugosa, a punção é vista também em volta do pilar, com a força que chega à base dele.
- As verificações (`CALICE_*`) são as mesmas da janela Concreto, em cada combinação do ELU e nos dois planos, com as armaduras dos dois somadas antes da mínima.
- O pilar no cálice não tem esperas: as barras dele ancoram em metade do embutimento ou, com chaves, se emendam no embutimento todo.

## Alternativas

- Cálice como peça à parte, ligada ao nó: duas peças para uma fundação só, e a sapata continuaria sem saber do colarinho.
- Nó no topo da sapata, com o colarinho acima: o trecho embutido teria de ser uma barra rígida no modelo, e quem já lançou o pilar teria de subir o nó.

## Consequências

- O formato 71 (radier, ADR 0292) entrou antes no main. A versão corrente fica em 71, que já inclui o cálice; um programa de desenvolvimento no 71 sem este PR abre o arquivo sem ler o cálice, e nenhuma versão publicada está nesse caso.
- O trecho embutido entra no volume e nas barras do pilar, mas não no comprimento de cálculo; as barras do colarinho entram na lista de ferros, sem desenho.
- Pilar tracionado e pilar circular no cálice ficam como não verificados.
