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
7. **Estado de tela.** Por ora a máscara vale enquanto o programa está aberto. Gravar no `.reacao` (caminho do arquivo, escala, base, origem, nível, visível, camadas escondidas) precisa de formato novo do núcleo: pedido ao consolidador no issue #118.
