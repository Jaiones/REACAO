# ADR 0033 — Qualidade de vida da interface (avaliação de 05/12)

- Situação: aceita
- Data: 05/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0020 (faixa pelo fluxo de trabalho), ADR 0027 (cargas pela seleção), ADR 0028, ADR 0030 (Tipo de barra)

## Contexto

O João usou a v0.2 no Windows e listou 13 pontos de uso. Este registro decide os que já tinham forma clara. Três ficam para uma proposta à parte: definir níveis e cortes de modo visual (item 8), refazer a janela Tipo de barra com desenho e subjanelas (item 10) e nomear e guardar vistas no navegador do projeto (parte do item 6).

## Decisão

1. **Ordem das abas.** A ordem passa a ser Arquivo, Configuração, Vista, Modelo, Cargas, Análise e Resultados: a Vista sobe para logo depois da Configuração.
2. **Ordem dos grupos.** Na aba Modelo, o lançamento vem primeiro (referências, nó, barra e apoio, superfícies, atributos), depois seleção e edição, depois organização, e o assistente por último. Na aba Cargas, o lançamento das cargas vem antes dos casos e das combinações.
3. **Perfis do usuário dentro da biblioteca.** O botão "Perfis do usuário" sai da faixa e a página própria sai da Configuração. A Biblioteca de perfis ganha duas abas: Catálogo e Perfis do usuário.
4. **Liberações.** A janela trabalha sobre as barras selecionadas. Para cada grau de liberdade local (Fx, Fy, Fz, Mx, My, Mz), em cada extremidade, ela escolhe rígido, livre ou mola (com a rigidez).
   - Com várias barras, a célula mostra "vários" quando elas diferem, e só as células mudadas são aplicadas.
   - Os graus não mudados continuam os de cada barra (`ReleaseEdits`, um passo do desfazer).
   - Há atalhos para rotular as duas pontas (My e Mz livres) e para deixar tudo rígido.
   - O núcleo já aceita qualquer combinação (`EndConnection`). Só a ponte OpenSees bloqueia as liberações que não são de flexão.
5. **Barra de resultados em três escolhas.** Primeiro o tipo (casos isolados, ELU, ELS, combinações do usuário ou envoltória), depois o caso ou a combinação daquele tipo, depois o esforço.
   - O tipo vem do `CombinationKind` da combinação.
   - Combinação do usuário cujo nome começa por "ELU" ou "ELS" entra nesse tipo, como as do exemplo.
6. **Esc sai de tudo.** Com uma ferramenta ativa, o Esc sai dela, como antes. Sem ferramenta, ele limpa a seleção e tira deformada, diagrama e reações da vista, voltando ao modelo para girar e olhar. Os botões da aba Resultados trazem cada um de volta.
7. **Inspetor sem a lista de cargas.** A lista "Cargas na seleção" (ADR 0028) sai do painel Propriedades. As edições `LoadEdits.On`, `DeleteOn` e `CopyTo` continuam no `Reacao.Editor`, com os testes, para uma tela futura.
8. **Barra de status enxuta.**
   - À esquerda: leitura do cursor ou da sonda, caixa de coordenadas e a mensagem, que encolhe com reticências.
   - À direita: as ajudas de desenho e de exibição, as unidades e a memória em uso (conjunto de trabalho do processo, a cada 2 s).
   - Tema e idioma ficam só na aba Arquivo.
   - O andamento do cálculo aparece só enquanto ele roda.
9. **Título por cima do logotipo.** No Windows, as decorações do Avalonia 12 desenhavam o título da janela no canto, por cima do logotipo. Um estilo da janela esconde `PART_TitleTextPanel` e `PART_TitlePresenter`. O título continua valendo para a barra de tarefas.
10. **Barras cortadas pelo plano.** Numa vista de um plano só (planta de um nível, elevação, corte), a barra que atravessa ou toca o plano aparece com o contorno da seção no ponto de corte, e pode ser clicada. Na planta do nível 0 aparecem as bases dos pilares e das diagonais.
11. **Níveis nas elevações e cortes (início do item 8).** Cada nível aparece como linha tracejada na cota, com triângulo e "Nome +cota", por cima do desenho. A planta de cada nível já se escolhe na lista de planos da vista Planta. O corte por linha desenhada na planta e as vistas com nome esperam o formato 9 (issue #95), porque o João quer tudo guardado no próprio `.reacao`.

## Consequências

- Os testes que fixavam a ordem das abas, o botão de perfis do usuário, a lista de cargas do inspetor e o idioma na barra de status foram atualizados.
- A janela sem tela confere a ordem dos grupos, o corte na planta, as Liberações e a barra de resultados, com capturas em `docs/interface/`.
- O item 9 não pôde ser conferido aqui: a janela sem tela não estende a área do cliente. Falta a conferência no Windows.
- A memória é a do processo inteiro (inclui o motor quando ele roda dentro do Reação), não só a do modelo.
