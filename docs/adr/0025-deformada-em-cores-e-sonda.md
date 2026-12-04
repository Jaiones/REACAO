# ADR 0025 — Deformada em cores e sonda no pórtico deformado

- Situação: aceita
- Data: 03/12/2026
- Frente: Interface (Reacao.App, Reacao.Editor)
- Relacionadas: ADR 0020, ADR 0024

## Contexto

Na avaliação dos resultados, o João sentiu falta de duas coisas na deformada:

- uma escala de cores que mostre onde a estrutura se desloca mais;
- passar o mouse no pórtico deformado, ou ao longo da barra, e ler o deslocamento daquele ponto.

Até aqui a deformada era uma linha de cor única com 11 pontos por barra, e a sonda mostrava só os esforços.

## Decisão

1. **O deslocamento é o real, não o da tela.** `ResultSampler.Build` guarda, para cada ponto da deformada, o deslocamento do ponto da barra (m), tirado da mesma linha elástica do motor (`DisplacementAt`). A cor e a sonda usam esse valor; a ampliação só muda o desenho. A barra ganhou 21 pontos (`DeformedSamples = 20` trechos), para a cor variar sem degraus.
2. **Escala contínua de |u|.** `ColorScale` vai de azul (zero) a ciano, verde, amarelo e vermelho (o maior |u| do estado mostrado). O zero é fixo em azul, para que dois estados se comparem pela cor. A legenda fica na vista, no canto direito abaixo do cubo, com cinco valores na unidade de deslocamento escolhida em Configuração. O botão "Escala de cores" da barra de resultados liga e desliga; sem ela, a deformada volta à cor única.
3. **A sonda da deformada fica no editor.** `FrameBuilder.PickDeformed` acha a barra e a posição (0 a 1) do ponto da deformada mais perto do cursor, na tela. A vista marca o ponto com uma bolinha e um rótulo com |u|. A barra de status mostra a barra, x, |u| e as componentes ux, uy e uz (eixos globais).
4. **Quem ganha quando o cursor está perto das duas.** Ganha o que estiver mais perto: o nó, o eixo original da barra ou a deformada. No eixo original continua a sonda de esforços, que agora também traz o |u| do ponto. Assim dá para ler o deslocamento andando ao longo da barra, sem precisar mirar a linha deformada.
5. **Estado de tela.** O liga/desliga da escala de cores não vai para o modelo nem para o arquivo.

## Consequências

- A envoltória continua sem deformada (já constava em `docs/limitacoes.md`), e por isso sem cores nem sonda de deslocamento.
- A escala colore só a deformada das barras. Mapas de cascas e sólidos seguem pendentes.
- Os testes estão em `DeformedColorTests` (Editor), em `DeformedProbeTests` e em `ResultsWorkflowTests` (App). Também há uma captura sem tela: `docs/interface/deformada-cores-sonda.png`.
- A flecha no meio do vão confere com a viga biapoiada de Gere e Goodno, 5qL⁴/384EI, já usada em `ResultsTests`.
