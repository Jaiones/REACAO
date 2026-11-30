# ADR 0008 — Motor pronto para a interface de lajes e paredes

- Situação: aceita
- Data: 2026-11-30

## Contexto

A interface só começa depois de o motor estar fechado e validado. Para lajes e paredes faltava o que a tela vai pedir todos os dias: malhar um painel, ligar a laje às vigas e aos pilares, pôr carga de parede, de água e concentrada, e mostrar tensões. Esta ADR registra as decisões que cruzam o modelo (`Reacao.Core`) e o solver.

## Decisões

1. **A malha automática mora no `Reacao.Core`** (`Reacao.Core.Meshing.PanelMesher`), não no solver nem na interface: é geometria do modelo, e o servidor MCP e os testes usam a mesma rotina. Três entradas:
   - painel de quatro lados retos, por número de divisões ou por tamanho máximo de elemento (malha mapeada);
   - painel plano de contorno ortogonal (L, T, U) com aberturas retangulares e pontos de passagem obrigatória; as linhas da malha passam por todos os vértices, de modo que o contorno é exato;
   - divisão das barras de pórtico nos nós que caem sobre o seu eixo.
2. **Ligação por nós comuns.** Um nó novo que coincide com um nó existente (tolerância de 10⁻⁶ na unidade do modelo) é reaproveitado. É assim que painéis vizinhos, pilares e vigas se ligam; não há restrição de borda entre malhas diferentes. Painéis vizinhos precisam do mesmo número de divisões no lado comum.
3. **Viga sob a laje = barra com trechos rígidos.** Não foi criado elemento novo: a barra liga os nós da laje e leva o mesmo trecho rígido vertical nas duas pontas. A divisão nos nós da malha interpola os trechos rígidos. O conjunto reproduz a viga T da teoria de vigas (flecha a 0,8%).
4. **Barras com carga aplicada, de treliça, de seção variável ou com empenamento impedido não são divididas.** As cargas referem-se à barra inteira; a ordem de trabalho é malhar e dividir primeiro, carregar depois. A interface deve seguir essa ordem (ou regerar as cargas).
5. **Tensões de casca são calculadas dos esforços** (σ = N/t ± 6M/t²), para seção homogênea. Face de cima = +z local. Valem para material isotrópico e ortotrópico de uma camada.
6. **Cargas em casca:** a pressão ganhou valores por nó (variação bilinear); o empuxo hidrostático é um atalho que gera esses valores; a força concentrada é dada num ponto global e vai aos nós pelas funções de forma; a carga em linha é dada sobre lados de elementos, e a linha precisa coincidir com lados da malha (erro claro quando não coincide). Por isso a malha aceita pontos de passagem obrigatória.
7. **Base de casca sem tração por elemento:** o elemento inteiro liga ou desliga pelo deslocamento do centro, no mesmo laço de tentativas das barras de um só sentido. A precisão do comprimento de contato é a do tamanho do elemento.
8. **Relação constitutiva única** (`ShellConstitutive`): matriz 3 × 3 de membrana e flexão, 2 × 2 de cortante e vetor de dilatações, nos eixos locais. Quadrilátero e triângulo usam a mesma, o que deu ao triângulo a ortotropia e a temperatura ortotrópica.
9. **Direção do material por vetor global.** Em painéis malhados a direção das nervuras é dada como vetor global e projetada em cada elemento, para não depender da numeração dos nós.
10. **Rigidez de membrana das cascas nas análises dinâmicas:** o caso de rigidez (P-Delta) da análise modal, harmônica e de histórico passa a levar também os esforços de membrana das cascas.

11. **Grandes deslocamentos em casca pela formulação corrotacional independente do elemento:** o elemento linear (quadrilátero ou triângulo) é reaproveitado sem mudança; um sistema de eixos acompanha o elemento e desconta o movimento de corpo rígido. A matriz de transformação e a rigidez tangente saem por diferenças centrais, como no pórtico espacial, e os elementos são calculados em paralelo. Decisão consciente de trocar velocidade por código curto e conferível; as expressões fechadas ficam para quando o tamanho dos modelos pedir.

## Validação

Ver `docs/benchmarks.md`, seção "Cascas: recursos para o edifício e exemplos 2-008 a 2-017 do SAP2000".

## Limites conhecidos

- Contorno com lado inclinado ou curvo só entra como painel de quatro lados; não há triangulação geral.
- Um elemento cortado pela superfície da água recebe a pressão interpolada entre os nós (o erro some com a malha).
- A base sem tração não entra na análise modal, de flambagem nem no P-Delta (essas usam a base nos dois sentidos).
- Grandes deslocamentos em casca: só cargas nos nós e deslocamentos impostos, sem base elástica; cerca de 2 ms por elemento por iteração e sistema em matriz cheia, o que limita a análise a algumas centenas de elementos. A opção de placa fina (penalidade no cortante) atrapalha a convergência e não deve ser usada nesta análise. Sem comprimento de arco: não passa de ponto limite.
- Reações de borda por comprimento e protensão em área continuam abertos (ADR 0007).
- Abertos fora das cascas, sem mudança nesta etapa: rótula plástica com interação N–M, controle por comprimento de arco, 7º grau de liberdade no elemento, flambagem lateral com torção, cargas móveis em mais de uma faixa, arquivo `.reacao`.
