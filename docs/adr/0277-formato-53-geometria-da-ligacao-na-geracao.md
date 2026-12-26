# ADR 0277 — Formato 53: geometria das barras da ligação na geração

- Status: aceita
- Data: 26/12/2026
- Frente: Ligações (PR de formato aberto pela frente Ligações com o acordo do coordenador, porque a frente Formato não estava ativa)

## Contexto

A ligação gerada guarda as peças medidas na geometria do momento em que foi gerada: cortes, cartelas e cordões dependem dos ângulos entre as barras. Se o usuário move um nó ou gira uma barra depois, a ligação continua no arquivo com as peças antigas, e nada avisa. A frente Bugs achou o caso, e ele está na lista do que pode passar contra a segurança. A frente Revit achou outro caso no galpão IBLab: os montantes da viga lateral foram girados 90° depois que as ligações já tinham sido geradas.

## Decisão

- `SteelConnection.Generated` (`connections[].generatedGeometry`) é uma lista de `GeneratedMember(Member, X, Y, Z, Roll)`. Cada item guarda a direção unitária de uma barra da ligação, saindo do nó, e o giro dela em torno do próprio eixo, em rad. O campo é opcional; uma ligação sem ele vem de arquivo antigo ou foi montada sem a marca.
- A marca é gravada quando a ligação entra no modelo: na geração e no "acrescentar todas" (`ConnectionEdits.AddAll`), ao acrescentar uma ligação (`ConnectionEdits.Add`), e na proposta do assistente. A troca de uma ligação (`Replace`) nunca grava marca nova: fica a da ligação gravada, para que mudar uma medida não esconda a pendência. Abrir e salvar um arquivo antigo também não marca nada; só gerar as ligações de novo marca.
- A conferência (`ConnectionStamp.Changed`) compara apenas os ângulos entre as barras da ligação e o giro de cada uma, com tolerância de 0,5°. Mover, copiar, girar ou espelhar a estrutura inteira não muda nada disso. No espelho, o giro pode trocar de sinal, e isso não conta como mudança.
- Na verificação de ligações, uma mudança abre a pendência `ligacao.pendencia.geometria`, "a geometria mudou desde a geração da ligação", com o que mudou. A pendência aparece onde as outras pendências de ligação aparecem: na tela, no memorial e no assistente.
- Ao dividir uma barra, a marca segue o trecho que chega ao nó (`WithMembers`).

## Consequências

- Ligações de arquivos anteriores ao formato 53 não têm marca e não ganham a pendência. Ao abrir um desses arquivos, o aviso das correções contra a segurança (item 45, #1447) seleciona os nós das ligações sem marca e pede para gerá-las de novo se algum nó foi movido depois da geração. Continuam valendo as conferências que já existiam: barra que não chega ao nó, interferência entre chapas e chapa que cruza barra vizinha (#1435). Gerar as ligações de novo grava a marca.
- O IFC, o CSV e o DXF não levam o campo.
