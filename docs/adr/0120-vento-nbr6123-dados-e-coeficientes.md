# ADR 0120 — Vento: dados da NBR 6123 e coeficientes de paredes e pressão interna

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-19
- Frente: Vento (faixa 0120–0129). Roteiro: 5.1a e 5.1b.

## Decisões

1. **Mesmo molde da ADR 0041.** Valores em `src/Reacao.Codes/Data/nbr6123-<edição>.json`, cada bloco com item e tabela; regras em `Nbr/Nbr6123.cs` (V0, S1, S2, S3, Vk, q) e `Nbr/Nbr6123Coefficients.cs` (Cpe das paredes, Cpi). Unidades: m, m/s e kN/m² (q = 0,613·Vk² sai em N/m² e é dividido por 1000).
2. **Edição padrão: NBR 6123:2023** (decisão do João em 2026-12-19), em `nbr6123-2023.json` e `Nbr6123.Edition2023`. A de 1988 com a Errata 1 de 2013 fica como alternativa (`Edition1988`). O identificador traz a edição, então as duas convivem.
3. **Situação dos dados.** A de 2023 foi lançada e conferida contra o texto (situação `conferida`) no que está cadastrado: limites do mapa (Figura 1), S1 (5.2), S2 (Tabelas 1 e 2, conferidas pela Tabela 3), S3 (Tabela 4), q (4.2), paredes (Tabela 6 com as Notas 2 e 3) e Cpi pelo método simplificado (6.3.2.1 e 6.3.2.2). A de 1988 foi lançada pela literatura de ensino (Blessmann; Pitta), sem o texto, e fica `pendente`. Um teste trava as duas situações.
   Diferenças notadas entre as edições no que foi lançado: o S3 mudou de grupos e valores (2023: 1,11; 1,06; 1,00; 0,95; 0,83, com residências no grupo 3); as tabelas foram renumeradas (S2 nas Tabelas 1 a 3, S3 na 4, paredes na 6); o S2 da categoria V é constante até 10 m; Cpi ganhou a tabela de abertura dominante em zona de alta sucção e o caso de edificação estanque. Os parâmetros de S2, S1 e a Tabela de paredes não mudaram.
4. **V0 não tem lista por cidade.** O mapa de isopletas é lido pelo projetista; o Reação só recusa V0 fora de 30 a 50 m/s. Uma lista de cidades seria leitura nossa do mapa, não dado da norma.
5. **S2 limitado à altura gradiente**: acima de z_g a função recusa em vez de extrapolar. Abaixo de 5 m (10 m na categoria V, na de 2023) usa o valor dessa altura, como a Tabela 3.
6. **S1 em talude e morro** só no topo (ponto B), com as interpolações em θ entre 3° e 6° e entre 17° e 45°. Pontos intermediários entre A, B e C ficam para quem chama.
7. **Paredes (Tabela 6 da de 2023)** com interpolação linear entre a/b = 3/2 e 2 (Nota 2) e as zonas A3 e B3 da Nota 3. Fora de h/b ≤ 6 ou a/b ≤ 4 a função recusa.
8. **Cpi devolve uma lista**: quando a norma pede o mais nocivo entre dois valores, o gerador de casos (5.1c) cria um caso para cada.
9. **Telhados (Tabelas 7 a 12 da de 2023)**: Ce por zona com chave `α:zona` e Cpe médio pela legenda da figura (hachurado, tracejado, listrado, pontilhado). Entre linhas de inclinação θ a função interpola linearmente, como se faz com as demais tabelas da norma; fora da faixa de θ da tabela, recusa. As zonas I e J a 0° seguem as Notas das Tabelas 7 e 8. Os Cpe médios da Tabela 9 vêm em figura e não foram lançados.
10. **Vedações**: `S3Cladding` aplica 0,92·S3 (Nota da Tabela 4 da de 2023).
11. **Casos de vento sobre os panos (5.1c)** em `Codes/Wind/WindCaseGenerator`: lê os dados do formato 15 (`StructuralModel.Wind`, ADR 0059) ou parâmetros diretos e devolve um caso por direção e por Cpi, com natureza vento e `WindOrigin` preenchido; não mexe no modelo. Vale para planta retangular alinhada a X e Y, paredes verticais e telhado plano ou de duas águas com cumeeira paralela ao lado maior (Tabelas 6 e 7); outra cumeeira gera aviso e deixa o telhado sem vento. Só direções múltiplas de 90°. Cada pano recebe q·(Ce − Cpi) uniforme na normal, pela zona onde fica o seu centro; um q só, com S2 no topo (a favor da segurança).
12. **Vento dinâmico (5.1f, Seção 9)** em `Codes/Wind/DynamicWind`: velocidade de projeto (9.2), campo de aplicação (9.1), Tabelas 31 e 32, modelo contínuo (9.3.2), modelo discreto (9.4.3) com a forma modal que a análise modal devolve, combinação pela raiz da soma dos quadrados (9.4.4) e transversal Y = X/3 (9.5). O `Reacao.Codes` não depende do solver: quem chama passa, para cada coordenada, z, área, massa, Ca e a amplitude do modo. O fator dinâmico ξ (Figuras 20 a 24) e o C2 (Figura 25) foram digitalizados como tabelas de pontos (V̄p/(fL) de 0,01 a 0,15 a cada 0,005, L = 1 800 m), com interpolação linear em V̄p/(fL), em h e em ζ, que o 9.4.3 admite (`DynamicFactor`, `SecondModeCorrection`). Só entram as curvas de ℓ1/h = 0, o maior ξ de cada altura, a favor da segurança; o ξ reduzido de ℓ1/h > 0 ainda pode ser passado direto. Fora dos gráficos o método recusa.
13. **Anexos A e B (2023)**: `S2ForInterval` dá o S2 para qualquer intervalo de 3 s a 1 h pela fórmula de A.1 com os parâmetros da Tabela A.1, interpolados linearmente entre as colunas; a Tabela A.2 fica só para conferência nos testes (difere da fórmula em até 0,01 perto da altura gradiente). `IntervalFor` resolve t = 7,5·Lt/Vt(h) (A.2) por aproximações sucessivas. `S3Probabilistic` usa a fórmula do Anexo B e nunca devolve menos que o S3 do grupo (Tabela 4), como o anexo exige. O gerador de casos ainda usa as classes A, B e C; ligar o intervalo do Anexo A a ele fica para depois.

## Fica para depois

- Conferir a de 1988 contra o texto, se ela continuar como alternativa.
- Mudança de rugosidade (5.5), coberturas isoladas (Seção 7) e Cpe médios da Tabela 9.
- Curvas de ℓ1/h > 0 das Figuras 20 a 24 e o desprendimento de vórtices (Seção 10); S2 por faixa de altura e divisão do pano nas zonas de Ce no gerador; telhado de uma água e múltiplos no gerador.
