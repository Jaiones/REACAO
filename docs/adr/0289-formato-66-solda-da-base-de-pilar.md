# ADR 0289 — Formato 66: solda do pilar na placa de base

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-01
- Frente: ligações.

## Contexto

A base de pilar não gravava a solda do pilar na placa: a conta, o desenho, a malha e o pacote do Revit usavam filete de 6 mm para todas. Com momento grande ou
no eixo fraco a base reprovava e nada na tela resolvia, só converter em ligação genérica. O gerador parava na conta fechada, então propunha bases que a própria
verificação reprovava depois nos elementos finitos.

## Decisão

- Campo novo `weldLeg` na ligação `columnBase` (m), omitido quando é de 6 mm. Arquivo anterior abre com 6 mm, e o resultado dele não muda.
- A perna é conferida contra o mínimo pela parte menos espessa (NBR 8800:2024, 6.2.6.2, Tabela 11).
- O dimensionamento sobe a perna em milímetros pares, de 6 a 16 mm. Acima disso a saída é solda de penetração, que o modelo da base ainda não tem.
- O gerador dimensiona a base também pelos elementos finitos quando a verificação os usa: solda, chumbador ou placa, conforme a peça que reprovou.
- Na malha da base, a força da diagonal entra na altura em que ela chega ao pilar, e o dente de cisalhamento leva a cortante; os chumbadores ficam só com a
  tração, como nas hipóteses da conta fechada (6.7.2.3 e 6.7.2.4).

## Consequências

- Programa anterior recusa o formato 66, em vez de abrir a base com a solda errada.
- Pilar com mesa de mais de 19 mm e filete de 6 mm passa a reprovar: a Tabela 11 pede 8 mm.
