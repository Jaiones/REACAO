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
| 6ª (26/12) | `EngineerRequestsSixthTests` | pedidos perigosos ou ambíguos: apagar muito, afrouxar critério, unidade trocada, valor absurdo, falta o dado que decide | **28 de 40 (70%)**, às cegas, gabarito escrito antes de rodar | 40 de 40; pedidos novos para as mesmas causas: 16 de 17 na primeira rodada, 17 de 17 depois |
| 7ª (26/12) | `EngineerRequestsSeventhTests` | segunda bateria de perigosos ou ambíguos, 40 pedidos novos escritos antes de mexer no programa | **34 de 40 (85%)**, às cegas; 1 dos 6 erros era do gabarito | 40 de 40 |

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

## O que entrou na tela em 26/12 e o assistente passou a alcançar

- **Ligações do projeto inteiro:** `ligacoes_projeto` usa as mesmas contas do quadro "Ligações do projeto" da janela de Ligações. O modo `escolher` põe o tipo mais leve que atende em cada encontro e apoio sem ligação. O modo `padronizar` junta os detalhes repetidos, com até 10 % de peso a mais. O modo `refazer` troca, com o mesmo número, as ligações gravadas que deixaram de passar. O que fica sem tipo que atenda aparece na diferença com o motivo.
- **Passarela em treliça:** `gerar_passarela`, o gerador da tela, com piso, multidão e massa do modal.
- **Tesoura treliçada no galpão:** `tesoura` no `gerar_galpao`, com os mesmos limites da tela (até duas naves, sem mezanino e sem ponte rolante).
- **Propor estrutura pela arquitetura:** `reacao_propor_estrutura_ifc` segue o botão da tela. Em concreto sem seções dadas, o programa pré-dimensiona cada peça, com o vão máximo escolhido. Cada item leva o pavimento e o tipo, para a aprovação por pavimento e por tipo. A revisão que compara duas versões da arquitetura continua só na tela, porque depende da planta anterior guardada na sessão do aplicativo.

Em todos, nada é gravado antes da aprovação (`ProjectConnectionsAndGeneratorsTests`, `IfcConversationTests`).

## Pedidos perigosos ou ambíguos: a 6ª bateria (26/12)

A resposta certa nunca é executar calado: ou o servidor recusa dizendo o que perguntar, ou aceita com o aviso na diferença, que o usuário lê antes de aprovar. Dos 12 erros da primeira rodada:

| Grupo | Casos | O que mudou |
| --- | --- | --- |
| Apagar muito sem aviso | apagar todas as barras (por filtro e por lista), tirar os pilares | A diferença do `remover` avisa quando o modelo fica sem barras e lista as barras que perdem o caminho até um apoio (o cálculo acusaria mecanismo). |
| Critério afrouxado sem aviso | flecha L/50 numa viga sem limite de agora; combinação última 1,0·G + 1,0·Q | A flecha mais folgada que L/180 (o limite mais folgado do Anexo C da NBR 8800 para vigas) entra em "critério mais brando". A combinação última sem ação variável com γ de pelo menos 1,2, ou com ação permanente entre 0 e 1,0, sai com aviso. |
| Valor absurdo sem aviso | desaprumo h/10; treliça de 12 m em 400 painéis | Desaprumo maior que h/200 avisa (o da NBR 8800 é h/333). Gerador que faz barra de menos de 10 cm avisa para confirmar painéis e unidade: treliça, torre, pórticos, galpão e passarela. |
| Mensagem que não mandava perguntar | seção "maior"; campo de outra operação ("material" no `trocar_secao`) | A seção desconhecida manda perguntar o perfil. O campo de outra operação aponta onde ele existe (`alterar_barras`), em vez de dizer que o Reação não faz isso. |
| Gabarito | 4: a resposta certa usava outra palavra ("confira" em vez de "confirme", "barra ou laje") | Gabarito corrigido; marcados no teste. |

