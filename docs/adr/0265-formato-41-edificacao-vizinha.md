# ADR 0265 — Formato 41: edificação vizinha

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Ponte OpenFOAM (pedido), Vento

## Contexto

A edificação vizinha só existia como parâmetro do gerador de vento (`WindNeighbor` do Codes: lado, afastamento e
altura, para a NBR 6123 6.4.4). Ela não ficava no `.reacao`, e o túnel virtual não tinha como modelá-la.

## Decisão

`NeighborBuilding(Footprint, Height)` no Core (`Core/Model/Wind.cs`, nome diferente do registro do Codes) e a lista
`StructuralModel.NeighborBuildings`. No arquivo, `neighborBuildings` guarda cada bloco com o contorno da base em
lista plana `[x1, y1, x2, y2, ...]` numa linha, o `z` do terreno e a `height`. O contorno é um polígono simples,
anti-horário visto de cima, com ao menos 3 pontos, e a altura é maior que zero. A leitura recusa o que não cumpre
isso.

Com a geometria, o gerador de vento tira o lado e o afastamento, e o túnel virtual põe o bloco como sólido, sem Cp. A
frente Vento decide se troca o parâmetro dela pelo do arquivo.

## Consequências

Arquivo do formato 40 abre sem vizinhos. O programa da v0.3 recusa o formato 41.
