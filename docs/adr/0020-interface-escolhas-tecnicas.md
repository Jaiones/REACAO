# ADR 0020 — Interface: escolhas técnicas do Reacao.App

- **Situação:** proposta (aguarda revisão do João)
- **Data:** 2026-12-01
- **Decisor:** João Ribeiro
- **Frente:** Interface (v0.2)

## Contexto

A v0.1 fechou o núcleo (`Reacao.Core`, `Reacao.Solver`, `Reacao.Catalogs`) sem interface. A ADR 0001 já fixou aplicativo desktop em .NET 8 com Avalonia. Falta escolher, antes de escrever código, como o `Reacao.App` resolve cinco pontos: a vista 3D dentro do Avalonia, o padrão MVVM, os painéis acopláveis, os testes de interface sem tela e a forma de editar o modelo com desfazer/refazer.

Fatos do núcleo que pesam nas escolhas (lidos no `main`, commit `b5aca29`):

- O modelo do núcleo foi feito para ser montado e calculado, não editado. `Node`, `Member` e `Support` não têm propriedades alteráveis; `StructuralModel` tem `Add…` para tudo, mas só `RemoveMember` para tirar. Não há como mover um nó, apagar um nó ou um apoio, nem tirar uma carga de um caso.
- As cargas apontam para o objeto (`Member`, `Node`), não para o número. Trocar a seção de uma barra exige criar outra `Member` e reapontar todas as cargas dela.
- `ModelIssue` traz só severidade, código e texto em português. O número do elemento está dentro do texto.
- As análises não aceitam cancelamento nem informam progresso.
- Os testes atuais usam xUnit 2.4.

Fatos externos conferidos em 01/12/2026:

- Avalonia estável: 12.2.1. A linha 11.3 só recebe correções (11.3.23). O Avalonia 12 aceita .NET 8 e recomenda .NET 10.
- O suporte da Microsoft ao .NET 8 terminou em novembro de 2026.
- No Avalonia 12 o pacote `Avalonia.Diagnostics` saiu; o substituto depende de licença do Avalonia Accelerate. O `TreeDataGrid` oficial também passou a exigir essa licença. O `DataGrid` continua livre.
- Os testes headless do Avalonia 12 exigem xUnit v3.

## Protótipo de verificação

Antes de decidir, um protótipo descartável (fora do repositório) rodou em .NET 8.0.428, Linux, sem placa de vídeo:

| Verificação | Resultado |
| --- | --- |
| `dotnet build` e `dotnet test` do `main` | 819 testes passam (136 do catálogo, 683 do solver) |
| Avalonia 12.2.1 + Dock 12.2.0 + CommunityToolkit.Mvvm 8.4.2 compilam juntos em `net8.0` | sim |
| Teste headless (xUnit v3 3.2.2) captura um desenho feito direto no Skia (linha e triângulos coloridos) e confere os pixels | passa |
| Janela com layout do Dock (ferramenta à esquerda, documento ao centro) abre e renderiza em headless | passa |
| `OpenGlControlBase` em headless | não inicializa: sem contexto OpenGL, nada é desenhado |
| `OpenGlControlBase` + Silk.NET.OpenGL num servidor X virtual (Xvfb) com Mesa llvmpipe, por GLX e por EGL | inicializa (OpenGL 4.5 core), compila os shaders, desenha com teste de profundidade e o pixel lido de volta confere |
| O mesmo, com as opções padrão do Avalonia | não inicializa: o Avalonia recusa o OpenGL por software (llvmpipe está na lista de bloqueio) e cai para renderização por CPU, onde o controle OpenGL fica vazio |
| Gravar o layout do Dock com `Dock.Serializer.SystemTextJson` | falhou: pede o gerador de metadados do próprio Dock; a resolver na implementação |

Não verificado, por falta de máquina: Windows (ANGLE) e macOS.

## Decisão 1 — Base: Avalonia 12 em .NET 10

Avalonia 12.2.x, tema Fluent com variantes claro e escuro, no mesmo alvo do resto do repositório: `net10.0` desde a ADR 0018 (a proposta original era `net8.0`).

| Opção | A favor | Contra |
| --- | --- | --- |
| **Avalonia 12.2** | Linha ativa; aceita .NET 8 por todo o ciclo da versão; Dock e headless já têm pacotes | Ferramentas de diagnóstico saíram do pacote livre; testes exigem xUnit v3 |
| Avalonia 11.3 | Mais material publicado; `Avalonia.Diagnostics` livre | Só manutenção; migrar depois custa mais do que começar no 12 |

