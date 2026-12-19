# ADR 0120 — Vento: dados da NBR 6123 e coeficientes de paredes e pressão interna

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: Vento (faixa 0120–0129). Roteiro: 5.1a e 5.1b.

## Decisões

1. **Mesmo molde da ADR 0041.** Valores em `src/Reacao.Codes/Data/nbr6123-1988.json`, cada bloco com item e tabela; regras em `Nbr/Nbr6123.cs` (V0, S1, S2, S3, Vk, q) e `Nbr/Nbr6123Coefficients.cs` (Cpe das paredes, Cpi). Unidades: m, m/s e kN/m² (q = 0,613·Vk² sai em N/m² e é dividido por 1000).
2. **Edição: pendente de decisão do João.** Existe a NBR 6123:2023, que alguns programas (o CYPE, por exemplo) já adotam. Este PR lança a de 1988 com a Errata 1 de 2013 porque é a que a literatura de ensino usada cobre. O identificador traz a edição (`NBR6123:1988`), então a de 2023 entra como outro arquivo de dados (`nbr6123-2023.json`) sem mexer neste, e o João escolhe qual adotar como padrão.
3. **Dados pendentes.** A norma não estava na pasta Normas quando a frente começou. Os números foram lançados pela literatura de ensino (Blessmann; Pitta) e conferidos entre si, mas a situação é `pendente` e um teste trava isso. Quem gerar caso de vento (5.1c) leva o aviso `DADOS_A_CONFERIR` até a conferência contra o texto.
4. **V0 não tem lista por cidade.** O mapa de isopletas é lido pelo projetista; o Reação só recusa V0 fora de 30 a 50 m/s. Uma lista de cidades seria leitura nossa do mapa, não dado da norma.
5. **S2 limitado à altura gradiente**: acima de z_g a função recusa em vez de extrapolar.
6. **S1 em talude e morro** só no topo (ponto B), com as interpolações em θ entre 3° e 6° e entre 17° e 45°. Pontos intermediários entre A, B e C ficam para quem chama.
7. **Tabela 4 (paredes)** com interpolação linear entre a/b = 3/2 e 2. Fora de h/b ≤ 6 ou a/b ≤ 4 a função recusa.
8. **Cpi devolve uma lista**: quando a norma pede o mais nocivo entre dois valores, o gerador de casos (5.1c) cria um caso para cada.

## Fica para depois

- Decidir a edição a adotar (1988 ou 2023) e, se for a de 2023, cadastrar e conferir os dados dela.

- Telhados (Tabela 5 em diante), coberturas isoladas e Ce em pórticos de galpão.
- Conferir item, tabela e valor de tudo contra a norma, e então passar a `conferida`.
- Geração dos casos sobre os panos (5.1c) e vento dinâmico (5.1f).
