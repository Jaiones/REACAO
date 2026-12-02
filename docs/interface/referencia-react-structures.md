# Interface — referência: Autodesk React Structures

Levantamento da interface do Autodesk React Structures para orientar a interface do Reação (v0.2). Feito em 01/12/2026 a partir da ajuda oficial do produto, que continua publicada em help.autodesk.com, e de textos da época. Tudo aqui é resumo com as nossas palavras; os links levam ao original.

## O que foi o produto

- Prévia técnica gratuita, lançada em 02/10/2015 no NCSEA Structural Engineering Summit, apresentada como sucessora mais simples do Robot Structural Analysis e ligada ao fluxo BIM (Revit, Advance Steel, Dynamo).
- Recebeu atualizações até o fim de 2016 (a última registrada pela Autodesk Labs é de 02/11/2016; a do Dynamo, de 30/12/2016). Depois disso foi abandonado, sem anúncio formal.
- O motor de cálculo era o do Robot. A novidade era a interface, desenhada pela agência Edisonda depois de entrevistas com 50 engenheiros, contagem de uso dos comandos e classificação por cartões de mais de 800 itens de navegação.
- Projeto em arquivo `.rstructure`.

## Princípios da interface

1. **Fluxo em cinco etapas**, que dão nome às abas: modelar elementos → definir atributos → aplicar cargas → rodar a análise → ver resultados.
2. **Faixa de abas contextual**: ao escolher uma ferramenta, aparecem na faixa os painéis daquela tarefa (por exemplo, "Modo" e "Propriedades da barra" ao desenhar barra). Fechou a ferramenta, os painéis somem.
3. **Quase sem janelas de diálogo**. A exceção são as cargas, que abrem num "organizador de diálogos" único, sem empilhar janelas.
4. **Desenho como no AutoCAD**: entrada dinâmica junto ao cursor, ortogonal, snap por categoria, Esc para sair.
5. **Seleção antes ou depois**: o mesmo comando funciona sobre o que já está selecionado (modo Seleção) ou elemento a elemento, clicando (modo Direto).
6. **Temas** escuro, claro e branco, com mais de 1.000 ícones nas duas variantes.

## Anatomia da janela

| Elemento | No React | No Reação |
| --- | --- | --- |
| Menu do aplicativo | Novo, abrir, salvar, fechar, recentes, opções, busca de comando por nome | Igual, com busca de comando também por atalho (paleta de comandos) |
| Barra de acesso rápido | Comandos frequentes; o usuário acrescenta clicando com o botão direito na faixa | Igual (lê do registro único de comandos, ADR 0020) |
| Barra de título | Nome do projeto e estado dos resultados: nenhum, disponível, desatualizado | Igual. Os resultados ficam presos à versão do documento (ADR 0020), então "desatualizado" sai de graça |
| Faixa de abas | Abas por etapa, painéis com seta para mais comandos, painéis contextuais, dicas que se expandem; três modos de minimizar | Igual, abas Modelo, Cargas, Análise, Resultados (e Vista) |
| Inspetor de objetos | Árvore de todo o modelo à esquerda; selecionar um item ou uma categoria inteira ("todos os pilares do pavimento"); Ctrl para vários; ícone de visibilidade por item | Igual, mais filtro por texto e por propriedade |
| Seletor de caso de carga | Lista acima do inspetor, sincronizada com a lista dentro de cada diálogo de carga; vale para lançar cargas e para ver resultados | Igual, aceitando também combinação e envoltória |
| Painel de propriedades | Abaixo do inspetor; com seleção mista, abas por tipo (barras, nós, painéis); lista os números em faixas ("33 36 47 49a57"); atributos como links azuis que abrem o gerenciador | Igual, com edição em lote e o estado "varia" (ADR 0020) |
| Área de desenho | Planta por padrão e aba 3D; novas vistas 3D e de planta; abrir só a seleção numa vista nova; lado a lado ou em cascata | Igual, mais elevação e corte; vistas acopláveis pelo Dock |
| Cubo de vista | 26 regiões clicáveis (faces, arestas, cantos), arrastar para girar, girar no plano, botão de vista inicial, bússola com pontos cardeais | Igual |
| Barra de status | Ver abaixo | Igual |

### Barra de status

Botões de liga/desliga, sempre à mão:

- Tema; unidades (abre a configuração de unidades); coordenadas do cursor.
- Grade (na planta), snap por categoria (nós, eixos, extremidades, pontos médios…), entrada dinâmica, ortogonal.
- Números de nós e de barras; descrição dos painéis (número, tipo, espessura).
- Símbolos de apoio, perfis reais, liberações, eixos locais, interior dos painéis.
- Símbolos de carga e valores das cargas.
- Modelo de cálculo (a malha de elementos finitos).
- Opções de exibição e "voltar ao padrão".

## Modelagem

