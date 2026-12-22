# ADR 0263 — Formato 39: efeito construtivo na análise

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Motor (pedido, #811), Interface A (caixa na tela)

## Contexto

O Motor passou a calcular o efeito construtivo (#811): os casos permanentes entram pavimento a pavimento, cada andar
carregando só a estrutura construída até ele. A escolha `AnalysisSettings.ConstructionSequence` existia só na sessão e
se perdia ao fechar o arquivo.

## Decisão

Campo `constructionSequence` (booleano) no bloco `analysis`, gravado só quando é verdadeiro. Ausente vale falso (carga
de uma vez), que é o comportamento de todos os arquivos anteriores.

## Consequências

Arquivo do formato 38 abre sem efeito construtivo. O programa da v0.3 recusa o formato 39. A Interface A põe a caixa
na tela de análise.
