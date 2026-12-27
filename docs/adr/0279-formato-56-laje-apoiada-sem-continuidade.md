# ADR 0279 — Formato 56: laje apoiada nas vigas sem continuidade

- Status: aceita
- Data: 27/12/2026
- Frente: Concreto, com o acordo do coordenador (a frente Formato estava parada)

## Contexto

A laje do Reação divide os nós com as vigas, as paredes e a laje vizinha, e por isso é sempre contínua com elas. Muitos projetos e livros calculam a laje como apoiada nas bordas: a laje leva mais momento positivo e a viga não recebe torção dela. No prédio de J. M. de Araújo (Projeto Estrutural de Edifícios de Concreto Armado, 4. ed.) a laje L207 tem 4,95 e 4,22 kN·m/m; no Reação, contínua, dava 2,7 e 2,4.

## Decisão

- `Plate.Hinged` (`plates[].hinged`), padrão falso e omitido quando falso. O padrão segue contínuo.
- No modelo de análise, os nós da laje sobre viga do plano dela ou sobre parede são duplicados na mesma posição e ligados aos do apoio só pelas três translações (`EqualConstraint`). A laje segue como diafragma e a carga chega à viga igual. As rotações ficam soltas, também entre lajes vizinhas.
- Pilar sem viga continua engastado na laje: é a laje lisa, com punção.
- A laje presa numa linha só (balanço) não pode ser articulada. Ela fica contínua com a viga, e a laje vizinha também naquele trecho, para o momento do balanço ter quem o equilibre.
- Não vale na laje de nervuras em barras, que tem `slabSystem.pinnedRibs` (ADR 00200), nem na protendida.
- A janela Concreto > Configurações > Análise liga em todas as lajes; as propriedades da laje mudam uma ou várias.

## Consequências

- No mesmo prédio, a L207 passa a 4,93 e 4,50 kN·m/m (`EdificioAraujoInteiroTests.Lajes_apoiadas_no_predio`).
- A armadura negativa na borda fica na mínima, que a verificação já exigia.
- Arquivo antigo abre com a laje contínua e o resultado não muda.
- O IFC analítico leva o campo; o CSV e o DXF não.
