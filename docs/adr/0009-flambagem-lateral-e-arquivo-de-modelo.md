# ADR 0009 — Flambagem lateral com torção e arquivo de modelo

- Situação: aceita
- Data: 2026-11-30

## Contexto

Dois itens que cruzam módulos estavam abertos: o 7º grau de liberdade (empenamento), necessário para a flambagem lateral de vigas, e o arquivo de modelo, de que a interface e o servidor MCP dependem.

## Decisões

1. **O modelo global continua com 6 graus de liberdade por nó.** O empenamento impedido por barra já existia (rigidez de torção não uniforme condensada no elemento). Levar o 7º grau de liberdade ao modelo inteiro mexeria em todas as análises para atender a um caso: a continuidade do empenamento entre barras.
2. **A flambagem lateral com torção é uma análise à parte** (`LateralBucklingAnalysis`): recebe a linha de barras de uma viga e o resultado de um caso de carga, monta um modelo de viga de parede fina com 4 graus de liberdade por estação (deslocamento lateral, sua derivada, torção e sua derivada, que é o empenamento) e devolve o fator crítico do carregamento. Dentro dessa análise o empenamento é contínuo ao longo da viga e pode ser impedido em qualquer contenção. Atende o que a verificação de vigas de aço precisa: momento crítico para qualquer diagrama de momentos, contenções intermediárias e altura da carga, sem depender de coeficientes tabelados.
3. **Limites assumidos:** seção duplamente simétrica, sem esforço normal (viga-coluna) e sem interação entre vigas vizinhas (cada linha de barras é analisada sozinha, com as contenções informadas). A altura da carga vale para todas as forças transversais, inclusive reações em estações sem contenção de torção.
4. **Arquivo `.reacao`:** JSON em UTF-8, gravado e lido por `Reacao.Core.IO.ModelFile`, com campo `format` (hoje 1). Guarda o modelo completo e nada de resultados. Materiais e seções ficam em tabelas e as barras e cascas apontam para elas por índice. Ligações rígidas são gravadas como `null` (JSON não tem infinito). Um arquivo de formato mais novo que o do programa é recusado com mensagem clara; mudanças de formato terão leitura das versões antigas.
5. **O arquivo não guarda unidades.** O núcleo trabalha com unidades consistentes (`docs/convencoes.md`); a interface grava as preferências de unidade e de exibição por conta própria, em campo que o núcleo ignora ou em arquivo ao lado. Fica para a ADR da interface.
6. **Malha de contorno qualquer:** triangulação de Delaunay por inserção (Bowyer e Watson) com a cavidade tomada por vizinhança, o que a mantém correta com pontos sobre um mesmo círculo. O contorno é conferido no fim; se algum trecho não virou lado de triângulo, a rotina recusa a malha em vez de entregar uma errada.
7. **Protensão em laje:** o cabo é uma poligonal sobre uma linha de nós da malha; as cargas equivalentes são as forças de desvio em cada nó e as de ancoragem, autoequilibradas. Não há elemento de cabo.
8. **Matrizes esparsas no que faltava:** a análise harmônica usa fatoração complexa simétrica em perfil; os grandes deslocamentos montam em matriz esparsa e, acima de 600 incógnitas, resolvem com a parte simétrica da tangente (o resíduo continua exato; o Newton gasta alguma iteração a mais).

## Limites que continuam

> Lista superada pela ADR 0012, que traz o que foi resolvido depois e os limites atuais.

- Grandes deslocamentos em casca: a rigidez tangente por diferenças centrais custa cerca de 2 ms por elemento por iteração. Serve a centenas de elementos, não a milhares.
- Rótula com interação N–M: plástica perfeita, um eixo de flexão por rótula.
- Comprimento de arco: só cargas nos nós.
- Protensão em área do exemplo 2-020 do SAP2000: sem os dados de entrada, não foi reproduzido; a rotina foi validada pelo balanceamento de cargas.
