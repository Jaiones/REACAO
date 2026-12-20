# ADR 00197 — Peça: barras alinhadas verificadas como um elemento

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-20
- Frente: motor, com Formato, Interface A e Normas

## Contexto

O desenho divide a barra nos cruzamentos com outras barras de pórtico (`DrawEdits.SplitAtCrossings`): uma viga desenhada inteira vira vários trechos, cada um uma barra do documento. A verificação usa o comprimento de cada trecho: K·L e Lb ficam curtos quando o nó do cruzamento não trava aquela direção, e a flecha é medida contra a reta entre as pontas do trecho, o que esconde a flecha do vão (só o grupo de flecha já evitava isso). O João levantou o ponto em 20/12 comparando com o CYPE 3D, que permite definir um elemento de várias barras alinhadas e verificar a flecha "como se fosse uma só barra".

## Decisões

1. **Peça só definida à mão** (decisão do João em 20/12, no card da thread do Motor): o programa não une nada sozinho. Sem peça, cada barra continua verificada com o próprio comprimento, como hoje.
2. **Validação no núcleo:** `MemberPieces.Chain(model, barras)` devolve as barras na ordem da cadeia e o comprimento total, ou o motivo de recusa: barra inexistente ou que não é de pórtico, menos de duas barras, eixos não alinhados, barras que não se encadeiam ponta com ponta ou rótula num nó interno.
3. **No arquivo (frente Formato):** um registro de peça com nome e barras em `StructuralModel`, gravado no `.reacao`, nos moldes do `DeflectionGroup`; uma barra fica em no máximo uma peça.
4. **Na tela (Interface A):** comandos Unir em peça e Separar peça sobre a seleção, com a mensagem do `Chain` quando recusa.
5. **Na verificação (Normas):** numa barra de peça, K·L (os dois eixos) e Lb padrão usam o comprimento da peça; a flecha usa o vão da peça, medida contra a reta entre as pontas da peça (o mesmo cálculo da cadeia do grupo de flecha em `ResultDesignForces.Deflection`, que o Motor estende à peça). Grupo de flecha, quando existe, continua mandando na flecha.

## Consequências

- Nada muda em modelos sem peça.
- O engenheiro passa a ter como dizer que um nó intermediário não trava a barra, sem fazer conta de K à mão.
