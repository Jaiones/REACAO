# 12. Demonstração do assistente: do pedido ao memorial em PDF

Dois roteiros curtos para mostrar o assistente a quem nunca usou o Reação: um galpão e um prédio, do pedido em
português ao memorial em PDF. Cada passo chega como proposta no painel **Modelo > Assistente**. Antes de aprovar,
o cartão mostra o que muda: uma linha por barra, apoio, caso ou carga, com o valor de antes e o de depois.
**Comparar antes e depois** calcula as duas versões, sem mudar o modelo, e mostra os maiores valores do solver.
Os dois roteiros são os testes `AssistantRoutesTests` do repositório; se um deles quebrar, o teste avisa.

Antes de começar, abra o Reação com um projeto novo e conecte o assistente (capítulo 10 e [docs/mcp.md](../mcp.md)).

## Galpão em Belém

| Você pede | O cartão mostra | O que conferir |
|---|---|---|
| "Crie um galpão de 20 × 40 m em Belém, pé-direito 6 m, cumeeira a 8 m, módulos de 5 m, três terças por água, pilares e vigas W 360 x 32,9, terças W 150 x 13,0, MR250, base rotulada." | **Galpão gerado**: cada pilar, viga, terça e tirante com a posição e o perfil; cada base com o apoio | Se faltar um perfil, o assistente pergunta antes de propor: ele não escolhe por você |
| "Telhas e terças pesam 0,3 kN/m nas terças; sobrecarga de 0,5." | **Casos de carga novos** (G com peso próprio, Q) e **Cargas nas barras**, terça por terça | As cargas são as que você disse, no caso que você disse |
| "Feche as paredes e a cobertura com panos e gere o vento do local, Cpi 0,2, a 0° e 90°." | **Panos de carga** e **Vento gerado (NBR 6123)**: V0 pelo mapa de isopletas, S1, S2, S3 e um caso por direção | O V0 vem do mapa da norma pela posição de Belém, não do assistente |
| "Gere as combinações." | **Combinações (NBR 8681)**, uma linha por combinação | Os coeficientes são os da norma |
| "Troque os perfis pelo mais leve que atende." | **Perfis mais leves que atendem**: perfil e massa de cada grupo, antes e depois | Aprovar é um passo só do desfazer |
| "Grave o memorial em PDF na pasta Documentos\Obras." | O assistente devolve o caminho do PDF | O PDF tem o mesmo texto do memorial da tela |

## Prédio de concreto de 5 andares

| Você pede | O cartão mostra | O que conferir |
|---|---|---|
| "Crie um prédio de concreto com 3 vãos de 5 m em X, 2 em Y e 5 andares de 3 m; pilares 30 × 60, vigas 20 × 50, C30, base engastada." | **Prédio de concreto gerado** e **Lajes e paredes novas** (uma laje de 12 cm por andar) | Peça as lajes junto, se quiser o peso delas no modelo |
| "Revestimento de 1,5 kN/m² e sobrecarga de 2 kN/m² nas lajes." | **Casos de carga novos** e **Cargas nas lajes** | |
| "Gere o vento de Belém nas quatro fachadas, categoria IV, grupo 2, Cpi 0." | **Panos de carga** e **Vento gerado (NBR 6123)** | |
| "Gere as combinações." | **Combinações (NBR 8681)** | |
| "Ponha sapatas de 2,4 × 2,4 × 0,6 m, fck 30, solo de 300 kPa, sob cada pilar." | **Fundações**, uma por pilar, com as medidas dadas | A verificação é a da janela de Fundações, pelas reações do cálculo |
| "Grave o memorial resumido em PDF." | O caminho do PDF | |

## Barra que não passa

Pergunte "por que a barra 12 não passa?" e "como faço passar?". O assistente mostra a verificação que governa, com o
item da norma e a trilha, e até três perfis da mesma família que atendem. Cada perfil é conferido com o cálculo
refeito, porque num pórtico o perfil mais rígido pode puxar mais esforço. Para cada um aparece o peso a mais na
barra. A troca só entra no modelo se você aprovar a proposta.

## Quando o Reação não faz o que se pediu

O assistente só propõe o que o programa tem. Uma operação ou um campo que não existe é recusado com o motivo. Por
exemplo, ao pedir "gere uma escada", a resposta diz que `gerar_escada` não existe e lista as operações que existem.
O assistente deve dizer isso a você numa frase, em vez de montar uma aproximação com outras operações. Se ele
montar mesmo assim, a proposta aparece no cartão, e nada entra no modelo sem a sua aprovação.
Também não há número de engenharia vindo do assistente: esforços, verificações e cargas de norma vêm do solver
e das normas do programa.
