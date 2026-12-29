# ADR 0005 — Seção variável, barras de um só sentido, P-Delta, flambagem e modal no núcleo

- **Situação:** proposta (pedido do João em 30/11/2026); código aguarda revisão no pull request
- **Data:** 30/11/2026
- **Altera o roteiro:** P-Delta estava na v0.4 e flambagem e modal na v0.7. Os motores entram agora na v0.1; a interface, as combinações e as verificações de norma que os usam continuam nas versões de origem.

## Contexto

Ao reproduzir os exemplos de verificação do SAP2000, ficaram de fora os que pediam recursos que o Reação não tinha. O João pediu que esses recursos fossem implementados com base nos livros do acervo e validados com os próprios exemplos.

## Decisão

| Recurso | Como foi feito | Fonte | Validação |
| --- | --- | --- | --- |
| Seção variável | Segunda seção na extremidade final da barra. Área, J e áreas de cisalhamento lineares; inércia com expoente 1, 2 ou 3. A rigidez sai da flexibilidade da barra em balanço, integrada numericamente (Princípio das Forças Virtuais) e invertida; o engastamento perfeito usa o mesmo método das barras prismáticas | Martha, cap. 4 (PFV); Hibbeler, cap. 13 (membros não prismáticos) | SAP2000 1-006 |
| Barra só de tração ou só de compressão | Propriedade da barra. A análise repete o cálculo linear desligando as barras com alongamento de sinal proibido e religando as que voltariam a trabalhar, até o conjunto ativo não mudar (limite de 50 tentativas) | Sem livro do acervo; procedimento descrito no enunciado do exemplo | SAP2000 1-012 |
| Temperatura variando ao longo do eixo | Valor opcional na extremidade final; a deformação livre entra no engastamento perfeito com a variação linear | Mesmo tratamento da temperatura uniforme (deformação inicial) | SAP2000 1-002, caso 2 |
| P-Delta | `PDeltaAnalysis`: rigidez geométrica cúbica somada à rigidez de cada barra antes das ligações, com o esforço normal atualizado até estabilizar. Os esforços ao longo da barra incluem o termo N·δ | Cook, Malkus e Plesha, 3ª ed., seções 14.1 e 14.2 (eq. 14.2-9) | SAP2000 1-016; viga-coluna de Timoshenko e Gere |
| Flambagem linear | `BucklingAnalysis`: (K + λ·Kg)·φ = 0 com Kg dos esforços da análise linear | Cook, 3ª ed., seção 14.5 | SAP2000 1-019; exemplo do Cook (p. 443–444); NBR 8800, Tabela E.1 |
| Análise modal | `ModalAnalysis`: K·φ = ω²·M·φ, massa consistente (padrão) ou concentrada, massas nos nós, rigidez opcional de um caso P-Delta | Logan, 4ª ed., seções 16.2, 16.4 e 16.6; Cook, 3ª ed., seções 13.3 e 13.5 | SAP2000 1-014, 1-017 e 1-021; Logan 16.3, 16.5 e 16.6 |
| Barras com liberações | Rigidez geométrica e massa condensadas com a mesma matriz de recuperação das ligações (Rᵀ·X·R) | Cook, 3ª ed., seção 13.7 (condensação de Guyan) | Treliças do 1-012 e casos da Tabela E.1 |
| Autovalores | Redução à forma padrão por Cholesky da rigidez (B·φ = μ·K·φ, que aceita massa singular), tridiagonalização de Householder e iteração QL | Wilkinson e Reinsch (EISPACK, tred2 e tql2) | Todos os exemplos acima |

### Regras que valem para todos os módulos

- Resultado de análise não linear (barras de um só sentido, P-Delta) não pode ser somado. O caso de carga precisa conter a combinação já ponderada. A interface de combinações (v0.2) precisa montar o caso combinado antes de chamar essas análises.
- A conferência de equilíbrio do P-Delta inclui o momento de 2ª ordem das cargas; a força resultante é conferida como na análise linear.
- A massa específica do material é dado separado do peso específico: o núcleo não converte unidades nem presume a gravidade.

## Limites conhecidos

- **P-Delta não é grandes deslocamentos:** a geometria não é atualizada. Para isso existe a análise corrotacional (ADR 0006).
- **Engastamento perfeito no P-Delta:** as cargas ao longo da barra usam o engastamento de 1ª ordem. O erro some com a discretização (0,4% com duas barras no Exemplo 1-016; nulo com 32).
- **P-Delta com barras de um só sentido:** resolvido depois (ADR 0006).
- **Flambagem:** desde 29/12/2026 cobre também a torção, a flexo-torção e a flambagem lateral das barras (momentos, cortantes, torção, N·r0² e empenamento condensado no trecho de barras alinhadas, sem 7º grau de liberdade nos nós). Sem βx nem centro de torção fora do centroide. Não substitui a verificação da NBR 8800.
- **Seção variável:** não combina com base elástica (erro de modelo). A massa usa a média das áreas das extremidades.
- **Modal:** fatores de participação e massa modal efetiva entraram depois, com o espectro de resposta (ADR 0006).
- **Autovalores densos:** todos os modos são calculados e os primeiros são devolvidos. Serve para os modelos atuais (300 graus de liberdade em menos de 1 s); com o solver esparso entra a iteração por subespaço ou Lanczos.

## Consequências

- O roteiro da v0.4 passa a usar o P-Delta existente (falta o γz e a classificação de deslocabilidade). O da v0.7 passa a usar a análise modal existente (faltam espectro, histórico no tempo e cascas).
- O Cook saiu da lista de "ainda não consultado": os capítulos 13 e 14 foram lidos pelas imagens das páginas.
