# ADR 0241 — Formato 17: parede como objeto e cor por caso de carga

- Situação: aceita (número e conteúdo pedidos pelo consolidador; faixa da frente Formato 0240–0249)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0036 (laje como objeto único), ADR 0050 (placa do formato 7), ADR 0240 (formato 16)

## Contexto

1. **Parede (7.1b).** A placa do formato 7 (`Plate`) já serve para laje, parede e radier: contorno plano, aberturas,
   espessura, material e malha gerada no cálculo. Faltava dizer qual é parede, para a ferramenta Parede (7.1d,
   Interface A), o painel Projeto e o memorial a separarem das lajes.
2. **Cor do caso (Interface B).** A tela pinta cada caso de carga com uma cor automática; o usuário quer escolher.

## Decisão

1. **Formato 17.**
2. **`Plate.Kind`** (`PlateKind.Slab` ou `PlateKind.Wall`), gravado em `plates[].kind` só quando é `"Wall"`. A parede
   não ganha tipo novo: é a mesma placa, com a mesma malha, carga por área (`PlatePressure`) e camada. A validação da
   placa recusa parede fora de um plano vertical (|n_z| < 0,001).
3. **`LoadCase.Color`** (e `LoadCaseEntry.Color` no editor), `#RRGGBB` como a cor da camada, gravada em
   `loadCases[].color`; nula = cor automática. A leitura recusa cor em outro formato.
4. **Migração.** Nos arquivos até o 16, a placa de plano vertical vira parede e a nota diz quantas; as outras ficam
   laje. Os casos abrem sem cor.

## Consequências

- O cálculo não muda: o `AnalysisModel` malha parede e laje do mesmo jeito. Malha própria da parede (quadriláteros,
  faixas por andar) fica com o Motor.
- A Interface A faz a ferramenta Parede e a edição do contorno (7.1d); a Interface B liga a cor do caso à tela.
- Testes: `Format17Tests` (Codes) e `WallAndCaseColorFileTests` (Editor).
