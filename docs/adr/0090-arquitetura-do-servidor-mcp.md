# ADR 0090 — Arquitetura do servidor MCP: processo próprio, propostas aprovadas na tela

- **Situação:** proposta (aguarda aceite do João)
- **Data:** 04/12/2026
- **Frente:** IA (v0.3, mapa mental galho 14); a parte de tela será combinada com a Interface pelo consolidador

## Contexto

A v0.3 põe um assistente de IA para ler, propor e analisar modelos do Reação. Três regras de projeto (CLAUDE.md e ADR 0017) limitam o desenho:

- **A IA nunca produz número de engenharia.** Quem calcula é o solver. Tudo que o assistente faz é proposta, e só entra no modelo depois da aprovação do usuário.
- **O `Reacao.Editor` é dono do documento aberto.** Desfazer, refazer e as transações já estão no `DocumentHistory`, e a interface lê o mesmo objeto. Qualquer escrita que contorne esse histórico quebra o desfazer e deixa a tela desatualizada.
- **O núcleo não depende de interface** (ADR 0001), e o `Reacao.Editor` também não depende de tela. O servidor MCP entra no mesmo nível do App, sem obrigar o App a conhecê-lo.

O cliente de IA (Claude Desktop, Claude Code ou outro) inicia o servidor como processo filho e fala com ele por entrada e saída padrão. Assim, o servidor é um programa de console próprio, não uma janela.

## Decisão

### 1. Onde o servidor roda

- Projeto novo `Reacao.Mcp`: programa de console em .NET 10, transporte **stdio**. Sem HTTP na v0.3.
- Ele **não roda dentro do `Reacao.App`**. Depende de `Reacao.Editor` (e, por ele, de `Core`, `Solver`, `Catalogs`, `OpenSees`), e o App não depende de `Reacao.Mcp`.
- Há dois modos, decididos pelo que está aberto:
  - **Sem o App aberto:** o servidor lê arquivos `.reacao` salvos, só para leitura e análise. Nada é gravado.
  - **Com o App aberto:** o App é a única autoridade sobre o modelo vivo. O servidor conversa com ele por um canal local (named pipe no Windows, socket de domínio Unix no Linux e no macOS), com mensagens JSON. O canal entra no PR 2, junto com as propostas.
- O servidor nunca grava um `.reacao` por conta própria. Gravar continua sendo ato do usuário, pelo App.

### 2. Ferramentas

| Grupo | Exemplos | Entra no PR |
| --- | --- | --- |
| Ler | modelo (nós, barras, apoios, cargas), casos, combinações, resultados do motor, mensagens da verificação | 1 |
| Propor | criar uma proposta de alteração do modelo, sem aplicar | 2 |
| Aplicar | aplicar uma proposta **já aprovada** na tela | 2 |
| Analisar | rodar o solver sobre o modelo atual ou sobre uma proposta pendente, em cópia | 2 |

- Toda ferramenta de leitura devolve, junto do dado, o **arquivo ou a versão** de onde veio, e o motor que gerou o resultado (ADR 0017, decisão 5).
- Nenhuma ferramenta aceita um resultado como entrada. Resultado só vem do solver.

### 3. Proposta é dado, não texto livre

- Uma proposta é uma lista de **operações tipadas** sobre o modelo (por exemplo, trocar a seção de uma barra, criar uma carga nodal, mudar o caso ativo). Cada operação tem o alvo (identificador estável), o valor atual e o valor proposto.
- O servidor valida a proposta contra o modelo: o alvo existe, o valor tem a unidade e o tipo certos, e a operação é permitida. Operação inválida é recusada com a razão, antes de aparecer na tela.
- Uma proposta não contém resultado, número de verificação nem valor calculado pela IA. Se o usuário pedir um número de engenharia, a resposta é uma análise do solver, nunca uma edição.
- Propostas ficam **pendentes no App**, não no servidor. Assim, a aprovação é sempre feita na tela, e o servidor não guarda estado que o usuário não vê.

### 4. Aprovação na tela

- O App mostra a proposta como **diferença**: alvo, valor atual, valor proposto, e o efeito previsto (quais barras, casos e combinações mudam).
- O usuário aprova ou recusa. Aprovação parcial (item a item) é permitida; a parte aprovada vira um só passo.
- Aprovada, a proposta entra no `Reacao.Editor` como **uma transação** no `DocumentHistory`, com um único `EditCommand`. Assim o desfazer volta tudo de uma vez, como qualquer outra edição.
- Recusada, nada entra no histórico nem no modelo. A recusa também fica registrada na sessão.

