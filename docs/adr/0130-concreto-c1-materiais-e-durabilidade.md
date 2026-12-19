# ADR 0130 — Concreto (C1): durabilidade, ponderação e diagrama de cálculo da NBR 6118

- **Situação:** proposta (aguarda a revisão do João)
- **Data:** 2026-12-19
- **Frente:** Concreto (faixa 0130–0149)

## Contexto

A frente de concreto foi aberta em 19/12/2026 (roadmap das versões, etapa C1). O material concreto já existe no catálogo (`Reacao.Catalogs.Materials.Concrete`, módulos e tração pela NBR 6118:2023) e as seções brutas também (ADR 0060). Faltavam os critérios de durabilidade e os parâmetros de cálculo que as etapas C2 (vigas) e C3 (pilares) vão usar. A NBR 6118 ainda não estava na pasta de normas.

## Decisão

1. **Pasta nova `src/Reacao.Codes/Concrete/`**, sem referência ao `Reacao.Catalogs`: o `Reacao.Codes` continua dependendo só do `Reacao.Core` (ADR 0041). Quem chama passa fck e fyk; o catálogo fica com as propriedades do material.
2. **Dados com origem** em `Data/nbr6118-2023.json` (ADR 0041): Tabela 6.1 (agressividade), Tabela 7.1 (classe mínima e água/cimento), Tabela 7.2 (cobrimento nominal, já com Δc = 10 mm) e Tabela 12.1 (γc e γs). `Nbr6118` lê o arquivo; o controle rigoroso (item 7.4.7.4) tira 5 mm e o cobrimento nunca fica abaixo do diâmetro da barra ou do feixe (7.4.7.5).
3. **`ConcreteDesignParameters`**: fcd, εc2, εcu, n, ηc, λ, αc e a tensão do diagrama parábola-retângulo. Adota o ηc da edição de 2023 (1 até C40, (40/fck)^(1/3) acima) no pico do diagrama (item 8.2.10.1) e no retângulo equivalente, com αc = 0,85·ηc (item 17.2.2).
4. **Dados `pendente`** até o João conferir contra o texto de 2023. Um teste trava essa situação. Quem usar estes valores em verificação deve levar o aviso `DADOS_A_CONFERIR`.
5. Nada é ligado na tela, nos critérios do modelo nem no `.reacao` nesta etapa: os campos de concreto nos critérios por tipo de barra esperam o 4.2a/4.2b (formato 13).

## A conferir no texto da NBR 6118:2023

- O retângulo equivalente: se a edição de 2023 manteve λ = 0,8 − (fck − 50)/400 acima de C50 e se αc passou a 0,85·ηc para todas as classes, no lugar do 0,85·[1 − (fck − 50)/200] de 2014. O ηc foi tirado de resumos publicados das mudanças de 2023, não do texto.
- As Tabelas 6.1, 7.1, 7.2 e 12.1 foram lançadas pela edição de 2014; os resumos de 2023 não relatam mudança nelas. A nota da Tabela 7.2 sobre faces superiores com revestimento seco (cobrimento menor) não foi lançada.

## Consequências

- C2 e C3 já têm de onde tirar fcd, fyd, o diagrama e o cobrimento.
- Quando a norma chegar à pasta, a conferência é trocar `pendente` por `conferida` no JSON e no teste, depois de bater os valores.
