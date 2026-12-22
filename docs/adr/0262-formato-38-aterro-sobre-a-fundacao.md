# ADR 0262 — Formato 38: aterro sobre a fundação

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Concreto (pedido)

## Contexto

A verificação da sapata e do bloco (#773) soma o peso do concreto, mas não tem de onde tirar o peso do aterro que fica
sobre a fundação, que pesa na pressão do solo e ajuda contra o arrancamento.

## Decisão

Dois campos opcionais na `Foundation` (`Core/Model/Foundations.cs`), gravados em `foundations[]` só quando informados:

- `fillHeight` (m): altura do aterro a partir do topo da sapata ou do bloco, maior ou igual a zero;
- `fillUnitWeight` (kN/m³): peso específico do solo, maior que zero.

Altura com peso específico nulo é gravada como veio: quem calcula usa 18 kN/m³. A leitura confere só os sinais. O
Concreto desconta o volume do pilar dentro do aterro e aplica o peso como desfavorável na pressão do solo e favorável
(0,9) no arrancamento.

## Consequências

Arquivo do formato 37 abre sem aterro. O programa da v0.3 recusa o formato 38.
