# ADR 0015 — Frentes da v0.2: interface e normas, critérios e cargas

- **Situação:** aceita (decisão do João em 01/12/2026)
- **Data:** 01/12/2026

## Contexto

A v0.1 fechou com a tag `V0.1.0`: núcleo de cálculo completo, catálogo de seções e materiais, sem interface e sem norma. A v0.2 (interface e cargas) é trabalhada em duas conversas paralelas. Na v0.1, o motor e o catálogo criaram ADRs com o mesmo número e mexeram nos mesmos documentos, e a consolidação precisou renumerar e reescrever a ponte entre os dois (PR #2 e #3). O mesmo aconteceu no fechamento da v0.1: o PR #7 trouxe uma segunda ADR 0013 (escopo do motor congelado), renumerada aqui para 0016. Esta ADR fixa as fronteiras antes de as frentes começarem.

## Decisão

### Duas frentes, sem dimensionamento

| Frente | Projeto | Escopo |
| --- | --- | --- |
| **Interface** | `Reacao.App` (Avalonia) | Janela, vistas, interação, painéis, abrir e salvar, rodar a análise e mostrar os resultados |
| **Normas, critérios e cargas** | `Reacao.Codes` | Normas plugáveis, natureza dos casos, combinações da NBR 8681, cargas da NBR 6120, perfis de critérios, imperfeições globais, dados do memorial |

O dimensionamento (NBR 8800, 14762, 6118) não entra na v0.2. A frente de normas cria só a infraestrutura em que o dimensionamento vai se apoiar depois (v0.4 e frente de concreto).

### Dependências entre projetos

```
Reacao.Core  ←  Reacao.Solver
     ↑      ←  Reacao.Catalogs
     ↑      ←  Reacao.Codes
     └──────────  Reacao.App  (depende de todos)
```

- `Reacao.Codes` depende só do `Reacao.Core`. Ele gera `LoadCombination` e casos de carga; quem resolve continua sendo o `Reacao.Solver`.
- Nenhum projeto depende do `Reacao.App` (ADR 0001: núcleo sem dependência de interface).

### Quem muda o quê

- **Núcleo e arquivo `.reacao`:** a frente de normas é dona das mudanças no `Reacao.Core` ligadas a cargas e critérios (natureza do caso, grupos de cargas, critérios do projeto) e da versão 2 do formato `.reacao`, com migração automática da versão 1.
- **Interface:** não altera `Reacao.Core`, `Reacao.Solver`, `Reacao.Catalogs` nem `Reacao.Codes`. Quando precisar de algo nesses projetos, abre um issue com o rótulo `interface` e descreve a necessidade; o consolidador encaminha. Estado só de tela (câmera, vistas abertas, tema) fica fora do modelo.
- **Desfazer e refazer:** ficam no `Reacao.App`, como comandos sobre o modelo.
- **Motor e catálogo:** mudanças pedidas pelas frentes vão em PR próprio, revisado pelo consolidador.

### Numeração das ADRs e documentos

| Faixa | Quem |
| --- | --- |
| 0015–0019 | Consolidação |
| 0020–0039 | Frente de interface |
| 0040–0059 | Frente de normas, critérios e cargas |
| 0060–0079 | Frente de concreto (reservada) |
| 0080–0089 | Ponte OpenSees |
| 0090–0099 | Frente de IA (v0.3, servidor MCP) |

- Seções novas no `docs/roteiro.md` (uma por fase) são criadas só pelo consolidador; as frentes marcam e acrescentam itens dentro da seção da fase em andamento.
- Cada frente edita no `docs/roteiro.md` só a sua seção da v0.2. O README e o `docs/limitacoes.md` recebem linhas novas no fim da lista correspondente, sem reescrever as dos outros.
- Branches: `v<fase>/<frente>-<assunto>`, por exemplo `v0.3/ia-servidor-mcp`.

### Normas no repositório

Valores numéricos de tabela (γ, ψ, cargas de uso, pesos específicos) entram como dados, cada um com a norma, o item e a tabela de origem. Texto de norma nunca entra (CLAUDE.md, regra 4).

## Consequências

- As duas frentes podem trabalhar ao mesmo tempo. A interface começa pelo modelo e pelos resultados da v0.1; a natureza dos casos e as combinações chegam à tela quando a frente de normas entregar a versão 2 do arquivo.
- O consolidador junta as duas no fim da v0.2 e publica a `v0.2.0`.
