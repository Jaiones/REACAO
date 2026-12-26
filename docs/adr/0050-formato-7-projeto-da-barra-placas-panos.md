# ADR 0050 — Formato `.reacao` versão 7: projeto da barra, disposição da seção, análise, placas e panos de carga

- Situação: proposta (aguarda revisão do João)
- Data: 2026-12-04
- Frente: normas, critérios e cargas (dona do formato, ADR 0015), a pedido da interface (avaliação do João comparando com o CYPE 3D)
- Relacionadas:
  - ADR 0049: formato 6, decisão 7, que adiou os itens 3c e 3d;
  - ADR 0012: trechos rígidos;
  - ADR 0007 e 0008: cascas e malha de painéis.

## Contexto

A interface pediu, num formato só:

- (a) flambagem por barra;
- (b) flambagem lateral (Lb nas duas mesas ou travamentos, e Cb);
- (c) flechas limites por barra e por grupo de flecha;
- (d) tipo de barra;
- (e) "considerar no cálculo" e "só verificar";
- (f) disposição da seção e configurações de análise, os itens 3c e 3d da ADR 0049;
- (g) placa como entidade;
- (h) pano de distribuição de carga.

O João decidiu três pontos:

- tudo entra no formato 7;
- (e) é do dimensionamento;
- (f) segue os parâmetros que o motor aceita hoje, sem esperar uma lista.

## Decisões

1. **Propriedades de projeto da barra.** `Member.Design` (`MemberDesign`; nulo = padrão) reúne:
   - `Role`: genérica, pilar, viga, diagonal ou contraventamento, terça, tirante;
   - `BucklingY` e `BucklingZ`: K ou comprimento de flambagem, um ou outro. Nulo vale K = 1.
   - `SkipBuckling`: "não verificar flambagem";
   - `LateralBuckling`: Lb ou posições dos travamentos em cada mesa, e o Cb, nulo = automático;
   - `Deflection`: limites total e ativo, cada um relativo (L/n), absoluto ou os dois, valendo o menor;
   - `ExcludeFromDesign`: "considerar no cálculo" desligado;
   - `CheckOnly`: "só verificar", sem trocar o perfil.

   Os campos lógicos são negativos, para que o padrão seja falso e o arquivo omita o que não mudou. O solver ignora tudo isso; quem usa é a NBR 8800, na v0.4. `MemberDesign.Validate` confere os valores para o comprimento da barra.
2. **Grupos de flecha.** `StructuralModel.DeflectionGroups` guarda o nome (único), as barras pelo número, na ordem do vão, e os limites. Uma barra fica em um grupo só. A flecha do grupo é medida em relação à reta entre as pontas, com vão igual à soma dos comprimentos; essa conta é da norma.
3. **Disposição da seção (3c).**
   - `Member.Placement` (`SectionPlacement`) guarda:
     - o ponto de inserção, centroide ou 1 a 9 (convenção em `docs/convencoes.md`);
     - os deslocamentos locais e globais em cada ponta;
     - `AffectsAnalysis`.
   - Os pontos 1 a 9 precisam do retângulo envolvente, que entra na seção como `Section.Bounds` (opcional). O catálogo deve preenchê-lo pelo `Outline`, em PR próprio.
   - Com "considerar no cálculo", o modelo de análise soma `AxisOffsets` aos `OffsetAtStart/End` da barra. Os trechos rígidos que o usuário lançou ficam separados da disposição, e trocar a seção atualiza o eixo sem mexer no arquivo.
   - Teste: balanço com força horizontal no nó e eixo 0,20 m abaixo. A flecha é M·L²/(2EI) com M = H·e (solução fechada) e é zero quando a disposição é só desenho.
4. **Configurações de análise (3d).** `AnalysisSettings` ganha três blocos, só com o que o código do motor aceita hoje:
   - `PDelta`: liga ou desliga e a tolerância de `PDeltaAnalysis.Run`. As iterações são fixas (50) no motor e não entram.
   - `Modal`: os parâmetros de `ModalAnalysis.Run`, `ModalOptions` e `MassSource.FromLoads`:
     - modos;
     - massa consistente ou concentrada;
     - massa do material;
     - inércia de rotação;
     - origem das massas, com casos e fatores, e a gravidade;
     - caso de rigidez.
   - `Buckling`: modos e o caso, ou a combinação pelo nome. A análise usa `LoadCase.FromCombination`.
   - Não há discretização de barras no motor, então ela fica fora.
   - Os casos são referências a objetos no núcleo e índices no arquivo. Índice inválido no arquivo é recusado. Caso que saiu do modelo é descartado na gravação.
   - No editor, os casos ficam em `ModelDocument.AnalysisCases`, pela chave, porque os objetos de caso são refeitos a cada ida ao núcleo. O `ModelDocument.Analysis` fica sem essas referências.