Não entram no repositório dependências com licença do Avalonia Accelerate (ferramentas de diagnóstico, `TreeDataGrid` oficial): o projeto é AGPL e qualquer pessoa precisa conseguir compilar.

## Decisão 2 — Vista 3D: cena própria, OpenGL na tela e Skia como reserva e nos testes

A vista é montada em três camadas:

1. **Cena** (sem Avalonia): a partir do documento, do estado da vista e dos resultados, gera listas de linhas, triângulos e marcadores com cor e identificador do elemento. Câmera (perspectiva e ortogonal), planos de corte, projeção, seleção por raio, por janela e cruzada, e snap ficam aqui, em precisão dupla, com índice espacial. Tudo testável sem tela.
2. **Desenho**: dois desenhadores para a mesma cena.
   - **OpenGL** (`OpenGlControlBase` do Avalonia, chamadas pelo Silk.NET.OpenGL): o desenhador normal. Dá buffer de profundidade, suavização e folga para modelos grandes com perfis reais e cascas. Shaders escritos no subconjunto comum a OpenGL 3.3 e OpenGL ES 3.0, porque no Windows o Avalonia entrega ES pelo ANGLE (sobre Direct3D 11).
   - **Skia** (`ICustomDrawOperation`): projeta na CPU e ordena por profundidade. Serve de reserva quando não há OpenGL (máquina virtual, área de trabalho remota, driver bloqueado), é o desenhador dos testes headless e gera as figuras do memorial, inclusive em vetor.
3. **Sobreposição 2D** (Avalonia comum, igual nos dois desenhadores): textos, valores dos diagramas, cotas, retângulo de seleção, marcas de snap, eixos e cubo de vista.

Planta, elevação e cortes são a mesma vista com câmera ortogonal e planos de corte. Várias vistas são vários controles, cada um com a sua câmera, sobre a mesma cena.

| Opção | A favor | Contra |
| --- | --- | --- |
| **OpenGL do Avalonia + Skia de reserva** | Só pacotes MIT; roda em Windows, Linux e Mac; verificado no protótipo; a reserva resolve headless, máquinas sem GPU e figuras do memorial | Dois desenhadores para manter; OpenGL está depreciado no macOS |
| Só Skia (projeção na CPU) | Um desenhador só; idêntico em todo lugar | Sem buffer de profundidade: perfis sólidos que se cruzam nos nós saem com erros de ordem; pesa em modelos grandes |
| Só OpenGL | Menos código | Nada de teste de imagem em headless; tela vazia onde o OpenGL não sobe (caso visto no protótipo) |
| HelixToolkit.Nex.Avalonia 1.3 | Motor pronto, MIT | Vulkan; só Windows e Linux documentados; exige .NET 9; 735 downloads |
| HelixToolkit.Avalonia.SharpDX | Motor maduro no WPF | DirectX 11: só Windows, contra a ADR 0001 |
| Ava3DControl (prévia) | Vários backends num pacote | Freeware de código fechado (incompatível com o espírito da AGPL), exige .NET 10, prévia |
| Vulkan/WebGPU próprio pela interoperação de GPU do compositor | Caminho moderno, sem OpenGL | Muito código de plataforma para um ganho que a v0.2 não precisa |

Cuidados já previstos:

- Coordenadas grandes: a GPU trabalha em precisão simples, então os vértices vão relativos ao centro da vista.
- Linhas grossas não existem no OpenGL ES: são desenhadas como faixas no shader.
- Suavização: buffer multiamostrado próprio, copiado para o do Avalonia.
- macOS: se o controle OpenGL não funcionar com o compositor em Metal, o aplicativo pede o modo OpenGL ao Avalonia; se ainda assim falhar, entra a reserva em Skia. A camada de cena isola uma futura troca por Metal ou Vulkan.
- Ordem de entrega: cena e desenhador Skia primeiro (já permitem vistas, seleção e snap com testes), OpenGL em seguida, ainda dentro do item 3 do roteiro.

## Decisão 3 — MVVM: CommunityToolkit.Mvvm

View-models com `CommunityToolkit.Mvvm` 8.4 (geradores de código para propriedades e comandos) e composição por `Microsoft.Extensions.DependencyInjection`. Bindings compilados (padrão do Avalonia 12).

