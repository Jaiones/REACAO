# ADR 0042 — Geração das combinações da NBR 8681:2025

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01

## Decisões

1. **Ação** = um caso sozinho ou um grupo de cargas (ADR 0040). Permanentes entram sempre; variáveis entram ou não.
2. **Últimas normais** (5.1.3.1): para cada subconjunto das variáveis de ocorrência normal e para cada ação principal do subconjunto, Σγg·G + γq·Q1 + Σγq·ψ0·Qj. O subconjunto vazio dá a combinação só de permanentes.
3. **Todos os subconjuntos** são gerados por padrão: é assim que a variável de efeito favorável fica de fora (peso mais vento de sucção, sem sobrecarga). Com n ações variáveis são n·2ⁿ⁻¹ combinações por variante de permanentes; há um limite configurável (padrão 2000) e, acima de 16 ações independentes, a geração pede grupos.
4. **Permanentes favoráveis**: duas variantes, todas desfavoráveis ou todas favoráveis. Não se gera cada permanente favorável em separado (seriam 2ᵖ variantes); fica como limitação.
5. **Especiais ou de construção** (5.1.3.2): a ação de ocorrência especial é a principal; coluna "especial ou de construção" das tabelas; secundárias com ψ0 (opção para ψ2).
6. **Excepcionais** (5.1.3.3): natureza excepcional ou sismo; ação excepcional com 1,0; secundárias com ψ2 por padrão, com a hipótese registrada como observação (opção para ψ0).
7. **Serviço** (5.1.5.2 a 5.1.5.4): quase permanente ΣG + Σψ2·Q; frequente ΣG + ψ1·Q1 + Σψ2·Qj; rara ΣG + Q1 + Σψ1·Qj.
8. **Coeficiente zero tira o caso** da combinação, e combinações iguais são eliminadas (ψ2 do vento é zero).
9. **Sem classe informada, vale a mais desfavorável**, com observação: permanente sem classe usa 1,50; uso sem classe usa os ψ de depósito.
10. **Ações agrupadas** (Tabelas 2 e 5) por opção. Variáveis conjuntas exigem permanentes agrupadas (nota da Tabela 5). Protensão, recalque e retração (Tabela 3) continuam à parte, e a temperatura fica com o coeficiente da Tabela 4, como a nota permite.
11. As combinações são nomeadas por família e número (`ELU-N 1`) e levam a expressão em texto.

## Limites

- Casos de análise não linear continuam valendo a regra da ADR 0010: resolver a combinação como caso único (`LoadCase.FromCombination`).
- A verificação de fadiga é das normas de cada material (5.1.8). Os fatores ψ1,fad e o número de ciclos da Tabela 7 ficam disponíveis como dados (`Nbr8681.FatigueFactors`, `FatigueFactorFor`), sem família de combinações própria.
- A perda de equilíbrio como corpo rígido (5.1.7) não gera combinações próprias. As combinações com permanentes favoráveis e os subconjuntos sem a variável estabilizante cobrem o caso em que todas as permanentes estabilizam. Separar permanentes estabilizantes de não estabilizantes e usar γqs = 1,0 para a variável estabilizante obrigatória fica com o usuário.

## Acréscimos (dezembro de 2026)

12. **Incêndio** (Tabela 6, nota c): o caso excepcional recebe a classe `incendio` em `LoadCase.GammaClass` (`IActionRules.ExceptionalClasses`). Com a opção `reducao-psi2-incendio = sim` e ψ2 nas excepcionais, as variáveis que acompanham o fogo entram com 0,7·ψ2. O fator vai como coeficiente próprio da parcela, com a origem. O padrão é `nao`, porque a norma permite a redução mas não a impõe.
13. **Silos e reservatórios** (Tabela 6, nota d): classe de ψ `silo-reservatorio`, com ψ0 = ψ1 = ψ2 = 1,0.
14. **Permanentes favoráveis por ação** (opção `permanentes-favoraveis = por-acao`): cada ação permanente (caso ou grupo de casos que atuam juntos) entra favorável ou desfavorável de forma independente, em todos os subconjuntos. Isso cobre a perda de equilíbrio de 5.1.7, com γgs nas estabilizantes e γgn nas demais, e a sucção de vento em coberturas leves. Até 10 ações permanentes independentes; acima disso, a geração pede grupos. O padrão continua `sim` (em bloco), para não multiplicar as combinações de quem não precisa.

