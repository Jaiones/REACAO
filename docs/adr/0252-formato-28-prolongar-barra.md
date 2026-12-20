# ADR 0252 — Formato 28: prolongar a barra na ligação genérica

- Situação: aceita (pedido da frente Ligações; faixa da frente Formato 0250–0259)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0244 (formato 20, corte), ADR 0249 e 0251

## Contexto

Na ligação no topo do pilar, o pilar termina no nó, no eixo da viga, e a ligação sai fora do perfil. É o "Ajustar
barra" do CYPE Connect: o pilar precisa subir até a mesa de cima da viga.

## Decisão

1. **Formato 28.** `ExtendOperation(Id, Member, Distance)`: prolonga a barra da ligação `Distance` (m, maior que zero)
   além do nó, no sentido contrário ao do `CutOperation`.
2. **No arquivo:** `op` "extend" com `member` e `distance`. **Migração:** nada muda do 27 para o 28.
3. O plano de referência (ajustar a barra a um plano qualquer), o perfil adicional e a abertura no perfil ficam para
   formatos seguintes.

## Consequências

- A frente Ligações usa o prolongamento na geometria, no cálculo e no modelo pronto de topo de pilar. A Interface A
  mostra a operação na árvore.
- Testes: `Format28Tests` (Codes).
