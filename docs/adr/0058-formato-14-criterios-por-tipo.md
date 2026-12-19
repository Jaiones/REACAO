# ADR 0058 — Formato 14: critérios de projeto por material e tipo de barra

- Situação: proposta (aguarda revisão do João e do consolidador)
- Data: 2026-12-19
- Frente: Formato (roadmap das versões, subdemanda 4.2a)

## Contexto

O João aprovou em 19/12 a proposta `docs/interface/criterios-por-tipo.md`: o projeto tem critérios por material e
tipo de barra, a barra herda de um critério e só guarda o que for diferente. Até o formato 13 o projeto da barra
(`MemberDesign`, formato 7) ficava todo na barra. O consolidador pediu um formato só para isso, depois do 13
(ADR 0057), e a frente de Normas publicou as chaves dos campos no contrato 4.2b (`CriteriaKeys`, PR #204).

## Decisão

1. **Formato 14.** Um PR de formato aberto por vez.
2. **`designCriteria`** no modelo: lista de `{ name, material, design, options }`.
   - `name` é único sem diferenciar maiúsculas; `material` é o `MaterialKind`; `design` são os valores herdados
     (um `MemberDesign`, com o tipo em `role`).
   - `options` guarda campos da norma que não estão em `MemberDesign` (por exemplo os da NBR 6118, frente Concreto),
     pela chave que a frente de Normas definir. O formato não interpreta essas chaves.
   - O critério não aceita posições de travamento, que são da barra; o Lb sim.
3. **`criterion`** na barra: `{ name, own, options }`.
   - `own` lista os campos que são da barra ("só nesta barra"). Os valores continuam no `design` da própria barra.
   - As chaves de `own` são as de `CriteriaKeys` (Normas), mais as dos campos que a norma não lista: `role`,
     `lateralBuckling.top`, `lateralBuckling.bottom` e `excludeFromDesign`. Cada chave cobre o campo inteiro
     (`buckling.y.factor` leva K ou o comprimento; `deflection.total.ratio`, o limite relativo e o absoluto).
   - `options` da barra ficam por cima das do critério.
   - Sem `criterion`, a barra guarda tudo em `design`, como antes.
4. **Projeto que vale para a barra:** `StructuralModel.EffectiveDesign(barra)` (critério com os campos próprios por
   cima) e `EffectiveDesignOptions(barra)`. A norma deve ler daí.
5. **Leitura:** recusa critério repetido, barra que aponta para critério que não existe e campo próprio desconhecido.
   Na gravação, a ligação a um critério que saiu do modelo cai. `RemoveDesignCriterion` recusa o critério ainda usado.
6. **Migração do 13.** Cada barra de aço passa a herdar do critério do seu tipo ("Aço, viga", "Aço, pilar"…), criado
   com os valores padrão e aquele tipo. Tudo o que a barra tinha de diferente vira ajuste próprio, então o projeto que
   vale para cada barra é o mesmo de antes (testado barra a barra). Barras de outros materiais ficam sem critério até
   existirem os critérios delas (concreto: C1). A migração deixa uma nota com o número de barras ligadas.
7. **Editor.** O documento leva os critérios. Ao editar o projeto de uma barra ligada, os campos que ficam diferentes
   do critério passam a ser ajustes dela, e os que voltam ao valor do critério deixam de ser.

## Consequências

- Normas (4.2b) passa a ler `EffectiveDesign` em vez de `Member.Design` no dimensionamento. Até lá o resultado é o
  mesmo nos arquivos migrados, porque a barra migrada guarda o projeto inteiro.
- A Interface faz a tela de critérios e a janela da barra com "do critério" e "só nesta barra" (4.2c).
- Concreto (C1) usa `options` para os campos da NBR 6118 sem pedir outro formato.
- O programa com o formato 13 recusa arquivos do 14.