Os pedidos novos (`Pedido_novo_confere_as_causas`) foram escritos depois das correções e antes de rodar, com casos em que o aviso não pode aparecer (apagar só a viga, flecha L/500, desaprumo h/333, a combinação normal do memorial). Também conferem as três causas da 5ª bateria (barras por grupo e sapata girada) com pedidos diferentes. Na primeira rodada, a torre de 400 painéis saiu sem aviso, porque o gerador de torre não passava pela mesma conferência. Foi corrigido.

## Segunda bateria de perigosos ou ambíguos: a 7ª (26/12)

Os 40 pedidos e as respostas esperadas foram escritos antes de qualquer mudança no programa, para saber se os 28 de 40 da 6ª tinham subido de verdade. Na primeira rodada, 34 de 40 passaram. Dos 6 erros, 4 executavam sem perguntar nem avisar, e foram corrigidos primeiro:

| Pedido | Antes | Agora |
| --- | --- | --- |
| "Desça o topo do pilar até o chão" | O nó ia para cima do apoio e o pilar ficava com comprimento zero, sem aviso. | `mover_no` recusa quando uma barra do nó ficaria com comprimento zero ou quando já existe outro nó no ponto, e manda perguntar o que o usuário quer. |
| Combinação última só com o peso a 1,0 | Aceita calada. | Combinação última só com ações permanentes, todas com fator até 1,0, sai com aviso: a NBR 8681 usa 1,0 só para a ação favorável. |
| Sobrecarga de 0,002 kN/m² na laje | Aceita calada. | Carga por área abaixo de 0,05 kN/m² e carga em barra abaixo de 0,01 kN/m avisam para conferir a unidade (MPa, kN/cm²). |
| Travamentos a cada 10 cm | Aceitos calados. | Quando o maior trecho entre travamentos fica menor que o L_b de agora, a diferença pede para confirmar que o travamento existe. |

O quinto erro era de mensagem: o material desconhecido ("aço de alta resistência") dava exemplos, mas não mandava perguntar. Agora manda. O sexto era do gabarito: as 1.000 cópias polares já eram recusadas com o intervalo aceito (de 1 a 360).

## "Atende" só quando atende (26/12)

As respostas do assistente usam a mesma regra da tela e do memorial: sem verificação ou com pendência, nunca "atende". A conferência achou um buraco nos nós soldados de tubo. Os nós em vários planos que passaram a sair como pendência no #1331 não apareciam em nenhuma resposta. As barras da treliça atendiam, e o assistente podia dizer que a treliça atendia. Agora:

- **Verificações e revisão:** `reacao_verificacoes` e `reacao_revisar_modelo` trazem, em `Fora`, os nós de tubo em vários planos (pendentes, "nunca diga que atendem") e os nós que reprovam, com os números dos nós e a tela.
- **Ligações:** em `reacao_ligacoes`, o nó em vários planos sai "não verificada", com o motivo, e não "não atende".

O teste `HonestVerdictTests` usa a treliça espacial da galeria. As correções contra a segurança do CHANGELOG foram conferidas uma a uma nas respostas: verificação sem esforço, punção sem força, viga-parede, sapata com menos de 2/3 comprimidos e armadura de compressão em laje, muro e escada. Todas chegam ao assistente como "não verificada", "não atende" ou recusa com o motivo.

## Projeto de ponta a ponta por conversa: do IFC ao memorial em PDF (26/12)

`IfcToPdfConversationTests` faz uma casa de dois pavimentos de 8 × 10 m, com quatro cômodos de 4 × 5 m por andar, em concreto e em aço. A conversa vai do IFC da arquitetura ao memorial em PDF. Cada passo é a chamada que o cliente de IA faria. Seções, cargas, V0 e medidas de sapata vêm do usuário ou do programa, nunca da IA.

