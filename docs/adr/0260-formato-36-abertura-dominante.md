# ADR 0260 — Formato 36: abertura dominante do vento

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Vento (pedido), Interface A (tela)

## Contexto

O gerador de casos de vento já calcula o Cpi de cada direção pela posição de uma abertura dominante (NBR 6123,
6.3.2.2), mas a escolha não ficava no `.reacao`, e a tela não tinha onde guardá-la.

## Decisão

`WindSettings.DominantOpening` (registro `WindDominantOpening(Panel, Ratio)` em `Core/Model/Wind.cs`), gravado em
`wind.dominantOpening`:

- `panel`: id do pano de carga (`loadPanels[].id`) que tem a abertura; tem de ser parede;
- `ratio`: área da abertura dominante sobre a soma das áreas das demais aberturas, finita e maior que zero (acima do
  último valor da tabela, vale o último).

Nulo (omitido) quando não há abertura dominante. A leitura confere só a razão. O pano não é conferido, para que apagar
ou trocar um pano não deixe o arquivo sem abrir: quem confere o pano e se ele é parede é o gerador, que avisa.

## Consequências

Arquivo do formato 35 abre sem abertura dominante. O programa da v0.3 recusa o formato 36. O registro do mesmo nome
no gerador do Vento (PR #745) passa a ser o do Core.
