# ADR 0281 — Formato 59: viga alavanca da sapata de divisa

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-28
- Frente: concreto, fundações.

## Contexto

A sapata de divisa guardava só o nó do pilar interno. A seção da viga alavanca era digitada na janela a cada vez, as barras não existiam em
lugar nenhum e o memorial saía sempre com a pendência `VIGA_ALAVANCA`. A cortante mostrada era só a do vão, R1d − N1d. Dentro da sapata, junto
à face interna do pilar, ela é N1d menos a reação sob o pilar: no Exemplo 8 de Bastos ("Sapatas de fundação", UNESP, 2023), 410 contra 79 kN.

## Decisão

- `foundations[].leverBeam` com `width` e `height` (m), só na sapata de divisa e omitido quando nulo.
- As barras ficam em `foundations[].bars`, como as da sapata, nas posições "viga superior", "viga inferior", "viga pele", "viga estribo
  sapata" e "viga estribo vão". Nos estribos, `count` é o número de ramos; na pele, o de barras por face. Nenhum registro novo.
- A verificação usa os maiores momento e cortantes entre as combinações, com a reação uniforme no comprimento da sapata
  (`AssociatedFootings.LeverForces`). Sem a seção ou sem as barras, a pendência continua.
- A sapata associada usa o mesmo caminho: posições "superior" (barras de cima, ao longo dos pilares) e "estribo" (`count` é o número de
  ramos), sem campo novo nem mudança de formato.
- "Otimizar as sapatas" dimensiona a divisa, com a viga, e a associada pelo menor volume (`FoundationDesigner.ResizePair`).

## Consequências

- Arquivo de formato anterior abre sem a seção e com a pendência, como antes.
- O momento da viga cai em relação a N1d·e, que era a favor da segurança, e a cortante sobe (nível 104 das correções).
- O Revit continua sem a viga, com o aviso de sempre; as barras dela também não vão.
