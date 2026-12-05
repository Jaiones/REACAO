# ADR 0092 — Auditoria das alterações do assistente

- **Situação:** proposta (aguarda aceite do João; a parte gravada no arquivo depende do consolidador, por mexer no `Reacao.Core`)
- **Data:** 04/12/2026
- **Frente:** IA (v0.3); completa a decisão 5 da ADR 0090

## Contexto

Quem usa o Reação precisa saber o que o assistente mudou no modelo, inclusive depois de fechar e abrir o arquivo. Hoje o `.reacao` não guarda histórico, e o formato é do núcleo (`ModelFile`, formato 7).

## Decisão

### 1. Na sessão (já neste PR)

- Cada passo do desfazer tem `Actor`: usuário ou assistente, com o cliente de IA e o identificador da proposta.
- A caixa de propostas (`AssistantInbox.Proposals`) guarda todas as propostas da sessão com a justificativa, a diferença, a situação e os itens aplicados.

### 2. No arquivo (pedido ao consolidador, formato 8)

Proposta para o núcleo: uma lista `assistente` no `.reacao`, só com as propostas **aplicadas** (inteiras ou em parte), cada uma com:

| Campo | Conteúdo |
| --- | --- |
| `data` | data e hora UTC da aprovação |
| `cliente` | nome do cliente de IA |
| `proposta` | identificador |
| `justificativa` | o pedido do usuário |
| `alteracoes` | as linhas aprovadas (alvo, antes, depois) |

- Edições do usuário não entram: quem grava o arquivo é o próprio usuário, e o histórico completo de edição não é objetivo do formato.
- Desfazer uma proposta aplicada antes de salvar tira a entrada; o registro mostra o que está no modelo salvo.
- Migração do formato 7: lista vazia.

## Consequências

- Até o formato 8, o registro some ao fechar o App (`docs/limitacoes.md`).
- O pedido ao núcleo vai em issue para o consolidador; esta frente não altera o `Reacao.Core`.
