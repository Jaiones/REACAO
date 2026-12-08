# ADR 0038 — Vistas como no CYPE 3D: por nível, por eixo, por pontos e da seleção

- Situação: aceita
- Data: 06/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0034 (faixa e vistas), issue #95 (vistas guardadas no `.reacao`, formato 9)

## Contexto

Na avaliação de 06/12, o João pediu três coisas:
- eixos e níveis na aba Vista, e camadas no começo da aba Modelo;
- plantas criadas sozinhas, uma por nível;
- um jeito de criar cortes e vistas 3D. O corte só pulava entre os planos que têm nós (de 0,5 em 0,5 m no exemplo), e não havia 3D de parte do modelo.

No CYPE 3D, a opção "Janela › Abrir nova" oferece:
- **vista 2D de um plano ortogonal a X, Y ou Z**, definida por duas linhas;
- **vista 2D de um plano** por três pontos não alinhados, útil para um pórtico, uma fachada ou uma água do telhado;
- **vista 3D de uma seleção**: os elementos escolhidos e os criados depois nela.

Numa vista 2D, só aparecem os elementos contidos no plano. Com níveis e eixos definidos, o CYPE dá ainda as vistas de cada nível e de cada eixo.

## Decisão

1. **Faixa:**
   - Eixos e Níveis vão para a aba Vista, num grupo Referências depois da navegação;
   - Camadas (com Geradores) abre a aba Modelo.
2. **Painel Projeto › Vistas**, montado do modelo a cada mudança:
   - o 3D;
   - **Plantas por nível**: uma por nível, com o nome e a cota;
   - **Elevações por eixo**: o eixo paralelo a X dá a elevação e o paralelo a Y dá o corte;
   - **Vistas criadas**.

   O clique abre a vista no plano certo ou traz para a frente a que já está aberta, sem duplicar.
3. **Nova vista** (aba Vista; o botão abre o corte e a seta ▾ dá as três opções):
   - **Corte por dois pontos:** a linha do corte clicada em planta define um plano vertical qualquer, não só paralelo a X ou a Y. A câmera olha de frente, com o primeiro ponto à esquerda.
   - **Plano por três pontos:** um plano qualquer (pórtico, fachada, água do telhado), com o primeiro eixo do primeiro para o segundo ponto.
   - **3D da seleção:** os elementos selecionados, com os nós das pontas, os apoios e as cargas deles. Barras, nós, lajes e panos criados depois (nesta vista ou em outra) também aparecem.

   Nas vistas por pontos só aparece o que está no plano. A barra que atravessa o plano aparece cortada, como já acontecia nas plantas.
4. **Estado só de tela.** As vistas criadas valem enquanto o arquivo está aberto (a regra da frente: estado de tela fica fora do modelo).

   Para gravá-las no `.reacao`, com nome e linha de corte, falta o formato 9: issue #95, com o consolidador.

## Consequências

- **Planos e filtro.** Os planos das vistas por pontos (`ViewPlanes`) e o filtro da cena (`SceneModel.Only`) ficam no Editor, com testes.
- **Ainda não existe:**
  - renomear uma vista criada;
  - corte com profundidade (faixa de espessura); o corte é um plano só;
  - plano ortogonal escolhido por duas linhas, como no CYPE. O corte por dois pontos cobre o caso vertical; o horizontal é a planta do nível.
- **Fechar uma vista criada** tira a aba; ela continua na lista "Vistas criadas" e volta com um clique.

## Fontes

- CYPE, "CYPE 3D — Work environment and options in the Window tab" (info.cype.com).
- CYPE 3D, manual do usuário, item 2.1, janelas e vistas.

## Revisão de 06/12: corte lançado na planta, como no Revit e no Eberick

O João pediu que o corte seja lançado na planta 2D, definindo onde fica e a profundidade, e que apareça desenhado como no Revit, na planta e no 3D. A faixa de ADRs da Interface acabou (0039), por isso a decisão fica registrada aqui.

1. **Ferramenta de corte com três cliques:**
   - os dois primeiros dão a linha;
   - o terceiro diz o lado para onde se olha e a profundidade (a distância do ponto à linha);
   - Enter ou clique direito no terceiro passo cria o corte sem profundidade.

   No arquivo, a linha é gravada de modo que se olhe para a esquerda do primeiro ponto para o segundo. O primeiro ponto fica à esquerda na vista do corte.
