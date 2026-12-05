# ADR 0036 — Laje como objeto único, com a malha gerada no cálculo

- Situação: aceita
- Data: 05/12/2026
- Frente: Interface (Reacao.App e Reacao.Editor)
- Relacionadas: ADR 0029 (placas pela tela), ADR 0031 (modelo de análise no Calcular), ADR 0050 (modelo de análise do núcleo), ADR 0035 (lote A)

## Contexto

Na segunda avaliação de 05/12 (item 4), o João estranhou a ferramenta Laje: ela criava dezenas de nós e cascas pequenas
no modelo. No CYPE 3D se desenha a laje, define-se a malha e a tela mostra um pano só; os elementos finitos ficam por
conta do cálculo.

O núcleo já tinha o que faltava:

- a placa como objeto do formato 7 (`Plate`: contorno, espessura, material, tamanho da malha, aberturas);
- a carga por área na placa (`PlatePressure`);
- o modelo de análise (`AnalysisModel`), que malha as placas a cada cálculo e divide as barras sob elas nos nós da malha, com as cargas repartidas.

Faltava a tela. Nenhum motor precisou mudar.

## Decisão

1. **A ferramenta Laje cria um objeto `Plate`.** O documento não ganha nós, barras divididas nem cascas. A mensagem diz
   quantos elementos o cálculo vai gerar e avisa quando a laje não toca barra nem apoio (mecanismo). A opção "Dividir
   as barras sob a placa" sai: a divisão é sempre feita, e só no cálculo.
2. **Na tela, a laje é um pano** com borda, preenchimento e o rótulo "L1 · 12 cm". Ela se seleciona com um clique dentro
   do contorno, entra no filtro de seleção e é apagada com Delete, levando as cargas dela.
3. **Malha sob demanda.** O botão "Malha" na barra de status mostra os elementos que o cálculo vai gerar. A malha é
   montada pelo mesmo `AnalysisModel` do cálculo e guardada enquanto o documento não muda.
4. **Inspetor da laje:**
   - espessura, tamanho da malha e material (concretos em uso e os usuais do catálogo);
   - número de elementos no cálculo;
   - as cargas da laje em todos os casos, com a mesma lista do pano: inverter, apagar e acrescentar. As direções são as globais (gravidade, ±X, ±Y, ±Z) e a normal da laje (±z local), que o núcleo aceita em `ShellLoadDirection`.
5. **Painel Projeto:** um grupo **Lajes**, com "L1 · 12 cm · C30" e o número de casos com carga. O clique seleciona a laje.
6. **Resultados das barras divididas só no cálculo.** Cada estado de resultados guarda os trechos (`ResultState.Pieces`).
   Os diagramas, a deformada e os valores sob o cursor leem a barra do documento pelos trechos (`ResultState.Locate`).
   Isso tira o atalho da ADR 0031, que mostrava só o primeiro trecho.
7. **Verificar** conta as lajes junto com as cascas e os sólidos.

## Consequências

- **Verificação da comparação com o jeito antigo.** Mesmo contorno, malha e pressão, num mezanino do exemplo que corta
  os pilares:
  - o equilíbrio bate;
  - as reações de cada apoio ficam dentro de 5% da maior reação;
  - a malha antiga tinha quadriláteros, a do cálculo tem triângulos e passa pelos nós de pilar dentro da laje.

  Teste: `Plate_object_gives_the_same_reactions_as_the_old_meshed_shells`.
- **Momentos da viga sob a laje.** Viga sob uma laje de 1 mm, comparada ao pórtico sem laje: os momentos ficam dentro
  de 3% em todo o vão. A diferença vem da membrana, que trava a viga no plano.

  Teste: `Beam_split_by_the_slab_mesh_shows_results_along_the_whole_beam`.
- **Malha de quadriláteros.** O núcleo malha toda placa-objeto com triângulos (`PanelMesher.Polygon`). Laje de quatro
  cantos sem abertura poderia usar quadriláteros, como fazia a ferramenta antiga e como faz o CYPE. Pedido aberto à
  frente do Motor no issue #98.
- **Esforços na laje.** Mapa de cores dos esforços e deslocamentos na laje: a tela ainda não desenha resultados de casca,
  nem antes nem agora.
- **Edição do contorno.** Mover vértices e acrescentar aberturas pela tela ainda não existem; apague e desenhe de novo.
  Mover e copiar a seleção ainda não levam a laje.
- As cascas soltas de arquivos antigos continuam abrindo e calculando; a função `PlateEdits.Create` fica para elas e
  para a comparação.
