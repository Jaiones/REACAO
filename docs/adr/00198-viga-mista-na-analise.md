# ADR 00198 — Viga mista com a inércia efetiva na análise

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-22
- Frente: motor, com Normas

## Contexto

A verificação da viga mista (NBR 8800:2024, Anexo L) já vinha do critério da barra (`composite.*`), mas a análise usava só a inércia do perfil de aço. No prédio de aço de 5 pavimentos com laje mista da frente de testes, a laje do modelo (faixas e capa) era mais rígida que a secundária e levava a carga para as vigas dos pilares. A viga 156 (9 m, rotulada, 3 kN/m²) ficou com M = 29 kN·m, contra 81 pela área de influência. O resultado ficava contra a segurança na flexão da secundária.

## Decisões

1. **Rigidez da seção mista na análise.** No `AnalysisRunner.Prepare`, a barra com critério `composite.*` que a fachada de aço verifica como viga mista (I ou H de catálogo em pé, aço do catálogo, critério válido) recebe o fator de rigidez à flexão no eixo forte `I_ef/I_a`. O fator multiplica o que já houver em `Modifiers.BendingY`.
2. **I_ef de curta duração.** É o mesmo `I_ef` da verificação (L.5.2.2.1, conectores parciais), com α_E = E/E_c. A conta mora na frente de Normas (`SteelMemberDesigner.CompositeBendingFactor`), e o Motor só a aplica. O `I_ef` de longa duração (α_E triplicado) continua só na flecha. Usar o de curta duração na análise dá mais carga à viga, a favor da segurança na flexão da secundária.
3. **O modelo do usuário não muda.** O fator só existe no modelo de cálculo, e o cálculo avisa as barras com a nota `VIGA_MISTA_RIGIDEZ`.

## Consequências

- Na viga 156, M passa de 29 para 49 kN·m e o V junto à principal de 99 para 75 kN. A sobra vem da capa contínua, que segura o giro da rótula da secundária; isso fica em aberto (`docs/limitacoes.md`).
- Momento negativo sobre apoio contínuo continua com a mesma rigidez da seção mista (sem fissuração da laje tracionada).
- Viga mista que a fachada não verifica (perfil deitado, tubo, perfil composto) continua com a rigidez do perfil.
