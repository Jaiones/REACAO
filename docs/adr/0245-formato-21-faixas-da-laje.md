# ADR 0245 — Formato 21: inércia, peso e faixa da alveolar e do steel deck

- Situação: aceita (pedido do Motor, de acordo com a frente Concreto; faixa da frente Formato 0240–0249)
- Data: 2026-12-19
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0132 (tipos de laje, item 3), ADR 0243 (formato 19)

## Contexto

A ADR 0132 analisa a alveolar e o steel deck como barras unidirecionais por faixa, com o peso do catálogo. O Motor
precisa da rigidez e do peso de cada faixa sem depender do `Reacao.Catalogs`.

## Decisão

1. **Formato 21.**
2. Três campos opcionais no `SlabSystem`, gravados em `plates[].slabSystem` só quando informados:
   - `inertiaPerMeter` (m⁴/m): inércia por metro do painel, ou da chapa com o concreto;
   - `selfWeight` (kN/m²): peso do painel, ou da chapa com o concreto, sem a capa;
   - `stripWidth` (m): largura da faixa; nula = `SlabSystem.DefaultStripWidth` (0,40 m, o do CYPECAD).
   A capa da alveolar continua em `topping`. A tela copia os valores do catálogo.
3. Positivos quando informados; a leitura recusa o que a validação recusa.
4. **Migração.** Nada muda do 20 para o 21.

## Consequências

- O Motor liga o cálculo por faixas. Os valores copiados não acompanham uma mudança posterior no catálogo; a tela
  decide se recopia.
- Testes: `Format19Tests` (ida e volta e recusa).
