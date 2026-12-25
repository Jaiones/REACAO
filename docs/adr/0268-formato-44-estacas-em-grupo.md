# ADR 0268 — Formato 44: estacas em grupo

- Status: aceita
- Data: 25/12/2026
- Frente: comparação com memoriais (número combinado com Formato; montagem combinada com Motor; verificação da estaca e do radier com Concreto)

## Contexto

Um radier estaqueado calculado com uma mola independente por estaca reparte a carga quase por igual. Na realidade cada
estaca carregada afunda as vizinhas: as do meio perdem rigidez e as de canto recebem mais. Na comparação com um memorial
externo (16 estacas sob um radier rígido), a estaca mais carregada saía 34% menor sem esse efeito, contra a segurança.

## Decisão

`StructuralModel.PileGroups`, gravado em `pileGroups[]`: número, nós das cabeças, diâmetro, raio de influência r_m, fator
de interação ξ e, opcional, a carga admissível de uma estaca (para a verificação do Concreto).

- A rigidez de uma estaca isolada **não** se repete no grupo: é a mola vertical do apoio do nó, que já existia.
- O recalque da estaca i é w_i = [N_i + Σ ξ·ψ(s_ij)·N_j] / k, com ψ(s) = ln(r_m/s)/ln(r_m/r_0), zero além de r_m
  (Randolph e Wroth, 1979), e ξ de Mylonakis e Gazetas (1998). O solver inverte essa flexibilidade e troca a diagonal de
  molas pela matriz cheia do grupo. Ela é linear e igual em todos os casos, então a soma de casos e o P-Delta seguem valendo.
- r_m e ξ são dados de entrada: dependem do solo e do comprimento da estaca, que o arquivo não guarda.
- A verificação do modelo recusa grupo sem mola vertical igual em todas as estacas, nó repetido ou nó em dois grupos, e
  avisa (`ESTACAS_SEM_GRUPO`) quando há duas ou mais molas verticais sob laje ou casca fora de grupo.
- Fibras com plasticidade e grandes deslocamentos recusam o modelo com grupo, em vez de ignorá-lo. A ponte OpenSees monta a
  mesma rigidez com molas entre os nós e os terrenos das estacas.

Arquivo do formato 43 ou anterior abre sem grupos, com o mesmo resultado de antes.

## Consequências

- A reação do nó é a carga da estaca, já com o efeito de grupo, em cada caso e combinação.
- As estacas de um grupo têm o mesmo diâmetro e a mesma rigidez; estaca inclinada, estaca que chega à carga última e
  contato do radier com o solo entre as estacas ficam fora.
