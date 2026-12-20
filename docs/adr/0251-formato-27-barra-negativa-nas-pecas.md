# ADR 0251 — Formato 27: barra como −id nas peças da ligação genérica

- Situação: aceita (pedido da frente Ligações; faixa da frente Formato 0250–0259)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0244 (formato 20), ADR 0247 (formato 23), ADR 0249 (formato 25)

## Contexto

`BoltOperation.Parts`, `AnchorOperation.Parts` e `ContactOperation.PartA/PartB` usavam o mesmo número para chapa (id
da operação) e barra (id da barra). Na chapa de cisalhamento pronta ficava `[2, 2]`: a chapa 2 e a barra 2. O cálculo
desfazia isso com uma heurística.

## Decisão

1. **Formato 27.** Nessas listas, a chapa entra pelo número da operação (positivo) e a barra da ligação como −id, a
   convenção que `PartSolid` e as verificações já usavam. A `WeldOperation` não muda, porque `TargetIsMember` já
   separa os dois.
2. **Validação** no construtor da `GenericConnection`: número positivo precisa ser chapa já criada; negativo, barra
   da ligação.
3. **Migração.** Ao ler os formatos 20 a 26, cada número que é uma chapa já criada, na primeira vez em que aparece na
   lista, continua chapa; os demais viram barra (−id). É a mesma regra que o `ConnectionFem` usava.
4. Os modelos prontos (`ConnectionTemplates`) passam a gerar barras com −id, e o `ConnectionFem` deixa a heurística.

## Consequências

- Telas que mostram a lista de peças devem exibir a barra pelo nome, não pelo número negativo.
- Testes: `Format27Tests` (Codes); ajustes em `Format20Tests`, `ConnectionTemplatesTests` e `GenericConnectionTests`.
