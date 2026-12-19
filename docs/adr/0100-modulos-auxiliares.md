# ADR 0100 — Módulos auxiliares em janela própria

- **Situação:** aceita (diretriz do João, 19/12/2026)
- **Data:** 2026-12-19
- **Frente:** Interface A (faixa 0100–0109)

## Contexto

Em 19/12/2026 o João definiu que ligações e fundações não cabem num painel do aplicativo: cada uma tem muitas
configurações e ferramentas de modelagem próprias. Elas viram **módulos auxiliares**, que abrem numa janela separada,
no jeito do CYPE Connect (ADR 0160, revisão de 19/12; ADR 0131). Esta ADR fixa o molde comum, para que cada módulo
novo siga o mesmo caminho sem combinar tudo de novo.

## Decisão

1. **Núcleo sem interface, janela no App.** O cálculo e o modelo do módulo ficam num projeto próprio, sem Avalonia
   (`Reacao.Connections`; no futuro `Reacao.Foundations`). A janela, os comandos e a vista ficam no App, em
   `src/Reacao.App/Modules/<Módulo>/` (por exemplo `Modules/Ligacoes/`), com o `ViewModel` e a `Window` do módulo lado a
   lado. Nada de projeto `*.App` separado.
2. **Um documento só.** A janela não tem modelo próprio: lê e altera o `ModelDocument` aberto pelo mesmo histórico do
   desfazer da janela principal. Cada alteração do módulo é um `EditCommand` em `Reacao.Editor/Editing/<Área>Edits.cs`
   (por exemplo `ConnectionEdits`). Assim o desfazer, o "não salvo" e o arquivo continuam valendo, e a janela
   principal vê a mudança na hora.
3. **Abre pela seleção ou pela faixa de opções.** Cada módulo tem um comando (`model.connections`, mais tarde
   `model.foundations`) que abre a janela, sempre uma por módulo; abrir de novo traz a janela que já está aberta para a
   frente. Se houver seleção adequada (barras num nó, apoios), a janela já começa nela.
4. **Abas fixas: Modelo, Cálculo e Memorial.** Modelo tem a lista dos itens do módulo e as propriedades do escolhido;
   Cálculo tem os esforços (das combinações ou digitados) e o resultado; Memorial vem da trilha de cálculo (ADR 0019).
   A vista 3D do módulo reaproveita o `ModelViewport` com as faces que o núcleo entrega (polígonos em metros com o
   número da peça).
5. **Textos e ações em arquivos da área.** Textos em `Strings/<módulo>.*.json` (chaves `<módulo>.*`, conferidas contra
   todos os arquivos antes do PR); o comando em `BuiltInCommands.<Área>.cs` e a ação em `ShellActions.<Área>.cs`.
6. **Divisão do trabalho.** A frente do módulo faz o núcleo (modelo, geometria, verificações). A Interface A faz a
   janela, os comandos, as edições do documento e a vista. A Interface B mostra os resultados do módulo na aba de
   resultados da janela principal, quando houver.

## Consequências

- Ligações (8.4) é o primeiro módulo; Fundações segue o mesmo molde quando o `Reacao.Foundations` existir.
- Gravar o que o módulo cria no `.reacao` continua com a frente Formato (a ligação já tem o formato 18).
- Testes da janela rodam sem tela, como os do App: o `ViewModel` do módulo é testado direto e a janela é desenhada uma
  vez com o Avalonia Headless.
