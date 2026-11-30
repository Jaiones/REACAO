# ADR 0007 — Placas e cascas: primeira etapa

- **Situação:** proposta (pedido do João em 30/11/2026: começar placas e cascas e ir validando); código aguarda revisão no pull request
- **Data:** 30/11/2026
- **Altera o roteiro:** as cascas estavam na v0.7. O motor começa agora; interface, malha automática e dimensionamento de lajes continuam nas versões de origem.

## Decisão

- **Elemento:** quadrilátero plano de quatro nós com 6 graus de liberdade por nó, os mesmos nós das barras. Laje, parede e chapa dobrada usam o mesmo elemento.
- **Membrana:** bilinear com modos incompatíveis (QM6; Taylor, Beresford e Wilson, 1976). Passa no teste da malha e representa flexão no plano.
- **Flexão:** Reissner-Mindlin com interpolação mista das distorções de cortante (MITC4; Bathe e Dvorkin, 1985). Vale para placa fina e espessa, sem travamento por cortante. Fator de cisalhamento 5/6.
- **Rotação em torno da normal:** penalidade que liga a média das rotações dos nós à rotação do contínuo no centro (Hughes e Brezzi, 1989) mais rigidez à diferença entre as rotações (Zienkiewicz e Taylor). As duas são nulas em movimento de corpo rígido. A primeira versão tinha uma parcela absoluta na diagonal, que quebrava o equilíbrio de momentos na cobertura de Scordelis-Lo e foi retirada.
- **Material:** isotrópico, com ν = E/2G − 1 (o núcleo continua sem presumir o coeficiente de Poisson).
- **Cargas:** uniforme por área (normal ao elemento ou em direção global) e peso próprio. Forças nodais consistentes.
- **Resultados:** esforços por unidade de comprimento no centro do elemento, nos eixos locais (Nx, Ny, Nxy, Mx, My, Mxy, Qx, Qy). Momento positivo traciona a face −z, como nas barras.
- **Massa:** concentrada nos nós (um quarto por nó), nas três translações.
- **Onde entra:** análise estática linear, modal, espectro de resposta, histórico no tempo, regime harmônico, construção em etapas e rótulas. No P-Delta e na flambagem as cascas entram só com a rigidez elástica (sem rigidez geométrica). A análise de grandes deslocamentos recusa modelos com cascas.

## Validação desta etapa

Ver `docs/benchmarks.md`: teste da malha de membrana e de flexão (exatos), placa quadrada apoiada e engastada, viga reta e cobertura de Scordelis-Lo de MacNeal e Harder, frequência de placa apoiada e laje sobre vigas.

## O que falta (próximas etapas, na ordem proposta)

1. Elemento triangular e correção para quadriláteros empenados (casca hemisférica e viga torcida de MacNeal e Harder; exemplos 2-004 e 2-007 do SAP2000).
2. Esforços nos nós com média entre elementos, tensões nas faces e reações de borda por comprimento.
3. Cargas: temperatura uniforme e gradiente (2-013, 2-014), pressão hidrostática, carga linear e concentrada dentro do elemento.
4. Base elástica por área (2-009), material ortotrópico (2-015), espessuras diferentes para membrana e flexão.
5. Rigidez geométrica da casca: flambagem (2-016, 2-017) e P-Delta.
6. Massa consistente e modos de placa em balanço (2-008).
7. Ligação barra–casca com excentricidade (viga abaixo da laje) e malha automática de painéis.
8. Grandes deslocamentos (2-018, 2-019) e protensão em área (2-020).

## Limites conhecidos

- **Enunciados do SAP2000:** o PDF do acervo traz só o índice do grupo de cascas (exemplos 2-001 a 2-020), sem as páginas dos exemplos. Os quatro reproduzidos são problemas clássicos de MacNeal e Harder, com dados conhecidos; os demais dependem do manual completo.
- **Elemento plano:** nós fora do plano médio geram aviso (`CASCA_EMPENADA`) e perda de precisão.
- **Solver denso:** uma malha de 16 × 16 (1734 graus de liberdade) leva cerca de 4 s. Malhas de laje reais precisam do solver esparso, que passa a ser o próximo item obrigatório do motor.
- **Esforços só no centro do elemento.**
