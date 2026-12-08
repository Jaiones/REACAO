# ADR 0091 — Propostas do assistente e canal com o App

- **Situação:** proposta (aguarda aceite do João)
- **Data:** 04/12/2026
- **Frente:** IA (v0.3); detalha as decisões 2 a 4 da ADR 0090. A tela fica com a Interface, pelo consolidador.

## Contexto

A ADR 0090 definiu que o servidor MCP propõe, o usuário aprova na tela e a parte aprovada entra como um passo do desfazer. Faltava dizer o formato da proposta, onde ela é validada, o que acontece se o modelo mudar antes da aprovação e como o servidor fala com o App.

## Decisão

### 1. Operações tipadas, só com dados de entrada

Primeiro conjunto (`Reacao.Editor/Assistant/Proposals.cs`), cada um com o campo `tipo`:

| Tipo | Campos | Edição usada |
| --- | --- | --- |
| `acrescentar_no` | x, y, z (m) | `ModelEdits.AddNode` |
| `mover_no` | no, x, y, z (m) | `PropertyEdits.SetNodes` |
| `trocar_secao` | barras, secao (designação do modelo ou do catálogo) | `ModelEdits.SetSection` |
| `acrescentar_carga_nodal` | caso, nos, fx, fy, fz, mx, my, mz (kN, kN·m, eixos globais) | `LoadEdits.AddNodal` |

- As operações reaproveitam as edições que a tela já usa; não há caminho novo de escrita no modelo.
- Uma proposta leva só dados de entrada vindos do pedido do usuário, mais uma justificativa (o pedido de onde vêm os valores), que a tela mostra junto da diferença. Resultado, esforço ou verificação nunca vão numa proposta.
- Novos tipos entram por PR, um de cada vez, com teste.

### 2. Validação na chegada

- O App valida a proposta contra o documento aberto, em sequência (uma operação pode usar o nó criado pela anterior). Alvo inexistente, número não finito, seção desconhecida, caso inexistente ou carga nula recusam a proposta inteira, com o motivo, e ela não entra na caixa.
- Sem limite de operações nem de alvos (revisão de 08/12/2026, a pedido do João: um galpão treliçado passa de 3000 barras). Os limites antigos, 200 operações e 1000 alvos, impediam o uso real; a proteção que fica é a validação de cada operação e a aprovação na tela.

### 3. Diferença guardada e proposta desatualizada

- Na chegada, cada operação gera as linhas da diferença (alvo, valor de agora, valor proposto). É isso que o usuário vê.
- Na aprovação, o Editor recalcula a diferença de cada item aprovado sobre o documento atual. Se não for igual à que o usuário viu (ele editou o modelo no meio), nada é aplicado e a proposta fica **Desatualizada**. O assistente consulta a situação e propõe de novo.

### 4. Aplicar é ato da tela

- Nenhuma ferramenta MCP aplica. O "aplicar" da ADR 0090 é a aprovação na tela: `AssistantInbox.Approve` aplica os itens escolhidos como um único `EditCommand` (`edit.assistantProposal`), com `Actor` do assistente (cliente e identificador da proposta).
- Aprovação parcial é por item (operação). A recusa não toca no modelo nem no histórico.
- Situações: Pendente, Aplicada, AplicadaEmParte, Recusada, Desatualizada.

### 5. Canal local

- `System.IO.Pipes` com o nome `reacao-assistente-<usuário>`: named pipe no Windows, socket de domínio no Linux e no macOS. `PipeOptions.CurrentUserOnly`: só processos do mesmo usuário conectam.
- Uma linha JSON por mensagem. Pedidos: `documento` (o modelo aberto, com alterações não salvas, mais a versão e o arquivo), `propor` e `situacao`. O canal não tem pedido que altere o modelo.
- O App hospeda (`AssistantChannelHost`); um App por usuário. Se o canal já estiver ocupado, o segundo App não escuta e segue normal.
- **Revisão de 08/12/2026 (limitações da v0.3): continua um canal por usuário, não um por janela.** Com um canal por janela, o cliente de IA teria de escolher a janela, e o usuário teria de dizer qual a cada pedido; com um só, o assistente sempre lê e propõe para o mesmo modelo, e a resposta de leitura diz qual arquivo é. A janela que não atende diz qual atende: o pedido `janela` do canal devolve o arquivo aberto na janela que atende, e a barra de status mostra "o assistente atende a janela do Reação com <arquivo>". Para trocar de janela, basta fechar a que atende e reabrir a outra.
- Sem `caminho`, as ferramentas de leitura do PR 1 leem o modelo aberto pelo canal.

### 6. Erros que a IA lê

Erros para o usuário saem como `McpException`: o SDK esconde a mensagem das demais exceções, e a IA ficaria sem saber o motivo.

## Fora desta ADR

- A tela (painel de propostas pendentes, diferença, aprovar e recusar por item, marca "feito pelo assistente" no desfazer e a tradução de `edit.assistantProposal`): com a Interface, pelo consolidador.
- Analisar uma proposta antes de aprovar (o solver numa cópia): entrou depois, como a ferramenta `reacao_analisar_proposta` (06/12/2026), que não cria proposta nem altera nada.
- Auditoria gravada no arquivo: ADR 0092.

## Consequências

- Tudo que é regra (validação, diferença, aplicação, situação) fica no `Reacao.Editor` e é testado sem tela.
- Até a Interface ligar o host no App, as propostas só funcionam nos testes; o servidor responde que o App não está aberto.
