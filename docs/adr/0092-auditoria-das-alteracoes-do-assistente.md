# ADR 0092 — Auditoria das alterações do assistente

- **Situação:** proposta (aguarda aceite do João); a decisão 2 foi implementada no formato 8 (issue #90)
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

#### Recusadas e desfeitas ficam fora do arquivo (revisão de 08/12/2026)

Revisto a pedido do consolidador ("guardar também propostas recusadas ou desfeitas, se servir à auditoria"). Decisão: **não guardar no arquivo**.
- O registro do `.reacao` responde "o que o assistente mudou neste modelo salvo". Uma proposta recusada ou desfeita não mudou nada nele.
- Guardá-la poria no arquivo, que pode ser compartilhado e é público quando o projeto é, pedidos e justificativas que ninguém aceitou.
- Quem precisa do histórico da conversa tem o registro da sessão (`AssistantInbox.Proposals`, com a situação de cada proposta) e o próprio cliente de IA.
- Se um dia a auditoria pedir, a entrada ganha um campo de situação: mudança de formato, pelo consolidador.

#### Como ficou (formato 8, issue #90)

- **Núcleo:**
  - `AssistantEntry` e `AssistantChange` em `Reacao.Core.Model`, com os nomes da tabela no arquivo;
  - `StructuralModel.AssistantLog`;
  - `ModelFile` versão 8. Arquivo sem registro continua sem a chave `assistente`.
- **Editor:**
  - `ModelDocument.AssistantLog`, levado nos dois sentidos pelo `ModelBridge`;
  - o `Proposal.Apply` acrescenta a entrada no **mesmo passo do desfazer** que aplica as linhas aprovadas, com a data UTC da aprovação. Desfazer tira a entrada junto com a alteração, e refazer a devolve.
  - O registro não é tirado depois do `AssistantInbox`. Assim, entradas de arquivos abertos antes continuam e passos que saem do limite do desfazer não somem.
- **Mudança no `Reacao.Editor.Assistant`:** três linhas no `Proposal.Apply`, autorizadas pelo João e marcadas no PR para a frente de IA revisar.

## Consequências

- Desde o formato 8, o registro das propostas aplicadas fica no arquivo salvo.
- O pedido ao núcleo vai em issue para o consolidador; esta frente não altera o `Reacao.Core`.
