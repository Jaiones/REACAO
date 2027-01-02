# Como contribuir com o Reação

Obrigado pelo interesse! O Reação é um projeto pessoal aberto ao público. Para manter a qualidade, toda contribuição segue as regras abaixo.

## Regras de engenharia

1. **Todo cálculo novo entra com teste.** Solução fechada ou exemplo resolvido de livro, com a fonte citada no teste (autor, edição, exemplo e página).
2. **Toda verificação normativa cita o item da norma** no código e no memorial. O texto das normas ABNT tem direitos autorais: escreva as fórmulas com suas palavras e cite o item, nunca copie o texto da norma.
3. **Siga as convenções** de [docs/convencoes.md](docs/convencoes.md): unidades, eixos e sinais.
4. **Decisões que afetam mais de um módulo** viram um registro em `docs/adr/`.
5. **Material com direitos autorais** (livros, normas, manuais em PDF) nunca entra no repositório.

## Fluxo de trabalho

1. Abra uma *issue* descrevendo o que pretende fazer.
2. Crie um *branch* a partir do `main`.
3. Rode `dotnet build` e `dotnet test` antes de abrir o *pull request*; a integração contínua repete os dois. Ela também compara o aproveitamento das peças de três modelos antes e depois do PR: se algo mudou de propósito, explique na seção `## Resultados` da descrição (`docs/vigia-de-resultados.md`).
4. Descreva no *pull request* o que mudou, como foi validado e quais fontes foram usadas.

### Textos da interface

Os textos ficam em `src/Reacao.App/Localization/Strings/<area>.<idioma>.json` (geral, edicao, cargas, configuracao, analise, dimensionamento, assistente). Recurso novo com muitos textos ganha um arquivo de área próprio (por exemplo `vento.pt-BR.json` e `vento.en-US.json`), para que frentes em paralelo não mexam no mesmo arquivo. Cada chave fica em um arquivo só: chave repetida impede o programa de abrir.

## Frentes de trabalho

O projeto é dividido em frentes, cada uma com um responsável que revisa as contribuições dela. A frente de **concreto armado (NBR 6118)** é desenvolvida em paralelo e procura colaboradores; veja o roteiro em [docs/roteiro.md](docs/roteiro.md).

## Termo de contribuição (CLA)

Ao enviar uma contribuição (código, documentação, testes ou dados), você declara que:

1. A contribuição é obra sua, ou você tem o direito de enviá-la, e ela não viola direitos de terceiros.
2. Você licencia a contribuição sob a AGPL-3.0-or-later, a licença do projeto.
3. Você concede ao mantenedor do projeto (Jaiones) uma licença perpétua, mundial, gratuita, não exclusiva e irrevogável para usar, modificar e sublicenciar a contribuição, **inclusive sob outras licenças**, abertas ou comerciais. Isso permite, por exemplo, oferecer uma licença comercial separada a empresas que não possam usar a AGPL.
4. Você mantém os direitos autorais da sua contribuição.

Para aceitar, inclua no primeiro *pull request* a frase: *"Li e aceito o termo de contribuição (CLA) do Reação."*

> Este termo é uma versão inicial e simplificada, e ainda não passou por revisão jurídica. Ele pode ser substituído por um CLA formal antes da primeira contribuição externa.
