# ADR 0270 — Formato 46: atrito das coberturas isoladas

- Status: aceita
- Data: 25/12/2026
- Frente: Formato (pedido da frente Vento, com a escolha do João de 25/12: manter 0,5, com aviso e editável)

## Contexto

A NBR 6123:2023 (7.2.2) dá um coeficiente de atrito próprio para as coberturas isoladas, diferente do coeficiente
das superfícies paralelas ao vento dos edifícios fechados (`WindSettings.Friction`, formato 33). O João escolheu manter
o valor da edição, com aviso, e deixar o usuário mudá-lo. O arquivo não tinha onde guardar o valor do usuário.

## Decisão

Campo `WindSettings.IsolatedFriction` (double?), gravado como `wind.isolatedFriction` só quando não é nulo.

- Nulo = o valor da edição escolhida (0,5 na de 2023); quem decide o valor padrão é o gerador de vento.
- 0 desliga o atrito. A leitura recusa valor fora de 0 ≤ c < 1, como no `Friction`.
- Arquivo do formato 45 ou anterior abre com o valor nulo, isto é, com o resultado de antes.
- A tela de vento, enquanto não tiver o campo, mantém o valor que veio do arquivo.

## Consequências

- Frente Vento: liga o gerador, o aviso e o campo na tela.
- IFC, CSV e DXF não levam o campo.
- Faixa da frente Formato: 0270–0279.
