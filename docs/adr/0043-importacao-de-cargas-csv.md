# ADR 0043 — Importação de cargas de tabela CSV

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-01

## Decisões

1. Fica no núcleo (`Reacao.Core.IO.LoadTableCsv`): é entrada de modelo, não é norma.
2. Uma linha por carga. Colunas `caso`, `tipo`, `alvo`, `direcao`, `valor` (obrigatórias) e `natureza`, `valor2`, `posicao`, `posicao2`, `projetada`. Cabeçalho obrigatório, ordem livre, com ou sem acento, nomes em inglês aceitos.
3. Tipos: `nodal`; em barras `uniforme`, `distribuida`, `pontual`, `momento`, `momento-distribuido`, `temperatura` (uniforme ou gradiente) e `alongamento`; `recalque` em nó apoiado; em cascas `pressao-casca` e `temperatura-casca`. Cargas em sólidos e em pontos ou lados de casca ficam de fora: dependem de geometria que uma linha de tabela não descreve bem.
4. Separador reconhecido pelo cabeçalho (ponto e vírgula, tabulação ou vírgula). Decimal com vírgula quando o separador não é vírgula — é o que o Excel em português grava.
5. **Tudo ou nada**: havendo erro em qualquer linha, o modelo não muda e o resultado lista linha e motivo.
6. O caso é achado pelo nome; se não existir, é criado com a natureza informada. Natureza diferente da que o caso já tem é erro.
