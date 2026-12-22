# ADR 0266 — Formato 42: atrito base–solo da fundação

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Concreto (pedido)

## Contexto

A verificação da sapata só deixava a nota DESLIZAMENTO (#821), porque faltava o coeficiente de atrito entre a base e
o solo.

## Decisão

Campo opcional `SoilFriction` (μ = tg δ, adimensional, 0 < μ ≤ 1) na `Foundation`, gravado em
`foundations[].soilFriction` só quando informado. Nulo mantém a nota. Com valor, o Concreto verifica o deslizamento na
combinação de serviço, com FS = 1,5 (prática da NBR 6122) e o peso da sapata mais o aterro.

## Consequências

Arquivo do formato 41 abre sem atrito. O programa da v0.3 recusa o formato 42.
