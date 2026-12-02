# ADR 0045 — Perfis de critérios em três níveis e dados do memorial

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01

## Decisões

1. **Três níveis** (`ProjectCriteria.Level`):
   - **Básico**: norma, tipo de edificação, material da estrutura e uso predominante. O resto é o padrão da norma.
   - **Avançado**: classe de γ e ψ por caso e opções de geração (agrupadas, famílias, favoráveis, subconjuntos, ψ0 efetivo, imperfeições, limite). Os coeficientes continuam os da norma.
   - **Especialista**: troca o valor de qualquer coeficiente, por chave (`gamma:pp-metalica:normal:desfavoravel`, `psi0:vento`), com justificativa.
2. **O nível é conferido pela norma**, não só pela tela: opção ou coeficiente fora do nível é erro e nada é gerado. Um arquivo editado à mão não burla o perfil.
3. **Desvio da norma** (`CriteriaIssueKind.Deviation`) não impede o cálculo, mas é sempre listado: coeficiente trocado (com o valor e a tabela da norma), geração sem permanentes favoráveis, sem subconjuntos ou com famílias a menos. Cada observação tem um código estável para a interface filtrar e traduzir.
4. **Memorial como dados** (`MemorialBuilder.Build`): resumo do modelo, norma e situação dos dados, opções (com a marca de padrão), coeficientes trocados, observações, casos com os coeficientes e a origem, e combinações com a regra e a origem de cada coeficiente. Sem formatação: a interface monta e exporta.
5. As combinações gravadas no modelo são conferidas contra os critérios atuais. Se os critérios mudaram depois da geração, o memorial marca as combinações como não rastreáveis e pede nova geração.
