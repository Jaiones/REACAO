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

12. **Valores de casca nos nós.** Além da recuperação por trechos (`ShellAtNode`), há a média dos valores que cada elemento calcula no nó (`ShellAverageAtNode`), que é a "tensão média na junta" dos programas comerciais e não alisa picos. Regra de uso: recuperação por trechos no interior e em bordas engastadas (converge mais depressa); média dos elementos em bordas livres carregadas no plano e para comparar com outros programas. Junto a furos as duas dão o mesmo pico e o que decide é a malha (caso SSLP02 da AFNOR).
13. **Rigidez geométrica das cascas de quatro nós.** Na flambagem e na 2ª ordem o esforço de membrana é interpolado entre os nós do elemento, em vez de tomado no centro (flexão no plano de almas e paredes: k = 24,19 contra 23,9 com 12 × 18 elementos).
14. **Superfície de influência.** A rigidez é montada e fatorada uma vez; cada posição da carga custa uma substituição e a recuperação dos resultados.
15. **Cabo de protensão no plano das cascas** (`ShellTendon.Columns`): a força de cada ponto do cabo é repartida entre os dois nós vizinhos da linha da malha, sem momento no giro em torno da normal (exemplo 2-020 do SAP2000).

16. **Grandes deslocamentos em barras, recursos que faltavam.** Ligação semirrígida e rótula (mola em série com a rigidez local da barra, por condensação), fatores de rigidez, gradiente de temperatura na seção (curvatura natural), base elástica de Winkler (molas presas ao terreno, concentradas nos nós da barra, inclusive de um só lado) e barras só de tração ou só de compressão (saem da estrutura enquanto o alongamento tem o sinal proibido). Um nó em que todas as barras chegam rotuladas recebe rigidez fictícia no giro livre, que não altera o resultado.
17. **Comprimento de arco com ações que não são forças.** Temperatura, alongamento imposto e deslocamento imposto crescem com o fator de carga; a direção de carga do método passa a ser q − ∂f/∂λ, refeita a cada montagem.
18. **Caso de rigidez nas análises dinâmicas.** Vibração, espectro, harmônica e histórico no tempo recebem o estado completo do caso de rigidez (`StiffnessState`): esforço normal, esforço de membrana interpolado nas cascas, tensões dos sólidos, barras frouxas fora e contato com a base. Nos triângulos a membrana é de deformação constante, de modo que o valor do centro já é o do elemento inteiro.

19. **Fibras com história e no espaço.** Cada fibra guarda o seu estado: o aço tem encruamento cinemático com retorno elástico (efeito Bauschinger) e o concreto descarrega com o módulo inicial e fica com deformação residual. A seção aceita fibras nas duas direções (flexão oblíqua) e a análise vale para pórticos planos e espaciais, com torção elástica. O carregamento pode ser cíclico (`Path`). Com a descarga, o Newton pode oscilar entre a rigidez de carga e a de descarga; o passo que não converge é dividido automaticamente.
20. **Rótula plástica com encruamento, interação e flexão oblíqua.** É a rótula de fibras: `HingeZones` limita as fibras a um comprimento junto às extremidades e deixa o resto da barra elástico. A interação N–M (nos dois eixos) e o encruamento vêm do material das fibras, sem diagrama de interação informado à mão. A rótula da análise por eventos (`PushoverAnalysis`) continua plástica perfeita, de um eixo, e serve aos casos simples.
21. **Fluência e retração na construção em etapas** (`StagedConstructionAnalysis.RunWithCreep`). Método passo a passo: cada etapa tem um instante; entre etapas, cada barra recebe a deformação de fluência de todas as variações de tensão anteriores, Σ Δσ_k·[φ(t_b, τ_k) − φ(t_a, τ_k)]/E, mais a retração, e trabalha com o módulo efetivo ajustado pela idade. As funções φ(t, t0) e ε_cs(t) são dadas por barra. Com o intervalo dividido, cada passo usa a regra do trapézio e o resultado converge sem depender do coeficiente de envelhecimento.

