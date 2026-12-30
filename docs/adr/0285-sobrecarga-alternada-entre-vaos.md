# ADR 0285 — Casos da sobrecarga alternada entre vãos

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-29
- Frente: concreto, normas, interface.

## Contexto

A NBR 6118:2023, 14.6.6.3, só dispensa a alternância da sobrecarga quando ela vai até 5 kN/m² e não passa de metade da carga total. O programa
punha a sobrecarga em todos os vãos ao mesmo tempo e, desde o PR #1626, avisava (`SOBRECARGA_SEM_ALTERNANCIA`). Lançar os casos à mão é
demorado, e gerar um caso por vão multiplica as combinações.

## Decisão

1. **Quem gera são as combinações.** O botão Gerar (e quem mais gera: Calcular, vento, estudo, assistente) cria, atualiza ou apaga os casos dos
   arranjos no mesmo passo do desfazer. Projeto dispensado pela norma não ganha caso nem combinação.
2. **Poucos arranjos, em cada direção do piso** (os da EN 1992-1-1, 5.1.3): vãos alternados (2), dois vizinhos a cada três (3), e o xadrez (2). Os
   vãos saem da geometria duas vezes: apoio em qualquer viga (laje e viga secundária) e só em pilar ou parede (viga principal). Arranjo repetido
   entra uma vez, e o número de arranjos não cresce com o tamanho do prédio. O mesmo arranjo vale em todos os pavimentos.
3. **O piso inteiro alterna** quando alguma laje, pano ou viga dele passa do limite; os outros pisos seguem com a carga inteira. Só piso de concreto.
4. **Combinações.** Um arranjo de cada vez, o mesmo em todas as sobrecargas, com as permanentes todas desfavoráveis ou todas favoráveis. Nas
   últimas normais entra com e sem vento; nas de serviço, sem vento. O desaprumo é o da sobrecarga inteira.
5. **Sem formato novo.** Os casos ficam num grupo alternativo chamado "Sobrecarga alternada: (caso)", com a sobrecarga inteira em primeiro lugar.
   `LoadGroup.IsArrangement` é o único lugar que conhece esse nome. As contas que somam casos variáveis (massa, forças nocionais, laje) ignoram os
   parciais (`StructuralModel.IsPartialArrangement`).
6. **Critério `alternancia`** da NBR 8681 (nível avançado): `norma` (padrão), `sempre` ou `nao` (desvio no memorial).

## Consequências

- Nos cinco projetos de concreto usados nos testes, a norma dispensa a alternância e nada muda: mesmas combinações, até 0,12 s para gerar.
- Prédio de 8 pavimentos com a sobrecarga triplicada (6 kN/m²): 114 para 521 combinações; em 1ª ordem o cálculo passou de 11 para 14 s, e a
  verificação das 231 vigas, de 35 para 43 s. Sem contar o vento, o positivo das vigas
  subiu 8 % em média e até 24 %; o negativo, 1 % e até 13 %.
- Deixar o vento fora dos arranjos daria menos combinações (169 no lugar de 521), mas o momento com vento e arranjo é até 20 % maior que sem um dos dois em algumas vigas.
- A posição mais desfavorável de cada laje do piso da viga daria, em 95 % das vigas, até 6 % a mais que os arranjos no prédio regular e até 16 % na
  planta irregular (Paiva com a sobrecarga quadruplicada).
- Na 2ª ordem por combinação cada uma guarda um resultado inteiro: esse prédio pediria mais memória do que um computador de 16 GB tem livre. O erro
  `MEMORIA_INSUFICIENTE` passa a citar a rigidez geométrica única, que não tem esse custo.
- Mudou a carga ou o piso depois de gerar: o resultado avisa `SOBRECARGA_ALTERNADA_DESATUALIZADA`, e o Calcular refaz os casos.
- Ficam fora, em `docs/limitacoes.md`: laje de vários vãos lançada numa placa só, pavimentos com arranjos diferentes, temperatura, ponte rolante e
  sobrecargas que o usuário já pôs em grupo.

## Testes

`MacGregorTests` (Wight e MacGregor, ex. 5-1 e 5-2: pórtico de 28, 24 e 28 pés) e `LiveLoadArrangementTests` (quais vãos cada arranjo carrega, a
dispensa, a atualização dos casos e as combinações).
