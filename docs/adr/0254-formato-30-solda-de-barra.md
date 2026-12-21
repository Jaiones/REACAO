# ADR 0254 — Formato 30: barra soldada e enrijecedor no pilar contínuo

- Situação: aceita (pedido da frente Ligações, ADR 0164 item 3; faixa da frente Formato 0250–0259)
- Data: 2026-12-21
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0251 (formato 27, barra como −id)

## Contexto

A viga soldada direto na mesa do pilar (ligação rígida com solda) precisa de uma solda cuja peça soldada é a própria
barra. A `WeldOperation` só aceitava chapa já criada como peça. A chapa estendida e a viga soldada pedem enrijecedor no
pilar nas duas mesas da viga, e com o pilar contínuo a mesa de cima fica acima do nó, na barra de cima, que não é barra
da ligação.

## Decisão

1. **Formato 30.** `WeldOperation.Part` aceita a chapa pelo número ou a barra da ligação como −id, como os parafusos e
   o contato desde o formato 27. A peça não pode ser o próprio alvo.
2. **Enrijecedor:** na barra que apoia, `StiffenerOperation.Position` negativa passa do nó para a continuação do pilar
   (a barra alinhada do outro lado do nó). Nas outras barras a posição continua maior ou igual a zero.
3. **No arquivo:** `part` do `weld` e `position` do `stiffener` passam a poder ser negativos. **Migração:** nada muda do 29 para o 30, porque os
   arquivos antigos só têm chapas.

## Consequências

- A frente Ligações liga a solda de barra na malha dos elementos finitos, no 3D e no gerador.
- Testes: `Format30Tests` (Codes).
