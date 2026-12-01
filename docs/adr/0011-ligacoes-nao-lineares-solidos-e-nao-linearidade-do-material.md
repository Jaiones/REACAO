# ADR 0011 — Ligações não lineares, sólidos, cabo, fluência, fibras e cascas em camadas

- Situação: aceita
- Data: 2026-11-30

## Contexto

Fechamento da lista de recursos que estavam como "podem esperar", para o motor ficar completo antes da interface e as limitações ficarem todas à vista.

## Decisões

1. **Ligações não lineares sobre estrutura linear** (`NonlinearLinkAnalysis`): a estrutura entra com a rigidez e a massa lineares e a não linearidade fica nas ligações (folga, gancho, mola por pontos, amortecedor, elastoplástica bilinear, pêndulo com atrito). Estática por passos e histórico no tempo por Newmark com Newton em cada passo. As curvas p-y de estacas são a mola por pontos; o motor não embute curvas de norma ou de autor (Matlock, Reese, API): quem fornece os pontos é a camada de fundações.
2. **O pêndulo com atrito é uniaxial e com carga vertical constante.** O isolador biaxial com força normal variável e atrito dependente da velocidade (o do Exemplo 20 do SAP2000) fica para depois.
3. **Sólidos no mesmo modelo** (`SolidElement`): hexaedro de 8 nós com modos incompatíveis e tetraedros de 4 e de 10 nós, três translações por nó. Os nós só de sólidos têm as rotações travadas pelo mesmo mecanismo dos nós de treliça. A ligação de uma barra ou casca a um sólido (que não tem rotação) é feita com corpo rígido sobre os nós vizinhos. Estado plano continua sendo a casca com a flexão travada.
4. **Solver iterativo como opção explícita** (`EquationSolver.Iterative`): gradientes conjugados com precondicionador de Gauss-Seidel simétrico. O padrão continua sendo a fatoração direta, que detecta mecanismos pelo pivô.
5. **Cabo = catenária elástica de Irvine** dentro da análise de grandes deslocamentos, sobre uma barra de treliça do modelo. O peso do cabo age inteiro desde o início. Na análise linear a mesma barra continua sendo treliça.
6. **Fluência e retração pelo módulo efetivo ajustado pela idade**, um intervalo por vez, com φ e ε_cs informados por barra. A redistribuição entre peças de idades ou materiais diferentes sai exata para o método; cascas e sólidos não fluem.
7. **Superfície de influência** por carga unitária em cada nó do tabuleiro, com a grandeza definida por uma função do resultado (em geral um corte). Uma resolução por nó.
8. **Plasticidade distribuída em barras** (`FiberFrameAnalysis`): pórtico plano, elemento em deslocamentos com Gauss-Lobatto, materiais uniaxiais elásticos não lineares (sem descarga). É uma análise à parte, como a de cascas em camadas, e não substitui as rótulas concentradas do `PushoverAnalysis`.
9. **Cascas em camadas** (`LayeredShellAnalysis`): parte do elemento linear e troca a parcela de membrana e flexão pela integral nas camadas. Concreto com fissura rotativa e lei uniaxial por direção principal (sem Poisson), armadura distribuída por direção, aço com von Mises em estado plano de tensões.

## Limites conhecidos

> Lista superada pela ADR 0012, que traz o que foi resolvido depois e os limites atuais.

- **Ligações:** leis sem degradação nem dependência da velocidade no atrito; sem carga estática prévia no histórico (parte do repouso); rigidez efetiva refatorada a cada iteração (lento em modelos grandes).
- **Exemplos 19 e 20 do manual antigo do SAP2000:** sem valores de comparação ("sample only") e com a geometria só nas figuras; não reproduzidos.
- **Sólidos:** só análise linear (estática, modal com massa concentrada); sem temperatura, sem rigidez geométrica, sem grandes deslocamentos; tensões só no centro do elemento; malha só de blocos de seis faces.
- **Solver iterativo:** não detecta mecanismo (só acusa a falta de convergência) e não vale para casos com barras de um só sentido.
- **Cabo:** não aceita cabo vertical; partida difícil quando o cabo está muito frouxo e quase sem peso (começar de uma geometria próxima do equilíbrio).
- **Fluência:** um intervalo com esquema estático constante, partindo do estado elástico; a integração com a construção em etapas (várias idades de carregamento e mudança de esquema) ainda é manual, intervalo a intervalo.
- **Superfície de influência:** custo de uma resolução por nó do tabuleiro; carga distribuída integrada pela média dos nós de cada elemento.
- **Fibras:** só pórtico plano, cargas nos nós e uniformes; carga de colapso converge por cima com a malha; sem descarga, sem grandes deslocamentos, sem cisalhamento.
- **Cascas em camadas:** só quadriláteros, modelo só de cascas, cortante transversal elástico (não capta punção), sem amolecimento à tração nem aderência, sem descarga; tangente numérica (lento).
