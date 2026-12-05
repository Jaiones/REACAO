# Servidor MCP do Reação (v0.3)

O `Reacao.Mcp` é um servidor do Model Context Protocol que um cliente de IA inicia como processo filho e fala com ele pela entrada e saída padrão. Arquitetura e decisões na ADR 0090.

## O que esta versão faz

Lê o modelo (um arquivo `.reacao` salvo ou, sem caminho, o modelo aberto no aplicativo, com as alterações não salvas) e propõe alterações ao modelo aberto. Nenhuma ferramenta grava arquivo nem altera o modelo: a proposta só entra se o usuário aprovar na tela (ADR 0091). Os testes conferem isso (`tests/Reacao.Mcp.Tests` e `tests/Reacao.Editor.Tests/AssistantProposalTests.cs`).

## Ferramentas

| Ferramenta | Entrada | Devolve |
| --- | --- | --- |
| `reacao_ler_modelo` | caminho absoluto do `.reacao`, ou vazio para o modelo aberto | contagens de nós, barras, apoios, cascas, sólidos, placas, casos, combinações, níveis e camadas |
| `reacao_listar_casos` | caminho | casos de carga com natureza, ocorrência, classes γ e ψ e quantidade de cargas |
| `reacao_listar_combinacoes` | caminho | combinações com tipo e cada caso com seu fator |
| `reacao_mensagens_verificacao` | caminho | erros, avisos e observações da verificação, com os elementos citados |
| `reacao_resultados` | caminho e, opcional, o nome de um estado | sem estado: o maior deslocamento de cada caso, combinação e envoltória. Com estado: deslocamentos de cada nó e, nos apoios, as reações. Para a envoltória: máximo e mínimo de cada deslocamento |

| `reacao_propor` | justificativa e operações (`acrescentar_no`, `mover_no`, `trocar_secao`, `acrescentar_carga_nodal`) | identificador, situação e a diferença de cada operação; fica pendente até a tela |
| `reacao_situacao_proposta` | identificador | Pendente, Aplicada, AplicadaEmParte (com os itens), Recusada ou Desatualizada |

Todo resultado diz o arquivo e o motor que o gerou. Os números de `reacao_resultados` são do solver; a IA não calcula nem arredonda nada.

## Limitações desta versão

- A tela de aprovação ainda não existe no aplicativo (com a Interface, pelo consolidador). Até lá, `reacao_propor` responde que o aplicativo não está aberto.
- Quatro tipos de operação; novos tipos entram um de cada vez.
- O registro do que o assistente alterou vive só na sessão até o formato 8 (ADR 0092).
- Resultados de placas, cascas e sólidos saem como o solver os entrega; a leitura detalhada deles fica para depois.