5. **Placas (g).**
   - `Plate` guarda número, nome, contorno plano, aberturas, espessura, material, tamanho da malha e eixo x local. O eixo x local vai para a `MaterialDirection` das cascas.
   - As cargas por área ficam em cada caso (`PlatePressure`, pelo número da placa).
   - A malha **não é gravada**. O modelo de análise malha cada placa a cada cálculo com `PanelMesher.Polygon`. Os nós do modelo dentro da placa, como os topos de pilar, entram como pontos obrigatórios da malha.
   - As barras de pórtico que recebem nós da malha são divididas nesses nós, com as cargas repartidas. A ligação da placa com os elementos fica em `AnalysisModel.PlateShells`, e a das barras com os trechos em `AnalysisModel.MemberPieces`.
   - Malhar a cada edição dividiria as barras do usuário a cada passo e espalharia as propriedades de projeto (Lb, grupo de flecha) pelos pedaços. Por isso a barra física fica inteira no modelo, e a divisão é só do cálculo.
6. **Panos de carga (h).**
   - `LoadPanel` guarda número, nome, contorno, uma ou duas direções, a direção do vão e, opcionalmente, as barras que recebem.
   - As cargas ficam em cada caso (`PanelLoad`, kN/m² sobre a área do pano, direção global).
   - `PanelLoadDistribution` reparte o pano numa grade fina:
     - duas direções: cada célula vai para a barra mais próxima, o que dá as linhas a 45° de um retângulo (NBR 6118:2023, 14.7.6.1);
     - uma direção: cada barra leva o pano até o meio da distância às vizinhas ao longo do vão (por tiras exatas desde 26/12/2026; antes, pela grade, com erro de até meia célula por faixa).
   - Empates são repartidos igualmente, e a força total é corrigida para a área exata. Na barra, a carga sai em trechos constantes do tamanho da célula.
   - A força que não acha barra vira observação.
   - Testes:
     - retângulo de 6 × 4 m: 20, 20, 40 e 40 kN, com pico de 10 kN/m;
     - uma direção: 10 kN/m nas vigas;
     - equilíbrio pelo solver.
7. **Modelo de análise.**
   - `Reacao.Core.Preprocessing.AnalysisModel.Build` copia o modelo pelo próprio `ModelFile` e aplica, em ordem: panos, disposição considerada, malha das placas e divisão das barras.
   - O modelo do usuário não muda. `AnalysisModel.IsNeeded` diz quando a cópia é necessária.
   - O solver não sabe de placas nem de panos. Quem chama o cálculo (interface e ponte OpenSees) passa a usar `AnalysisModel.Build(model).Model` e mapeia os resultados das barras divididas de volta pela fração.
8. **Camadas.** `LayerTarget` ganha `Plate` e `LoadPanel`.
9. **Arquivo.**
   - Formato 7, com migração da 6 sem nota, porque nada muda.
   - Tudo o que é novo é omitido quando está no padrão, então um arquivo sem esses dados só muda o número do formato.
   - Na gravação caem as ligações com o que saiu do modelo: barras de grupo, cargas de placa ou pano removidos e casos citados na análise.

## Consequências

- Um programa anterior recusa arquivos da versão 7 (regra da ADR 0009).
- O exemplo embutido foi regravado no formato 7; só o número mudou.
- **Interface:**
  - campos e janelas para os novos dados;
  - chamar o modelo de análise antes do solver e levar os resultados dos trechos para a barra original;
  - limpar as chaves de caso em `AnalysisCases` ao apagar um caso.
- **Catálogo:** preencher `Section.Bounds` e `Material.Kind` no `CoreAdapters`, em PR próprio.
- **Ponte OpenSees:** exportar o modelo de análise, e não o do usuário.
- **Motor:**
  - iterações do P-Delta configuráveis;
  - discretização de barras.

  Quando existirem, entram no `AnalysisSettings` sem novo formato de arquivo, porque o bloco é opcional campo a campo.