| Opção | A favor | Contra |
| --- | --- | --- |
| **CommunityToolkit.Mvvm** | MIT, mantido pela Microsoft, sem reflexão, curva curta para quem contribui, view-models são classes comuns fáceis de testar; o Dock tem modelo compatível (`Dock.Model.Mvvm`) | Sem operadores reativos prontos |
| ReactiveUI | Composição reativa forte | Curva de aprendizado e depuração mais difíceis para um projeto aberto a estudantes |
| Prism | Módulos e regiões | Licença dupla (comercial) nas versões atuais; mais estrutura do que o App precisa |
| MVVM feito à mão | Zero dependência | Reescrever o que o toolkit já entrega |

Os comandos da interface ficam num **registro único** (identificador, rótulo traduzível, ícone, atalho, condição de uso). A faixa de abas, os menus de contexto e os atalhos leem desse registro. O Avalonia não tem faixa de abas pronta: ela será um controle próprio simples (abas Modelo, Cargas, Análise, Resultados; grupos de botões).

Textos: um dicionário de recursos por idioma (`pt-BR` e `en-US`), ligado por `DynamicResource`, com troca sem reiniciar. Um teste garante que os dois idiomas têm as mesmas chaves.

Tabelas editáveis: `Avalonia.Controls.DataGrid` (livre). Inspetor e propriedades: view-models próprios, com o estado "varia" para edição em lote.

## Decisão 4 — Painéis acopláveis: Dock

`Dock.Avalonia` 12.2 com `Dock.Model.Mvvm` e o tema Fluent do próprio Dock.

| Opção | A favor | Contra |
| --- | --- | --- |
| **Dock (Wiesław Šoltés)** | MIT; acoplar, flutuar, abas, documentos; pacotes para Avalonia 12; funcionou em headless no protótipo | Um mantenedor principal; a gravação do layout pede ajuste (ver protótipo) |
| Painéis fixos com divisores | Sem dependência | Não atende "painéis acopláveis" |
| Docking próprio | Controle total | Meses de trabalho fora do objetivo |

O App fala com o Dock por uma camada fina própria (lista de painéis e de vistas), para que trocar de biblioteca não toque nos view-models.

Estado de tela fica fora do `.reacao`: tema, idioma, layout dos painéis e arquivos recentes numa pasta de dados do usuário; câmeras e vistas de cada modelo no mesmo lugar, indexadas pelo caminho do arquivo.

## Decisão 5 — Edição, desfazer/refazer: documento próprio do App

O App mantém um **documento editável** próprio e converte para o modelo do núcleo quando precisa calcular, validar ou gravar.

- `ModelDocument`: registro imutável com coleções persistentes (`System.Collections.Immutable`), entidades ligadas por número, não por objeto.
- Comando: função com nome que recebe um documento e devolve outro. O histórico guarda os documentos; como as coleções compartilham estrutura, desfazer e refazer são imediatos e baratos em memória. Arrastar um nó vira uma transação só.
- `ModelBridge`: converte documento ⇄ `StructuralModel`. Abrir e salvar passam sempre pelo `ModelFile` do núcleo; o App não escreve JSON do modelo.
- Resultados ficam presos à versão do documento que os gerou; mudou o documento, ficam marcados como desatualizados.
- A análise roda fora da linha de execução da interface.

| Opção | A favor | Contra |
| --- | --- | --- |
| **Documento imutável no App + ponte** | Não toca no núcleo; desfazer trivial e seguro; seleção sobrevive às edições (números estáveis); serve ao assistente da v0.3 (propor = comando ainda não aplicado) | Repete no App a lista de entidades do núcleo |
| Editar o `StructuralModel` direto, com comandos de fazer/desfazer | Sem repetição | O núcleo não tem como apagar ou alterar; cargas por objeto; exigiria mudança grande no núcleo, fora da fronteira desta frente |
| Guardar o JSON do `.reacao` a cada passo | Simples | Custo proporcional ao modelo a cada edição; lento em modelos grandes |

Proteções contra a repetição: (a) teste de ida e volta, em que todo arquivo de exemplo aberto, convertido e regravado sai idêntico; (b) teste que falha quando um tipo do núcleo ganha propriedade que a ponte não conhece, para pegar de imediato as mudanças da frente de Normas (natureza dos casos, formato 2). O documento carrega todas as entidades do formato, inclusive cascas, sólidos e restrições, mesmo sem tela de edição na v0.2, para não perder dados ao abrir e salvar.

