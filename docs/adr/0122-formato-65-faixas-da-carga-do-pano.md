# ADR 0122 — Formato 65: faixas da carga do pano (zonas do vento)

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-01
- Frente: Vento (faixa 0120–0129). Limitação contra a segurança de `docs/limitacoes.md` (Vento, gerador de casos).

## Contexto

O gerador de vento dava a cada pano a média de q(z)·(Ce − Cpi) na área. Quando o pano atravessa zonas das Tabelas 6 e 7 da
NBR 6123:2023 (por exemplo, a água inteira de um galpão com EG, FH e IJ, ou a parede lateral com A1, A2 e A3), a resultante
ficava certa, mas a faixa de borda saía diluída: as terças, longarinas e pilares do vão da ponta recebiam menos sucção do que a
zona deles pede. No galpão IBLab da v1.0, a envoltória das terças da ponta sobe 10 % com as faixas, e num caso isolado a carga
da barra chega a 1,8 vez a da média.

## Decisão

- `PanelLoad.Bands` (record `PanelLoadBands(Axis, Steps, Reference)`, com `PanelLoadBand(From, Value)`), gravado como
  `loadCases[].panelLoads[].bands` só quando não é nulo: `axis` é o vetor unitário do vento `[x, y, z]`, `steps` os degraus em
  ordem crescente de posição ao longo do eixo (cada um vale a partir de `from`, em m, medido como produto escalar do ponto com o
  eixo) e `reference` o valor do pano quando as faixas foram criadas.
- `Value` continua a média do pano. A carga num ponto vale `At(posição)·Value/Reference`: quem multiplica só `Value` (combinação,
  edição do valor na tela) escala as faixas junto, e o que lê só `Value` continua com a resultante certa.
- A distribuição às barras (`PanelLoadDistribution`) pesa cada célula da grade e cada trecho das tiras pelo degrau; a força total
  não muda.
- O gerador corta o pano nos limites das zonas ao longo do vento (x da Tabela 6, a/2, 2h ou b/2 das paredes, zonas da cobertura e
  início do atrito) e junta faixas vizinhas iguais. Pano numa zona só fica sem faixas.
- Fica com a média a exportação CSV, que avisa quantas faixas deixou de levar (o IFC leva as faixas). As paredes da excentricidade (6.1.4, de frente para o vento) e as do caso alternativo do
  canto reentrante têm Ce único ao longo do vento: não têm faixas a guardar. Pano sobre laje sem barras (vira pressão na placa em `AnalysisModel`) leva a faixa do centro de cada
  elemento, reescalada para a força do pano não mudar com a malha.
- A leitura recusa faixas sem degraus, eixo não unitário, referência nula ou degraus fora de ordem.
- Arquivo do formato 64 ou anterior abre com a carga uniforme de antes. A lista de correções contra a segurança avisa os projetos
  com vento gerado para gerar de novo.

## Consequências

- Tela e memorial mostram o valor médio do pano, como antes.
- Formato 65 do arquivo; o campo é opcional.
