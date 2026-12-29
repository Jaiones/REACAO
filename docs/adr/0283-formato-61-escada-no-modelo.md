# ADR 0283 — Formato 61: escada no modelo, com as reações nas vigas

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-28
- Frente: concreto, cargas.

## Contexto

A escada só existia como calculadora avulsa. O peso dela chegava às vigas à mão, ou não chegava: numa casa ou num prédio, a viga do patamar é
das mais carregadas do pavimento.

## Decisão

- `stairs` no arquivo, um registro por lance: apoio de baixo e de cima (meio da largura), largura, espelhos, espessura, patamares,
  revestimento, uso, fck e barra. Escada em L ou U é um lance por trecho.
- A escada não tem rigidez no pórtico. Cada lance é uma laje inclinada biapoiada, a mesma conta da calculadora (`Stair.Design` e
  `Stair.Service`), e o modelo recebe só as reações, uniformes na largura, na viga paralela embaixo de cada ponta ou, sem viga, na laje.
  A busca é a mesma do peso das paredes (ADR 0282).
- `loadCases[].stairLoads` diz quanto da carga permanente (`dead`) e da de uso (`live`) da escada entra em cada caso. As reações são
  calculadas na análise, então mudar a espessura ou a viga muda a carga sem lançar de novo.
- A permanente vai para o caso "Escadas", criado se não existir. A de uso vai para um caso variável que já existe, escolhido pelo usuário:
  num caso separado, as combinações tratariam a mesma sobrecarga como duas ações independentes.
- Lançamento pela aba Escada do módulo Concreto (entre duas vigas paralelas) e pelo assistente (`escada` e `remover_escada`). Desde 29/12, também
  pela ferramenta Escada da aba Modelo (reta, em L e em U, por cliques), que grava os mesmos lances: o formato não mudou.

## Consequências

- Arquivo de formato anterior abre igual, sem escadas.
- Ponta sem viga nem laje embaixo sai no aviso de cargas perdidas, com o comprimento e a força. Escada fora de todos os casos sai no memorial.
- Ficam de fora o empuxo horizontal da laje inclinada, a torção que a reação excêntrica daria à viga e a escada engastada nos apoios.
