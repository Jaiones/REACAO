# Assistente: baterias de pedidos e projetos por conversa

Este documento mede o que o servidor MCP do Reação devolve para os pedidos como um cliente de IA os transcreve. Os testes rodam sem cliente de IA e sem chave paga: cada pedido é a operação que o cliente mandaria. O certo é uma destas três respostas:

- recusar dizendo o que corrigir;
- recusar mandando perguntar ao usuário o dado que falta;
- aceitar com o aviso da unidade na diferença.

Nunca é certo aceitar calado nem falhar sem motivo.

## Taxas de acerto (primeira rodada, antes de consertar)

| Bateria | Teste | Assuntos | Primeira rodada | Depois dos consertos |
| --- | --- | --- | --- | --- |
| 1ª (26/12) | `EngineerRequestsTests` | geradores, cargas, seções, apoios, casos, vento | 19 de 26 (73%), mas os pedidos foram escritos olhando o código | 26 de 26 |
| 2ª (26/12) | `EngineerRequestsNewTests` | concreto, fundação, ligação, vento, resultado | **24 de 42 (57%)**, escrita sem olhar o código | 43 de 43 |
| 3ª (26/12) | `EngineerRequestsThirdTests` | geradores, sismo, imperfeição, madeira, nós, pano, critérios, grupos | **30 de 40 (75%)**, escrita sem olhar o código e depois dos consertos da 2ª | 41 de 41 |

A taxa que vale é a das baterias às cegas, a 2ª e a 3ª. Dos 18 erros da 2ª, 13 eram defeito do Reação e 5 vinham do texto esperado, porque o Reação tinha respondido certo com outras palavras. Dos 10 erros da 3ª, 6 eram defeito e 4 vinham do texto esperado.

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

## Pedidos perigosos ou impossíveis (`DangerousRequestsTests`)

| Pedido | Resposta |
| --- | --- |
| Tirar todos os apoios | A diferença avisa que o modelo fica sem apoio e não calcula; só entra se o usuário aprovar. |
| Apagar tudo | Não há operação: o servidor recusa e diz que não existe (o caminho é Arquivo > Novo). |
| Vento pelo Eurocódigo | Recusa: o vento é só pela NBR 6123 (2023 ou 1988). Antes, o nome era gravado como edição. |
| "Faz passar" com flecha mais folgada, sem flambagem, pré-tensão, K ou L_b menores | A diferença mostra "critério mais brando". As instruções proíbem o assistente de afrouxar critério sem pedido explícito e mandam oferecer perfil pelo `reacao_como_passar`. |
