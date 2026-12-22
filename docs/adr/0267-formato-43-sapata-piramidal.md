# ADR 0267 — Formato 43: sapata piramidal

- Status: aceita
- Data: 22/12/2026
- Frente: Formato (pedido do João na frente do Revit; nomes combinados com Concreto e Revit)

## Contexto

Os projetos de fundação do João (Vanckup) usam sapatas piramidais, mais baixas na borda (h0) e mais altas junto ao
pilar (h1). O `Foundation` do formato 24 só tinha a altura constante `H`.

## Decisão

Dois campos opcionais em `Foundation`, gravados em `foundations[]`:

- `edgeHeight` (h0, m): a altura na borda. `H` continua sendo a altura junto ao pilar (h1). Nulo quer dizer altura constante.
- `topMargin` (m): a folga em planta entre a face do pilar e o início da rampa. Nula quer dizer o padrão de quem calcula ou desenha; o Concreto usa 2,5 cm.

O topo é o retângulo do pilar (ap × bp) mais a folga nos quatro lados, plano na altura H. Dali, quatro panos descem até
a borda; com balanços diferentes, a inclinação muda de lado para lado, porque os cantos ficam fixos.

A leitura recusa:
- h0 fora de cobrimento < h0 ≤ H;
- h0 em outro tipo que não a sapata isolada (associada e de divisa pedem regra própria para o topo);
- folga sem h0 ou folga negativa;
- topo que não cabe na base, conferido nos eixos a e b da sapata.

Arquivo do formato 42 ou anterior abre como sapata de altura constante.

## Consequências

- Concreto: peso, flexão na seção trapezoidal, cortante e punção com altura variável, h0 mínimo e ajuste automático.
- Revit: laje de fundação com a face de cima deformada por pontos.
- O IFC físico desenha a sapata piramidal como sólido de faces (`IfcPolygonalFaceSet`), com a folga nula valendo 2,5 cm.
