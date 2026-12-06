# ADR 00191 — Pares de contraventamento

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-06
- Frente: motor, a pedido do consolidador (issue #101, item 2)

## Contexto

As barras de um só sentido saem da estrutura quando ficariam com o esforço que não resistem. Num X de tirantes só de tração, sob carga só vertical, os pilares encurtam e as duas diagonais comprimem: saem as duas. A 1ª ordem resolve esse caso desde a issue #102 (a direção fica sem carga), mas a 2ª ordem, a flambagem e a modal ficam sem rigidez lateral e acusam perda de rigidez, embora na estrutura real uma das diagonais entre assim que há deslocamento lateral. O CYPE 3D trata isso com tirantes declarados aos pares.

Cabe no escopo congelado do motor (ADR 0016): não é formulação nova, é uma regra a mais no conjunto ativo das barras de um só sentido.

## Decisões

1. **Dado no modelo.** `StructuralModel.BracingPairs` é uma lista de `BracingPair(MemberA, MemberB)`, com `AddBracingPair` e `RemoveBracingPair`. O par aceita duas barras diferentes do modelo, de treliça, de um só sentido (o mesmo nas duas), e cada barra entra em um par só. O dado vem pela API: o arquivo do modelo não muda nesta ADR; gravar os pares fica com a frente de Normas (formato). Enquanto isso, `AnalysisModel.Build` leva os pares do modelo do usuário para o modelo de análise.

2. **Regra.** Quando, no estado de um caso, as duas barras do par estão no sentido proibido, as duas continuam ativas com metade da rigidez axial. Com uma só no sentido proibido, ela sai e a outra trabalha inteira; com nenhuma, as duas trabalham inteiras. Assim o X mantém, nos três estados, a rigidez lateral de pelo menos uma diagonal inteira (duas metades em sentidos opostos somam uma).

3. **Onde vale.** No conjunto ativo da 1ª ordem (`LinearStaticAnalysis.Run`) e do P-Delta, e, por herdarem esse estado, na flambagem e na modal com caso de rigidez. A modal sem caso de rigidez continua linear, com todas as barras inteiras. A construção por etapas e os grandes deslocamentos não usam a regra (o conjunto de barras desligadas neles tem outro sentido).

4. **Sem par, nada muda.** Modelos sem pares dão os mesmos resultados de antes, inclusive o erro de perda de rigidez do X todo frouxo na flambagem.

5. **Aviso.** O resultado traz a observação `PARES_COM_MEIA_RIGIDEZ` com as barras; elas deixam de aparecer em `BARRAS_DESLIGADAS`.

## Alternativas descartadas

- **Meia rigidez só na rigidez tangente** (flambagem, 2ª ordem, modal), com as diagonais sem esforço na 1ª ordem: seria mais fiel ao tirante, mas o P-Delta calcula os esforços com a mesma rigidez que monta, e a separação pediria um estado de referência por barra. Fica para quando houver necessidade.
- **Uma diagonal inteira e a outra fora:** dá a mesma rigidez lateral, mas é assimétrico e a carga vertical passa a deslocar o quadro para o lado.
- **Meia rigidez sempre** (o método geral do CYPE): muda os resultados de quem hoje calcula com uma diagonal tracionada inteira.

## Consequências

- No caso só de gravidade, as diagonais do par aparecem com uma compressão pequena (metade da rigidez vezes o encurtamento entre os nós; menos de 0,1% da carga do pilar no teste), apesar de serem só de tração. É o preço da simplificação e está dito na observação.
- A flambagem do X só com gravidade passa a dar carga crítica finita: no quadro de pilares biarticulados do teste, P_cr = k·h/2, com k a rigidez lateral de uma diagonal.
- Falta o formato (Normas) e a tela para declarar os pares (Interface, provavelmente junto do lançamento do contraventamento em X).
- Limite: o par vale para barras de treliça; a posição do alongamento axial dentro da barra com meia rigidez é interpolada com a rigidez inteira (não afeta nós nem esforços).