## Decisão 6 — Testes

| Camada | O que cobre | Ferramenta |
| --- | --- | --- |
| Lógica | Documento, comandos, histórico, ponte, cena, câmera, seleção, snap, diagramas | xUnit v3, sem Avalonia |
| View-models | Faixa, inspetor, edição em lote, tabelas, fluxo de análise | xUnit v3 |
| Interface headless | Janela, abas, painéis, teclado e mouse na vista (desenhador Skia), captura de quadro com conferência de pixels e poucas imagens de referência com tolerância | `Avalonia.Headless.XUnit` 12.2 |
| OpenGL | Inicialização, shaders e leitura de pixel | Execução sob Xvfb com Mesa no CI (Linux); Windows a acrescentar |

Projetos: `tests/Reacao.App.Tests` em xUnit v3. Os testes atuais continuam em xUnit 2.4; os dois convivem em projetos separados.

## Decisão 7 — Módulos futuros visíveis desde já

A interface mostra desde a v0.2 os módulos do roteiro que ainda não existem (dimensionamento, vento, ligações, memorial, assistente), para que o plano fique visível dentro do programa e os módulos sejam ligados aos poucos.

- Cada comando futuro entra no registro único de comandos (Decisão 3) com o campo "disponível na versão". A faixa mostra o item apagado, com uma etiqueta da versão, e a dica de ferramenta diz quando ele chega.
- Ligar um módulo é trocar esse campo e escrever a ação; não há outro lugar a mexer.
- Só a interface antecipa. O `.reacao` não ganha campos vazios para módulos que não existem: o formato muda quando o módulo chegar.
- A opção "Mostrar recursos futuros" fica ligada durante a 0.x; quem quiser a faixa limpa desliga.
- Um teste falha se algum comando marcado como futuro tiver ação ligada, para que nenhum botão finja funcionar.

## Identidade visual

Referência aprovada pelo João em 02/12/2026: `docs/interface/mockup-v0.2.png` (gerada por `docs/interface/mockup-v0.2.html`).

- Tema escuro por padrão, com destaque vermelho (`#E5383B`) para a aba contextual, o botão ativo e a seleção no navegador; azul só para o elemento selecionado no desenho.
- Três painéis com cantos arredondados: Projeto à esquerda (estreito, com seletor Modelo · Vistas · Cargas · Grupos e caso ativo no rodapé), vistas em abas no centro com barra de ferramentas flutuante, Propriedades à direita com os resultados do elemento.
- Faixa com alturas fixas, ícones de traço único e botões de mesma largura; barra de status com pílulas de liga/desliga.
- Cores de resultado: positivo vermelho, negativo verde, apoios amarelos.

O levantamento do React Structures que orientou o desenho está em `docs/interface/referencia-react-structures.md`.

## Organização dos projetos

- `src/Reacao.Editor`: documento, comandos, histórico, ponte, cena, seleção e snap. Sem Avalonia. Depende de `Reacao.Core`, `Reacao.Solver` e `Reacao.Catalogs`.
- `src/Reacao.App`: Avalonia, views, view-models, desenhadores, Dock.

Motivo da separação: o compilador passa a impedir que lógica dependa de tela, e o servidor MCP da v0.3 vai precisar do documento e dos comandos sem carregar a interface. Se o João preferir um projeto só, as mesmas pastas ficam dentro de `Reacao.App`.

## Consequências

- Dependências novas, todas MIT ou Apache-2.0 (compatíveis com a AGPL): Avalonia, Dock, CommunityToolkit.Mvvm, Silk.NET.OpenGL, Microsoft.Extensions.DependencyInjection, xUnit v3.
- Dois desenhadores para manter; em troca, testes de imagem, máquinas sem GPU e figuras do memorial ficam resolvidos.
- A ponte precisa acompanhar o núcleo; os dois testes de proteção acusam quando ficar para trás.
- O CI ganha restauração de pacotes maior e, mais adiante, uma etapa com Xvfb.

## Pedidos a outras frentes (issues com rótulo "interface", a abrir depois de aceita esta ADR)

