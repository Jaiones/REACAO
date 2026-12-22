# ADR 0201 — Flexão da cantoneira simples pela AISC 360-22

- Situação: aceita (decisão do João em 22/12/2026, no card da frente Normas)
- Data: 2026-12-22
- Frente: Normas

## Contexto

A NBR 8800:2024 trata a cantoneira simples à compressão (5.3.5.4) e à tração, mas não traz procedimento para a flexão. Até aqui, uma cantoneira simples com momento fletor voltava da fachada como "não verificada". Em pórticos e em terças de cantoneira isso deixava barras sem verificação nenhuma.

## Decisão

1. A flexão da cantoneira simples segue a ANSI/AISC 360-22, seção F10, nos eixos principais:
   - escoamento (F10.1);
   - flambagem lateral com torção (F10.2), com C_b = 1;
   - flambagem local da aba (F10.3).
2. A resistência de cálculo é M_n/γ_a1, com o γ_a1 = 1,10 da NBR 8800, a mesma ponderação do resto da fachada.
3. A fachada não sabe qual aba fica comprimida. Por isso:
   - o β_w (calculado no catálogo, PR #581) entra com o sinal desfavorável;
   - a flambagem local usa a aba maior e o módulo elástico mínimo.
4. A interação com a força axial é a de 5.5.1.2 da NBR, com os momentos nos eixos principais.
5. A trilha e a nota CANTONEIRA_FLEXAO_AISC deixam claro que este é um complemento fora da NBR.

## Consequências

- A cantoneira simples com momento passa a ter verificação. O resultado fica a favor da segurança quando o sinal real de β_w ou a aba comprimida seriam mais favoráveis.
- Se a ABNT passar a tratar o caso, esta ADR é substituída.
