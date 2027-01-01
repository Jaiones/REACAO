# ADR 0289 — Formato 67: pré-laje como tipo de laje

- Situação: proposta (aguarda revisão do João)
- Data: 2027-01-01
- Frente: concreto, pré-moldado.

## Contexto

A pré-laje treliçada com capa era lançada como maciça. A armadura que cruza as juntas entre placas saía com a altura útil da laje inteira, quando só a
capa trabalha nessa direção, e nem o contato dos dois concretos nem as escoras da concretagem eram calculados.

## Decisão

- Tipo novo em `slabSystem.type`: `PrecastPlank`. A espessura da placa do modelo é a total; `topping` é a capa, `direction` é o sentido das placas,
  `product` é a treliça do catálogo e `ribSpacing`, a distância entre treliças. Nenhum campo novo.
- É uma laje de seção cheia (`SlabSystem.IsSolid`): peso, análise, flexão, cortante, punção, flecha, fissura, incêndio, barras, IFC e Revit seguem o
  caminho da maciça, e não o das nervuradas.
- O sentido das placas acompanha um dos eixos das armaduras, para cada malha ter uma altura útil só.
- Ao longo das placas a barra de baixo está dentro delas. Atravessando as juntas, a barra de baixo corre sobre as placas e a seção é só a da capa, nas
  duas faces (Elliott, *Precast Concrete Structures*, 2002, 4.5).
- O contato segue a NBR 9062:2017, 6.3.3 e 6.3.4, sem contar as diagonais da treliça como costura. As escoras usam a conta da laje treliçada.

## Consequências

- Laje maciça sai como antes. Programa anterior recusa o formato 67.
- A laje lançada como maciça no lugar de pré-laje não muda sozinha: o tipo é escolha do usuário.