1. **Core:** `ModelIssue` com referência estruturada (tipo e número do elemento) e argumentos da mensagem. Sem isso, o item 7 do roteiro (mensagem apontando o elemento) e o inglês dependem de ler o texto em português.
2. **Solver:** observações e exceções com código e argumentos, pelo mesmo motivo do inglês.
3. **Solver:** cancelamento e progresso nas análises longas (`CancellationToken`, `IProgress`).
4. **Geral:** o .NET 8 saiu de suporte em novembro de 2026; avaliar a ida para o .NET 10 (mexe na ADR 0001 e no `global.json`). Atendido pela ADR 0018 (issue #17).

## Notas de implementação (item 1 do roteiro, 02/12/2026)

- **Geradores do Avalonia 12 e SDK.** Os analisadores e o gerador de nomes do Avalonia 12 exigem o compilador do SDK 9.0.300 ou mais novo (Roslyn 4.14); o SDK 8 acusava CS9057. Com o SDK 10 da ADR 0018 eles funcionam normalmente; nenhum contorno ficou no código.
- **Textos.** Os dicionários ficam em JSON embutido (`Localization/Strings`), lidos por um `Localizer` sem Avalonia; o XAML usa `{l:Tr chave}` e os view-models leem pelo indexador. Testes garantem as mesmas chaves e os mesmos marcadores `{0}` nos dois idiomas.
- **Estados dos comandos.** Além de "pronto" e "previsto" (decisão 7), há "em desenvolvimento": comandos da versão atual ainda sem ação, desabilitados e com a dica "Em desenvolvimento para a v0.2". O teste da decisão 7 vale para os dois.
- **Tema do Dock.** As cores do Dock (`Dock*Brush`) são redefinidas nos dicionários de tema do Reação; os cantos arredondados dos painéis do mockup ficam para quando o Dock permitir sem reescrever os modelos.

## Notas de implementação (item 2 do roteiro, 02/12/2026)

- **Projeto `Reacao.Editor`** (sem Avalonia), como previsto em "Organização dos projetos".
- **Documento.** O `ModelDocument` guarda as próprias entidades imutáveis do núcleo (nós, barras, apoios, cascas, sólidos, restrições e os registros de carga) em coleções persistentes, pelo número, em vez de repetir cada tipo no App. Regra do documento: referências entre entidades valem só pelo número; a `ModelBridge` religa tudo ao montar o `StructuralModel`. Para as classes do núcleo sem `with` (barra, apoio, casca, sólido) há cópias explícitas em `CoreCopy`.
- **Casos de carga** têm uma chave interna estável; as combinações apontam para ela, porque os nomes podem repetir.
- **Proteções da decisão 5:** (a) ida e volta com um modelo que usa todas as entidades e os 16 tipos de carga, comparando o JSON do `ModelFile`; (b) testes que listam as propriedades públicas das entidades copiadas e falham se o núcleo mudar (por exemplo, com a natureza dos casos de carga do formato 2).
- **Histórico.** Guarda estados, não diferenças; transações juntam passos (arrastar); cada estado tem versão, e voltar ao estado salvo limpa o "modificado". Limite de 500 passos.
- **Salvar** grava num arquivo temporário e troca no fim.
- **Exemplo embutido:** galpão de 20 × 18 m (28 nós, 47 barras, 3 casos e 3 combinações) com perfis do catálogo, gerado pelo núcleo; um teste garante que ele continua no formato atual.

## Notas de implementação (item 3 do roteiro, 02/12/2026)

- **Cena fora da tela.** Câmera, cena, contornos dos perfis, quadro e cubo de vistas ficam em `Reacao.Editor/Scene`, sem Avalonia. O `Reacao.Editor` passou a referenciar o `Reacao.Catalogs` para achar o perfil pela designação. O quadro (`Frame`) é uma lista de primitivas em pixels (faces sombreadas, linhas, nós, apoios, rótulos), que serve à tela e servirá às figuras do memorial.
- **Skia primeiro, OpenGL depois.** O controle `ModelViewport` pinta o quadro com as primitivas do Avalonia (Skia). O desenho é por pintor, com descarte das faces de costas, sem buffer de profundidade. Isso dispensou o Silk.NET por ora e mantém os testes em headless. O OpenGL da decisão 2 entra quando modelos grandes pedirem; a cena e a câmera não mudam.
- **Câmera.** Z sempre para cima; giro em torno do alvo por azimute e elevação. A escala é a altura visível no plano do alvo, nas duas projeções, para trocar de ortográfica para perspectiva sem perder o enquadramento.
- **Perfis reais.** O contorno sai das cotas do catálogo (sem raios), centrado no centroide e posto nos eixos locais da barra calculados pelo próprio núcleo (`Member.LocalAxes`). Um teste confere que todos os perfis dos catálogos têm contorno com área a menos de 15 % da calculada (25 % no trilho).
- **Vistas.** Planta, elevação e corte são a mesma vista com direção fixa e uma faixa (`ViewRange`) ao longo de Z, Y ou X: o que está no plano escolhido é desenhado; o resto fica apagado e não responde ao mouse. Os planos vêm das coordenadas dos nós. A vista 3D gira; as outras só arrastam e aproximam.
- **Várias vistas.** Cada vista é um documento do Dock; "Lado a lado" cria outro grupo de abas à direita (o `SplitToDock` do Dock 12 não criou a faixa de abas e deixou o grupo novo sem largura, então a divisão é montada à mão na fábrica).

## Notas de implementação (item 4 do roteiro, 02/12/2026)

- **Seleção é estado de tela.** O `SelectionSet` (nós e barras, pelo número) fica no `Reacao.Editor`, mas não entra no `.reacao` nem no histórico. Depois de cada edição, tira o que deixou de existir. É comum a todas as vistas (`InteractionState`).
- **Convenções do AutoCAD**, conhecidas pelos engenheiros: janela da esquerda para a direita (contínua, azul) e cruzada da direita para a esquerda (tracejada, verde); Shift acrescenta, Ctrl alterna; F3 snap, F7 grade, F8 ortogonal; Esc sai da ferramenta e, sem ferramenta, limpa a seleção. O botão do meio e o direito continuam com a navegação (item 3).
- **Atração** (`Snapper`): nó, meio de barra, grade, nessa ordem; o ortogonal prende às direções do plano da vista a partir do ponto anterior, e a atração a nós e meios vence o ortogonal. Os pontos caem no plano de trabalho da vista: planta no nível, elevação no pórtico, corte no plano X; na 3D, o horizontal na cota mais baixa.
- **Coordenadas digitadas** (`CoordinateInput`): três valores são globais; dois valores ficam no plano da vista; `@` é relativo ao ponto anterior e `@d<ângulo` é polar no plano. O separador é ponto e vírgula (a vírgula é o decimal em português); ponto e espaço também valem.
- **Primeiros usos.** Para a seleção e a atração não ficarem sem efeito, entraram Apagar (nós em cascata: barras, apoios, cascas, sólidos, cargas e vínculos ligados) e a ferramenta Nó, com desfazer. As demais ferramentas de desenho e edição são o item 5.
- **O controle de desenho recebe o mouse na área toda** (`ICustomHitTest`); sem isso, só os pontos pintados recebiam o clique.

## Notas de implementação (item 5 do roteiro, 02/12/2026)

- **Edições no Editor, ferramentas no App.** As edições (`DrawEdits`: barra entre pontos, apoios, cargas, mover, copiar, matriz, espelhar) são funções puras sobre o documento, testadas sem tela, e cada uma é um único passo do desfazer. O `ToolRunner` do App guarda a etapa da ferramenta (primeiro ponto, destino) e recebe das vistas só o ponto já atraído ou os elementos clicados; também é testado sem tela.
- **Dois tipos de ferramenta.** As de ponto usam o snap, o ortogonal e as coordenadas digitadas: Nó, Barra, Mover, Copiar, Espelhar, Matriz e Medir. As de clique pegam elementos por clique ou retângulo: Apoio, Carga nodal e Carga em barra. Se já há seleção ao ligar uma ferramenta de clique, ela é aplicada na hora.
- **Nós coincidentes.** Barra, cópia, matriz e espelho reaproveitam o nó que já existe no ponto (tolerância de 0,1 mm) e arredondam as coordenadas novas ao décimo de milímetro. Não ficam nós duplicados nem barras repetidas.
- **Cópias completas.** A cópia de uma barra mantém todos os atributos (via `CoreCopy`, que ganhou o número novo como parâmetro). Os apoios e as cargas dos elementos copiados vêm junto.
- **Caso ativo e cargas na tela.** O caso ativo é estado de tela, escolhido no rodapé do painel Projeto. A cena passou a incluir as cargas desse caso (`SceneModel` com a chave do caso). As setas têm comprimento fixo em pixels, não em escala, com o valor escrito.

## Notas de implementação (item 6 do roteiro, 02/12/2026)

- **Edições do inspetor e das tabelas** em `PropertyEdits` (Editor): coordenadas e propriedades de barras em lote (só o que foi informado muda), troca e remoção de cargas pela posição no caso, casos (criar, mudar, apagar levando junto as referências em combinações, grupos e imperfeições) e combinações. Combinações em texto: "1,25 G + 1,5 Q", com o caso achado pelo nome inteiro ou pelo nome curto (antes do primeiro espaço ou travessão).
- **Inspetor por campos.** O painel Propriedades monta uma lista de campos (texto, escolha, escolha no catálogo, leitura) para a seleção. Valores diferentes aparecem vazios com a dica "vários"; o texto é aplicado no Enter ou ao sair do campo; texto inválido volta e mostra o erro.
- **Catálogo completo** pela `ProfileLibrary` (ADR 0014): séries por fabricação e formato e busca pela designação em todas, numa janela modal. Nos testes, um dublê do diálogo responde.
- **Tabelas com o DataGrid do Avalonia** (`Avalonia.Controls.DataGrid` 12.1.2, licença MIT; o TreeDataGrid foi evitado pela licença, como diz a decisão 6). Cada linha aplica a edição pelo setter da propriedade e as linhas são remontadas a cada documento novo. As tabelas formam um documento do Dock ao lado das vistas; a seleção nas tabelas de nós e barras vira a seleção das vistas.
- **Normas pela interface.** O App passou a referenciar o `Reacao.Codes`, sem alterá-lo: as classes de γ e ψ das listas vêm de `IActionRules` (NBR 8681:2025) e "Gerar NBR 8681" chama o gerador da frente de Normas. As combinações geradas trocam as anteriores e as escritas à mão ficam. O exemplo do galpão passou a ter Q como variável e V0 como vento, para a geração funcionar nele.

## Notas de implementação (item 7 do roteiro, 02/12/2026)

- **Resultados no Editor.** O `Reacao.Editor` passou a referenciar o `Reacao.Solver`. O `AnalysisRunner` verifica o modelo (`ModelValidator`), resolve os casos (`LinearStaticAnalysis`) e as combinações (`CombinationAnalysis`) e monta a envoltória (`ResultEnvelope`). As exceções do motor viram mensagens com os elementos citados (`Diagnostic.Entities`), em vez de chegar à tela. O conjunto guarda a versão do documento calculado.
- **Desenho dos resultados** (`ResultSampler`): a deformada vem da linha elástica do próprio motor (`DeflectionAt`), e os diagramas, dos esforços em 21 pontos por barra (`InternalForcesAt`). Momentos ficam do lado tracionado, pela convenção de `InternalForces`: My positivo traciona −z local e vai para −z. Escalas automáticas: deformada a ~6 % e diagramas a ~8 % do tamanho do modelo. O desenho é montado uma vez no mundo e cada vista só projeta.
- **Desatualizados.** Os resultados são válidos enquanto a versão do histórico for a calculada. Ao editar, somem da tela e o título mostra "desatualizados"; desfazer até a versão calculada os traz de volta sem recalcular.
- **Cálculo em segundo plano** (`Task.Run`), com andamento por caso na barra de status; o documento usado é o do momento do clique.
- **Painel Mensagens**, embaixo das vistas, para a verificação e o cálculo; clicar seleciona os elementos. O layout ganhou uma coluna central vertical (vistas e mensagens).

## Fora desta ADR

Unidades de exibição e conversão, formato do arquivo de estado de tela, ícones e empacotamento/atualização automática terão ADRs próprias (0021 em diante) quando chegarem.

## Fontes

- Avalonia 12, mudanças incompatíveis: https://docs.avaloniaui.net/docs/avalonia12-breaking-changes
- Avalonia, desenho personalizado e interoperação de GPU: https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering
- Avalonia, plataforma headless: https://docs.avaloniaui.net/docs/concepts/headless/
- Avalonia, opções no macOS: https://docs.avaloniaui.net/docs/platform-specific-guides/macos
- Dock: https://github.com/wieslawsoltes/Dock
- HelixToolkit.Nex.Avalonia: https://www.nuget.org/packages/HelixToolkit.Nex.Avalonia/
- Ava3DControl: https://www.nuget.org/packages/Ava3DControl
- TreeDataGrid (licença): https://www.nuget.org/packages/Avalonia.Controls.TreeDataGrid/
