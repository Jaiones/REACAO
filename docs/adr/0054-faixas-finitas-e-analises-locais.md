# ADR 0054 — Faixas finitas e análises locais no dimensionamento

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: normas (v0.4, PR #161, continuação do #133)

## Contexto

Quatro verificações ficaram de fora da ADR 0052 porque as normas pedem "análise", não uma expressão fechada:

- a força de flambagem distorcional da NBR 14762 (9.7.3 e C.2: análise de estabilidade elástica);
- a barra composta fora de 5.3.6.2 na NBR 8800 (5.3.6.4: análise de estabilidade ou procedimento aceito);
- as tensões de empenamento de seção aberta com torção (5.5.2.3: Teoria da Elasticidade);
- as ligações mistas de vigas semicontínuas (Anexo O), que dependem de componentes.

## Decisão

1. **Faixas finitas (`Reacao.Codes.Stability.FiniteStrip`).**
   - Implementação própria do método clássico (Cheung, 1976) com a formulação usual de Schafer e Ádány (CUFSM): membrana linear e flexão cúbica na transversal, seno ou cosseno na longitudinal, uma meia onda, extremidades simplesmente apoiadas e compressão uniforme.
   - As matrizes são integradas por Gauss. O problema K·d = λ·K_g·d é resolvido por Cholesky e Jacobi.
   - A curva de assinatura dá o primeiro mínimo (local) e o segundo (distorcional), refinados por seção áurea. N_dist = σ_dist·A.
   - Fica em `Reacao.Codes`, e não no solver, porque é uma análise da seção e não da estrutura, e o `Reacao.Codes` só depende do núcleo.
   - Conferências:
     - placa apoiada (k = 4), exata a 0,01 %;
     - Euler de tubo, a 0,3 %;
     - k_ℓ da Tabela 9 da NBR 14762 num U enrijecido, a 0,5 %.
2. **Barra composta por análise:** coluna com deformação por cisalhamento das presilhas ou do treliçado (Timoshenko e Gere, 1961, seção 2.18), N_e = N_e0/(1 + N_e0·γ1). É o "procedimento aceito pela comunidade técnico-científica" de 5.3.6.4. O resultado entra em `Nbr8800Compression.ResistanceFromNe`.
3. **Torção não uniforme (`WarpingTorsion`):** equação de Vlasov com as soluções fechadas do AISC Design Guide 9 para perfil I duplamente simétrico. São quatro casos: torção distribuída ou concentrada no meio do vão, com empenamento livre ou impedido nos apoios. Saem σ_w, τ_t e τ_w para a verificação por tensões de 5.5.2.3. As soluções são conferidas pela própria equação diferencial nos testes.
4. **Ligações mistas (`Nbr8800CompositeConnection`):**
   - Anexo O completo: armadura, conectores na região negativa, ligação da mesa inferior (chapa de extremidade ou cantoneira parafusada), rigidez inicial, momento resistente e capacidade de rotação.
   - A rotação necessária vem das Tabelas O.1 a O.3, com interpolação linear.
   - F_b,Rd do parafuso é dado de entrada (vem das ligações, 6.3.3). A frente de ligações pode substituí-lo pelo cálculo dela.

## Consequências

- **N_dist e k_ℓ:** deixam de ser dados de entrada obrigatórios. O usuário ainda pode informá-los (por exemplo, de outro programa).
- **Faixas finitas:** a classe cobre compressão uniforme. Flexão (gradiente de tensão) é extensão direta: basta a tensão variar na seção. Entra quando vier a flexão da NBR 14762.
- **Custo:** a curva de assinatura com 40 a 60 pontos e o refinamento custa alguns segundos por seção. A interface deve calcular em segundo plano.
