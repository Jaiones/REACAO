# ADR 0297 — Formato 74: biblioteca de cargas e a origem de cada carga

- Status: aceita
- Data: 02/01/2027

## Contexto

As tabelas da NBR 6120:2019 já estavam no programa, conferidas, mas só para consulta: o usuário lia o valor e digitava a carga. Depois de digitada, 1,5 kN/m² não diz se é dormitório ou se foi engano. O pedido é lançar por uma biblioteca já cadastrada, como no Eberick, e depois conferir no desenho que carga foi usada em cada lugar.

## Decisão

- `LoadLibrary` (Reacao.Editor) monta os itens a partir de `Nbr6120.Edition2019`, sem repetir valor nenhum. As cargas do usuário ficam em `cargas-usuario.json`, junto das preferências, e valem em todos os projetos do computador.
- A carga lançada pela biblioteca leva `source` no arquivo: item, nome, peso, unidade e fator (altura da parede ou espessura). Vale para carga uniforme e distribuída em barra, pressão e linha em laje, e pano. O cálculo não lê esse campo.
- A etiqueta é completa: o projeto mostra o nome e o peso em outro computador, sem a biblioteca de quem lançou.
- A conferência compara o valor atual com peso × fator. Se alguém mudar o valor depois, a linha aparece como "valor mudado"; a etiqueta não é apagada.
- Carga antiga ou digitada aparece como "Digitada" e pode ser identificada com um item, sem mudar de valor.

## Alternativas

- Guardar só o código do item: perderia o nome e o peso das cargas do usuário em outro computador.
- Adivinhar o item pelo valor: dormitório, sala e banheiro têm o mesmo 1,5 kN/m²; seria inventar a informação que se quer conferir.
- Campo sem número de formato: um programa anterior abriria o arquivo e apagaria as origens ao salvar, sem avisar.

## Consequências

- Nenhum resultado muda. Arquivo sem carga da biblioteca sai igual ao do formato 73, a não ser pelo número.
- CSV e IFC levam a carga, mas não a origem (`docs/limitacoes.md`).
