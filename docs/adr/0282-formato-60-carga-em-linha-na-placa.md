# ADR 0282 — Formato 60: carga em linha na placa e peso das paredes do IFC

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-28
- Frente: cargas, IFC de arquitetura.

## Contexto

O peso das paredes era lançado à mão, barra por barra, com as tabelas da NBR 6120. O IFC de arquitetura já dá o eixo, a espessura, a altura e o
tipo de cada parede. A parede sobre a laje, sem viga embaixo, não tinha como entrar: a placa só aceitava pressão uniforme, e espalhar a parede
pela laje inteira dá menos momento do que a linha, contra a segurança.

## Decisão

- `loadCases[].plateLineLoads` com `plate`, `start`, `end` (m) e `value` (kN/m, vertical global, negativo para baixo), omitido quando vazio.
- No cálculo, a linha vira pontos iguais a cada 1/4 do lado da malha, dentro de cada casca, então a malha não precisa passar pela parede. Na laje
  por faixas sem capa, o ponto vai inteiro para a faixa mais próxima. O que cai numa abertura ou fora da laje sai no aviso de cargas perdidas.
- "Propor carga das paredes" (painel Máscaras) e `reacao_propor_cargas_paredes` (assistente) montam a operação `cargas_parede`, uma por nível, no
  quadro de propostas. O peso por m² sai da NBR 6120:2019, Tabela 2 (alvenaria, pela espessura sem o revestimento) ou Tabela 3 (divisórias), ou
  do peso específico do concreto. O material parte do nome do tipo da parede e se troca na tela.
- A parede desce para a viga paralela embaixo dela, com as larguras se cobrindo e até 35 cm de diferença de cota; o resto, para a laje. A altura
  vai até a face de baixo da viga de cima. Portas e janelas só são descontadas se o usuário pedir.
- As cargas ficam no caso permanente "Paredes". Aprovar de novo troca as cargas do caso naquele nível, sem somar.

## Consequências

- Arquivo de formato anterior abre igual, sem cargas em linha.
- A carga em linha acompanha a laje ao mover, copiar, esticar inteira e apagar.
- O IFC físico e o CSV não levam a carga em linha, e a contagem do que ficou de fora a inclui.
