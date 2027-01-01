# ADR 0288 — Formato 64: estaca do bloco pela sondagem

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-01
- Frente: concreto, fundações.

## Contexto

A carga admissível da estaca era só digitada: nada no arquivo dizia de onde vinha, e nem ela nem o fuste eram verificados.

## Decisão

- Campo novo `foundations[].pile`, só no bloco sobre estacas: `type` (hélice contínua, escavada com e sem fluido, Strauss, Franki, raiz ou pré-moldada),
  `length` (m, abaixo do bloco) e `spt`, com `n` e `soil` de cada metro, o primeiro a 1 m do terreno. Omitido quando não informado.
- A carga digitada continua mandando no bloco. Com a sondagem, ela é comparada com a menor entre Aoki-Velloso e Décourt-Quaresma, com fator global 2
  (NBR 6122:2019, 6.2.1.2.1); o botão da janela copia essa menor carga para o campo.
- O fuste usa γc, fck e a tensão limite da Tabela 4 da NBR 6122:2019, pela classe de agressividade do projeto.
- A sondagem fica em cada bloco, e não numa lista do projeto: é o menor campo que leva a origem da carga ao memorial. Se um projeto pedir várias sondagens com
  os fatores ξ da Tabela 2, a lista do projeto vem com outro formato.

## Consequências

- Bloco sem o campo sai como antes, sem a verificação. Programa anterior recusa o formato 64.