- **Elementos**: pilar, viga, laje, parede (elementos "de construção") e barra, painel, nó, treliça tipo joist (elementos "analíticos").
- **Pilar**: modo "para baixo" (o clique é o topo e o pilar desce até o pavimento de baixo) ou "para cima".
- **Barra**: material e seção escolhidos no painel contextual antes de desenhar; modo "em cadeia" (o fim de uma barra é o início da próxima) até apertar Esc.
- **Eixos (grid)**: desenhados com entrada dinâmica (x, y, depois dx, dy); os eixos seguintes por distância "D" e Enter; nome do eixo editável; eixo destacável pelo painel de propriedades.
- **Pavimentos**: elementos atribuídos a um pavimento; copiar o conteúdo de um pavimento para os outros.
- **Editar**: selecionar por janela da esquerda para a direita, copiar por vetor de dois pontos com snap.
- **Atributos**: apoios, seções, espessuras, liberações e modelo de cálculo. Seção e espessura já são escolhidas ao desenhar e podem ser trocadas depois.
- **Gerenciador de atributos**: lista de rótulos por tipo de atributo, com coluna "em uso" e botões novo, editar e excluir.
- **Seções**: aço, concreto armado, madeira e joist; seção composta; parâmetros elastoplásticos.
- **Modelo de cálculo de painéis**: tipos prontos (casca, laje armada numa direção, laje como diafragma rígido, parede-cortina), enrijecimento dos nós e forma de distribuir as cargas (pelos elementos finitos ou pelas áreas de influência).

## Cargas

- **Casos**: o peso próprio já vem criado; cada caso tem nome, número, natureza (permanente, variável, vento, neve…) e subnatureza.
- **Caso ativo**: toda carga nova vai para ele; o seletor fica acima do inspetor.
- **Lançar**: por tipo (nó, barra, superfície), com aplicação "Direta" (clicar nos elementos) ou "Seleção" (aplicar à seleção atual, ou a uma lista digitada de números).
- **Conferir**: ligar símbolos e valores na barra de status e trocar o caso ativo.
- **Vento por simulação CFD**: túnel de vento virtual com mapa de pressões no modelo; parâmetros de direção, velocidade, perfil de vento, cota do terreno e elementos expostos; gera as cargas ao convergir ou quando o usuário manda.

## Análise

- **Verificar o modelo** (opcional), com lista de erros e avisos.
- **Analisar**: janela de progresso; se houver problema, a análise para e mostra as mensagens.
- Ao fim, a barra de título e a de status mostram "resultados disponíveis".

## Resultados

- **Tipos**: deformada, reações (e resíduos de equilíbrio por nó), diagramas nas barras, mapas nas barras e mapas nos painéis.
- **Diagramas nas barras**: N, Vy, Vz, T, My, Mz, tensões (máxima, mínima, normal, de flexão, de torção, de cortante) e reação da base elástica.
- **Opções de exibição** (painel contextual de cada tipo): ajustar a escala automaticamente, aumentar, reduzir, rótulos (máximo em vermelho, mínimo em verde), textos, extremos locais ou globais, cor diferente para positivo e negativo, preenchimento, mostrar a estrutura indeformada, limpar.
- **Mapas nos painéis**: cores ou isolinhas; direção local ou projetada de um eixo global; face de cima, do meio ou de baixo; suavização por painel, global ou pela seleção; deslocamentos, tensões, esforços de membrana, cortantes, momentos, rotações, reação do solo, valores principais e combinados.
- **Vários resultados ao mesmo tempo**: deformada e mapa juntos. O botão do tipo mostra dois estados: borda azul (visível, painel recolhido) e fundo azul (visível, painel aberto). "Limpar tudo" apaga tudo.
- **Várias vistas**: cada vista tem a sua própria exibição, por exemplo momentos numa e deslocamentos noutra, lado a lado.
- **Diagramas da seleção**: selecionar vigas e pilares abre os diagramas só deles numa vista 3D nova, enquadrada.
- **Tabelas**: reações e deslocamentos; filtro pelo caso ativo; ordenar clicando no cabeçalho; aba de extremos globais; exportar para CSV.

## O que o Reação faz melhor

1. **Desfazer e refazer em tudo**, inclusive atributos e cargas (a ajuda do React não trata disso).
2. **Combinações da NBR 8681 e envoltórias** no seletor de caso, ao lado dos casos simples (a ajuda do React só mostra casos).
3. **Sondas**: clicar num ponto da barra e ler N, V, M e o deslocamento ali; extremos com o ponto onde ocorrem.
4. **Mensagens que levam ao elemento**: clicar no aviso seleciona e enquadra o nó ou a barra (pedido 1 da ADR 0020 ao Core).
5. **Tabelas editáveis e ligadas à seleção**: selecionar linhas seleciona no desenho e vice-versa; editar a célula é um comando com desfazer.
6. **Seleção sincronizada entre vistas e inspetor**, com filtro por tipo e por propriedade.
7. **Seção pelo catálogo** na ordem fabricação → formato → série → perfil (ADR 0014), com busca por nome.
8. **Unidades por grandeza** (força, comprimento, momento, tensão) e casas decimais, só na exibição.
9. **Paleta de comandos** (busca por nome e atalho), além da busca no menu.
10. **Resultados conferíveis**: equilíbrio global e resíduos sempre à vista, como já faz o núcleo.
11. **Assistente (v0.3)**: propostas como comandos pendentes, aplicadas só com aprovação.