### 5. Auditoria: quem alterou o quê

- `EditCommand` ganha o campo **`Actor`**: `Usuário` ou `Assistente`. Para o assistente, guarda o nome do cliente de IA e o identificador da proposta. O padrão continua sendo `Usuário`, então o código existente não muda de comportamento.
- O passo do desfazer aparece na interface marcado como **"feito pelo assistente"**, com o nome do cliente.
- A gravação desse registro no arquivo `.reacao` (quem alterou o quê, em que data, em qual sessão) entra com um formato novo. A escolha do formato e a migração ficam para a ADR 0092, no PR 2. Até lá, o registro vive na sessão e some ao fechar o App. Isso está escrito como limitação, não como comportamento final.

### 6. Pacote MCP

- **Pacote:** `ModelContextProtocol` (NuGet, 2.4.0), o SDK oficial para C#, mantido em conjunto pela Microsoft e pela Anthropic, no repositório `modelcontextprotocol/csharp-sdk`.
- **Licença:** Apache-2.0. Conferido no nuspec do pacote 2.4.0 (`license` do tipo `expression`). Apache-2.0 é compatível com AGPL-3.0: o Reação, sob AGPL, pode usar e distribuir o pacote, e o conjunto segue a AGPL. As obrigações que restam são manter a licença Apache-2.0 e o arquivo `NOTICE` do pacote, se ele tiver um, junto da distribuição, e marcar as alterações. Uma busca anterior indicou MIT; a conferência direta no pacote mostrou Apache-2.0, e é essa que vale.
- **Versão:** a versão estável mais recente que suporte .NET 10, fixada no projeto (nada de faixa aberta). O SDK ainda muda entre versões; a escolha exata e a data ficam registradas no PR 1.
- O pacote fica **só** no `Reacao.Mcp`. Os projetos de cálculo continuam sem dependência de IA.

### 7. Fora desta ADR

- **Entrada por texto e voz:** o cliente de IA faz a transcrição e a conversa; o servidor recebe só operações tipadas. Ganha ADR própria.
- **Entrada por croqui ou planta (PDF e DWG):** leitura de arquivo e interpretação de geometria. Ganha ADR própria, com a questão de direitos autorais das plantas.
- **Scripts (API C# e Python, geradores paramétricos):** ganham ADR própria.

### 8. Regras que não mudam

- A IA não produz número de engenharia. Quem calcula é o solver.
- Nenhuma alteração do modelo entra sem aprovação.
- Nenhum texto de norma ou de livro vai para o repositório. O servidor devolve valores do modelo e do motor, e a citação de norma vem da trilha (ADR 0019).
- Mudanças no `Reacao.Core`, `Reacao.Solver`, `Reacao.Codes` ou `Reacao.Catalogs` são avisadas ao consolidador antes. Esta ADR não exige nenhuma delas; a mudança do `Actor` está no `Reacao.Editor`, e a parte de tela vai pela Interface por meio do consolidador.

## Sequência de PRs

1. **PR 1 (leitura):** `Reacao.Mcp` com ferramentas só de leitura, testes de ida e volta com um modelo de exemplo (o galpão embutido ou um pórtico do catálogo de exemplos), e verificação de que o servidor não grava nada.
2. **PR 2 (propor e aplicar):** canal com o App, propostas, diferença na tela, aprovação como transação com `Actor`, desfazer marcado como feito pelo assistente. Formato de auditoria na ADR 0092.
3. **Depois:** texto e voz; croqui; scripts. Cada um com a sua ADR.

## Consequências

- O App ganha um painel de propostas pendentes e o canal local. O App continua funcionando sem o servidor.
- O `Reacao.Editor` ganha `Actor` no histórico; o formato `.reacao` não muda neste PR.
- O servidor herda a versão e o motor de cada resultado do solver, então a resposta do assistente sempre diz de qual versão veio o número.
- Os riscos ficam registrados: o canal local precisa de controle de acesso (só o processo do mesmo usuário conecta), e o SDK MCP ainda evolui, por isso a versão é fixada.
