# ADR 0010 — Combinações, fatores de rigidez, massa das cargas, cortes e restrições

- Situação: aceita
- Data: 2026-11-30

## Contexto

Cinco recursos que a interface pede no primeiro uso e que o motor ainda não tinha.

## Decisões

1. **Combinação = superposição de casos lineares.** `LoadCombination` fica no modelo (e no arquivo `.reacao`); `CombinationAnalysis` resolve cada caso uma vez e soma com os coeficientes. Os coeficientes são do usuário: o motor não embute γ nem ψ de norma (isso é da camada de norma, v0.2). Caso com comportamento não linear (barra de um só sentido, base que descola) gera aviso na combinação: o correto é um caso único com as ações já majoradas.
2. **Envoltória por componente** (`ResultEnvelope`): maior e menor valor de cada componente, não simultâneos, mais uma consulta genérica que devolve o nome do estado crítico. `AnalysisResult` e `CombinedResult` implementam `IResultState`.
3. **Fatores de rigidez** multiplicam as rigidezes do elemento (barra: axial, duas flexões, torção, dois cortantes; casca: membrana, flexão, cortante). Não mudam peso nem massa. Os esforços de casca saem com a rigidez reduzida; as tensões continuam calculadas com a espessura real.
4. **Massa das cargas** (`MassSource.FromLoads`): parcela vertical para baixo das cargas nodais equivalentes dividida por g, como massa nas três translações. Para não contar o peso próprio duas vezes, `ModalOptions.MaterialMass = false` desliga a massa dos materiais.
5. **Corte** (`SectionCut`): soma das forças nodais dos elementos de um lado do corte nos nós do corte (rigidez × deslocamentos menos cargas do elemento). É exato em equilíbrio para qualquer malha, ao contrário da integração de tensões. A interface escolhe os nós do corte e o grupo de elementos.
6. **Restrições gerais** entram na mesma transformação u = T·q dos diafragmas: igualdade de graus de liberdade em eixos globais e corpo rígido completo. Sem encadeamento (um nó dependente não pode ser referência de outra restrição) e sem apoio no grau de liberdade dependente — a verificação do modelo recusa. Nós na mesma posição são aceitos quando ligados por restrição.

## Limites

> Lista superada pela ADR 0012, que traz o que foi resolvido depois e os limites atuais.

- Combinações só da análise linear; envoltória de resultados de 2ª ordem exige um caso por combinação.
- Igualdade só em eixos globais; restrições não entram na análise de grandes deslocamentos.
- O corte não inclui a parcela geométrica (P-Delta) das cascas.