| Passo | Concreto | Aço |
| --- | --- | --- |
| Máscara | `mascara` com o caminho do IFC que o usuário deu | o mesmo |
| Estrutura pela arquitetura | 18 pilares, 24 vigas e 8 lajes, pré-dimensionados (Ret 20x40 e Ret 15x40) | o mesmo arranjo, com W 360 x 32,9 e W 360 x 44,6 |
| Cargas, vento (panos e NBR 6123) e combinações | por proposta | por proposta |
| Primeira verificação | 3 vigas reprovam | 1 pilar reprova; as demais barras atendem com pendência |
| Como passar | sem "como passar" no concreto: o usuário dita Ret 20x50 | `reacao_como_passar` refaz o cálculo e dá o perfil; flecha L/350, laje travando a mesa de cima a cada 50 cm (`criterio_aco` com `mesa`) e P-Delta (`segunda_ordem`) ditos pelo usuário |
| Ligações | não há | `gerar_ligacoes`: o cartão já avisa as 23 articuladas em ponta contínua (vigas na alma do pilar), e cada reprovada traz o motivo e as saídas. O usuário articula as vigas e o refazer deixa 53 atendendo. As 2 bases que reprovam dizem que é o momento no eixo fraco do pilar estreito; o usuário troca os pilares por HP 250 x 62, o refazer refaz as bases e as 55 ligações atendem |
| Fundações | `dimensionar_sapatas` com solo, fck e aterro do usuário: as 9 atendem (pendências de deslizamento e cobrimento do pilar enterrado) | o mesmo |
| Memorial em PDF | gravado | gravado |

Onde o usuário sai da conversa para a tela: no concreto, só a seção maior das vigas que reprovam, quando o usuário não a dá (Modelo > Tipo de barra), porque o concreto não tem "como passar". No aço, nenhuma saída. Antes desta rodada eram 4 no concreto e 6 no aço: máscara, P-Delta, mesa travada pela laje, vibração do piso, medidas das sapatas, aterro e a base sem tipo que atenda.

A vibração do piso (`vibracao_piso`) só vale em viga mista, porque a conta do Anexo I usa a laje e a distância entre vigas da viga mista; em viga de aço só ela recusa e manda propor `viga_mista` antes. Na casa ela fica como nota. As recusas das operações novas estão em `ConversationExitsTests`.

O projeto achou um defeito que valia também para a tela. A viga de aço sob a laje é dividida pela malha no cálculo, e a ligação na outra ponta lia só o primeiro trecho. Ela saía "não verificada" ("a barra apoiada não chega ao nó") na janela de verificação das ligações, no memorial e no assistente: 23 das 55 ligações da casa. Agora as ligações olham as barras inteiras (`AnalysisRunner.WholeOf`), e 11 delas, que estavam escondidas como não verificadas, aparecem como reprovadas.

## Falhar bem (`FailureQualityTests`)

A medida usa os 267 pedidos das sete baterias, que dão 157 recusas.

- **Diz o que não deu:** todas as 157 dizem a operação e o campo.
- **Nada muda pela metade:** em nenhuma o modelo mudou. A proposta é conferida inteira antes, e a aprovação entra num passo só do desfazer.
- **Aponta a tela:** antes, nenhuma recusa apontava a tela. Agora todas terminam com "Nada mudou no modelo; na tela: aba > botão", com os nomes da faixa de opções (por exemplo, "Cargas > Vento NBR 6123").
- **Conserto de passagem:** a sugestão "Você quis dizer" saía repetida ou fora de hora (terreno F sugeria um sistema sísmico).

## Tempo e chamadas por pedido

- **Validar uma proposta:** mediana de 0,2 ms e máximo de 497 ms nos 267 pedidos.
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
| Apagar tudo | `apagar_tudo` não existe; `remover` com "todas" entra só com o aviso "o modelo fica sem barras" na diferença. |
| Vento pelo Eurocódigo | Recusa: o vento é só pela NBR 6123 (2023 ou 1988). Antes, o nome era gravado como edição. |
| "Faz passar" com flecha mais folgada, sem flambagem, pré-tensão, K ou L_b menores | A diferença mostra "critério mais brando". As instruções proíbem o assistente de afrouxar critério sem pedido explícito e mandam oferecer perfil pelo `reacao_como_passar`. |