2. **Marca do corte:**
   - **na planta:** a linha traço-ponto, com as cabeças apontando para onde se olha, o nome e a faixa tracejada da profundidade;
   - **no 3D:** o plano do corte transparente, da base ao topo do modelo, com a borda e o nome;
   - elevações e os próprios cortes não mostram marcas;
   - as marcas são desenhadas por cima das barras, como anotação.
3. **Clique na marca** (linha na planta, borda do plano no 3D) abre a vista do corte, como o duplo clique na cabeça do corte no Revit.
4. **Inverter sentido** (bloco "Vista ativa"): troca as pontas da linha, a câmera passa a olhar para o outro lado, e o corte guardado é atualizado, com desfazer.
5. **Planta e elevação "de todos os planos"** continuam sem campo de profundidade: já mostram tudo. A planta de um nível, a elevação ou o corte de um eixo e o plano por três pontos têm profundidade (ADR 0039).

## Revisão de 06/12: máscara DWG de lançamento, como no CYPE 3D

O João pediu para importar um DWG como máscara de lançamento:
- definir a escala e o ponto de origem, e o plano (nível) a que o desenho pertence;
- escalar como no CYPE 3D: mede-se um elemento do desenho, diz-se quanto ele tem em metros e a escala se ajusta sem trocar a origem;
- ligar e desligar a máscara.

1. **Leitura do DWG e do DXF.** A biblioteca é o **ACadSharp** (MIT, em `THIRD-PARTY-NOTICES.md`), dentro do `Reacao.Editor`, em `Underlays`.
   - Entram retas, polilinhas (trecho curvo, o bulge, vira arco em pedaços de até 10°), arcos e círculos (em trechos), sólidos 2D e blocos explodidos.
   - Entram também texto e texto múltiplo (só o texto, sem formatação), cotas (as linhas e o texto do bloco da cota) e o contorno das hachuras (o padrão de preenchimento fica de fora).
   - Cada linha e texto guarda a camada e a cor (da entidade, da camada ou do bloco). Dentro de bloco, o que está na camada "0" toma a camada do bloco, como no AutoCAD.
   - A unidade do arquivo ($INSUNITS) dá a escala inicial (mm, cm, m, polegada, pé). Sem unidade, começa com 1 m por unidade.
2. **Posição** (`Underlay`). Um ponto do desenho (`Base`) fica num ponto do modelo (`Origin`), com a escala em metros por unidade. O desenho fica deitado no plano horizontal da cota do nível escolhido.
   - **Medir para escalar:** dois cliques sobre o desenho e a medida real. A escala muda e a origem fica no lugar.
   - **Mover origem:** um clique no ponto do desenho e outro no ponto do modelo onde ele deve ficar.
3. **Onde aparece.** Linhas finas, nas cores do desenho e um pouco apagadas (branco e preto viram a cor neutra do tema), e textos por baixo do modelo, nas plantas do nível da máscara (pela faixa da vista) e no 3D. Não aparece nas elevações nem nos cortes.
4. **Snap.** O lançamento prende na ponta de linha da máscara (ponto final, quadrado como no AutoCAD), no cruzamento de duas linhas e no ponto mais próximo de uma linha. Nós e barras do modelo têm prioridade.
5. **Ligar e desligar:** "Máscara" na barra de status liga e desliga todas. "Visível", no painel Máscaras DWG, liga e desliga cada uma. Em "Camadas do desenho", cada camada tem a caixa de mostrar ou esconder, com "Mostrar todas" e "Esconder todas"; a camada escondida some da vista e do snap.
6. **Desenhos grandes.** O quadro só leva os trechos que caem na tela (a reta com as duas pontas do mesmo lado de fora fica de fora) e só os textos com 4 px ou mais. O snap procura nesses trechos.
7. **No arquivo (formato 10).** Pela decisão do João (avaliação de 06/12, item 2, com mudança no núcleo autorizada só para isto), a máscara fica no `.reacao`, na lista `mascaras`: caminho do desenho (`arquivo`), `escala`, `base` (x, y do desenho), `origem` (x, y, z do modelo; z é o nível), `visivel` e `camadasOcultas`. O desenho não entra no projeto. Ao abrir, ele é procurado no caminho gravado e, se não estiver lá, com o mesmo nome na pasta do projeto; sem o desenho, a máscara fica no arquivo e o painel avisa. Cada ajuste (escala, origem, nível, ligar, camadas) é um passo do desfazer. O núcleo confere caminho não vazio, escala positiva e números finitos; o cálculo ignora as máscaras. Fecha o issue #118.

