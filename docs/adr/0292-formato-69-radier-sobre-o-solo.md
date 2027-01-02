# ADR 0292 — Formato 69: laje apoiada no solo (radier)

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-02
- Frente: ponte OpenSees, com as fundações.

## Contexto

A casca do núcleo já aceitava base de Winkler, mas a laje desenhada na tela não tinha onde dizer que se apoia no solo. Quem lançava um radier
precisava pôr molas à mão, e nada conferia a tensão no solo.

## Decisão

- Dois campos novos na placa, só para laje maciça e horizontal: `plates[].foundationModulus`, coeficiente de reação vertical (kN/m³), e
  `plates[].soilPressure`, tensão admissível em serviço (kN/m²), com o nome do campo da sapata. Omitidos quando nulos.
- O solo só empurra: onde a laje levanta, descola. Por isso cada combinação é calculada inteira, e não por soma dos casos.
- Na horizontal o solo entra como mola de metade do coeficiente vertical, pela área de cada nó (Barkan, *Dynamics of Bases and Foundations*, 1962).
  Sem isso o prédio que só se apoia no radier é um mecanismo.
- Em serviço: tensão máxima k·w contra a admissível, com o acréscimo do vento do critério (NBR 6122:2019, 6.3.2), e pelo menos 2/3 da base em
  contato (7.6.2). Radier sem tensão admissível aparece como não verificado.
- A flecha do radier é medida contra os pés dos pilares que nascem nele, ou contra o plano médio dele quando só há paredes. O recalque aparece à parte.

## Consequências

- Laje sem os campos sai como antes. Programa anterior recusa o formato 69. O 68 é da sapata corrida.
- O coeficiente é digitado: o programa não o tira da sondagem nem o varia entre centro e borda.
- A punção não desconta a reação do solo dentro de C', a favor da segurança.