22. **Sólidos em grandes deslocamentos.** Formulação lagrangiana total com material de Saint-Venant–Kirchhoff (grandes deslocamentos e rotações, deformações moderadas), para os três elementos, dentro da mesma análise das barras e cascas. O hexaedro entra sem os modos incompatíveis: em flexão, usar tetraedros de 10 nós ou refinar.
23. **Pressão seguidora** (`ShellPressure.Follower`): nas cascas, a pressão acompanha a normal e a área da superfície deformada. A rigidez de carga não é simétrica e entra por diferenças; acima de 600 incógnitas a resolução usa a parte simétrica (o resíduo é exato).
24. **Isolador de pêndulo com atrito completo** (`FrictionPendulumIsolator`): duas direções horizontais acopladas (plasticidade com superfície circular), força normal do instante (tombamento e sismo vertical mudam o atrito e a força restauradora) e descolamento. A tangente fica simétrica, sem o termo da variação da normal; o resíduo é exato.
25. **Ligação com degradação** (`LinkLaw.Degrading`): a força de escoamento cai com a deformação plástica acumulada até um valor residual; a degradação é resolvida dentro do passo.

26. **Hexaedro em grandes deslocamentos com modos incompatíveis.** O gradiente de deslocamentos recebe os mesmos modos da análise linear; os nove parâmetros internos são achados por Newton dentro do elemento a cada avaliação e condensados. O hexaedro deixa de travar em flexão (balanço com 20 elementos: 0,4942 contra 0,4935).
27. **Pressão em face de sólido** (`SolidPressure`), de direção fixa ou seguidora, e pressão seguidora variável entre os nós nas cascas.
28. **Atrito do isolador variável com a velocidade** (`SlowFriction` e `RateParameter`): μ(v) = μ_rápido − (μ_rápido − μ_lento)·e^(−a·|v|).
29. **Degradação de rigidez** na ligação com degradação, e carregamento cíclico na análise estática com ligações (`path`).

30. **Plasticidade em sólidos** (`SolidPlasticityAnalysis`): critério de von Mises com encruamento isótropo linear, retorno radial e tangente consistente, em pequenos deslocamentos, para os três elementos. No hexaedro a parte volumétrica da deformação é a média do elemento (B-barra), para não travar no escoamento a volume constante. Carregamento cíclico por `path`.
31. **Grandes deslocamentos em barras com seção variável, deformação por cortante e liberação de cortante.** As rigidezes das deformações naturais (alongamento, torção e rotações das pontas em relação à corda) são lidas da matriz local da análise linear, já com as ligações. Só o trecho rígido próprio continua fora (usar nó e corpo rígido).
32. **Fibras com 2ª ordem e com cortante.** `SecondOrder` soma a rigidez geométrica consistente com o esforço normal médio do elemento (P–Δ e P–δ; rotações moderadas, não grandes rotações). A deformação por cortante entra elástica, pela interpolação interdependente da viga de Timoshenko.
33. **Fluência em etapas para cascas e sólidos.** O módulo efetivo ajustado pela idade entra por um fator de rigidez por elemento, e a deformação de fluência das variações de tensão anteriores entra como forças nodais do elemento. Só fluência: retração em cascas e sólidos não entra.
34. **Atrito do isolador variável com a pressão** (`PressureExponent` e `ReferenceNormal`): μ = μ_ref·(N/N_ref)^(−n).
35. **Construção em etapas com grandes deslocamentos** (`LargeDisplacementAnalysis.RunStaged`). Cada etapa é equilibrada na posição deformada a partir do estado da anterior. A barra que entra guarda as deformações naturais do instante da entrada (comprimento e giros das pontas em relação à corda) como referência sem esforço; a que sai deixa de contribuir e o resto se reequilibra. Barras fora da estrutura deixam uma rigidez desprezível nos seus nós. As cargas das etapas se acumulam, com direção fixa. Cascas e sólidos estão presentes desde o início; recalque, temperatura e pressão seguidora não entram por etapa.