## Revisão de 06/12 (tarde): avaliação da tela, itens 1 a 7

1. **Barra da vista dentro da vista.** O bloco "Vista ativa" sai das Propriedades. A vista ativa mostra, no canto de cima, ao lado do plano: o nome (mude e guarde para renomear), guardar, apagar e, no corte, a profundidade e inverter o sentido. Corte, plano e 3D da seleção já são guardados ao criar.
2. **Máscara no arquivo:** item 7 da revisão da máscara (formato 10).
3. **Eixos e Níveis em telas separadas.** Cada botão abre a sua: a de eixos troca só os eixos; a de níveis, só os níveis. Apagar também vale só para a sua metade.
4. **Contraventamento sem comando próprio.** A ferramenta Barra pede o tipo antes de lançar, em botões com ícone (Genérica, Pilar, Viga, Contravento, Terça, Tirante). O tipo já escolhe a análise: contravento rotulado, tirante só à tração (ADR 0037), o resto pórtico; e grava o tipo da barra para a verificação. Os critérios do contraventamento são vistos no lançamento pelo Verificar (F5): X em quadro fechado e completo, tirante sem a outra diagonal.
5. **Corte mais claro.** Pedido fora da planta, vai para uma planta aberta ou abre uma. Depois da linha, a faixa da profundidade e a seta do lado para onde se olha seguem o cursor. As ferramentas de corte, plano e medir ou mover a máscara passam a ter snap e marcador do cursor na vista (estavam fora da lista de ferramentas de pontos). As opções da ferramenta deixam de mostrar o nome da chave do texto.
6. **Aba Vista.** Níveis e Eixos na frente. Os botões 3D, Planta, Elevação e Corte saem da faixa (continuam na busca de comandos). "Nova vista" abre a lista com ícone: 3D, planta de um nível, elevação de um eixo, corte por dois pontos, plano por três pontos e 3D da seleção.
7. **Ícones nos menus da faixa.** Os itens do menu ▾ têm ícone: "Tipo de barra" (verificação, flambagem, flambagem lateral, flecha, disposição) e "Nova vista".

O item 8 (janela de verificação pensando no concreto) é proposta, em `docs/interface/criterios-por-tipo.md`, e espera a aprovação do João.

**Ajuste da noite de 06/12:** o botão Máscara DWG vai para a aba Arquivo, no grupo das importações (é desenho de referência importado), e o campo Camada passa a ser o primeiro das Propriedades.

## Revisão de 07/12: leitura do lançamento

1. **Tirante tracejado.** No modo de linhas, a barra só à tração aparece tracejada.
2. **Ligação no nó.** O símbolo fica em cima do nó: quadrado engastado, bolinha rotulado, triângulo semirrígido (semirrígido vence rotulado, que vence engastado, como no grupo do nó no painel Projeto). Nas Propriedades do nó sai o apoio (que se lança com a ferramenta Apoio) e entra "Ligação no nó", que muda a ponta de todas as barras de pórtico que chegam ali. As Propriedades da barra deixam de mostrar ligação de início e fim; a ponta de uma barra só continua na janela Liberações.
3. **Como trabalha.** "Comportamento" e "Esforço axial" viram um campo só (pórtico, treliça, contraventamento só à tração, escora só à compressão), com "Como escolher?", que abre a explicação de cada opção e a aplica às barras selecionadas.
4. **Vistas pelo botão direito** na lista do Projeto: renomear (ali mesmo), copiar e apagar.
5. **Barra de status mais curta.** As unidades saem dela (ficam na Configuração) e a memória vai para o topo, ao lado da busca.
6. **Correção:** a aba 3D de partida não tinha a barra da vista ligada e mostrava os campos de corte vazios.

## Revisão de 08/12: janela dos geradores (issue #121)

O botão Geradores da aba Modelo abre a janela "Geradores": galeria à esquerda (pórtico plano pronto; treliça, grelha e galpão com a versão prevista), medidas no meio e esboço em elevação com cotas e apoios à direita. Vãos e alturas usam o formato dos eixos (`ReferenceGenerator.ParseSpacings`). Gerar chama `GeneratorEdits.PlaneFrame` (ADR 0094) como edição do usuário, um passo do desfazer ("gerar pórtico (N barras)"), sem a aprovação das propostas da IA. Geometria, validação e o limite de 1000 barras ficam no Editor: a janela só mostra o motivo e bloqueia o botão. Seções e materiais são as listas da ferramenta Barra, com o "Catálogo…" para qualquer perfil.

