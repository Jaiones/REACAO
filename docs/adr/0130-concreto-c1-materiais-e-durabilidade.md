# ADR 0130 — Concreto (C1): durabilidade, ponderação e diagrama de cálculo da NBR 6118

- **Situação:** proposta (aguarda a revisão do João)
- **Data:** 2026-12-19
- **Frente:** Concreto (faixa 0130–0149)

## Contexto

A frente de concreto foi aberta em 19/12/2026 (roadmap das versões, etapa C1). O material concreto já existe no catálogo (`Reacao.Catalogs.Materials.Concrete`, módulos e tração pela NBR 6118:2023) e as seções brutas também (ADR 0060). Faltavam os critérios de durabilidade e os parâmetros de cálculo que as etapas C2 (vigas) e C3 (pilares) vão usar. A primeira versão (PR #195) saiu sem o texto da norma; a conferência veio na C1, parte 2.

## Decisão

1. **Pasta nova `src/Reacao.Codes/Concrete/`**, sem referência ao `Reacao.Catalogs`: o `Reacao.Codes` continua dependendo só do `Reacao.Core` (ADR 0041). Quem chama passa fck e fyk; o catálogo fica com as propriedades do material.
2. **Dados com origem** em `Data/nbr6118-2023.json` (ADR 0041): Tabela 6.1 (agressividade), Tabela 7.1 (classe mínima e água/cimento), Tabela 7.2 (cobrimento nominal, já com Δc = 10 mm) e Tabela 12.1 (γc e γs). `Nbr6118` lê o arquivo; o controle rigoroso (item 7.4.7.4) tira 5 mm e o cobrimento nunca fica abaixo do diâmetro da barra ou do feixe (7.4.7.5).
3. **`ConcreteDesignParameters`**: fcd, εc2, εcu, n, ηc, λ, αc, a tensão do diagrama parábola-retângulo (pico 0,85·ηc·fcd, item 8.2.10.1) e a do retângulo equivalente (αc·ηc·fcd, ou 0,9 disso quando a largura diminui para a borda comprimida, item 17.2.2 e). Em 2023 o αc continua o de 2014 (0,85 até C50; 0,85·[1 − (fck − 50)/200] acima) e o ηc entra multiplicando.
4. **Dados `conferida`** contra o texto da NBR 6118:2023 em 19/12/2026 (Tabelas 6.1, 7.1, 7.2, 12.1 e 13.3; itens 7.4.7.4 a 7.4.7.6, 8.2.10.1 e 17.2.2). Um teste trava essa situação.
5. **Controle rigoroso (Δc = 5 mm):** em 2023 o item 7.4.7.4 o restringe às estruturas projetadas pela NBR 9062. O campo do critério avisa isso; o cálculo não bloqueia.
6. **Campos de concreto nos critérios por tipo de barra** (`ConcreteCriteriaFields`, contrato do 4.2b): agressividade, cobrimento, controle rigoroso, comprimento equivalente (pilar) e flechas da Tabela 13.3 (viga, L/250 total). Ficam nas `options` do critério e da barra (formato 14, ADR 0058), com números em cultura invariante; `ConcreteCriteria` lê o critério efetivo da barra e recusa valor inválido citando a chave. Mostrar na tela é da Interface.

## Não lançado nesta etapa

- A redução de até 5 mm do cobrimento quando o concreto tem classe acima da mínima (texto após a Tabela 7.2, novo em 2023).
- O cobrimento mínimo de 45 mm no pilar junto à fundação (nota d da Tabela 7.2) e o de 15 mm nas faces revestidas (nota b).

## Consequências

- C2 e C3 já têm de onde tirar fcd, fyd, o diagrama e o cobrimento.
