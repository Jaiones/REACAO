# ADR 0026 — Camadas na interface

- Situação: aceita
- Data: 03/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0024 (avaliação de 03/12), ADR 0049 (formato 6 com as camadas)

## Contexto

Na avaliação de 03/12, o João pediu camadas (layers), como no AutoCAD e no CYPE: agrupar elementos para mostrar, esconder e colorir. O formato 6 (ADR 0049, PR #65) já guarda as camadas no núcleo:

- `StructuralModel.Layers`, com nome, cor e visível;
- `LayerAssignments`, a ligação de cada nó, barra, casca e apoio, pelo nome.

A ponte do editor já levava os dois. A ADR 0049 deixou três coisas para a interface:

- os comandos;
- limpar a ligação de objeto apagado;
- mostrar as camadas na tela.

## Decisão

1. **Edições no editor.** `LayerEdits` faz cada operação como uma edição com desfazer: criar, renomear, trocar a cor, mostrar ou esconder, mostrar todas, apagar, e pôr ou tirar a seleção. Também responde às consultas:
   - camada do objeto;
   - camada efetiva do apoio;
   - objetos e contagens de uma camada;
   - camada comum da seleção.
2. **O nome é a chave, sem diferenciar maiúsculas**, como no núcleo. Renomear leva os objetos junto, e apagar a camada deixa os objetos no modelo, sem camada.
3. **O apoio acompanha o nó.** Pôr um nó numa camada põe também o apoio dele. Sem ligação própria, o apoio segue a camada do nó.
4. **Mostrar e esconder é dado do modelo.** O núcleo já guarda `Visible` no arquivo, como o AutoCAD. Por isso esconder é uma edição, com desfazer, e o arquivo sai como modificado. A exceção à regra "estado de tela fora do modelo" vem do formato 6, não desta frente.
5. **Escondido sai da cena.** `SceneModel.Build` tira nós, barras, apoios, cascas e as cargas deles. O objeto escondido não é desenhado, não é apontado pelo cursor, não atrai o snap e não entra na deformada.
6. **Cor por camada é estado de tela.** A barra numa camada é desenhada com a cor dela, em perfil e em linha; sem camada, fica com a cor do tema. O botão "Cores das camadas" da barra de status liga e desliga, sem ir para o arquivo. A seleção e a pré-seleção continuam por cima da cor.
7. **Objeto apagado sai da camada.** O `DocumentHistory` tira as ligações de objetos que não existem mais, a cada edição. Assim, um nó ou uma barra nova com o número de um apagado não herda a camada, e o desfazer volta a ligação junto com o objeto.
8. **Onde aparece.**
   - **Gerenciador "Camadas"** (aba Modelo, grupo Organizar): nova camada, que já recebe a seleção; ver; nome editável; paleta de dez cores; contagem; botões "Pôr seleção", "Selecionar" e "Apagar"; "Mostrar todas" e "Tirar seleção da camada".
   - **Painel Projeto:** grupo Camadas com a cor, o nome (marcado quando escondida) e a contagem; o clique seleciona os objetos.
   - **Inspetor:** campo "Camada" para a seleção inteira, quando o modelo tem camadas.

## Consequências

- Nenhuma mudança no núcleo, no solver ou no formato.
- As cascas entram nas camadas só pelo arquivo: a seleção da tela ainda não pega cascas.
- A cor é escolhida numa paleta de dez cores. Não há seletor livre de cor; outra cor só pelo arquivo.
- Os testes estão em `LayerEditsTests` (Editor) e em `LayersWorkflowTests` (App), com gravar e reabrir. Há também uma captura sem tela: `docs/interface/camadas.png` e `camadas-vista.png`.
