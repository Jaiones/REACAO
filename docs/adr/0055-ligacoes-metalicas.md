# ADR 0055 — Ligações metálicas no Reacao.Codes

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-08
- Frente: normas (v0.4, PR #161, continuação do #133), em diálogo com a frente de ligações (v0.8)

## Contexto

O roteiro deixa as ligações para a v0.8, que inclui montar a ligação completa e devolver a rigidez ao modelo. As verificações em si, porém, são expressões normativas como as das barras. São elas: a Seção 6 da NBR 8800:2024 e a Seção 10 da NBR 14762:2010. Sem essas verificações, nenhuma ligação pode ser conferida, mesmo à mão pelo usuário. O João pediu que entrassem no PR #133; como ele foi mesclado antes, seguem no #161.

## Decisão

1. **Verificação por componente, não ligação montada.**
   - O Reacao.Codes passa a ter três classes: `Nbr8800Connections` (6.1.2 a 6.6), `Nbr8800ColumnBase` (6.7) e `Nbr14762Connections` (Seção 10).
   - Cada método recebe a geometria e os esforços de um componente e devolve a força resistente com a trilha (ADR 0019), citando o item.
   - A distribuição dos esforços entre parafusos e soldas fica com quem chama. O mesmo vale para a escolha das linhas de rasgamento e para a montagem de uma ligação viga-pilar. Tudo isso é trabalho da frente de ligações (v0.8), que vai usar estas classes.

2. **Grupo de soldas excêntrico pelo centro instantâneo (6.2.5.2-b).**
   - A norma dá as leis de força e deformação de cada elemento, mas não diz como achar o centro.
   - Os trechos de filete são divididos em elementos (40 por trecho). O centro instantâneo sai de Newton em duas variáveis, com jacobiano numérico e busca linear, a partir da estimativa elástica r₀ = J/(L·e). O equilíbrio usado é ΣF_x = 0 e ΣF_y = P. P vem do equilíbrio de momentos.
   - A carga é paralela a y; outra direção pede girar o grupo antes.
   - A conferência é por limites:
     - com excentricidade pequena, P tende ao filete com θ ≈ 0;
     - com excentricidade grande, P·e tende ao momento com o centro no centroide.
   - Falta comparar com tabelas publicadas (limitações).

3. **Bases de pilares pelo método de 6.7.**
   - Os casos C1 a C3 (compressão) e T1 a T3 (tração) são escolhidos pela excentricidade e pelos limites de 6.7.2.2.
   - A força axial é positiva na compressão e negativa na tração, só nesta função. O momento é o do eixo de maior inércia.
   - A_2/A_1 e as dimensões a_1, a_2 e a (Tabela 18 e Figura 21) são dados de entrada.
   - A placa de cisalhamento (6.7.2.4) e as arruelas soldadas (6.7.2.5) são funções à parte, usadas quando V_Sd passa do atrito.

4. **Tabelas como dados, não como texto.** As Tabelas 10, 11, 14, 16, 17, 19 e A.3 entram como números no código. A Tabela 15 da NBR 14762 entra como regra. Nenhum texto da norma é copiado.

5. **Limites das normas viram recusa.**
   - Na NBR 14762, a parte mais fina acima de 4,75 mm é recusada e manda para a NBR 8800.
   - O parafuso auto-atarraxante fora de 2,00 a 6,35 mm é recusado, e a interação de 10.5.4 é recusada fora dos seus limites.
   - Na NBR 8800, recusam-se o enchimento acima de 19 mm sem as alternativas de 6.5.7.2, β < 0 no efeito alavanca e a base tipo 2 nos casos C3 e T3.

## Consequências

- O usuário consegue conferir qualquer componente de ligação usual, com a trilha citando o item.
- A frente de ligações (v0.8) monta as ligações sobre estas funções, sem refazer as expressões.
- As limitações estão em `docs/limitacoes.md` (linha "Ligações metálicas"). São elas:
  - o centro instantâneo foi validado só por limites;
  - γ_w das combinações excepcionais não está incluído;
  - a Tabela 18 não está no programa;
  - as ligações de tubos (NBR 16239) não estão incluídas.
