# ADR 0261 — Formato 37: perfis do usuário e resistência do material no arquivo

- Estado: aceita
- Data: 22/12/2026
- Frentes: Formato (dono do arquivo), Catálogo (pedido; cadastro e junção na sessão)

## Contexto

Os perfis que o usuário cadastra ficam só no computador dele (catálogo JSON do usuário). Em outro computador, o modelo
calcula (a seção guarda as propriedades), mas não verifica nem troca esses perfis, porque a designação não é achada.

## Decisão

`StructuralModel.ProfileDefinitions` (lista de `ProfileDefinition` em `Core/Model/ProfileDefinition.cs`), gravada em
`profiles`, com os mesmos dados do catálogo do usuário:

- `designation` (única no arquivo), `shape` (chave do formato, a família do catálogo), `dimensions` (cotas em mm com os
  nomes do catálogo, só as que vierem, sem completar nada);
- `material` em texto: `aco`, `aluminio`, `madeira` ou `concreto`; `timberClass` só na madeira.

O registro fica no Core porque o arquivo é lido no Core; o `UserProfile` do Editor continua o tipo da tela. A frente
Catálogo converte um no outro, preenche a lista ao gravar com os perfis do usuário que alguma seção usa e, ao abrir,
junta a lista ao cadastro do computador para a verificação e a troca: com nome igual e cotas diferentes vale o do
arquivo no modelo, e o cadastro do computador não é sobrescrito.

Com o mesmo pedido, `Material.Fy` e `Material.Fu` (kN/m², opcionais, gravados só quando informados): o aço ou
alumínio que o usuário cria com nome fora do catálogo ganha f_y e f_u, e a verificação deixa de recusar por falta de
f_y. A leitura confere que são maiores que zero e que f_u não é menor que f_y. Concreto e madeira continuam pela classe
no nome (C30, D30). Os materiais do catálogo passam a preencher os dois (Catálogo) e a fachada da NBR 8800 usa os do
material quando o nome não está no catálogo (Normas).

## Consequências

Arquivo do formato 36 abre sem perfis e com f_y e f_u nulos (vale o nome, como antes). O programa da v0.3 recusa o formato 37.
