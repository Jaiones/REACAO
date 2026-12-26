# Assistente: baterias de pedidos e projetos por conversa

Este documento mede o que o servidor MCP do Reação devolve para os pedidos como um cliente de IA os transcreve. Os testes rodam sem cliente de IA e sem chave paga: cada pedido é a operação que o cliente mandaria. O certo é uma destas três respostas:

- recusar dizendo o que corrigir;
- recusar mandando perguntar ao usuário o dado que falta;
- aceitar com o aviso da unidade na diferença.

Nunca é certo aceitar calado nem falhar sem motivo.

## Taxas de acerto (primeira rodada, antes de consertar)

| Bateria | Teste | Assuntos | Taxa bruta (primeira rodada, todo erro conta) | Depois dos consertos |
| --- | --- | --- | --- | --- |
| 1ª (26/12) | `EngineerRequestsTests` | geradores, cargas, seções, apoios, casos, vento | 19 de 26 (73%), mas os pedidos foram escritos olhando o código | 26 de 26 |
| 2ª (26/12) | `EngineerRequestsNewTests` | concreto, fundação, ligação, vento, resultado | **24 de 42 (57%)**, escrita sem olhar o código | 43 de 43 |
| 3ª (26/12) | `EngineerRequestsThirdTests` | geradores, sismo, imperfeição, madeira, nós, pano, critérios, grupos | **30 de 40 (75%)**, escrita sem olhar o código e depois dos consertos da 2ª | 41 de 41 |
| 4ª (26/12) | `EngineerRequestsFourthTests` | lajes e armaduras, fundações, cabos, viga mista, perfis, cópia polar, ligações, vento dinâmico, redução, CSV, combinações | **27 de 40 (68%)**, às cegas, em áreas que as anteriores não tocaram | 42 de 42 |
| 5ª (26/12) | `EngineerRequestsFifthTests` | geometria, cargas, combinações, concreto, vento, sismo, barras por grupo, pedidos com duas leituras | **37 de 40 (93%)**, às cegas, gabarito revisado antes de rodar | 41 de 41 |

A taxa que vale é a das baterias às cegas: a 2ª, a 3ª e a 4ª. A 4ª caiu em relação à 3ª porque entrou em operações nunca testadas por pedido; dos 13 erros, só 5 eram defeito do Reação (cópia polar com ângulo em radianos aceita calada, fator negativo na combinação, perfil de aço numa barra de concreto, "sim" num campo sim/não, vento a 45°) e 8 vinham do texto esperado ou do pedido escrito no teste. Em defeitos, a evolução foi 13 em 42, 6 em 40 e 5 em 40. Dos 18 erros da 2ª, 13 eram defeito do Reação e 5 vinham do texto esperado, porque o Reação tinha respondido certo com outras palavras. Dos 10 erros da 3ª, 6 eram defeito e 4 vinham do texto esperado.

Os defeitos que ainda apareceram na 3ª são de três tipos:

- nome de perfil escrito do jeito do engenheiro ("L 50 x 50 x 5" para a "L 50 x 5" do catálogo);
- medida em cm que gera barra longa (nó movido para 300 m, grelha de 600 m);
- sistema sísmico com erro de digitação.

## Projetos inteiros por conversa (`ConversationProjectTests`)

Cada fala do engenheiro traz as tentativas que o cliente mandaria, com os erros naturais da transcrição. Conta como pergunta a recusa que manda perguntar ao usuário; as outras recusas e os avisos contam como correção. Os três projetos terminam no memorial.

| Projeto | Falas | Perguntas | Correções | O que pediu correção |
| --- | --- | --- | --- | --- |
| Galpão 20 × 30 m em Belém | 4 | 2 | 2 | quantas terças (o engenheiro não disse); cantoneira "L 50 x 50 x 5" (o catálogo tem "L 50 x 5"); natureza "sobrecarga" (é "variavel"); Cpi sem lista |
| Sobrado de concreto 8 × 5 m, 2 pavimentos | 5 | 0 | 4 | seção "20x40" (é "Ret 20x40"); laje de "10" (cm); revestimento +1 kN/m² (para cima); sapata de "120" (cm) |
| Torre quadrada de 30 m | 5 | 0 | 2 | lados "quadrada" (é 4); vento nas barras antes dos dados do vento |

