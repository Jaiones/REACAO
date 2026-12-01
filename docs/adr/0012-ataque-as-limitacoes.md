# ADR 0012 — Ataque às limitações do motor

- Situação: aceita
- Data: 2026-11-30

## Contexto

Com todos os recursos do motor prontos (ADRs 0005 a 0011), ficou uma lista de limites espalhada pelas ADRs. Esta rodada ataca essa lista, primeiro os limites antigos e depois os novos, e deixa numa só página o que foi resolvido e o que continua. Esta ADR substitui as seções de limites das ADRs 0009, 0010 e 0011.

## Decisões

1. **Combinações em análises não lineares.** Os resultados de casos não podem ser somados quando há 2ª ordem, barras de um só sentido, base que descola ou grandes deslocamentos. `LoadCase.FromCombination` monta um caso único com todas as ações já multiplicadas pelos coeficientes (o peso próprio ganha um fator próprio, `SelfWeightFactor`), e `CombinationAnalysis.RunAsSingleCase` e `RunSecondOrder` resolvem a combinação assim. O mesmo caso único serve a qualquer outra análise não linear.
2. **Protensão em barra.** O traçado do cabo passa a ser uma poligonal no espaço local da barra, com excentricidade nos dois eixos da seção (o momento é e × F), e o cabo pode atravessar várias barras alinhadas com o atrito acumulado de ponta a ponta (`Continuation`). Vários cabos na mesma barra são várias chamadas no mesmo caso.
3. **Grandes deslocamentos, cargas.** Cargas nas barras, peso próprio e cargas em cascas entram como cargas nodais equivalentes da geometria inicial, de direção fixa (não acompanham a estrutura), tanto por passos de carga como por comprimento de arco. A variação uniforme de temperatura e o alongamento imposto mudam o comprimento natural da barra (treliça, pórtico plano e espacial).
4. **Grandes deslocamentos, restrições.** Igualdade de graus de liberdade, corpo rígido, diafragma e apoio inclinado entram pela transformação u = T·q. No corpo rígido e no diafragma a rotação é finita: T usa o braço da posição deformada, os nós dependentes são recolocados exatamente a cada iteração e a rigidez recebe a parcela geométrica da restrição, (g·r)·I − r·gᵀ, que mantém a convergência quadrática. A reação do mestre inclui o que os dependentes passam a ele. Trecho rígido de barra em grandes deslocamentos se modela com um nó a mais e um corpo rígido.
5. **Cascas corrotacionais.** A tangente passa a ser Bᵀ·K·B mais a parcela geométrica, com a tangente completa por diferenças só quando a iteração não converge (de 4 s para 0,4 s no semicírculo de teste).
6. **Flambagem lateral.** Aceita esforço normal (viga-coluna: a compressão entra na flexão lateral e, com r0², na torção) e seção monossimétrica (βx).
7. **Base de um só sentido fora da estática.** O resultado de um caso não linear guarda o estado das partes de um só sentido (barras desligadas, trechos em contato, cascas descoladas). A 2ª ordem atualiza o contato junto com o esforço normal; a análise modal usa o contato do caso de rigidez; a flambagem é calculada em torno do estado do caso (com as barras frouxas fora).
8. **Sólidos.** Variação uniforme de temperatura (`SolidTemperature`) e tensões nos nós; no hexaedro as tensões nos nós incluem os modos incompatíveis recuperados dos deslocamentos, que dão a variação linear da tensão na flexão. Rigidez geométrica dos sólidos (∫ ∇Nᵀ·σ·∇N dV, com a tensão do centro de cada elemento) na flambagem e na 2ª ordem.
9. **Solver iterativo.** Acusa mecanismo quando a direção de busca não tem rigidez (pᵀ·K·p desprezível diante de pᵀ·diag(K)·p) e aponta o nó e o grau de liberdade, como o solver direto.
10. **Cabo.** Cabo vertical ou quase a prumo (desvio até 1% do comprimento) pela solução do fio pendurado; a catenária geral passa a usar o jacobiano exato das equações de Irvine com busca em linha, o que resolve a partida com cabo frouxo ou muito inclinado.
11. **Ligações não lineares.** O histórico pode partir do equilíbrio estático não linear sob uma carga permanente (`initialLoad`), que continua atuando; a matriz efetiva só é fatorada de novo quando a rigidez tangente de alguma ligação muda.

## Limites que continuam

Sem dados para resolver:

- Exemplos 2-011, 2-012, 2-015, 2-016 e 2-020 do SAP2000 e Exemplos 19 e 20 do manual antigo: os dados de entrada (ou os valores de comparação) não estão nos manuais nem foram achados na internet.

Inerentes à formulação escolhida (não são defeitos):

- Fibras formuladas em deslocamentos: a carga de colapso converge por cima com a malha (0,35% com elementos de L/96).
- Cargas em grandes deslocamentos têm direção fixa; carga que acompanha a superfície (pressão seguidora) não é modelada.
- Flambagem e vibração com partes de um só sentido são lineares em torno do estado do caso informado.

Abertos, por ordem de utilidade:

- **Rótula plástica:** com interação N–M a rótula é plástica perfeita e de um eixo de flexão; encruamento com interação e flexão oblíqua pedem o modelo de fibras, que hoje é só plano.
- **Fibras:** só pórtico plano; sem descarga (análise monotônica), sem grandes deslocamentos e sem cisalhamento.
- **Cascas em camadas:** só quadriláteros, modelo só de cascas, cortante transversal elástico (não capta punção), sem amolecimento à tração, sem descarga; tangente numérica (lento).
- **Sólidos:** sem grandes deslocamentos; a tensão dos sólidos ainda não entra na rigidez da análise modal, harmônica e de histórico; malha automática só de blocos de seis faces.
- **Grandes deslocamentos em barras:** barra prismática com ligações rígidas (sem ligação semirrígida, sem base elástica, sem barra de um só sentido); gradiente de temperatura na seção não entra; os esforços ao longo da barra carregada saem só nas extremidades (dividir a barra).
- **Comprimento de arco:** sem temperatura e sem deslocamentos impostos.
- **Cascas na flambagem e na 2ª ordem:** esforços de membrana tomados no centro de cada elemento.
- **Momentos nos nós junto a furos e cantos reentrantes:** a recuperação por trechos suaviza o pico; refinar a malha.
- **Fluência:** um intervalo com esquema estático constante; com construção em etapas, intervalo a intervalo, à mão.
- **Construção em etapas:** sem grandes deslocamentos e sem não linearidade do material.
- **Ligações não lineares:** sem degradação; no pêndulo com atrito, força normal constante e movimento numa direção.
- **Superfície de influência:** uma resolução por nó do tabuleiro.
- **Histórico e espectro com barras de um só sentido:** as barras frouxas do caso de rigidez não são retiradas (só o contato com a base é levado).

## Consequências

- O caso único da combinação é a porta de entrada para as verificações de norma em 2ª ordem (ABNT NBR 6118:2023, seção 15; ABNT NBR 8800:2008, item 4.9), que exigem as ações já majoradas.
- Os limites abertos são todos de não linearidade do material ou de recursos pouco usados em projeto corrente; nenhum impede a interface.
