# ADR 0003 — Solver da v0.1: pórtico plano, rigidez direta, Cholesky denso

- **Situação:** substituída em parte pela ADR 0004 (modelo único 3D); continuam valendo rigidez direta, Cholesky denso, detecção de mecanismos e conferência de equilíbrio
- **Data:** 30/11/2026

## Decisão

- Elemento de pórtico plano de Euler-Bernoulli, 3 graus de liberdade por nó.
- Treliça e rótulas tratadas por condensação estática da rotação nas extremidades liberadas.
- Montagem global densa e fatoração de Cholesky, sem dependências externas.
- Rotação de nó sem rigidez (só barras rotuladas) é travada automaticamente e registrada.
- Mecanismos detectados por pivô nulo na fatoração, com o nó e o grau de liberdade informados.
- Todo resultado traz a conferência de equilíbrio global, calculada a partir das cargas originais (independente do solver).

## Por quê

Simples, auditável e suficiente para os modelos de validação. A interface do solver não expõe a matriz, então trocar por um solver esparso (previsto) não afeta quem usa o resultado.

## Próximos passos

Pórtico espacial 3D, solver esparso e elemento de Timoshenko.