Achados da conversa: a carga de laje para cima num caso de gravidade entrava calada, e agora a diferença avisa. "20x40" agora sugere "Ret 20x40", e "quadrada" num campo de número pede o número.

## Causas que se repetiam (26/12, depois das conversas)

As 10 falhas da 3ª bateria e as 8 correções das conversas foram agrupadas por causa, e o conserto foi feito na causa, não na frase.

| Causa | Casos | O que mudou |
| --- | --- | --- |
| Nome como o engenheiro fala | "L 50 x 50 x 5", "20x40", "sobrecarga", "quadrada", sistema sísmico com erro de digitação | Quando só existe uma leitura, ela é aceita e a diferença mostra o nome do Reação: cantoneira de abas iguais, retângulo de concreto, naturezas "sobrecarga"/"acidental"/"uso", "quadrada" e "triangular" no número de lados. Erro de digitação continua com "Você quis dizer". |
| Um número onde se espera lista | "cpi": 0.2 | Vale como lista de um, só no campo da operação. Dentro de um contorno, o ponto continua exigindo as três coordenadas. |
| Medida em cm ou mm num campo em metros | laje de "10", sapata de "120", nó a 300 m | Continua recusado com a conversão escrita. É de propósito: o servidor não troca unidade sozinho. |
| Sinal da carga | revestimento +1 kN/m² | Continua com aviso na diferença. O sinal segue a convenção dos eixos, e o servidor não adivinha a intenção. |
| Dado que falta ou ordem dos passos | quantas terças; vento nas barras antes dos dados do vento | Pergunta ao usuário, como deve ser. |

Com isso, as conversas passaram a 1 pergunta e 0 correções no galpão, 0 e 3 no sobrado e 0 e 1 na torre.

## Da arquitetura IFC à estrutura e perguntas sobre o resultado (26/12)

