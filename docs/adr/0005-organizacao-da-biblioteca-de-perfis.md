# ADR 0005 — Organização da biblioteca de perfis

- **Situação:** aceita
- **Data:** 2026-11-30
- **Decisor:** João Ribeiro

## Contexto

O catálogo tem 12 arquivos de dados, um por fonte (fabricante ou norma), com 2.964 perfis. Para escolher um perfil, o usuário pensa primeiro no tipo de produto e no formato, e só depois no fabricante, como no CYPE 3D: material ou fabricação, formato do perfil, série e perfil. A organização por fonte também esconde quais formatos ainda faltam.

## Decisão

A biblioteca de perfis tem três níveis acima do perfil:

1. **Fabricação:** aço laminado, aço soldado, aço formado a frio, madeira, alumínio, concreto e genérico.
2. **Formato:** I, U, cantoneira, tubo, U enrijecido, Z, cartola etc. (`ProfileShape`).
3. **Série:** uma família de um catálogo, identificada pelo fabricante ou norma (por exemplo "Gerdau — W").

Como fica no código e nos dados:

- Cada família do arquivo de dados ganha o campo `fabricacao` (`laminado`, `soldado`, `formado-a-frio`, `madeira`, `aluminio`, `concreto` ou `generico`). Sem o campo vale a fabricação usual do formato.
- Os arquivos continuam **um por fonte**, para manter a rastreabilidade com o documento de origem. A organização por fabricação e formato é uma vista (`ProfileLibrary`), montada sobre os catálogos embutidos e os do usuário.
- Tubos com costura ficam em formado a frio; tubos de solda helicoidal, em soldado; barras, em laminado.
- O mesmo formato pode aparecer em mais de uma fabricação: o I de mesas paralelas é laminado (W, HP) e soldado (CS, CVS, VS).

## Consequências

- A interface de escolha de perfil (v0.2) segue a ordem fabricação, formato, série e perfil, e o cadastro de perfil do usuário entra na série certa só com formato, fabricação e cotas.
- `ProfileLibrary.MissingShapes` e a tabela de `docs/catalogos.md` mostram os formatos sem série.
- Madeira, alumínio, concreto e genérico existem como grupos vazios até terem séries.
- Formato novo exige um valor em `ProfileShape`, a seção paramétrica e o rótulo na biblioteca.
