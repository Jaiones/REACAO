# ADR 0247 — Formato 23: base de pilar, emenda e operações novas da ligação

- Situação: aceita (pedido da frente Ligações, ADR 0161; faixa da frente Formato 0240–0249)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0160 e 0161 (ligações no jeito do CYPE Connect), ADR 0242 (formato 18), ADR 0244 (formato 20)

## Contexto

A frente Ligações precisa gravar a base de pilar (8.2b, cálculo da NBR 8800 em `Nbr8800ColumnBase`), a emenda de
viga ou pilar (8.2c) e as operações furo, chumbadores e recorte da ligação genérica (8.5 parte 2b).

## Decisão

1. **Formato 23.** Tipos no Core (`Core/Model/Connections.cs` e `GenericConnection.cs`), só números e nomes de catálogo.
2. **`ColumnBaseConnection`** herda de `SteelConnection` com a barra que apoia = 0 (a fundação) e a face sem uso:
   pilar (`Column`), tipo 1 ou 2, n_b, d_b, a_1, a_2, t_p, aços da placa e do chumbador, f_ck, A_2/A_1 (1 a 4, padrão 1),
   braço `AnchorArm` opcional (nulo = o cálculo deduz) e dente `ShearLug` opcional. Só ela aceita a barra que apoia = 0.
3. **`SpliceConnection`**: `MemberA` e `MemberB`, chapa de mesa e parafusos, chapa de alma e parafusos; face sem uso.
4. **Operações novas**: `HoleOperation` (chapa, u, v, diâmetro), `AnchorOperation` (grupo, posição, peças,
   ancoragem) e `CopeOperation` (barra, comprimento, altura, mesa de cima ou de baixo), com a validação no construtor
   da `GenericConnection`. Enrijecedor continua sendo `PlateOperation`.
5. **No arquivo:** `type` "columnBase" (com `column`, `baseType`, …) e "splice" (com `memberA`, `memberB`), sem
   `face` nem `supportingMember`/`supportedMember`; `op` "hole", "anchors" e "cope". A_2/A_1 = 1 e `top` falso são
   omitidos. Os outros tipos gravam como antes.
6. **Migração.** Nada muda do 22 para o 23.

## Consequências

- A frente Ligações liga o cálculo (8.2b, 8.2c) e os modelos prontos. A tela de ligações ainda trata os tipos novos
  como genéricos ao nomeá-los.
- Testes: `Format23Tests` (Codes).