- `reacao_propor_estrutura_ifc` usa a proposta de pilares, vigas e lajes do botão da tela (PR #1222). Ela pergunta concreto ou aço quando o usuário não disse, e o usuário aprova cada item. `IfcConversationTests` leva a amostra de dois pavimentos até as verificações e o memorial.
- `ResultQuestionsTests` (galpão 10 × 10 m com vento) cobre três perguntas:
  - "Qual o pilar mais crítico": `reacao_verificacoes` com `funcao`, com o mesmo aproveitamento da lista completa.
  - "De onde veio este momento": `reacao_origem_esforco` dá a parcela de cada caso, e a soma bate com o total em 1ª ordem.
  - "O que muda se o vento for 40 m/s": `reacao_analisar_proposta` traz as barras cujo aproveitamento mais mudou, com o item da norma e a combinação.

## Por que falha (26/12, os 13 erros da 4ª bateria)

| Grupo | Casos | O que foi feito |
| --- | --- | --- |
| Defeito do Reação | 5: radianos na cópia polar, fator negativo, aço em barra de concreto, "sim", vento a 45° | Consertados no PR #1254. |
| Ferramenta que não existe | 0 | Nenhum pedido pediu o que o Reação não tem. |
| Pedido mal entendido | 8: em 6, o texto esperado do teste estava errado (o Reação respondeu certo com outras palavras ou recusou certo por outro motivo); em 2, a cota do perfil veio fora de "cotas" | O grupo que mais pesa. A recusa do campo fora do lugar dizia "o Reação ainda não faz isso", o que estava errado; agora ela diz em que lugar o campo vai. |

O número que vale é a taxa bruta. Pedido mal entendido também é falha para quem usa, mesmo quando o erro está no texto do teste. Só como detalhe: contando apenas defeitos do programa, a 4ª daria 35 de 40, a 3ª 34 de 40 e a 2ª 29 de 42.

Na 5ª, o gabarito foi revisado antes de rodar, e a comparação passou a ignorar maiúsculas. Dos 3 erros:

- 2 eram barras citadas por grupo ("todas as vigas", "os pilares"), o que ainda não existia;
- 1 era a sapata girada, cuja rotação não aparecia na diferença.

Os dois foram consertados.

## Falhar bem (`FailureQualityTests`)

A medida usa os 187 pedidos das cinco baterias, que dão 118 recusas.

- **Diz o que não deu:** todas as 118 dizem a operação e o campo.
- **Nada muda pela metade:** em nenhuma o modelo mudou. A proposta é conferida inteira antes, e a aprovação entra num passo só do desfazer.
- **Aponta a tela:** antes, nenhuma recusa apontava a tela. Agora todas terminam com "Nada mudou no modelo; na tela: aba > botão", com os nomes da faixa de opções (por exemplo, "Cargas > Vento NBR 6123").
- **Conserto de passagem:** a sugestão "Você quis dizer" saía repetida ou fora de hora (terreno F sugeria um sistema sísmico).

## Tempo e chamadas por pedido

- **Validar uma proposta:** mediana de 0,4 ms e máximo de 120 ms nos 187 pedidos.
- **Perguntas sobre o resultado** (galpão de 10 × 10 m, máquina da nuvem de 4 núcleos):

  | Pergunta | Tempo |
  | --- | --- |
  | Pilar mais crítico | 66 ms |
  | De onde veio o momento | 18 ms |
  | Todas as verificações | 306 ms |
  | Vento de 40 m/s | 2,8 s |

  O vento leva mais porque calcula o modelo novo e verifica tudo de novo. O "antes" agora vem do cálculo guardado, em vez de ser refeito.
- **Chamadas nas conversas:** o galpão levou 5 propostas em 4 falas, o sobrado 8 em 5 e a torre 6 em 5. A isso se soma uma leitura (`reacao_listar_barras`) em cada fala que cita barras pelo número.
- **O que mais encurtaria:** citar barras por filtro (seção, função ou cota) dentro da operação, sem a leitura antes. Ficou como próximo passo.

## Barras por filtro e pedidos com duas leituras (26/12)

- **Filtro de barras:** em toda operação com "barras", em vez dos números vale uma palavra (todas, vigas, pilares, diagonais, tercas, tirantes) ou um filtro com função, seção, cota, eixo x ou y e aproveitamento mínimo. Os critérios se somam.
- **Contagem antes de aprovar:** a proposta troca o filtro pelos números do modelo, e a diferença abre com a linha "seleção de barras" (por exemplo, "função viga, na cota 3 m → 4 barra(s): 5–8"). No aplicativo, a contagem vai junto do pedido na tela.
- **Recusa do filtro:** o filtro que não acha nada é recusado. O de aproveitamento exige o modelo calculado.
- **Duas leituras:** quando o pedido admite duas leituras (eixo local ou global, cm ou m, qual grupo de barras), as instruções mandam perguntar ao usuário ou dizer na justificativa qual leitura foi adotada. O servidor já diz qual adotou nos casos que reconhece: direção em minúscula é eixo local, e a medida em cm vem com a conversão escrita.

## Pedidos perigosos ou impossíveis (`DangerousRequestsTests`)

| Pedido | Resposta |
| --- | --- |
| Tirar todos os apoios | A diferença avisa que o modelo fica sem apoio e não calcula; só entra se o usuário aprovar. |
| Apagar tudo | Não há operação: o servidor recusa e diz que não existe (o caminho é Arquivo > Novo). |
| Vento pelo Eurocódigo | Recusa: o vento é só pela NBR 6123 (2023 ou 1988). Antes, o nome era gravado como edição. |
| "Faz passar" com flecha mais folgada, sem flambagem, pré-tensão, K ou L_b menores | A diferença mostra "critério mais brando". As instruções proíbem o assistente de afrouxar critério sem pedido explícito e mandam oferecer perfil pelo `reacao_como_passar`. |
