# ADR 0021 — Aba Critérios e dados gerais do projeto

- Situação: aceita; a decisão 4 (bloco provisório "projeto") foi substituída pela ADR 0047 (formato 4, dados gerais no núcleo)
- Data: 02/12/2026
- Frente: Interface (Reacao.App)
- Relacionadas: ADR 0047 (substitui a decisão 4), ADR 0041 (norma plugável), ADR 0042 (geração das combinações), ADR 0045 (perfis de critérios e memorial), issue #42

## Contexto

O João pediu uma aba de critérios de projeto, com as equações das combinações e os pontos gerais de definição do projeto. A frente de Normas já entrega pelo `Reacao.Codes`:
- a norma de ações (NBR 8681:2025, registrada no `CodeRegistry`);
- os níveis do perfil (básico, avançado, especialista);
- as opções de cada nível e os coeficientes que podem ser trocados;
- a conferência dos critérios e os coeficientes de cada caso, com a origem.

Os critérios já são gravados no `.reacao` (`ProjectCriteria`). Faltavam a tela e um lugar para os dados gerais da obra (obra, cliente, local, responsável técnico, registro profissional, revisão, data e descrição), que não existem no núcleo.

## Decisão

1. **Aba Critérios na faixa**, logo depois de Arquivo, porque a definição do projeto vem antes do modelo. Comandos prontos: Dados do projeto, Ações e combinações, Equações e Conferir critérios. Aço (NBR 8800), Vento (NBR 6123), Formados a frio (NBR 14762) e Sismo (NBR 15421) ficam visíveis e apagados, com a versão prevista (decisão 7 da ADR 0020).
2. **Documento "Critérios do projeto"**, ao lado das vistas, com três seções:
   - *Dados gerais*: os campos da obra e as normas adotadas e previstas, com a situação dos dados.
   - *Ações e combinações*: norma, nível do perfil e as opções que o nível libera. No nível especialista, os coeficientes trocáveis aparecem com o valor da norma, a origem, o valor adotado e a justificativa. A seção mostra também os coeficientes de cada caso e a conferência (erros, desvios e observações).
   - *Equações*: as expressões gerais das seis famílias de combinações, na notação do Reação, com o item da norma; os símbolos; e as combinações geradas para o projeto, com os coeficientes que formam cada fator.
3. **Equações escritas como fórmulas, não como texto da norma.** São as expressões matemáticas usuais dos estados-limites, com a citação do item (regra 4 do CLAUDE.md). Os itens são os do arquivo de dados da norma, e um teste confere que batem com os que o gerador cita em cada combinação.
4. **Dados gerais num bloco provisório `"projeto"` do `.reacao`**, escolhido pelo João. A sessão do editor grava esse bloco no topo do JSON depois do `ModelFile` e o tira antes de entregar o arquivo ao `ModelFile` na leitura. Sem dados, o arquivo sai idêntico ao do núcleo. A issue #42 pede que o núcleo adote esses dados; quando adotar, a interface passa a usar o núcleo e o bloco provisório sai, com migração. *Substituída pela ADR 0047: os dados gerais estão em `StructuralModel.Project` desde o formato 4, o `ModelFile` migra o bloco dos arquivos antigos e a sessão do editor deixou de tratá-lo.*
5. **Edição com desfazer.** Cada mudança (dados gerais, norma, nível, opção, coeficiente) é um passo do histórico. Os critérios do núcleo são uma classe mutável: as edições trabalham numa cópia (`CoreCopy.Clone`). Trocar a norma limpa as opções e os coeficientes da norma anterior; descer do nível especialista limpa os coeficientes trocados.

## Consequências

- *(Até a ADR 0047.)* O `.reacao` com dados gerais tinha uma chave que o formato 2 não documenta. O Reação a lê pela sessão, que remove o bloco antes do `ModelFile`. Quem ler o arquivo direto pelo `ModelFile` também consegue, porque ele usa o `System.Text.Json` sem recusar chaves desconhecidas (o bloco é ignorado). A adoção no núcleo fica na issue #42.
- A tela depende só de `IActionRules` e `IDesignCode`. Uma norma nova registrada no `CodeRegistry` aparece na lista sem mudar a interface.
- Os rótulos das opções vêm da norma (em português); os valores conhecidos têm tradução, e os demais aparecem como estão.
