# ADR 0031 — Panos de carga pela tela e modelo de análise no Calcular

- Situação: aceita
- Data: 04/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0028, ADR 0029, ADR 0030, ADR 0050 (formato 7)

## Contexto

No item 4 da segunda avaliação de 03/12, o João pediu os panos do CYPE 3D: uma região que leva a carga por área às vigas, em uma ou duas direções.

O formato 7 (#72) e o Motor (#70) já trazem:

- o pano (`LoadPanel`);
- a carga dele por caso (`PanelLoad`);
- a distribuição às barras (`PanelLoadDistribution`);
- o `AnalysisModel.Build`, que leva para o solver os panos, a disposição considerada no cálculo e as placas-objeto.

Havia um problema maior: `docs/limitacoes.md` registrava, como pendência pesada, que o `AnalysisModel.Build` só era chamado nos testes. O Calcular da tela usava o modelo do usuário, então um pano ou o "Considerar no cálculo" da janela Tipo de barra (ADR 0030) não mudavam nada no resultado.

## Decisão

1. **O Calcular passa pelo modelo de análise.**
   - `AnalysisRunner.Prepare` é o passo comum aos motores Reação e OpenSees. Quando `AnalysisModel.IsNeeded`, ele monta o modelo de análise depois da verificação e entrega esse modelo ao solver.
   - As observações do Build vão para o painel Mensagens, e um erro do Build impede o cálculo.
   - O documento não muda.
2. **Barras divididas só no cálculo** (malha das placas-objeto) mostram na tela os resultados do primeiro trecho. Um aviso lista essas barras.
   - Hoje isso não acontece pela tela: os panos e a disposição não dividem barras, e a ferramenta Laje (ADR 0029) gera a malha no próprio documento.
   - Mapear os trechos (`MemberPieces`) fica para quando a tela criar placas-objeto.
3. **Ferramenta Pano** (aba Cargas):
   - os cantos do contorno são clicados como na Laje: fecha no primeiro canto ou em "Fechar e criar", e Esc tira o último canto;
   - a distribuição é em duas direções (áreas de influência) ou numa direção, com o vão em X ou em Y;
   - a carga q em kN/m² (Z global) entra no caso ativo;
   - a lista "Panos do modelo" tem área, distribuição, carga no caso ativo, "+ q" (soma carga no caso ativo) e ✕ (apaga o pano e as cargas dele em todos os casos);
   - as regras do núcleo (`LoadPanel.Validate`) conferem o pano antes de criar.
4. **Na vista**, o pano aparece com contorno tracejado, preenchimento leve e "P1 · 0,25 kN/m²", na cor do caso ativo, sempre visível.
5. **As cargas que o pano manda às barras são desenhadas** quando as cargas estão à vista.
   - A distribuição é a mesma do núcleo que o Calcular usa (`PanelLoadDistribution`), juntada por barra num perfil de 25 pontos. Por isso o desenho mostra o que vai ao solver.
   - Aparecem setas, o contorno do perfil e o maior valor.
   - Num quadrado de 4 m com 2,5 kN/m², o perfil soma os mesmos 40 kN das reações.
6. **O pano é um elemento selecionável.**
   - A seleção (`SelectionSet.Panels`, `ElementKinds.Panels`) aceita panos.
   - Na vista, o clique dentro do contorno escolhe o pano quando não há nó nem barra perto; com panos sobrepostos, vale o menor. O pano selecionado fica destacado.
   - No painel Projeto, o grupo Elementos → Panos lista cada pano com distribuição e área; o clique seleciona.
   - No inspetor aparecem área, distribuição (duas direções, ou uma com vão em X ou em Y) e "q no caso ativo", editáveis. As cargas da seleção incluem as do pano.
   - Delete apaga o pano e as cargas dele.

## Consequências

- O valor do pano fica em kN/m², sem unidade de exibição própria para carga por área.
- A seleção por janela ainda não pega panos; eles são escolhidos por clique ou pelo painel Projeto.
- Ao abrir o Selecionar, o aviso da ferramenta anterior agora é limpo. Esse defeito já existia antes.
- Testes:
  - `PanelEditsTests` (Editor): equilíbrio de corpo livre (reações verticais = q × área), em duas e numa direção, soma de cargas, apagar, a disposição considerada chegando ao modelo do solver, o perfil desenhado somando q × área, a seleção, o clique no pano e as edições do inspetor;
  - `PanelsWorkflowTests` (App): pano numa água do telhado do galpão, reação vertical aumentando q × área inclinada, Calcular, desenho e lista; seleção pelo painel Projeto, inspetor, setas nas barras e Delete;
  - janela sem tela, com as capturas `docs/interface/panos-de-carga.png` e `panos-selecao-e-cargas.png`.
