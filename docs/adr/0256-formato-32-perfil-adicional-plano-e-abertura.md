# ADR 0256 — Formato 32: perfil adicional, plano de referência, abertura no perfil e modelo de origem

- Situação: aceita (pendências da frente Ligações desde o formato 25 e lista de ligações padrão do Revit; faixa da frente Formato 0250–0259)
- Data: 2026-12-22
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0249 (formato 25), ADR 0252 (formato 28, prolongar barra), ADR 0253 (formato 29, corte pela peça)

## Contexto

O CYPE Connect, referência da janela de Ligações, monta mísulas e consoles com trechos de perfil, ajusta barras a um
plano de referência e abre furos e rasgos nos perfis. A chapa passante das ligações viga–viga do Revit atravessa um
rasgo retangular na alma ou na mesa da viga principal. A ligação genérica só tinha chapas, furo circular em chapa e
prolongamento por distância.

## Decisão

1. **Perfil adicional:** `ProfileOperation(Id, Profile, Steel, Length, At)`, op `profile`. O perfil vem pela designação do
   catálogo, com o eixo ao longo de u do plano e a alma no plano. É peça com número positivo, como a chapa, e vale em
   parafusos, soldas, contato, furos e cortes.
2. **Plano de referência:** `ReferencePlaneOperation(Id, At)`, op `plane`, sem espessura nem material. Só serve de face
   para o corte (`CutOperation.Part`) e para o prolongamento.
3. **Prolongar até a peça:** `ExtendOperation.Part` (peça, plano ou outra barra como −id). Com a peça, `distance` é a
   folga, e pode ser 0.
4. **Abertura no perfil:** `HoleOperation.Part` aceita a barra como −id. Na barra, u é a distância ao nó ao longo da
   barra e v é medido do eixo na face `Face` (alma, que é o padrão, ou uma das mesas). `Width`/`Height` (em u e v) fazem
   a abertura retangular. Sem eles o furo é circular, com `Diameter`. A face só vale na barra.
5. **Modelo pronto de origem:** `GenericConnection.Template` (texto livre, nulo = montada à mão), gravado como
   `template`, para a janela dar nome e desenho (pedido da Interface A). Os geradores preenchem; `With`/`Without`
   copiam.
6. **Migração:** nada muda do 31 para o 32.

## Consequências

- A frente Ligações liga as três operações na vista 3D e nos elementos finitos. Plataforma e cantoneira inclinada
  usam `Rotation`/`Tilt` do formato 31, sem campo novo.
- Testes: `Format32Tests` (Codes).
