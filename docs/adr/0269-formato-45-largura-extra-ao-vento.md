# ADR 0269 — Formato 45: largura extra da barra ao vento

- Status: aceita
- Data: 25/12/2026
- Frente: Formato (pedido da frente Vento, PR #1057)

## Contexto

O vento em barras isoladas (NBR 6123, coeficientes de arrasto de barras) usa a largura exposta da seção. Em torres,
árvores de Natal e pórticos de fachada, coisas presas à barra (cordão de luzes, cabos, revestimento) aumentam essa
largura sem mudar a rigidez nem o peso da estrutura. O gerador `MemberWindLoads.IsolatedBars` já aceita uma largura
extra por barra, mas o arquivo não tinha onde guardá-la.

## Decisão

Campo `Member.WindExtraWidth` (m, ≥ 0, padrão 0), gravado como `members[].windExtraWidth` só quando maior que zero.

- Entra só na área exposta ao vento; não muda rigidez, massa nem peso próprio.
- Dividir, copiar, espelhar e compartilhar propriedades em grupo levam o valor aos trechos e cópias.
- A leitura recusa valor negativo ou que não seja número.
- Arquivo do formato 44 ou anterior abre com largura extra zero.

## Consequências

- Frente Vento: liga o gerador e a tela de vento nas barras.
- IFC, CSV e DXF não levam o campo.
- Esta é a última ADR da faixa 0260–0269 da frente Formato; o próximo formato precisa de faixa nova.
