# ADR 0041 — Norma plugável e valores de norma como dados com origem

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01

## Decisões

1. **Projeto `Reacao.Codes`**, que depende só do `Reacao.Core` (ADR 0015). Gera `LoadCombination` e casos de carga; quem resolve é o `Reacao.Solver`.
2. **`IDesignCode`** identifica a norma (identificador, designação, edição, situação dos dados). **`IActionRules`** são as regras de ações e combinações: classes, opções de critérios, conferência dos critérios, coeficientes por caso e geração. A interface não presume γ e ψ: cada parcela gerada traz a lista de coeficientes usados, com símbolo, valor e origem. EN 1990 (expressões 6.10a/b) e ASCE 7 (combinações fixas) cabem sem mudar quem consome. O dimensionamento entra depois como novas propriedades opcionais de `IDesignCode`.
3. **`CodeRegistry`**: registro por identificador (`NBR8681:2025`). O identificador traz a edição, de modo que duas edições convivem e o arquivo diz qual foi usada.
4. **Valores em arquivos JSON embutidos**, um por norma e edição (`src/Reacao.Codes/Data`). Cada linha traz a chave, uma descrição curta escrita por nós, o valor, o item e a tabela. Texto de norma não entra.
5. **Situação dos dados** (`conferencia`: `pendente` ou `conferida`). Com dados pendentes, toda geração e o memorial levam o aviso `DADOS_A_CONFERIR`. Um teste trava a situação de cada norma, para que qualquer mudança seja um ato consciente. O campo `fonte` diz o que foi conferido, quando, e o que ficou de fora.
6. **NBR 6120** é só consulta (`Nbr6120`): cargas de uso e pesos específicos em kN e m, com busca por texto. Não lança carga sozinha.

## Situação dos dados nesta entrega

- **NBR 8681:2025** (edição vigente, escolhida pelo João): Tabelas 1 a 7, as notas da Tabela 6 (incêndio, silos e reservatórios) e as expressões de 5.1.3 e 5.1.5, lançadas e conferidas contra o texto.
- **NBR 8681:2003**: não cadastrada. Foi substituída e não há o texto para conferir. Diferenças notadas ao lançar a de 2025: a Tabela 1 juntou classes, as Tabelas 2 e 5 perderam a divisão por tipo de edificação, a Tabela 3 ganhou a protensão e os itens das combinações de serviço mudaram de número.
- **NBR 6120:2019**: norma inteira lançada e conferida, menos o Anexo B (sinalização, informativo). Os números ficam no arquivo de dados: Tabelas 1 a 19, Tabela A.1 (materiais de armazenagem) e os parâmetros dos Anexos C (pontes rolantes) e D (empoçamento). As regras de aplicação ficam em `Nbr6120Rules` e `Nbr6120Annexes`, citando o item: faixas, interpolação, decréscimo com a distância, contagem de pisos da redução, forças de pontes rolantes e inclinação efetiva. As cargas concentradas que a Tabela 10 dá por nota de rodapé entram como observação da linha.
- **Anexo D da NBR 6120, interpretação adotada (confirmada pelo João em 2026-12-02)**: no último termo das equações 1 e 2, a rotação g·L³/(24·E·I) sai em radianos e as inclinações estão em %. O Reação multiplica esse termo por 100. Lido ao pé da letra, o termo pesaria cem vezes menos, contra a segurança. A conversão é conferida com a solução fechada e com o próprio solver.
