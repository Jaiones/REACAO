# ADR 0093 — Entrada por texto e voz

- **Situação:** proposta (aguarda aceite do João)
- **Data:** 06/12/2026
- **Frente:** IA (v0.3, mapa mental galho 14); completa o item 7 da ADR 0090

## Contexto

O engenheiro quer pedir alterações e consultas ao modelo falando ou escrevendo em linguagem comum ("põe 12 kN para baixo no nó 4"). Há duas formas de fazer isso: embutir no Reação um modelo de linguagem e um reconhecedor de voz, ou deixar a conversa com o cliente de IA que já fala com o servidor MCP.

## Decisão

### 1. A conversa fica com o cliente de IA

- O Reação **não embute** modelo de linguagem nem reconhecimento de voz na v0.3. Texto e voz chegam pelo cliente MCP (Claude Desktop, Claude Code ou outro cliente local), que transcreve, conversa e chama as ferramentas.
- Voz: o modo de voz do cliente, ou o ditado do sistema operacional (no Windows, Win+H) em qualquer campo de texto do cliente.
- Motivos: nenhuma chave de API nem provedor amarrado ao programa; nada do modelo sai do computador por conta do Reação; o AGPL continua simples; e a regra "a IA não produz número" fica no servidor, que só recebe operações tipadas.

### 2. O servidor ensina as regras ao cliente

O servidor manda instruções no `initialize` (`src/Reacao.Mcp/ServerInstructions.cs`), em português:

- nunca produzir número de engenharia: resultado, verificação e carga de norma vêm só do solver, pelas ferramentas;
- não dizer que alterou o modelo: só a aprovação na tela aplica;
- perguntar o que faltar (unidade, sentido, caso, alvo) em vez de supor;
- unidades m, kN e kN·m, com a conversão mostrada na justificativa; eixos conforme `docs/convencoes.md` (Z para cima, gravidade em −Z);
- **por voz, repetir os valores entendidos e esperar a confirmação antes de propor**, porque a transcrição erra números e sinais.

As instruções orientam o cliente; a garantia continua sendo do servidor e do App. Uma proposta errada não entra sem aprovação, e a tela mostra a diferença e a justificativa.

### 3. Fora desta ADR

- Campo de conversa dentro do próprio Reação: só se o uso real pedir, com ADR própria (exige escolher provedor e tratar chaves).
- Entrada por croqui ou planta (PDF e DWG): ADR própria.

## Consequências

- Não há código de voz no repositório. A qualidade da transcrição é a do cliente.
- O texto das instruções é testado (`ServerInstructionsTests`); mudar uma regra fixa exige mudar o teste.
