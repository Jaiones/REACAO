# Servidor MCP do Reação (v0.3, PR 1: leitura)

O `Reacao.Mcp` é um servidor do Model Context Protocol que um cliente de IA inicia como processo filho e fala com ele pela entrada e saída padrão. Arquitetura e decisões na ADR 0090.

## O que esta versão faz

Só leitura. Ela abre um arquivo `.reacao` salvo e devolve o que ele contém ou o que o solver calcula sobre ele. Nenhuma ferramenta grava arquivo nem altera o modelo, e os testes conferem isso (`tests/Reacao.Mcp.Tests`, teste "Leitura nunca grava nem cria arquivo").

## Ferramentas

| Ferramenta | Entrada | Devolve |
| --- | --- | --- |
| `reacao_ler_modelo` | caminho absoluto do `.reacao` | contagens de nós, barras, apoios, cascas, sólidos, placas, casos, combinações, níveis e camadas |
| `reacao_listar_casos` | caminho | casos de carga com natureza, ocorrência, classes γ e ψ e quantidade de cargas |
| `reacao_listar_combinacoes` | caminho | combinações com tipo e cada caso com seu fator |
| `reacao_mensagens_verificacao` | caminho | erros, avisos e observações da verificação, com os elementos citados |
| `reacao_resultados` | caminho e, opcional, o nome de um estado | sem estado: o maior deslocamento de cada caso, combinação e envoltória. Com estado: deslocamentos de cada nó e, nos apoios, as reações. Para a envoltória: máximo e mínimo de cada deslocamento |

Todo resultado diz o arquivo e o motor que o gerou. Os números de `reacao_resultados` são do solver; a IA não calcula nem arredonda nada.

## Limitações desta versão

- Só arquivos `.reacao` salvos. O modelo aberto no aplicativo, com alterações não salvas, não é lido.
- Caminho absoluto e extensão `.reacao`, nada mais.
- Sem propostas, aprovação ou desfazer: vêm no PR 2.
- Resultados de placas, cascas e sólidos saem como o solver os entrega; a leitura detalhada deles fica para depois.