36. **Fibras dentro da análise de grandes deslocamentos** (`fibers` em `Run`, `RunArcLength` e `RunStaged`). A seção de fibras passa a ser a lei das deformações naturais da barra corrotacional (alongamento e rotações das pontas em relação à corda), com três seções de Gauss–Lobatto por barra e a história de cada fibra. Vale para grandes rotações, no plano e no espaço, e dá de uma vez o material não linear na construção em etapas. Cada barra do modelo é um elemento: dividir a barra onde a plasticidade se espalha. No espaço, a resposta das fibras é calculada uma vez por montagem e entra linearizada nas avaliações perturbadas da rigidez.
37. **Colapso com fibras sem lentidão.** Fibra parada sobre o escoamento responde com a rigidez de carga (antes, a elástica), o que dá a previsão certa ao passo seguinte; com isso o comprimento de arco atravessa a carga máxima e o ramo descendente em poucos passos (pilar de teste: de mais de 3000 passos sem chegar ao fim para 38 passos). A análise por passos de carga e a por etapas dividem sozinhas o passo que não converge.
38. **Etapas com grandes deslocamentos, o que faltava.** Cascas e sólidos entram e saem por etapa (`AddShells`, `RemoveShells`, `AddSolids`, `RemoveSolids`): a casca guarda as deformações locais do instante da entrada, como a barra; o sólido é refeito com a posição dos nós nesse instante como forma sem tensão. Temperatura e alongamento imposto nas barras, recalque de apoio e pressão seguidora passam a entrar por etapa, crescendo com a fração da etapa. Um nó sem nenhum elemento ativo fica preso onde está (rigidez só nesse nó), em vez de uma rigidez desprezível em cada barra inativa.
39. **Drucker–Prager nos sólidos** (`SolidPlasticMaterial.DruckerPrager`): resistência dependente da pressão, ajustada às resistências uniaxiais à compressão e à tração, α·I1 + √J2 = k, elástico perfeitamente plástico, com retorno ao cone ou ao vértice e dilatância de 0 a 1. A tangente vem por diferenças da própria atualização de tensões e é simetrizada (com fluxo não associado custa iterações, não precisão).
40. **Plasticidade dos sólidos com grandes deslocamentos** (`solidMaterials` em `Run`, `RunArcLength` e `RunStaged`): a mesma atualização de tensões aplicada à deformação de Green e à 2ª tensão de Piola-Kirchhoff da formulação lagrangiana total. Vale para grandes deslocamentos e rotações com deformações pequenas a moderadas, nos três elementos (no hexaedro, junto com os modos incompatíveis). Com isso a plasticidade dos sólidos convive com barras, cascas, cabos e etapas.

## Limites que continuam

Sem dados para resolver:

- Exemplos 2-011 e 2-016 do SAP2000 e Exemplos 19 e 20 do manual antigo: as fichas não trazem geometria, vínculos e carregamento suficientes. Os exemplos 2-012, 2-015 e 2-020 foram reproduzidos com os dados reunidos pelo João.
- Casos da AFNOR cujo enunciado original não está no acervo (lista em `docs/benchmarks.md`).

Inerentes à formulação escolhida (não são defeitos):

- Fibras formuladas em deslocamentos: a carga de colapso converge por cima com a malha (0,35% com elementos de L/96).
- Flambagem e vibração com partes de um só sentido são lineares em torno do estado do caso informado.

Abertos, por ordem de utilidade:

- **Fibras:** em grandes deslocamentos cada barra é um elemento (dividir a barra); cortante e torção elásticos (sem ruptura por cortante); a análise de fibras de pequenos deslocamentos continua só para pórticos com ligações rígidas.
- **Fluência:** não entra na construção em etapas com grandes deslocamentos (só na linear); em cascas e sólidos só fluência (sem retração); sem fissuração.
- **Cascas em camadas:** só quadriláteros, modelo só de cascas, cortante transversal elástico (não capta punção), sem amolecimento à tração, sem descarga; tangente numérica (lento).
- **Sólidos:** sem fissuração nem amolecimento (o Drucker–Prager é perfeitamente plástico, sem encruamento); plasticidade para deformações pequenas a moderadas; não se combina com as ligações não lineares; malha automática só de blocos de seis faces.
- **Grandes deslocamentos em barras:** sem trecho rígido próprio (usar nó e corpo rígido); a base elástica é concentrada nos nós (dividir a barra); os esforços ao longo da barra carregada saem só nas extremidades.
- **Construção em etapas com grandes deslocamentos:** a retirada de um elemento é instantânea (retirada muito brusca pode não convergir); peso próprio automático só quando não há cascas ou sólidos fora da estrutura; um nó que só recebe elementos mais tarde fica na posição inicial até lá.
- **Ligações não lineares:** a variação do atrito com a normal, a pressão e a velocidade não entra na rigidez tangente (mais iterações, mesmo resultado).

## Consequências

- O caso único da combinação é a porta de entrada para as verificações de norma em 2ª ordem (ABNT NBR 6118:2023, seção 15; ABNT NBR 8800:2008, item 4.9), que exigem as ações já majoradas.
- Os limites abertos são todos de não linearidade do material ou de recursos pouco usados em projeto corrente; nenhum impede a interface.