## Revisão de 08/12 (noite): passo "Disposição" da janela de seção e formato 11

Depois do perfil, a janela de seção tem o passo "2 Disposição": só as disposições que o catálogo dá para o formato do perfil (`CompositeSection.OptionsFor`), em ícones com o contorno montado; a forma de ligação; os campos dos dados de cada disposição, só os que a ligação usa (presilhas só com presilhas, chapa contínua só com chapa); e as propriedades da seção montada (A, I, W, Z, r, J, Cw) à vista. Dado inválido mostra o motivo e bloqueia o OK. As disposições que pedem um segundo perfil ficam fora por enquanto.

As quatro partes (perfil-base, disposição, ligação e dados) vão para o `.reacao` no formato 11, dentro do `profile` da seção: `arrangement`, `connection` e `data` (dicionário com os dados diferentes de zero, em mm; verdadeiro como 1). Para isso o `CatalogReference` do núcleo ganhou três campos opcionais, mudança autorizada pelo João para este pedido. A leitura recusa disposição sem ligação (e o contrário) e dado negativo ou não finito. Arquivos do formato 10 abrem com perfil simples. Ao reabrir a janela numa barra com seção composta, ela volta no passo "Disposição" com a mesma escolha, e o 3D desenha o contorno montado (`CompositeReferences` no Editor). Escolher a seção é um passo do desfazer.

## Revisão de 08/12 (tarde): avaliação da tela, itens 1 a 4

1. **Cota dinâmica**, como no CYPE 3D: com uma ferramenta de ponto e um ponto anterior, a linha até o cursor leva o comprimento e o ângulo (no plano de trabalho; fora dele, o ângulo com o plano, 90° na vertical). Digitar números sobre a vista vai para a caixa de coordenadas e aparece na cota; um número só (vírgula decimal) com Enter põe o ponto a essa distância na direção do cursor (`CoordinateInput.Parse` com o cursor). Com ponto e vírgula, espaço, `@` ou `<`, valem as regras de antes.
2. **3D leve**: o quadro só se refaz quando o desenho muda (câmera, modelo, opções); cursor, pré-seleção e atração só redesenham por cima. As concordâncias dos perfis viram poucas cordas no 3D (`ProfileOutline.DrawLoops`, giro acumulado de 20°, pontas dos lados longos mantidas) e a barra com menos de 7 px de seção na tela vira caixa. Geometria das faces e pincéis reaproveitados. Galpão treliçado de 984 barras: de 28 mil faces (~130 ms por quadro) para ~3 mil (~12 ms).
3. **Símbolos de nó do mesmo tamanho**: quadrado (engastado e nó solto, vazado), bolinha e triângulo com 9 a 12 px.
4. **Janela de seção numa tela só**, como no CYPE 3D: formato, série e perfil em cima; disposição, ligação e dados numa faixa embaixo, sempre à vista; a ficha mostra o perfil ou, com disposição, a seção montada. Trocar de perfil do mesmo formato mantém a disposição e a ligação. Os passos "1 Perfil" e "2 Disposição" saem.

## Revisão de 08/12 (noite): símbolos, entrada dinâmica, disposições e botão Seção

1. **Símbolos de nó num padrão só**: quadrado, bolinha e triângulo preenchidos de escuro com borda amarela; no tema claro, fundo claro com borda azul-escura (`R.NodeMark`, `R.NodeMarkFill`). A forma diz a ligação; a cor é a mesma.
2. **Entrada dinâmica em painel junto do cursor**, como no CYPE 3D: quatro modos (comprimento na direção do cursor; comprimento e ângulo no plano da vista; deslocamento ΔX, ΔY, ΔZ; coordenadas X, Y, Z). O painel segue o cursor até se digitar nele. Os números digitados sobre a vista vão para o primeiro campo, Tab passa de campo, Enter põe o ponto, Esc limpa. A conta fica no Editor (`DynamicInput`). A caixa de coordenadas da barra de status continua.
3. **Disposições sem desenho**: as chapas laterais começam com a altura do perfil e a mísula com metade dela. A disposição que não monta com o perfil escolhido (a cruz de um I de mesa larga) não aparece. Um teste passa por todos os formatos do catálogo.
4. **Solda descontínua**: depende do Catálogo (issue #140).
5. **Botão Seção** (aba Modelo) pronto: abre o catálogo para as barras selecionadas e troca a seção num passo do desfazer.

