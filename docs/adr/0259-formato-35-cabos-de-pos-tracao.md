# ADR 0259 — Formato 35: cabos de pós-tração da laje

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Motor e Concreto (pedido)

## Contexto

O solver já tem as cargas equivalentes da protensão (`ShellTendon`, `PrestressLoads.AddTo`), e o Concreto precisa dos
dados do cabo para as verificações da NBR 6118. Falta guardar o cabo no `.reacao`.

## Decisão

`Plate.Tendons` (lista de `SlabTendon`, em `Core/Model/Slabs.cs`), só na laje, gravada em `plates[].tendons`:

- traçado (`path`, pontos no plano da placa, m), excentricidade por ponto (`eccentricities`, m, positiva para o lado da
  normal da placa), força no macaco (`jackingForce`, kN) e o nome do caso que recebe as cargas (`loadCase`);
- perdas: `friction` (μ, 1/rad), `wobble` (k, 1/m), `anchorSlip` (m), `elasticShortening` e `longTermLosses`
  (frações de 0 a 1); `bothEnds` para macaco nas duas pontas;
- aço: `area` (área total do cabo, todas as cordoalhas), `strands` (só informativo), `fptk`, `fpyk` e `ep` (kN/m²,
  padrão 195e6, omitido no padrão), `bonded`, `prestressing` (`Complete`, `Limited`, `Partial`), `transferAge` (dias) e
  `cover` (m, nulo = o do critério da laje).

Um caso só: o Motor lança nele as cargas com a força depois das perdas imediatas; o ato e as perdas progressivas ficam
com o Concreto. `Plate.Validate` confere os valores, uma excentricidade por ponto e pontos no plano e dentro do
contorno (aberturas não contam). A existência do caso não é conferida na leitura, para que renomear um caso não deixe o
arquivo sem abrir: quem lança as cargas avisa o caso que falta.

## Consequências

Arquivo do formato 34 abre sem cabos. O programa da v0.3 recusa o formato 35.
