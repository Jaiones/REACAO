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

- **NBR 8681:2025** (edição vigente, escolhida pelo João): Tabelas 1 a 6 e expressões de 5.1.3 e 5.1.5 lançadas e conferidas contra o texto. Fora: Tabela 7 (fadiga), redução de ψ2 em incêndio e fatores 1,0 de silos e reservatórios.
- **NBR 8681:2003**: não cadastrada. Foi substituída e não há o texto para conferir. Diferenças notadas ao lançar a de 2025: a Tabela 1 juntou classes, as Tabelas 2 e 5 perderam a divisão por tipo de edificação, a Tabela 3 ganhou a protensão e os itens das combinações de serviço mudaram de número.
- **NBR 6120:2019**: Tabela 1 (64 pesos específicos), Tabelas 2 a 9 (192 componentes construtivos: alvenarias, divisórias, revestimentos, telhas, telhados, enchimentos, forros e tubos) e Tabela 10 (190 cargas de uso) lançadas e conferidas. Cada carga de uso traz a carga concentrada quando a tabela dá número, uma observação curta com a condição de aplicação e se a redução de cargas é permitida. Os componentes trazem a unidade em cada linha (kN/m², kN/m³ ou kN/m). Fora: Tabelas 11 a 19 e a redução de cargas (6.12).