## O que muda no plano da interface

A ADR 0020 já cobre o essencial (faixa por registro de comandos, Dock, inspetor, propriedades, várias vistas). Este levantamento acrescenta ao roteiro da interface:

- Barra de status com os botões de liga/desliga acima.
- Entrada dinâmica junto ao cursor (coordenadas absolutas e relativas, distância), ortogonal e modo "em cadeia".
- Painéis contextuais na faixa: cada ferramenta declara os seus no registro de comandos.
- Modos Direto e Seleção para atributos e cargas.
- Seletor de caso ativo acima do inspetor.
- Gerenciador de atributos (seções, materiais, apoios, liberações) com coluna "em uso".
- Pavimentos e eixos nomeados no inspetor. Pavimentos exigem decidir onde ficam (só no App ou no formato do arquivo): isso toca o formato 2 do `.reacao`, da frente de Normas.
- Estado dos resultados na barra de título.
- Exportar tabelas para CSV.
- Vento por CFD fica com o túnel virtual da v0.9; não entra na v0.2.

## Fontes

Ajuda oficial (help.autodesk.com, React Structures Tech Preview):

- Índice da ajuda: https://help.autodesk.com/view/RCTSTR/ENU/
- Fluxo básico: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-StartProject/files/GUID-0CA4907D-6DF5-49B6-B516-0F812017D779.htm
- Interface: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-E578BAD1-F4C3-4694-AC0A-275C6E1191BB.htm
- Barra de status: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-7B46C744-3DFA-4878-98D7-FE8FB42E6F3F.htm
- Inspetor de objetos: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-ED6A09A0-5A4A-4234-A637-5461627E91C4.htm
- Painel de propriedades: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-AF19FDBF-880C-4462-8F03-EFACF0F290C7.htm
- Área de desenho e várias vistas: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-E670B836-81B7-45D6-9E39-A2763DD06AA8.htm e https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-FC6C8723-A9D6-429C-9FD0-FCC526D442BB.htm
- Faixa de abas: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-FBAB5117-ECC6-4293-AB19-B933ED005F6D.htm e https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-81320891-B15F-4B5D-ADFD-C6C07D96A42F.htm
- Cubo de vista: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-C517733E-70C1-4D78-B7C6-5C16734CC62F.htm
- Menu do aplicativo: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-UI/files/GUID-48827FF9-E656-4BF3-997D-59A83E73B119.htm
- Desenhar elementos: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-F7027B22-DCB4-4F52-A942-6FD393190367.htm e https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-E4C352E1-4017-4E1C-9B1D-CCDB02760DFE.htm
- Atributos, modos e gerenciador: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-CABE3A5C-121E-48CC-9F51-9462F1AAF862.htm, https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-7AA601E3-B0E2-4637-A62A-E7ED6A5C941E.htm e https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-BFC26603-8912-4F2A-9522-5536A5847483.htm
- Seções: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-624AF9DC-4432-4104-A2A8-662F78992B9B.htm
- Modelo de cálculo: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-PrepModel/files/GUID-58BE48E6-6142-4DA4-AF5B-7B27C8EB6561.htm
- Cargas: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-Loads/files/GUID-FBE201CE-C4BD-4902-911B-1F2BBF73AB4D.htm, https://help.autodesk.com/cloudhelp/ENU/RCTSTR-Loads/files/GUID-2FE38AB1-3591-4BE4-8BC8-ED57EA5F6494.htm e https://help.autodesk.com/cloudhelp/ENU/RCTSTR-Loads/files/GUID-169E6E7F-16A6-4072-9063-3C45C9062ADD.htm
- Resultados: https://help.autodesk.com/cloudhelp/ENU/RCTSTR-Results/files/GUID-72AF1A5A-2A7E-4790-853F-2ADDA1F78E87.htm (e as páginas de deformada, reações, diagramas, mapas de barra e de painel ligadas a ela)
- Tutorial "Simple building" (19 passos): https://help.autodesk.com/cloudhelp/ENU/RCTSTR-Tutorials/files/GUID-E77BEE3B-3BA2-4B43-8623-A49D76166C38.htm

Outros:

- Anúncio da Autodesk (2015): https://adsknews.autodesk.com/en/news/autodesk-launches-tech-preview-of-future-structural-analysis-platform-called-react-structures/
- Estudo de caso da Edisonda (projeto da interface): https://edisonda.com/case-study/autodesk-application-case-study/
- Blog "dal BIM in poi" (2016): https://blogs.autodesk.com/dalbiminpoi/2016/03/31/autodesk-react-structures-la-nuova-generazione-del-calcolo-strutturale/
- Histórico de atualizações da Autodesk Labs: https://labs.blogs.com/its_alive_in_the_lab/whats-new-continued.html
- Revit Structure Blog (abandono): https://revitstructureblog.wordpress.com/2018/03/12/autodesk-react-structures-and-autodesk-robot-structural-analysis-futures/
