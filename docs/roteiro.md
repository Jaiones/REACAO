# Roteiro do Reação

Uma fase de cada vez: a próxima só começa quando a anterior está testada, validada e publicada. Toda fase termina com testes automáticos, benchmarks de livro, registro do que foi feito e uma versão publicada.

Desde 19/12/2026 as fases da v0.4 à v0.8 andam em paralelo, e o João decidiu (22/12/2026) não publicar as versões intermediárias: tudo segue no `main` e a próxima versão publicada é a v1.0. O que falta para ela está separado no roteiro das versões do projeto; o resumo do que já entrou está no [CHANGELOG](../CHANGELOG.md).

| Versão | Fase | Conteúdo |
| --- | --- | --- |
| v0.1 | Núcleo | Fundação do projeto, modelo de barras, solver linear, resultados, testes |
| v0.2 | Interface e cargas | Janela, vistas, cargas, combinações NBR 8681, ponte OpenSees (o memorial virou a apostila da ADR 0019) — **concluída** |
| v0.3 | IA no lançamento | Servidor MCP, texto, voz e croqui, scripts; validada no lançamento — **concluída** (`V0.3.0`) |
| v0.4 | Aço e estabilidade | Trilha de cálculo (ADR 0019), NBR 8800, γz, tipo de barra (o motor P-Delta já está no núcleo, ADR 0005) |
| v0.5 | Vento e organização | NBR 6123, layers, geradores, quantitativos |
| v0.6 | Formatos e desempenho | IFC, DXF, CSV, formados a frio, solver iterativo |
| v0.7 | Cascas e dinâmica | Lajes e paredes em casca, sismo pela NBR 15421 (os motores modal, de flambagem, espectral e de histórico no tempo já estão no núcleo, ADR 0005 e 0006) |
| v0.8 | Ligações | Ligações de aço e rigidez de volta ao modelo |
| v0.9 | Túnel virtual | Lattice Boltzmann em GPU ligado às cargas |
| v1.0 | Revit e estável | Revit ida e volta, apostila do cálculo nos três níveis (ADR 0019), validação pública |

## Frente de concreto (paralela)

| Etapa | Conteúdo |
| --- | --- |
| C1 | Seções e critérios NBR 6118 (seções brutas paramétricas já no catálogo, ADR 0060) |
| C2 | Vigas |
| C3 | Pilares |
| C4 | Lajes e fundações |
| C5 | Detalhamento de armaduras |

- [x] C1, parte 1 (ADR 0130): agressividade, classe mínima, água/cimento e cobrimento nominal (Tabelas 6.1, 7.1 e 7.2), γc e γs (Tabela 12.1) e parâmetros do diagrama parábola-retângulo e do retângulo equivalente com o ηc de 2023, em `Reacao.Codes/Concrete`; conferidos com o texto da NBR 6118:2023 na parte 2 (o αc do retângulo acima de C50 foi corrigido)
- [x] C1, parte 2: campos de concreto nos critérios por tipo de barra (`ConcreteCriteriaFields`, sobre o contrato do 4.2b): agressividade, cobrimento, controle rigoroso, comprimento equivalente no pilar e flechas da Tabela 13.3 na viga; mostrar na tela fica com a Interface
- [x] C1, parte 3: leitura das opções `concrete.*` do critério do formato 14 (`ConcreteCriteria.For(modelo, barra)`), com o cobrimento efetivo da barra
- [x] C2, flexão: viga retangular com armadura simples e dupla, limites de x/d (14.6.4.3), domínio, armadura mínima pelo momento mínimo (17.3.5.2.1, confere com a Tabela 17.3) e máxima de 4 % (`Concrete/Beams/RectangularBeamFlexure`)
- [x] C2, força cortante: modelo I (17.4.2.2) com VRd2, Vc, estribos inclinados, fywd ≤ 435 MPa e taxa mínima (`Concrete/Beams/BeamShear`)
- [x] C2, flecha: momento de fissuração (17.3.1), rigidez equivalente de Branson com estádio II (17.3.2.1.1) e flecha diferida αf com ξ(t) da Tabela 17.1 (17.3.2.1.2), em `Concrete/Beams/BeamDeflection`
- [x] C2, força cortante: modelo II (17.4.2.3) com Vc1 interpolado e decalagem aℓ dos dois modelos
- [x] C2, torção: seção retangular cheia com seção vazada equivalente, TRd2, estribos, barras longitudinais, taxas mínimas e interação com a cortante (17.5.1 e 17.7.2), em `Concrete/Beams/BeamTorsion`
- [x] C2, flexão de viga T: mesa comprimida com bloco na mesa (retângulo bf) ou na alma (mesa + alma retangular), armadura mínima pelo W0 da seção T (17.3.5.2.1), em `Concrete/Beams/TeeBeamFlexure`
- [x] C2, fissuração: abertura wk (17.3.3.2) com σs no estádio II (αe = 15), η1 da Tabela 8.2, limites do ELS-W (Tabela 13.4) e dispensa pela Tabela 17.2, em `Concrete/Beams/BeamCracking`
- [x] C2, torção de seção T ou L: repartição de TSd pelos retângulos na proporção de a³·b (17.5.1.4.2), em `BeamTorsion.Share`
- [ ] C2: ponderação da rigidez em vigas contínuas (Figura 17.3); trilha de cálculo
- [x] C3, 2ª ordem local de pilar retangular: M1d,mín (11.3.3.4.3), γn (Tabela 13.1), αb e λ1 (15.8.2), pilar-padrão com curvatura e com κ aproximados (15.8.3.3.2 e 15.8.3.3.3), até λ = 90, em `Concrete/Columns/ColumnSecondOrder`
- [x] C3, flexão composta normal e oblíqua: seção retangular com barras quaisquer, parábola-retângulo por fibras e domínios de deformação (17.2.2), envoltória (Mx, My) sob Nd e aproveitamento, em `Concrete/Columns/RectangularColumnSection`
- [x] C3, detalhamento: armadura longitudinal mínima e máxima (17.3.5.3), diâmetros e espaçamentos de barras e estribos (18.4.2 e 18.4.3), em `Concrete/Columns/ColumnDetailing`; excentricidade de fluência ecc (15.8.4) em `ColumnSecondOrder.CreepEccentricity`
- [x] C3: pilar-padrão acoplado a diagramas M, N, 1/r para 90 < λ ≤ 140 (15.8.3.3.4): rigidez secante no ponto MRd/γf3 (Figura 15.1, `RectangularColumnSection.SecantStiffness`) e `ColumnSecondOrder.DesignWithDiagram`, com fluência obrigatória
- [x] C3: método geral (15.8.3.2, `ColumnSecondOrder.GeneralMethod`: flecha integrada com a relação momento-curvatura real, γn1 acima de λ = 140) e pilares-parede (15.9: ℓe da Figura 15.4, λi e faixas verticais, `WallColumn`)
- [x] C4, punção em pilar interno: τSd nos contornos C e C' com momento transferido (K da Tabela 19.2), τRd2, τRd1 e τRd3 com ke ≤ 2 (edição 2023), fywd de conectores e estribos, armadura de punção por contorno e contra colapso progressivo (19.5), em `Concrete/Slabs/Punching`
- [x] C4, punção em pilares de borda e de canto: perímetro reduzido u*, excentricidade e* e MSd* (19.5.2.3 e 19.5.2.4), Wp pela integral de 19.5.2.2, em `Punching.Edge` e `Punching.Corner`
- [x] C4, lajes pelos esforços de casca: momentos de Wood e Armer para armadura ortogonal inferior e superior e armadura por metro, em `Concrete/Slabs/WoodArmer`
- [x] C4, fundações: parâmetros de bielas e tirantes (22.3), sapata isolada rígida ou flexível (22.6.1), tensões no solo com distribuição plana, tirante por bielas e compressão junto ao pilar (22.6.2.2), bloco rígido sobre n estacas em polígono regular com tirantes nos lados e tensões nas bielas no pilar e na estaca (22.7, modelo de Blévot), em `Concrete/Foundations`
- [x] C4: punção com capitel em pilar interno (19.5.2.5, contornos C1' e C2' por ℓc) e pressão no solo com descolamento numa direção (`SpreadFooting.SoilPressureUniaxial`)
- [x] C4: punção com aberturas a menos de 8d (19.5.2.6, `Punching.InteriorWithOpenings`) e armaduras mínimas de laje sem protensão (19.3.3.2, Tabela 19.1, `SlabMinimumSteel`)
- [x] C4: sapata com descolamento nas duas direções (`SpreadFooting.SoilPressureBiaxial`, Newton numa malha); blocos com momento (`PileCap.Reactions` para qualquer arranjo e `DesignWithMoments` com Nd = n·Rmáx)
- [x] C4: sapata de divisa com viga alavanca (R1 = N1·ℓ/(ℓ − e), alívio do pilar interno e momento da viga) e sapata associada de dois pilares centrada na resultante, com momentos e cortantes da viga invertida (`AssociatedFootings`)
- [x] C4: bloco com estacas em qualquer arranjo (Blévot generalizado: biela de cada estaca a ±ap/4, ±bp/4 do centro, trações totais em x e y pelo equilíbrio no plano do pilar, `PileCapGeneral`)
- [x] C4: `FoundationDesigner.Check` verifica a fundação gravada no arquivo (formato 24): sapata isolada e bloco regular pelas fachadas, bloco em qualquer arranjo com o pilar fora do centroide, sapata de divisa (largura adotada contra a necessária) e associada (solo com a resultante fora do centro)
- [x] Pilares de concreto na tela cerca de 27 vezes mais rápidos (exemplo galpão com mezanino: 136 s para 5 s nos seis pilares): triagem das combinações com 8 e 24 direções da envoltória, que são subconjuntos das 72, e direções calculadas em paralelo
- [x] Ficha da verificação NBR 6118 no formato do `CheckSheet` (estilo CYPE 3D): `ConcreteMemberDesigner.Sheet` com cabeçalho do concreto (f_ck, aço, CAA, cobrimento nominal e armadura longitudinal adotada pela `BarChoice`) em `SheetHeader.Details`, e os esforços da seção que governa em cada verificação
- [x] Correção: a pressão no solo com flexão oblíqua (`SpreadFooting.SoilPressureBiaxial`) parava em "não convergiu" em cerca de 5 % dos casos, quando a busca linear não descia mais na malha; agora aceita o resíduo relativo de 1e-8 ou, sem descida, o equilíbrio a 0,1 % (3000 casos aleatórios sem falha)
- [x] C5: detalhamento de viga a partir das armaduras adotadas (`BeamDetailing`, `ConcreteMemberDesigner.DetailBeam`): decalagem a_ℓ (17.4.2.2-c), cortes pela cobertura do diagrama de tração com ℓb e 10φ (18.3.2.3, Figura 18.3), barras nos apoios (18.3.2.4-c), ganchos de 90° com pino da Tabela 9.1, estribos com ganchos de 135° (9.4.6.1), smáx e diâmetro do estribo (18.3.3.2), lista de ferros; critérios novos `concrete.aggregate`, `concrete.stirrupDiameter` e `concrete.barDiameters` (biblioteca de bitolas)
- [x] Módulo Concreto em janela própria (molde da ADR 0100): aba Configurações (Análise, Dimensionamento, Detalhamento, Biblioteca de bitolas) gravada em todos os critérios de concreto num passo do desfazer (`ConcreteSettingsEdits`), e aba Elemento com a seção e os esforços, armaduras editáveis (inferior, superior e estribos, guardadas só na sessão), elevação com cortes e dobras, verificações do detalhamento e lista de ferros. Comandos `criteria.concrete` e `design.concreteElement`; `OpenConcreteElement(id)` para abrir de outras telas
- [x] Armaduras editadas gravadas no arquivo (formato 26, `ReinforcementEdits`), com desfazer; edição do pilar: barras longitudinais (par, 4 ou mais, cantos e faces por `ColumnDetailing.Layout`) e estribos, verificados por 17.3.5.3.2 (2·As ≤ 8 % Ac), 18.4.2.1 (φℓ), 18.4.2.2 (espaçamentos) e 18.4.3 (estribos)
- [x] Não linearidade física aproximada (15.7.3) na aba Análise do módulo Concreto: grava `Member.Modifiers` com EI × 0,4 nas vigas e × 0,8 nos pilares de concreto (`ConcreteSettingsEdits.SetPhysicalNonlinearity`), um passo do desfazer; lajes em placa ficam com a rigidez cheia (a placa não tem fatores no arquivo). Corrigido: aplicar as configurações perdia P-Delta e desaprumo digitados, porque a tela recarregava entre as edições
- [x] 15.7.3 nas lajes: a mesma opção grava `Plate.StiffnessFactor` = 0,3 nas lajes de concreto (formato 33); paredes ficam com 1
- [x] C5: quantitativo do modelo (`ConcreteMemberDesigner.Quantities`): volume, fôrma e aço das vigas e pilares de concreto com as armaduras gravadas ou automáticas, aço por bitola e taxa kg/m³, na aba Quantitativo do módulo Concreto. Pilar detalhado por `DetailColumn` e lista de ferros `ColumnDetailing.Schedule` (sem esperas nem emendas)
- [x] Quantitativo com lajes (área sem aberturas × espessura, fôrma do fundo), fundações gravadas (a × b × h, fôrma lateral, barras gravadas retas) e espera dos pilares para a emenda com o lance de cima (traspasse comprimido, 9.5.2.3; `ConcreteColumnDetail.Lap`)
- [x] Pilar circular no dimensionamento: seção por fibras dentro do círculo (`RectangularColumnSection.Circular`), Ac = πD²/4, λ = 4ℓe/D, armadura máxima 8 % de πD²/4 e 8 barras no raio; λ > 90 é recusado. Falta o detalhamento circular (pelo menos 6 barras, 18.4.2.2) na tela e no quantitativo
- [x] C5: detalhamento de laje maciça (20.1, `SlabDetailing`): φ e espaçamento pela área por metro, verificações (φ ≤ h/8, principal ≤ 2h e 20 cm, secundária ≤ 33 cm e ≥ 20 % da principal) e lista de ferros da malha do painel com 4 cm além do eixo do apoio. Falta gravar a armadura da laje (formato 34) e a tela
- [x] C2: correções da viga contínua (14.6.6.1): momento no apoio extremo pela rigidez dos pilares (Figura 14.8) e pisos de engastamento perfeito das alíneas a e b (`ContinuousBeam`)
- [x] C4: geometria de lajes (13.2.4: espessuras mínimas, γn de balanço, regras da nervurada e espessura de flexão equivalente, `SlabGeometry`) e redistribuição e dutilidade (14.6.4.3, 14.7.3.2 e 14.7.4, `MomentRedistribution`); flecha de laje usa `BeamDeflection` por faixa de 1 m
- [x] C4: tipos de laje pelo SlabSystem (formato 19): geometria e nervura em T da nervurada, vigota protendida e alveolar pela tabela do fabricante (`SlabTypeDesign`)
- [x] C4: treliçada e vigota de concreto armado como T com a capa, cortante da nervura (critério de laje ou de viga, 13.2.4.2), cortante de laje sem estribo (19.4.1, `SlabShear.VRd1`) e mínimas de lajes protendidas, aderentes e não aderentes (Tabela 19.1)
- [ ] C4: treliçada e vigota convencional como T com a capa (depois da grelha do Motor); lajes protendidas na Tabela 19.1
- [x] C4: sapatas associadas e de divisa; blocos com estacas em qualquer arranjo (#449)
- [x] C5, parte 1: ancoragem por aderência (fbd com η1 da Tabela 8.2, ℓb e ℓb,nec, 9.3.2.1, 9.4.2.4 e 9.4.2.5) e lista de ferros com resumo por diâmetro e taxa de aço (sem prancha), em `Concrete/Detailing`
- [x] C5: emendas por traspasse (9.5.2: ℓ0t com α0t da Tabela 9.4, ℓ0c, proporção emendada da Tabela 9.3, `Detailing/Laps`)
- [x] C5: escolha de bitolas para a As (menor área com duas barras ou mais, uma camada primeiro, espaçamento de 18.3.2.2, `BarChoice`)
- [ ] C5: comprimentos de barra a partir das peças dimensionadas e quantitativo do modelo
- [x] Tela "Concreto NBR 6118" nos resultados, separada da "Aço NBR 8800" (que deixa de listar barras de concreto): `ConcreteMemberDesigner` verifica vigas retangulares (flexão, cortante pelo modelo I e torção com a cortante, 17.5.1 e 17.7.2.2) e pilares retangulares até λ = 200 (flexo-compressão oblíqua com 2ª ordem pela curvatura aproximada até 90, pelo diagrama M, N, 1/r até 140 e pelo método geral acima, com a fluência de 15.8.4 pela Tabela 8.1 e a combinação quase permanente; 8 barras iguais), com aproveitamento, cor da barra e trilha de cálculo
- [x] Tela do concreto: vigas T e L pela designação do catálogo (mesa comprimida no momento positivo, alma no negativo, torção repartida pelos retângulos)
- [ ] Tela do concreto: seção circular e escolha de bitolas (aba Lajes e Punção no #587)
- [x] Fachada das fundações para a janela do módulo (`FoundationDesigner.Footing` e `PileCapCheck`): esforços por combinação com horizontais, solo com descolamento e estacas em serviço, bielas e tirantes no ELU, no mesmo `MemberCheckResult` das barras

## Interop: IFC (v0.6, paralela)

Troca do modelo por IFC no projeto `Reacao.Interop` (o DXF da 6.2 fica no mesmo projeto).

- [x] 6.1a: ADR 0150, proposta (GeometryGymIFC, MIT; xBIM descartado por ser CDDL, incompatível com a AGPL; esquema IFC4 e mapeamento do modelo analítico)
- [x] 6.1b: exportar e importar o modelo analítico em IFC4 (`IfcStructuralAnalysisModel`: nós, barras, apoios, ligações das pontas, casos e cargas de nó e de barra), com ida e volta conferida no motor em 10⁻¹⁰ e conversão de unidades na leitura
- [x] 6.1c, parte 1: conferência com arquivo de outro programa (exemplo `structural-curve-member` da buildingSMART, IFC 4.3 em polegadas: nós, barras, apoios, carga e reações), com leitura de unidades convertidas
- [x] 6.1c, parte 2 (Interface B): comandos na aba Arquivo (Importar/Exportar IFC, DXF e CSV), depois do DXF da 6.2 (PR #348)

## Revit (v1.0, paralela)

Decisões na ADR 0180. Projeto do add-in: `src/Reacao.Revit`, fora da solução.

- [x] 10.1a: pacote de troca `.rvtreacao` (`RevitPackage`), mapeamento de barras, perfis, materiais, níveis, eixos, apoios e liberações nos dois sentidos (`RevitExchange`), comparação do que muda no Revit (`RevitPlan`) e comandos Importar do Revit e Exportar para o Revit na aba Arquivo
- [x] 10.1b: add-in do Revit 2026 (`src/Reacao.Revit`, `docs/revit.md`): Enviar ao Reação e Receber do Reação, com número da barra no elemento, resumo antes de aplicar e nada apagado; compila no CI contra as referências da API
- [ ] 10.1c: atualizar o modelo aberto pelo pacote, sem perder cargas e critérios
- [ ] 10.1d: ligações padrão do Revit nos dois sentidos
- [ ] Teste dentro do Revit (computador do João)

## Ligações (v0.8, paralela)

Ligações de aço montadas no projeto `Reacao.Connections` (ADR 0160), sobre as verificações por componente do `Reacao.Codes` (ADR 0055). Desde 19/12 é um módulo auxiliar em janela própria, no jeito do CYPE Connect: ligação genérica por peças e operações, cálculo pelos componentes da NBR 8800 e por elementos finitos (ADR 0160, revisão).

- [x] Projeto `Reacao.Connections` e modelo da ligação em memória (chapa de cisalhamento, cantoneiras de alma, chapa de extremidade; chapas, cantoneiras, parafusos e soldas), ADR 0160
- [x] 8.1: gravar a ligação no arquivo (formato 18, PR #356 da frente Formato)
- [x] 8.2a, parte 1: duas cantoneiras de alma parafusadas (`DoubleAngleDesign`), conferida com Pfeil, 8. ed., problema resolvido 9.10.2
- [x] Verificação no nível do modelo (`ConnectionChecks.Run`): cortante da combinação última na ponta da barra apoiada, espessuras e aço pelas barras ligadas (para o assistente e a tela)
- [x] 8.2a, parte 2: chapa de cisalhamento (`ShearPlateDesign`, grupo excêntrico conferido com Pfeil, 8. ed., problema resolvido 3.5.6) e chapa de extremidade (`EndPlateDesign`, solda da alma conferida com o problema resolvido 4.6.7), ligadas em `ConnectionChecks`
- [x] Valores iniciais por tipo (`ConnectionDefaults`), para a janela de Ligações propor a ligação a partir da viga
- [x] 8.7a: esforços automáticos das combinações na ponta de cada barra da ligação, com filtro de extremos ou de fração do máximo (`ConnectionForces.At`, ADR 0161); pilar ou viga de apoio contínuos pelo nó trazem as seções logo antes e logo depois do nó (`MemberEndForces.After`, Motor)
- [x] 8.7b: geração automática das ligações nos nós (viga em pilar, mesa ou alma, e viga secundária na principal), com grupos de ligações iguais (`ConnectionGenerator.Generate`, ADR 0161); desde 20/12, só as clássicas (perfis I de catálogo, sem contraventamento, terça ou tirante, sem chapa sobrando)
- [x] 8.7c: biblioteca de modelos prontos com escolha automática pela compatibilidade (`ConnectionLibrary.Options` e `Best`: face aceita, cabe na alma, passa na verificação; ADR 0161)
- [x] 8.2b: emendas de viga e de pilar com talas parafusadas (`SpliceDesign`, método de Pfeil, 8. ed., item 9.4.2; ligada em `ConnectionChecks.Run`)
- [x] 8.2c: bases de pilar (`ColumnBaseDesign`: base da NBR 8800, 6.7, montada pelo perfil do pilar, na combinação que governa; ligada em `ConnectionChecks.Run`)
- [x] 8.3, parte 1 (Motor): `ConnectionSprings.Apply` põe a S_i de cada ligação como mola à rotação no eixo forte da ponta da barra apoiada, numa cópia do modelo, com a classificação de 6.1.2 nas notas; a reanálise é a análise comum da cópia
- [x] 8.3, parte 2a: `ConnectionStiffness.Initial` (método dos componentes da EN 1993-1-8, 6.3) para a chapa de extremidade rente na mesa do pilar; cantoneiras, chapa de cisalhamento e chapa baixa voltam como rótula
- [x] 8.3, parte 2b: chamada na análise da tela (Motor): `AnalysisRunner.Prepare` aplica `ConnectionSprings` com a `ConnectionStiffness.Initial` de cada ligação gravada; `AnalysisRunner.UseConnectionStiffness` desliga (opção na tela fica com a Interface A)
- [x] 8.5, parte 1: `GenericConnection` com operações (chapa poligonal, parafusos, solda, corte), aplicar e desfazer, e `ConnectionGeometry.Plates` (chapas como prismas em coordenadas globais, para a vista 3D)
- [x] 8.5, parte 2a: genérica no arquivo (formato 20, ADR 0244) e modelos prontos gerando as operações (`ConnectionTemplates.ToGeneric`)
- [ ] 8.5, parte 2b: enrijecedores, chumbadores, recortes e furos (formato novo) e verificação da genérica
- [x] 8.4 parte 1 (Interface A, ADR 0100): aba Modelo › Ligações abre o módulo em janela própria sobre o mesmo documento e desfazer; lista, cria na seleção (o mais vertical apoia), edita medidas, tipo, apoio e papéis (`ConnectionEdits`) e verifica com V_Sd digitado (`ConnectionChecks.Check`)
- [x] 8.4 parte 2a (Interface A): aba "Vista 3D" na janela de Ligações com as chapas do modelo pronto (`ConnectionTemplates.ToGeneric` + `ConnectionGeometry.Plates`) e um trecho de 0,6 m de cada barra no nó; gira arrastando
- [x] 8.4 parte 2b-1 (Interface A): aba "Operações" com a lista do modelo pronto (corte, chapa, parafusos, solda) e, na aba Cálculo, "Verificar pelas combinações do modelo" (`ConnectionChecks.Run` sobre o último resultado) com o aproveitamento de cada verificação
- [x] 8.4 parte 2b-2 (Interface A): na aba Cálculo, os esforços nas pontas das barras no nó (`ConnectionForces.At`, filtro máximos e mínimos ou todas) e a caixa "Considerar a rigidez das ligações na análise" (`AnalysisRunner.UseConnectionStiffness`, #425)
- [x] 8.4, geometria: barras (perfil I extrudado do corte) e parafusos (fuste, cabeça e porca) como sólidos para a vista 3D (`ConnectionGeometry.Members` e `Bolts`)
- [x] 8.4 parte 2b-3 (Interface A): "Gerar ligações em todo o modelo" (`ConnectionGenerator.Generate`, um passo do desfazer, `ConnectionEdits.AddAll`) com o grupo de cada ligação na lista, e na aba Modelo os modelos prontos do nó (`ConnectionLibrary.Options`) com "Usar" e "Escolher o mais indicado"
- [x] 8.4 parte 2b-4 (Interface A): a vista 3D da janela de Ligações mostra as barras com o perfil I e os parafusos em cor de aço (`ConnectionGeometry.Members` e `Bolts`), nas duas vistas (OpenGL e reserva)
- [x] 8.4 parte 2b-5 (Interface A): a tabela de esforços da janela de Ligações é editável, aceita linhas digitadas e "Verificar com estes esforços" verifica cada linha da barra apoiada, com o aproveitamento por linha e a trilha da que governa (8.7a)
- [x] 8.4 parte 2b-6 (Interface A): "Exportar memorial (texto)" grava a ligação, o resumo da combinação que governa e a trilha completa da última verificação num arquivo .txt
- [x] 8.4 parte 2b-7 (Interface A): aproveitamento por peça (`ConnectionParts.ByPart`, #467) na aba Cálculo e a vista 3D pintada pelo aproveitamento (verde, amarelo, vermelho); base de pilar e emenda com nome próprio na lista
- [x] 8.4 parte 2b-8 (Interface A): base de pilar (uma barra que nasce num apoio) e emenda (duas barras no nó) criadas pela seleção, com os campos editáveis (placa, chumbadores, f_ck, braço e dente; talas e parafusos da mesa e da alma)
- [x] 8.4 parte 2c-1 (Interface A): aba "Elementos finitos" na janela de Ligações com a rigidez à rotação pela malha de cascas (`ConnectionFem.RotationalStiffness`, ADR 0162) e a classificação da NBR 8800, fora do fio da tela
- [x] 8.4 parte 2c-2 (Interface A): na aba Elementos finitos, von Mises (linear) e deformação plástica (limite de 5%) por peça com a combinação escolhida da tabela de esforços (`ConnectionFem.LoadsFrom`, `Analyze`, `Plastic`), e a vista 3D pintada por peça com o resultado
- [x] 8.4 parte 3a (Interface A, ADR 0163): janela de Ligações com a lista à esquerda, a vista 3D no centro sempre à vista e as abas à direita (Modelo, Operações, Cargas, Verificação, Cálculo); aba Cargas com "Trazer do último resultado" sem verificar; flambagem linear (`ConnectionFem.Buckling`) no Cálculo
- [x] 8.4 parte 3b (Interface A): "Colar da planilha" na aba Cargas (combinação e os seis esforços, barra opcional, vírgula ou ponto decimal, cabeçalho ignorado)
- [x] 8.4 parte 3c (Interface A): aba Resultados na janela de Ligações com o maior aproveitamento por tipo (chapas, parafusos, chumbadores, soldas, barras), a lista por peça e as verificações da peça escolhida, destacada na vista 3D; escala de cores embaixo da vista
- [x] 8.4 parte 3d (Interface A): a vista 3D da janela de Ligações mostra a malha de elementos finitos da última conta pintada elemento a elemento (σ_vM/f_y, ε̄p/5% ou o modo 1 da flambagem) com a escala contínua, e a deformada com escala automática
- [x] 8.4 parte 3e (Interface A): tensões e plástica da aba Cálculo rodam a verificação pelos elementos finitos (`ConnectionFem.Check`: parafusos, chumbadores, soldas e chapas) e o resultado vai para a aba Resultados, com cores por aproveitamento e verificações por peça
- [x] 8.4 parte 3f (Interface A, capturas do CYPE Connect enviadas pelo João em 20/12): janela de Ligações com os modos Modelo e Cálculo e a faixa de comandos de cada um, ligações e operações à esquerda (a operação escolhida fica destacada no 3D), propriedades ou resultados no meio e a vista 3D grande à direita; resultados com aproveitamentos máximos por tipo e a verificação que governa, lista de todas as verificações em % (filtro só das não cumpridas), memória de cálculo e escala de cores em faixas de 20 %
- [x] 8.4 parte 3g (Interface A, formato 25): árvore de operações editável na janela de Ligações: nome, ligar/desligar (sai do 3D e das contas, com o que depende da peça), subir, descer, excluir e propriedades por operação (chapa, parafusos, chumbadores, solda, corte, recorte, furo, enrijecedor, bloco de concreto) com "Encostada a", face e localização; o modelo pronto vira genérica na primeira mudança
- [x] Início travado (Interface A, pedido do João 20/12): o programa abre na aba Arquivo, com as outras abas, a área de trabalho e os atalhos travados até Novo, Abrir (ou recente) ou Exemplo
- [x] Janela de Ligações mais enxuta (Interface A, pedido do João 20/12): lateral estreita, medidas e modelos prontos recolhidos em seções que abrem pelo cabeçalho, a dica de seleção some com uma ligação escolhida e a vista 3D fica com o resto da largura; como na captura do CYPE Connect, a ligação vem numa lista suspensa, a árvore de operações tem uma linha por operação (descrição na dica) e as propriedades da operação vêm em grupos Geral, Geometria e Posição, com valor à direita e unidade ao lado
- [x] Qualidade de vida (Interface A, pedido do João 20/12): olho no painel Projeto para ocultar e mostrar cada tipo de elemento (nós, barras, apoios, chapas, cascas, panos, sólidos) na vista; Esc também sai de tabela ou tela do centro e volta à vista 3D, inclusive dentro de um campo de texto; as setas de carga dos painéis seguem o botão Cargas e o seletor do caso ativo só aparece com as cargas ligadas ou na aba Cargas
- [x] Unir em peça e Separar peça (Interface A, pedido do Motor e do João 20/12, formato 29, ADR 00197): sobre a seleção; `MemberPieces.Chain` põe as barras na ordem da cadeia ou recusa com o motivo na barra de status; nomes P1, P2…
- [x] Peças em negrito na vista (Interface A, pergunta do João 20/12, como no CYPE 3D): linha com o dobro da espessura e, com perfil, corpo mais escuro
- [x] Ligações pelos nós (Interface A, João 20/12): com nós selecionados na estrutura, Nova ligação na seleção cria as ligações clássicas que faltam neles (`ConnectionGenerator.Generate(..., nodes)`)
- [x] Gerar ligações com duas escolhas (Interface A, João 21/12): Soldada e Rígida ao lado de Gerar; `ConnectionGenerator.GeneratePreferred` com os esforços do último cálculo, cada ligação dimensionada pela cortante que governa
- [x] Desenho esquemático de cada ligação clássica (Interface A, João 21/12): na lista de tipos e nos modelos prontos (`ConnectionSketch`)
- [x] Modelos prontos clássicos na janela (Interface A, 21/12): os oito tipos de `ClassicTemplates.Options` (#560) na lista de modelos prontos, com nome, rígida/articulada, soldada/parafusada e desenho
- [x] Aba Cargas da janela de Ligações (Interface A, 22/12): valor mínimo do filtro de esforços (`ConnectionForces.At(..., minimum)`) e modelo de cálculo por barra da genérica (N, Vy, Vz, Mx, My, Mz e distância da carga ao nó, `MemberModels`); joelho com mísula na lista com nome e desenho
- [x] Nome e desenho dos modelos prontos gerados pela chave `GenericConnection.Template` (Interface A, formato 32, 22/12): cumeeira, viga quebrada, ligações dos dois lados da alma, emendas, bases, cartela, X, diagonal direta, tubos e terças; sem chave conhecida, "Genérica"
- [x] Momento nodal desenhado na vista (Interface A, 22/12): seta de ponta dupla saindo do nó pelo vetor do momento (regra da mão direita), com o valor na unidade de momento; selecionável como as outras cargas
- [x] Desenhos das ligações polidos e por classe (Interface A, João 22/12): aço em dois tons, parafuso com cabeça, solda laranja, concreto hachurado; lista de modelos prontos e folha agrupadas em viga–pilar, viga–viga, emendas, bases, contraventamento, terças e tubos; chaves ThroughPlate, MomentBeamToBeam e WeldedShearPlate
- [x] Manual do usuário em PT-BR, parte 1 (Interface A, 22/12): `docs/manual/`, 10 capítulos com capturas do programa; falta a versão EN-US e as telas novas de vento
- [x] Vento na tela (Interface A, 22/12): Cf de atrito (6.1.5) e excentricidade (6.1.4) gravados no formato 33 e usados no Gerar; cálculos avulsos com muros e placas (Tabela 23), força e posição pelo q do projeto ou digitado
- [x] Aberturas na laje pela tela (Interface A, 22/12): ferramenta Modelo › Abertura (cantos dentro da laje, fecha no primeiro), desenho vazado com X nas duas vistas, lista no inspetor com Tirar; usa `Plate.Openings`, que a malha do cálculo já contorna
- [x] Faixa mais limpa (Interface A, pedido do João 20/12): Ligações, Fundações e Túnel de vento (OpenFOAM) na aba Análise; Seção, Liberações e Tipo de barra fora da faixa do Modelo (ficam nas Propriedades da barra); Desfazer, Refazer e Recursos futuros fora da aba Arquivo (acesso rápido, Ctrl+Z/Ctrl+Y e busca de comandos)
- [x] Grupos de barras (Interface A, pedido do João 20/12, formato 29): Modelo › Agrupar junta as barras selecionadas num grupo, e mudar seção, material, liberações, giro, tipo ou verificação de uma muda as outras no mesmo passo de desfazer (`MemberGroupEdits.Sync` no histórico); os nós e as excentricidades são de cada barra. A aba Grupos do painel Projeto lista os grupos e seleciona as barras; Desagrupar desfaz
- [x] Soldas no 3D da janela de Ligações (Interface A, pedido do João 20/12): os cordões de `ConnectionGeometry.Welds` em cor de palha, desenhados por cima das peças para não sumirem na ordem por profundidade; com a verificação, a cor do aproveitamento
- [x] Entrada da janela de Ligações (Interface A, pedido do João 20/12): abre com a estrutura em 3D (botão Estrutura), com a mesma seleção da janela principal, para escolher as barras da ligação; a janela principal fica travada enquanto o módulo está aberto
- [x] 8.4 parte 2 (fluxo da ADR 0161): gerar ligações e grupos, modelo pronto pela compatibilidade, esforços editáveis por combinação (8.7a), resultado por peça, memorial; barras com o perfil e parafusos na vista 3D (#422, #434, #440, #444, #463, #467, #468)
- [x] Fundações parte 1 (Interface A, ADR 0131): aba Modelo › Fundações abre o módulo em janela própria; sapata isolada rígida num nó de apoio com esforços por combinação (reações do último resultado ou digitados): solo com descolamento no serviço, tirantes e τSd junto ao pilar no ELU (`SpreadFooting`); dados só na janela
- [x] Fundações parte 2 (Interface A): a janela usa a fachada `FoundationDesigner` (#436): sapata ou bloco sobre estacas, abas Cargas (N, Ma, Mb, Ha, Hb por combinação, reações com o sinal da ação do pilar), Seção e Cálculo detalhado (verificação que governa e a trilha), avisos da fachada
- [x] Fundações parte 3a (Interface A): sapata de divisa com viga alavanca e sapata associada de dois pilares na janela (`AssociatedFootings`, #449), pré-dimensionadas pela maior carga de serviço, com a trilha do equilíbrio; N do segundo pilar pela reação do modelo
- [x] Fundações parte 3b (Interface A): "Gravar no arquivo" põe a fundação no documento (formato 24, `FoundationEdits`, com desfazer), ligada aos nós dos pilares; selecionar o nó reabre a gravada; divisa e associada com o eixo a do pilar 1 ao 2 e o centro deslocado (excentricidade ou resultante)
- [x] Fundações parte 3c (Interface A): "Verificar" monta a fundação dos campos como no arquivo e chama `FoundationDesigner.Check` (#469) nos quatro tipos, com os esforços girados para os eixos a e b; divisa e associada somam a verificação do solo ao pré-dimensionamento
- [x] Fundações parte 4a: aba Armadura com a armadura adotada (`FoundationBars`) por posição, As necessária da última verificação, "Sugerir" pelo `BarChoice` e gravação no arquivo
- [x] Fundações parte 4b: fundações gravadas desenhadas na vista 3D (caixa de concreto abaixo do nó do pilar, estacas do bloco)
- [x] 8.6a: malha de cascas da ligação e análise linear no solver do Reação, von Mises por peça (`ConnectionFem.Analyze`)
- [x] 8.6b: análise elastoplástica da ligação com o limite de 5% de deformação plástica por peça (`ConnectionFem.Plastic`, sobre a `LayeredShellAnalysis`)
- [x] 8.6c: rigidez à rotação pelos elementos finitos e classificação da NBR 8800, 6.1.2 (`ConnectionFem.RotationalStiffness`), com contato entre chapas e pilar contínuo
- [x] 8.6d parte 1: placa de base apoiada no concreto só por compressão e chumbadores com L_b = 8·d (`ConnectionFem.Analyze`, `concreteModulus`)
- [x] 8.6d parte 2: flambagem linear da ligação, fatores e modos sem limite, como no CYPE Connect (`ConnectionFem.Buckling`)
- [x] 8.6e: malha de chapas recortadas, cartelas e furos (triângulos) e recorte da viga nos elementos finitos
- [x] 8.8a: verificação pelos elementos finitos (`ConnectionFem.Check`): parafusos por tração, cortante, pressão de contato e interação (NBR 8800 6.3), soldas de filete pela força de cada elo (6.2.5), chapas e perfis pela deformação plástica de 5%; corrigidos a solda que só pegava a barra de baixo do pilar contínuo, a divisão do anel entre parafusos vizinhos e o contato inclinado entre malhas que não casam
- [x] 8.8b parte 1: parafuso com as molas do relatório de cálculo do CYPE Connect (tração E·A_s/L_b, cortante e pressão de contato da EN 1993-1-8, tabela 6.11); falta o encruamento E/1000 do aço (pedido ao Motor) e o trecho plástico da tração
- [x] Topo do pilar (formato 28): a chapa de extremidade na mesa prolonga o pilar até a borda de cima da chapa e fecha com chapa de topo; a geração automática passa a ligar a viga no topo do pilar (`ConnectionOperations.Start` mede cortes e prolongamentos)
- [x] Formato 25 nos elementos finitos: enrijecedor na alma da barra (malha com os nós do perfil, prisma na vista 3D), contato sem contato ou soldado entre peças, bloco de concreto com E_cs pelo f_ck no apoio da placa de base
- [x] Formato 25 no núcleo das ligações: operações desligadas saem do 3D, da malha e das verificações junto com o que depende delas (`ConnectionOperations.Active`); chapa "encostada a" uma face de barra (alma, mesas, topo; frente ou trás) vai para a posição (`ConnectionOperations.Resolve`); modelos prontos gravam chapa retangular
- [x] 8.8d parte 1: valor mínimo no filtro de combinações (`ConnectionForces.At(..., minimum)`), modelo de cálculo por barra nos elementos finitos (só os esforços escolhidos em `LoadsFrom`; trecho da barra até o ponto de aplicação da carga); falta a carga pela resistência da barra
- [x] 8.8e: listagens para o memorial (`ConnectionReport.Summary`: maior aproveitamento por tipo de peça; `ConnectionReport.AnchorForces`: tração e cortante em cada chumbador por combinação); as verificações ponto a ponto são as do `ConnectionFem.Check`
- [x] 8.8d parte 2: carga pela resistência da barra (`ConnectionFem.CapacityLoad`: A·f_y, 0,6·f_y·A_v, Z·f_y vezes a sobrerresistência, padrão 1,1·1,25)
- [x] Soldas no 3D da janela de Ligações: `ConnectionGeometry.Welds` devolve os cordões como prismas triangulares nas arestas em que as peças encostam (pedido do João em 20/12)
- [x] Viga inclinada na mesa do pilar: chapa de extremidade no plano da mesa, encostada, com a viga cortada pela face da chapa (formato 29, `CutOperation.Part`) e soldada nela; o corte inclinado vale na vista 3D e nos elementos finitos; no pilar contínuo a solda corre a borda inteira da chapa (pedido do João em 20/12)
- [x] 8.8c curva momento-rotação (`ConnectionFem.MomentRotation`): controle da rotação da ponta da viga com o pivô por linha do Motor, aço com inclinação E/1000 também na análise plástica, M_j,Rd na deformação plástica de 5%, S_j,ini e secante no M_Ed
- [x] 8.9a (ADR 0164): gerador pela escolha do usuário (parafuso ou solda, articulada ou rígida) e dimensionamento automático das articuladas pela cortante que governa (`ConnectionGenerator.GeneratePreferred(model, preference, forces)`, `ConnectionSizing`)
- [x] 8.9b (ADR 0164): chapa de extremidade estendida (rígida com parafuso) como genérica, com enrijecedores do pilar, dimensionada pelos elementos finitos (`ClassicTemplates.ExtendedEndPlate`, `ConnectionSizing.SizeByFem`)
- [x] 8.9c (ADR 0164): viga soldada direto na mesa do pilar contínuo (rígida com solda), com solda de barra e enrijecedor na continuação do pilar (formato 30), filete dimensionado pelos elementos finitos (`ClassicTemplates.WeldedBeam`)
- [x] 8.9f (ADR 0164): emenda e base engastadas dimensionadas pelo momento no gerador (`SpliceBaseSizing`)
- [x] 8.9g (ADR 0164): cantoneira de assento com cantoneira de topo e tê parafusado (`ClassicTemplates.SeatedAngle`, `ClassicTemplates.Tee`), dimensionados pelos elementos finitos; o gerador põe o assento quando a viga é baixa demais para a chapa ou as cantoneiras de alma
- [x] 8.9h (ADR 0164, ligações padrão do Revit): chapas nas mesas, tês nas mesas, assento enrijecido, tê de assento, emenda articulada de viga (talas só na alma, a emenda do gerador quando a escolha é articulada), emenda por chapas de topo (`EndPlateSplice`) e placas de base com travessas (soldadas ou parafusadas), de canto e recortada; `ClassicTemplates.Options` lista os modelos prontos clássicos que servem na face, para a janela oferecer
- [x] 8.9i (ADR 0164): joelho de pórtico com mísula e chapa de extremidade e cumeeira com mísulas, com chapa em plano inclinado (formato 31); o gerador rígido põe o joelho na viga inclinada e a cumeeira no nó de duas vigas que descem
- [ ] 8.9j (ADR 0164): o resto das ligações padrão do Revit (viga–viga, diversos; feitos: joelho na alma do pilar, viga quebrada e emenda em ângulo pelo bissetor, `ClassicTemplates.MitredJoint`; chapas de extremidade e cantoneiras dos dois lados da alma, `DoubleSidedEndPlate` e `DoubleSidedClipAngles`; chapa passante e rígida viga–viga, `ThroughPlate` e `MomentBeamToBeam`, com as barras adicionais na vista e nos elementos finitos); comparação em /mnt/project-files/ligacoes/ligacoes-padrao-revit.md
- [x] 8.9d e 8.9e (ADR 0165): contraventamento com cartela (cantoneira, U, barra chata; parafusada ou soldada) e tubos (CHS/RHS no rasgo da cartela, emenda CHS com chapas de topo), montados como genérica e dimensionados pela NBR 8800 com a flambagem da cartela do SCI P358 8.5 (`BracingTemplates`, `BracingDesign`); entram no `GeneratePreferred` e no `ConnectionChecks.Run`
- [x] Placa de base de pilar tubular (CHS e RHS) no gerador, pela área efetiva do SCI P358 cap. 7 com o concreto da NBR 8800 6.6.5 (`TubeBaseDesign`, `BracingTemplates.TubeBase`); item "Tube base plate" da lista do Revit
- [x] Tubo entre duas chapas (sanduíche) na cartela: parafusos em corte duplo, cada chapa com metade da força, cartela centrada (`BraceLayout.Sandwich`); item "Sandwich plates" da lista do Revit
- [x] Cartela comum para várias diagonais no mesmo apoio, plano e lado (`BracingTemplates.Gusset`, formato 31 com `OtherMembers`): contorno convexo das cartelas, cada diagonal verificada sozinha e a solda no apoio com a soma das forças; itens "Gusset plate" de 2 a 4 diagonais da lista do Revit
- [x] Cruzamento em X com chapa central (`BracingTemplates.Crossing`): quatro diagonais em duas retas no mesmo plano, cada uma parando fora da faixa da outra; sem barra de apoio
- [x] Terça formada a frio (U, U enrijecido, Z) na chapa de apoio soldada na mesa da tesoura, uma ou duas terças em linha (`PurlinTemplates.Cleat`, `PurlinDesign`): parafusos e alma pela NBR 14762 10.3, chapa e solda pela NBR 8800; itens "Purlin connection" e "Two purlins" da lista do Revit
- [x] Cartela no pé do pilar apoiado cortada no nível do nó, sobre a placa de base, com a solda no pilar só no trecho que sobra; item "Gusset plate to column and base plate" (sem a solda na placa, que é de outra ligação)
- [x] Emenda de terça por chapa na alma (`PurlinTemplates.Splice`, `PurlinDesign.CheckSplice`): duas colunas de parafusos em cada terça, grupo pelo método elástico, chapa a N + M; item "Purlin splice plate" da lista do Revit
- [x] Diagonal (cantoneira ou chata) parafusada direto na mesa do apoio quando o plano da diagonal é o da mesa e a furação cabe nela (`BracingTemplates.Direct`, `BracingDesign.CheckDirect`); senão, cartela; item "Direct bolt" da lista do Revit
- [x] Terças transpassadas sobre o apoio quando o modelo tem momento de continuidade (`PurlinTemplates.Lap`, `PurlinDesign.CheckLap`): chapa de apoio, prolongamento L/2 de cada terça e parafusos nas pontas com o momento como binário; item "Lap purlin" da lista do Revit
- [x] Terça de beiral: no nó com pilar e tesoura a terça se apoia na tesoura (a barra mais deitada), com a chapa acima do nó; item "Eaves beam bracket" da lista do Revit
- [x] Emenda de tubo retangular com chapas de topo (`BracingTemplates.BoxSplice`, `BracingDesign.CheckBoxSplice`): T-stub com efeito de alavanca do SCI P358 item 6.7, conferido com o exemplo 4; item "Tube end to end" da lista do Revit
- [x] Diagonal em perfil I (marcada como contraventamento ou tirante) emendada na cartela por duas chapas, com parafusos em corte duplo na cartela e na alma (`BracingDesign.CheckISplice`); item "Bracing I splice, plates double" da lista do Revit
- [x] Longarina de fechamento (terça com papel de terça num nó só de pilar): chapa de apoio soldada na face de fora do pilar, longe do centro do modelo; item "Side rail connection bolts" da lista do Revit
- [x] Montante tubular de guarda-corpo parafusado na mesa da viga por placa soldada (`BracingTemplates.RailPost`, `RailingDesign`): parafusos à tração pelo binário, placa à flexão na face do montante e solda como linha; item "Railing post connection" da lista do Revit
- [ ] Lista do Revit, parte C (`ligacoes/ligacoes-padrao-revit.md` no projeto): cartela de 2 a 4 diagonais, cruzamento em X, cartela no pilar e na base, ligação direta, terças e longarinas, tubos com chapas sanduíche e cantoneiras; os de três ou mais barras esperam o formato com barras adicionais
- [x] 8.8 (ADR 0163, seguir o CYPE Connect): 8.8a verificação pelos elementos finitos (#495); 8.8b molas do parafuso da EN 1993-1-8 (#498); 8.8c curva momento-rotação (#536); 8.8d cargas (#522, #525); 8.8e listagens (#523); 8.8f em parte: enrijecedor e bloco de concreto (#527), barras adicionais (#561, #570), chapas recortadas (#488)
- [ ] 8.8f, o que falta das operações novas: plano de referência, abertura em perfil, chapa frontal
- [x] 8.6: elementos finitos de casca da ligação no solver do Reação, com o OpenSees como conferência (ADR 0162): 8.6a malha e análise linear com von Mises por peça; 8.6b elastoplástica com limite de 5%; 8.6c rigidez à rotação e classificação; 8.6d contato e flambagem; conferência da malha linear no OpenSees (`ConnectionFemBridgeTests`: chapa de extremidade, chapa de cisalhamento e base)

## Ponte OpenFOAM (paralela)

CFD de vento como motor auxiliar e opcional, com o OpenFOAM do usuário em processo separado (F.1 a F.6 do roadmap do consolidador). Saída: Cp médio por pano para o gerador de casos de vento (5.1c).

- [x] F.1: ADR 0230, proposta (licença GPL-3.0 com processo externo, arquitetura, localizar a instalação: Linux, WSL ou blueCFD-Core no Windows)
- [x] F.2: projeto `Reacao.OpenFoam` com o localizador e o gerador do caso (STL por pano, domínio COST 732/AIJ, blockMesh e snappyHexMesh, entrada Vk(z) da NBR 6123, k-ω SST), malha conferida na OpenCFD v2506 e na Foundation 11
- [x] F.3: rodar em processo separado (Linux e WSL), com tempo limite e cancelamento, e ler o Cp médio por pano (média das últimas iterações, aviso de instabilidade); rodada real conferida com a OpenCFD v2506
- [x] F.4, parte 1: prisma 40 × 20 × 6 m contra as Tabelas 6 e 7 da NBR 6123:2023, zona a zona, nas direções 0° e 90° (benchmarks.md)
- [x] F.4, parte 2a: estudo de malha no prisma (grossa x média, até 0,03; benchmarks.md)
- [x] F.4, parte 2c: galpão em L contra o gerador (planta côncava, benchmarks.md)
- [ ] F.4, parte 2b: ensaios de túnel publicados (cubo de Silsoe, base TPU), quando houver os dados
- [x] F.5: casos de vento com o Cp do OpenFOAM (`OpenFoamWindCases`), no formato dos casos do 5.1c, com aviso de carga menor que as Tabelas e recusa de Cp instável; sem formato novo
- [x] F.6 (tela, parte 1): Cargas > Túnel virtual (OpenFOAM) localiza a instalação, gera um caso por direção na pasta do projeto, roda em sequência com cancelamento e lista o Cp médio e o desvio de cada pano
- [x] F.6 (parte 2): botão "Gerar casos de vento com estes Cp" troca os casos gerados pelos do OpenFOAM nas direções rodadas (F.5), com os avisos de carga menor que a tabela
- [x] F.6 (parte 3): vista do escoamento na tela do túnel: setas da velocidade coloridas em planta (meia altura) ou corte (linha do vento) e Cp nas faces da edificação em pontos, por direção rodada (`OpenFoamFlowField`, #369)
- [x] F.6 (parte 4): a tela do túnel não pede mais pasta: os casos são gerados numa pasta temporária interna (`%TEMP%/Reacao/OpenFoam/<id>`), apagada no fim de cada rodada
- [x] F.6 (parte 5): cada direção rodada vai para o arquivo (formato 22, `WindEdits.SetTunnel`, um passo do desfazer por direção) com Cp, σ e os campos reduzidos (`OpenFoamWindTunnel.ToDirection`); a tabela e a vista do escoamento leem do documento e voltam ao abrir o projeto; "Gerar casos de vento" sai do Cp guardado, sem rodar de novo
- [x] Campos para a janela do vento (`OpenFoamFlowField`): velocidade num plano horizontal e num vertical e Cp nas faces da edificação, nas coordenadas do modelo; falta a janela na tela (Interface A)

## v0.4 — Aço e estabilidade (em andamento)

Começa depois da tag `V0.3.0` (08/12/2026). Boa parte do dimensionamento já entrou durante a v0.3, pela frente de Normas (lista em "Pendências levadas para as próximas fases", itens **v0.4**).

### Falta

- [x] Motor: deslocamento axial dentro da barra com temperatura variando no eixo (item 4.5a, issue #156)
- [x] Ligar o dimensionamento à interface: aba de verificações por barra (issue #137, Interface) (4.1b, PR #247; telas de aço e concreto nos PRs seguintes)
- [x] Critérios de projeto por material e tipo de barra (proposta em `docs/interface/criterios-por-tipo.md`, espera aprovação do João; veio da v0.3) (aprovado pelo João em 19/12; formato 14, PR #223; telas no #245 e #324)
- [x] Motor: imperfeição geométrica inicial como cópia do modelo, por desaprumo (h/333) ou pela forma do modo de flambagem (item 4.4b, ADR 00194); falta ligar na tela (4.4d)
- [x] Máximo de iterações do P-Delta e divisões por barra no formato e na aba Configuração (o motor já aceita; a tolerância já está gravada) (formato 13, PR #199; cálculo no #234; aba no #249)
- [x] Estabilidade global: γz e α; imperfeições geométricas (γz, α e B2 calculados em `Reacao.Codes.Stability.GlobalStability`, 4.4a, com a classificação da NBR 8800:2024 (4.10.4, limites com e sem imperfeições) e o R_s do C.2.3; faltam a imperfeição geométrica, 4.4b, e a tela, 4.4d) (tela 4.4d no #262 e imperfeição no formato 16, #275/#283)
- [ ] Revisão das pendências e limitações de cada frente no fechamento da versão (combinado em 08/12)
- [x] Formato 13 (frente Formato, ADR 0057): máximo de iterações do P-Delta, divisões por barra e segundo perfil da seção composta, com migração do 12; a máscara DWG já estava no formato 10 (#118). Faltam as telas (4.3b, 4.7c) e o Motor ligar as divisões
- [x] Motor: divisões por barra (`analysis.memberDivisions`) ligadas no modelo de análise; os trechos voltam para a barra do documento pela tabela de trechos (item 4.3c)
- [ ] Fachada única de dimensionamento por barra (4.1a, Normas): NBR 8800 para I e H (com Cb pelo diagrama e flecha total) e tubos circulares e retangulares, em pé ou deitados, e NBR 14762 para o U enrijecido (`SteelMemberDesigner`, ADR 0200); I e H também deitados; U laminado e cantoneira simples (axial); barra de peça com K·L, L_b e vão da flecha pela peça (ADR 00197); T em pé e tração com os furos das ligações (`INetSections`); dupla cantoneira em T (5.3.6, D.2.4), dois U em I ou em caixão, I com chapas laterais e com platabandas, dois I em caixão e em cruz e as alveolares (ADR 0053, passo adotado), T deitado e M_z no T
- [x] Máximo dos diagramas e da ferramenta Extremos sob carga distribuída parcial: vértice da parábola refinado no motor, em casos, combinações e envoltória (4.5g, Interface B)
- [x] Critérios por tipo de barra, campos de cada norma (4.2b, Normas): campos e padrões de aço em `Reacao.Codes.Design.CriteriaFields`; concreto quando houver a NBR 6118 (PR #204)
- [x] Motor: rotações travadas sem massa nem rigidez geométrica na modal e na flambagem (item 4.4c)
- [x] Gerador de galpão de duas águas (5.2b, IA, da v0.5 adiantado): pórticos, terças e contraventamento em X nos módulos das pontas, pela proposta `gerar_galpao` e por `galpao()` no Python; a tela é o 5.2e (Interface)
- [x] Formato 14 (frente Formato, ADR 0058): critérios de projeto por material e tipo de barra; a barra herda do critério e guarda só os ajustes, com as chaves do contrato 4.2b; migração do 13 sem mudar o projeto de nenhuma barra. Faltam a tela (4.2c) e a norma ler o projeto herdado (4.2b)
- [x] Formato 15 (frente Formato, ADR 0059): dados do vento da NBR 6123, origem dos casos de vento gerados e uso de cada piso na redução da NBR 6120, com migração do 14. Faltam o gerador (5.1c, Vento) e a tela da redução gravar os usos (4.1c, Interface B)
- [x] Formato 16 (frente Formato, ADR 0240): imperfeição geométrica por desaprumo e casos sísmicos por espectro (sempre por pontos), com migração do 15. Faltam a tela da estabilidade gravar a escolha (Interface B) e o Motor ligar o caso sísmico ao cálculo
- [x] Formato 17 (frente Formato, ADR 0241): parede como placa de papel próprio (`Plate.Kind`, migração do 16 pela vertical) e cor livre por caso de carga. Faltam a ferramenta Parede (Interface A, 7.1d) e a cor na tela (Interface B)
- [x] Formato 18 (frente Formato, ADR 0242): ligações de aço no arquivo (`connections` com `type`), registros da ligação movidos para o Core, sem migração de dados (até o 17 abre sem ligações)
- [x] Formato 19 (frente Formato, ADR 0243): tipo de laje (`Plate.System`) e regiões da laje (maciça, capitel ou ábaco, rebaixo), pelo plano da ADR 0132; placa sem tipo continua maciça. Falta o Motor ligar a análise por tipo
- [x] Formato 20 (frente Formato, ADR 0244): ligação genérica por operações (chapa, parafusos, solda, corte) no arquivo, tipos movidos para o Core
- [x] Formato 21 (frente Formato, ADR 0245): inércia por metro, peso e largura da faixa da alveolar e do steel deck no `SlabSystem`, para o cálculo por faixas do Motor
- [x] Formato 22 (frente Formato, ADR 0246): resultados do túnel virtual por direção (Cp, σ, malha, Vk(h), campos do escoamento) dentro do arquivo. Falta a ponte OpenFOAM converter e gravar
- [x] Formato 23 (frente Formato, ADR 0247): base de pilar, emenda e operações furo, chumbadores e recorte da ligação genérica no arquivo
- [x] Formato 24 (frente Formato, ADR 0248): fundações do módulo Fundações (sapatas isolada, de divisa e associada, blocos sobre estacas, armaduras adotadas) no arquivo
- [x] Formato 25 (frente Formato, ADR 0249): propriedades por operação da ligação genérica (nome, ligada, chapa retangular, cantos, encostada a), enrijecedor, contato, bloco de concreto e modelo de cálculo por barra
- [x] Formato 26 (frente Formato, ADR 0250): armaduras editadas das barras de concreto (inferior, superior, estribos e barras do pilar) no arquivo
- [x] Formato 27 (frente Formato, ADR 0251): barra como −id nas peças de parafusos, chumbadores e contato da ligação genérica, com migração
- [x] Formato 28 (frente Formato, ADR 0252): operação de prolongar a barra ("Ajustar barra") na ligação genérica
- [x] Formato 29 (frente Formato, ADR 0253): grupos de barras do usuário, peças definidas à mão e corte da ligação pela face de uma peça no arquivo
- [x] Formato 30 (frente Formato, ADR 0254): solda de barra direto em barra (viga soldada no pilar) e enrijecedor na continuação do pilar
- [x] Formato 31 (frente Formato, ADR 0255): peça da ligação em plano inclinado (tilt) e barras adicionais na ligação genérica (cartela com diagonais, traspasse de terças)
- [x] Formato 32 (frente Formato, ADR 0256): perfil adicional (mísula, console), plano de referência, prolongar barra até a peça e abertura no perfil (rasgo para chapa passante)
- [x] Formato 33 (frente Formato, ADR 0257): fator da rigidez à flexão da placa (NBR 6118 15.7.3), coeficiente de atrito e excentricidade do vento
- [x] 7.1d (parte 1): ferramenta Parede (Modelo › Parede): dois cliques da linha de base em planta, altura e espessura da ferramenta, paredes encadeadas até o Esc; grava a placa como `PlateKind.Wall`
- [x] 7.1d (parte 2): contorno da placa no inspetor (um campo "x; y; z" por canto, recusa canto fora do plano) e papel laje ou parede
- [x] Sólidos na tela: faces externas desenhadas, clique, janela e cruzada, Propriedades (tipo e material) e Delete que leva as cargas das faces
- [x] Assistente de vento na tela (5.1d, Interface A): aba Cargas › Vento NBR 6123 com edição, V0, S1, categoria, classe, grupo do S3, Cpi e direções; gerar grava os dados e troca os casos gerados antes num passo do desfazer, guardando a chave do caso de mesma direção e Cpi (as combinações continuam valendo)
- [x] Tela de vento mais guiada (5.1d, Interface A): mapa do Brasil (estados do Natural Earth, domínio público) para marcar o local, S1 pela situação do terreno (plano, vale protegido ou talude com z, d e θ, calculado pelo `Nbr6123.S1Slope`), Cpi pela situação das aberturas, e figura desenhada no programa com texto de ajuda para cada categoria, classe, S1 e Cpi; isopletas da frente Vento desenhadas no mapa e o clique preenche o V0 (edição de 2023)
- [x] Critérios de projeto de concreto e madeira na Configuração (Interface A): lista, duplicar, excluir e ligar pelo tipo, com nomes "Concreto, viga", "Madeira, pilar"…; aba Madeira com as classes D20 a D60
- [x] Seção digitada fora do catálogo desenhada como o retângulo de mesma área e mesma I_y, em vez de linha (Interface A); as paramétricas seguem pela forma
- [x] Mover e copiar lajes, panos e cascas com as cargas deles (5.4b, Interface A): no espelho a ordem dos vértices se inverte para a normal e as pressões ficarem do mesmo lado, e a carga de borda troca começo e fim
- [x] Cascas selecionáveis (5.4a parte 3, Interface A): clique na face, janela e cruzada, pré-seleção com espessura e material, Propriedades e Delete que tira só a casca e as cargas dela. Cargas do caso mostrado selecionáveis pela seta (5.4a parte 4), com Delete que tira só a carga
- [x] Cadastro de perfis do usuário com trilho Vignole (cotas da NBR 7590, inclinações como tangente) e as variantes do Z (abas desiguais, Ze de abas e enrijecedores desiguais, Ze a 45°), resto da 5.4d (Interface A)
- [x] Gerador de treliça plana (5.2c, IA, da v0.5 adiantado): Pratt, Howe e Warren, de banzos paralelos, curvo (parábola) ou triangular, biapoiada, pela proposta `gerar_trelica` e por `trelica()` no Python; a tela é o 5.2e (Interface)
- [x] Gerador de pórtico espacial de vários andares e de grelha (5.2d, IA, da v0.5 adiantado), pelas propostas `gerar_portico_espacial` e `gerar_grelha` e por `portico_espacial()` e `grelha()` no Python; a tela é o 5.2e (Interface)
- [x] Ferramenta MCP `reacao_verificacoes` (4.1d, IA): o assistente lê o aproveitamento, a verificação que governa e a trilha de cada barra, com os mesmos esforços da aba de verificações (4.1b)
- [x] Ferramenta MCP `reacao_estabilidade` (IA): o assistente lê γz, α e B2 de cada combinação última e direção, com a trilha, pelo mesmo cálculo da aba Estabilidade global (4.4d)
- [x] Propostas `definir_imperfeicao` e `acrescentar_caso_sismico` (IA, formato 16): o assistente propõe o desaprumo do cálculo e o caso sísmico, com o espectro por pontos do usuário ou de outro caso
- [x] Ferramenta MCP `reacao_modal` (IA): o assistente lê períodos, massas participantes e o cortante na base dos casos sísmicos, pelo mesmo cálculo do botão Modal
- [x] Cliente Python lê os relatórios das ferramentas novas (`verificacoes`, `quantitativos`, `estabilidade`, `modal`) pelo canal do App, com o exemplo `exemplo_relatorios.py` testado no CI do Windows
- [x] Vista OpenGL, parte 1 (ADR 0020, decisão 2; pedido do João em 19/12: peças sumindo atrás das malhas): barras em perfil, cascas, sólidos, mapas de resultado, lajes, grade e máscara desenhados pela placa de vídeo com profundidade por pixel e antisserrilhado 4×, quinas vivas e curvas lisas nos tubos; o clique nas faces pega o que está na frente (raio na malha 3D); a malha só se refaz quando o modelo muda, não ao girar. Símbolos, textos, cargas, diagramas e deformada continuam no Skia por cima. Sem OpenGL (ou com `REACAO_SKIA=1`) o Skia desenha tudo, como antes
- [x] Vista OpenGL, parte 2: preferência "Vista OpenGL" (Arquivo › Preferências, gravada nas preferências do usuário) e a vista 3D da janela de Ligações pela placa de vídeo (chapas com profundidade, arestas, giro, zoom na roda, arraste com o botão do meio, duplo clique enquadra), com o Skia de reserva. O mapa de Cp do túnel virtual já sai na vista 3D; o painel do escoamento é um corte 2D e fica no Skia. Diagramas, deformada e setas seguem por cima, como anotação
- [x] Proposta `acrescentar_caso_sismico` pela NBR 15421 (IA): o assistente passa ag/g, classe do terreno, categoria e sistema; o espectro sai do `Nbr15421Spectrum`, gravado por pontos com escala I/R e os parâmetros
- [x] 6.3 (Interop, pela IA): CSV do modelo ida e volta (`ModelCsv`: materiais, seções, nós, barras, apoios e cargas pela tabela do `LoadTableCsv`, que ganhou `Export`) e leitura das tabelas de resultados exportadas (`ResultTableCsv`), em `Reacao.Core/IO/Csv` (ADR 0151)
- [x] CSV pelo assistente: ferramenta `reacao_csv` (modelo e resultados), proposta `importar_csv` (modelo vazio, aprovada na tela) e `csv()`/`importar_csv()` no cliente Python
- [x] Laje, parede e cor de caso pelo assistente (formato 17): propostas `acrescentar_placa` (laje ou parede, parede só em plano vertical) e `cor_caso` (#RRGGBB ou automática); `placa()` e `cor_caso()` no cliente Python
- [x] 6.2 (Interop, pela IA): DXF do modelo ida e volta (`Reacao.Interop/Dxf/DxfModel`): barras como linhas 3D em metros com a seção na camada; na volta, linhas e polilinhas viram barras, pontas a menos de 1 mm se juntam e a unidade vem do desenho (ADR 0152)
- [x] 10.3 (validação pública, pela IA): pacote `tests/Reacao.Benchmarks` com 10 casos de livro, AFNOR e SAP2000 rodados no Reação e no OpenSees (quando instalado), tabela "referência × motor × diferença" em `docs/validacao-publica.md`; roda no CI
- [ ] 10.4 (instaladores): `scripts/instaladores` e o workflow Instaladores geram o `.exe` do Windows e o `.dmg` do macOS (Apple Silicon e Intel), instalam e abrem o programa em cada sistema. Falta o teste no computador do João e o do OpenSees no Windows
- [x] Ligações pelo assistente (formato 18): proposta `acrescentar_ligacao` (chapa de cisalhamento, cantoneiras duplas, chapa de extremidade), leitura `reacao_ligacoes` e `ligacao()`/`ligacoes()` no cliente Python
- [x] Verificação das ligações no `reacao_ligacoes`: combinação última que governa, V_Sd, aproveitamento e trilha, pelo `ConnectionChecks` do `Reacao.Connections`
- [x] DXF: ARC e arcos de polilinha entram como barras retas de até 15° sobre a circunferência (antes viravam a corda)
- [x] Tipo de laje pelo assistente (formato 19): proposta `tipo_laje` com o catálogo de lajes (cubeta dá entre-eixo e nervura; painel alveolar dá peso e inércia) e `tipo_laje()` no cliente Python
- [x] Grupos, peças e ligações clássicas pelo assistente (formatos 29 e ADR 0164): propostas `agrupar_barras`, `unir_peca` e `gerar_ligacoes`, pelas mesmas edições da tela, e as funções no cliente Python
- [x] Fundações e armaduras pelo assistente (formatos 24 e 26): `reacao_fundacoes`, pedido `fundacoes` no canal e `fundacoes()` no Python, com a verificação do `FoundationDesigner.Check` pelas reações do cálculo
- [x] Modelo pronto de ligação pelo nome (assistente): proposta `modelo_ligacao` com os modelos da biblioteca e os clássicos (ADR 0161 e 0164), trocando uma ligação ou acrescentando no nó
- [x] Fundação e armadura pelo assistente (formatos 24 e 26): propostas `fundacao` e `armadura`, pelas mesmas edições das janelas de Fundações e do Concreto
- [x] 10.5, preparação: pacotes NuGet da API (Core, Solver, Catalogs, Codes, Connections; versão em Directory.Build.props) e do cliente Python montados pelo fluxo `Pacotes`; publicar só com tag V1.* e os segredos do João (falta: contas e tokens)
- [x] Concreto pelo assistente: `reacao_concreto`, pedido `concreto` no canal e `concreto()` no Python, com o quantitativo (C5), a flexão das lajes e a punção da tela NBR 6118
- [x] Quantitativo das ligações pelo assistente: `reacao_quantitativos` traz chapas, parafusos, chumbadores e solda das ligações gravadas (`ConnectionQuantities`, 5.3a)
- [x] Vento pelo assistente no formato 33 (ADR 0257): `gerar_vento` e `vento()` gravam o atrito C_f e a excentricidade de 6.1.4 nos dados do vento
- [x] Exportar pelo assistente: ferramenta `reacao_exportar` grava IFC, DXF ou CSV (com resultados) só na pasta que o usuário indicou, sem substituir arquivo existente sem pedido
- [x] Casos de vento pelo assistente (5.1e, IA, da v0.5 adiantado): proposta `gerar_vento` e `vento()` no Python; grava os dados do vento e gera os casos pelo gerador 5.1c, pela mesma edição da tela do 5.1d (`WindEdits.ApplyGenerated`)
- [x] Madeira nova nas propostas (IA): classe da NBR 7190-1:2022 do catálogo (D20 a D60) com o G dado pelo engenheiro ("D30 G=750 MPa"); a classe sozinha só acha madeira que já está no modelo
- [x] Ferramenta MCP `reacao_quantitativos` (IA, sobre o 5.3a do Catálogo): peso, massa, volume de concreto, comprimento e pintura por seção e material, com os totais

## v0.3 — concluída (tag `V0.3.0`, 08/12/2026)

Começa depois da tag `V0.2.0` (04/12/2026, commit `942c0c7`, que já inclui os PRs #66 a #80). Frente nova de IA, com ADRs 0090 a 0099 (ADR 0015). Regra fixa: a IA nunca produz número de engenharia; toda ação do assistente é proposta e só entra no modelo depois da aprovação do usuário.

### IA (`Reacao.Mcp`)

Ordem definida pela ADR 0090.

- [x] ADR 0090: arquitetura do servidor (processo próprio, stdio; propostas pendentes no App; aprovação como transação; pacote `ModelContextProtocol`, Apache-2.0)
- [x] PR 1: projeto `Reacao.Mcp` com ferramentas só de leitura (modelo, casos, combinações, resultados e mensagens da verificação), testes de ida e volta com o galpão embutido, e teste de que o servidor não grava arquivo (`docs/mcp.md`; 9 testes)
- [x] PR 2: propor e aplicar no `Reacao.Editor` e no servidor (ADR 0091 e 0092): quatro operações tipadas, validação na chegada, diferença guardada, aprovação parcial como um passo do desfazer com `Actor` do assistente, proposta desatualizada se o modelo mudar, canal local por usuário, leitura do modelo aberto e as ferramentas `reacao_propor` e `reacao_situacao_proposta` (9 testes no Editor e 2 no servidor)
- [x] Tela de propostas no App (issue #89): host do canal ao abrir e fechar o App (outro App no canal: segue normal, com aviso na barra de status), painel "Propostas do assistente" com a diferença de cada operação e uma caixa por item, aprovar no todo ou em parte (um passo do desfazer), recusar, aviso de proposta desatualizada, dica do desfazer "feito pelo assistente (cliente)", botão Assistente na faixa e traduções (5 testes na janela sem tela)
- [x] Máscara DWG de lançamento, como no CYPE 3D (ADR 0038, revisão de 06/12): importar DWG ou DXF (ACadSharp), nível, escala pela unidade do arquivo ou medindo um elemento (a origem fica), mover a origem, snap na ponta, no cruzamento e no ponto mais próximo das linhas, ligar e desligar na barra de status e por máscara; cores, textos, cotas, contorno de hachura e trechos curvos de polilinha; mostrar ou esconder cada camada do desenho; só o que cai na tela entra no quadro; gravada no `.reacao` (formato 10, fecha o #118)
- [x] Avaliação da tela de 06/12, itens 1 a 7 (ADR 0038): barra da vista dentro da vista; Eixos e Níveis em telas separadas e na frente da aba Vista; Nova vista com lista de ícones no lugar dos botões 3D/Planta/Elevação/Corte; corte com prévia da profundidade e snap; Barra com o tipo em ícones (Contravento e Tirante) no lugar do comando Contraventamento; ícones nos menus da faixa
- [x] Tela de 06/12 (noite): Máscara DWG na aba Arquivo (grupo das importações); campo Camada em primeiro nas Propriedades
- [x] Ferramenta Barra: todos os aços do catálogo na lista de materiais e botão "Catálogo…" para qualquer perfil; botão "Nó no cruzamento" na barra de status (nó e divisão das barras de pórtico que a barra nova cruza ou toca)
- [x] Tela de 07/12: tirante tracejado no modo de linhas; símbolo da ligação em cima do nó; "Ligação no nó" nas Propriedades do nó (no lugar do apoio) e fora das Propriedades da barra; "Como trabalha" num campo só, com a explicação de pórtico, treliça, tirante e escora; renomear, copiar e apagar vistas pelo botão direito; unidades fora da barra de status e memória ao lado da busca
- [x] Botão Geradores (aba Modelo): janela do pórtico plano com vãos e alturas no formato dos eixos ("3x6 8"), direção, origem, seções do pilar e da viga (com o catálogo), material e apoio da base; esboço ao vivo; gera com `GeneratorEdits.PlaneFrame` num passo do desfazer (issue #121, ADR 0094). Treliça, grelha e galpão aparecem na galeria para a v0.5
- [x] Disposição na janela de seção (ADR 0038, revisão de 08/12): disposições válidas para o perfil em ícones com o contorno montado, ligação, dados de cada disposição e propriedades calculadas à vista; as quatro partes gravadas no `.reacao` (formato 11), reabertas na janela e desenhadas no 3D; um passo do desfazer
- [x] Tela de 08/12 (ADR 0038): cota dinâmica com comprimento digitado na direção do cursor; 3D leve nas treliças (quadro guardado, concordâncias simplificadas, barra pequena como caixa); símbolos de nó do mesmo tamanho; janela de seção numa tela só (disposição, ligação e dados embaixo)
- [x] Tela de 08/12 (noite): símbolos de nó num padrão (escuro com borda amarela; azul-escura no tema claro); entrada dinâmica em painel com comprimento, comprimento e ângulo, deslocamento e coordenadas; disposições sem desenho corrigidas; botão Seção pronto; solda descontínua pedida ao Catálogo (#140)
- [→ v0.4] Critérios de projeto por material e tipo de barra (proposta em `docs/interface/criterios-por-tipo.md`, espera aprovação)
- [x] Corte como no Revit e no Eberick (ADR 0038, revisão de 06/12): lançado na planta com três cliques (linha, lado e profundidade); marca na planta (linha, cabeças, nome, faixa) e no 3D (plano transparente); clique na marca abre o corte; inverter sentido
- [x] Tela das vistas guardadas (#95, parte 2): corte, plano e 3D da seleção viram vista guardada; bloco "Vista ativa" nas Propriedades (salvar com nome, renomear, apagar); Projeto › Vistas salvas reabre com plano e câmera (ADR 0039)
- [x] Vistas com nome gravadas no `.reacao`, formato 9: lista `vistas` (nome, tipo, plano, linha de corte com profundidade, pontos, elementos, câmera), migração do 8 com lista vazia, validação de nome, tipo e números; edição com desfazer no Editor (ADR 0039, issue #95)
- [x] Registro do assistente gravado no `.reacao`, formato 8: lista `assistente` com as propostas aplicadas e só as linhas aprovadas, gravada no mesmo passo do desfazer da aprovação; migração do formato 7 (ADR 0092, issue #90)
- [x] Analisar a proposta no solver antes de aprovar: ferramenta `reacao_analisar_proposta` (cópia do modelo, maior deslocamento atual e proposto de cada estado; `Proposal.Preview` no Editor; 3 testes, um conferindo contra o arquivo já alterado)
- [x] Entrada por texto e voz (ADR 0093): a conversa e a voz ficam com o cliente de IA; o servidor manda no `initialize` as regras do Reação (não produzir número, só propor, perguntar o que faltar, unidades e eixos, repetir os números entendidos por voz antes de propor)
- [x] Entrada por croqui ou planta (ADR 0095), PR 1: ferramenta `reacao_ler_mascara` (lê a máscara DWG/DXF do formato 10 em m do modelo, resumo por camada, filtro por camada e região, limite com aviso) e regras ao cliente para planta, PDF e croqui (só cotas escritas, confirmadas); 8 testes com DXF gerado na hora
- [x] Propostas depois do teste com o galpão treliçado (08/12): sem limite de operações, alvos e barras do gerador; tipo de barra, função (pilar/poste, viga, diagonal, terça, tirante) e rotação do perfil em graus na barra nova; operação `alterar_barras`; concreto pela classe (C30); gerador marca pilares e vigas
- [x] Seção composta nas propostas (08/12, pedido do consolidador): campo `composta` em `trocar_secao` e `acrescentar_barra` (perfil-base, disposição, ligação, dados, segundo perfil), montada e validada pelo `CompositeSection` do catálogo; `composta()` no cliente Python; 5 testes contra a seção montada direto pelo catálogo
- [x] Seção composta também em `alterar_barras` e no gerador de pórtico (`compostaPilar`, `compostaViga`); 3 testes contra o catálogo
- [x] Limitações da v0.3, grupo 1 (08/12): um canal por usuário, com a janela que não atende dizendo qual atende (pedido `janela`); agrupar e paginar propostas grandes pedido à Interface (#143); recusadas e desfeitas fora do registro do arquivo, por decisão (ADR 0092)
- [x] Limitações da v0.3, grupo 2 (08/12): a análise antes de aprovar compara também esforço normal, cortante, momento e reação, pela amostragem dos diagramas da tela; teste do balanço pela estática
- [x] Limitações da v0.3, grupo 3 (08/12): cliente Python testado no Windows na integração contínua (job `python-client-windows`, named pipe real) e instalável com pip a partir do repositório (`scripts/python/pyproject.toml`)
- [x] Limitações da v0.3, grupo 4 (08/12): PDF vetorial como máscara sem conversão manual (`PdfDrawing` com PdfPig, Apache-2.0; traços e palavras, uma camada por página, escala pela calibração); janela de importar aceita `.pdf`; instruções ao cliente atualizadas; 5 testes com PDF gerado na hora
- [x] Croqui ou planta, PR 2 (08/12): `reacao_ler_mascara` devolve os contornos fechados isolados (retângulo, círculo, polígono) com centro pelo centroide de área e medidas, montados no servidor a partir das linhas do leitor (sem mexer no código da Interface); 2 testes por conta fechada
- [x] Limitações da v0.3, grupo 6 (08/12): concreto pré-moldado pelo nome ("C30 pré-moldado", "C30 pm") nas propostas, com o rótulo na diferença; material do modelo achado pelo rótulo ("C30" não acha mais o pré-moldado); madeira depende do catálogo
- [x] Limitações da v0.3, grupo 7 (08/12): camadas do CAD gravadas no PDF (conteúdo opcional) viram camadas da máscara; o que está fora fica na camada da página; teste com PDF escrito à mão
- [x] Scripts e geradores (ADR 0094): gerador de pórtico plano no Editor (`GeneratorEdits`), operações por coordenadas `acrescentar_barra`, `definir_apoio` e `gerar_portico`, cliente Python só com biblioteca padrão pelo canal (tudo vira proposta) e script C# de arquivo único do .NET 10 (`docs/scripts.md`; 7 testes do gerador e 1 do Python de ponta a ponta)

### Entrou na `V0.2.0` depois do fechamento de 03/12 (PRs #66 a #80)

- [x] Interface: deformada em cores, camadas, tipo de barra (janela do formato 7), materiais do modelo, varredura do Verificar, cargas pela seleção, placas pela tela, panos de carga e modelo de análise no Calcular (ADRs 0025 a 0031)
- [x] Normas: formato 7 (projeto da barra, disposição da seção, configurações de análise, placas e panos; ADR 0050)
- [x] Núcleo: panos de carga, lista de verificações, malha de contorno, divisão das barras carregadas e revisão do motor gráfico
- [x] Catálogo: tipo do material no `CoreAdapters` (ADR 0049), `Section.Bounds` (ADR 0050), seções de concreto vazadas e aço de armadura (C1)

### Entregue na v0.3

- [x] Motor (PR #87): flecha no vão exata depois de força ou momento concentrado
- [x] Interface: contorno real das seções (`Properties.Contour`, PR #52; entregue no PR #84) e perfil deitado pela orientação gravada (issue #25); tirar "Perfis simplificados na tela" do `docs/limitacoes.md` e limpar as linhas superadas da tabela da interface
- [x] Interface, qualidade de vida (avaliação de 05/12, ADR 0033): Vista depois de Configuração; lançamento antes de edição e assistente por último na aba Modelo; cargas antes de casos e combinações; perfis do usuário dentro da Biblioteca de perfis; janela Liberações (rígido, livre ou mola por grau de liberdade); resultados por tipo (casos, ELU, ELS, envoltória), depois caso e esforço; Esc sai da deformada e dos diagramas; inspetor sem a lista de cargas; barra de status com a memória em uso; título que sobrepunha o logotipo no Windows; barras cortadas pelo plano nas plantas, elevações e cortes; níveis com nome e cota nas elevações e cortes
- [x] Interface: janela Tipo de barra em abas com desenho (flambagem, flambagem lateral, flecha) e disposição como no CYPE 3D: perfil com linhas de referência e pontos clicáveis, giro com o desenho do perfil, deslocamentos locais e globais iguais ou diferentes nas pontas; seta ▾ no botão para abrir direto em cada aba (ADR 0034)
- [x] Interface, lote A da segunda avaliação de 05/12 (ADR 0035): pano na aba Modelo com setas de distribuição e das cargas; botão direito conclui o contorno; cargas do pano nas propriedades (caso, valor, direção e sentido); atrações de interseção, perpendicular e ponto mais próximo; camada sempre no inspetor; Tipo de barra com tipos explicados por desenho, casos de flambagem prontos e Aplicar por aba; Liberações com desenho
- [x] Interface, lote B da segunda avaliação de 05/12 (ADR 0036): laje como objeto único, como no CYPE 3D, com a malha de elementos finitos gerada só no cálculo; botão "Malha" na barra de status; inspetor da laje (espessura, malha, material, cargas em todos os casos, inclusive na normal da laje); grupo Lajes no painel Projeto; diagramas e deformada das barras divididas pela malha lidos pelos trechos
- [x] Interface, lote C da segunda avaliação de 05/12 (ADR 0037): contraventamento com tirantes como no CYPE 3D; combinações calculadas como caso único quando há barra só de tração; tipo Tirante liga o "Só tração"; ferramenta Contraventamento em X; Verificar avisa tirante fora de quadro fechado, X incompleto e X com seções diferentes; caso V90 no exemplo. Pedidos: Normas #100, Motor #101 e #102
- [x] Interface, avaliação de 06/12 (ADR 0038): eixos e níveis na aba Vista e camadas no começo da aba Modelo; Projeto › Vistas com uma planta por nível e uma elevação ou corte por eixo; Nova vista como no CYPE 3D (corte por dois pontos, plano por três pontos, 3D da seleção). Gravar as vistas no arquivo espera o formato 9 (#95)
- [x] Motor (PR #82): iterações e tolerância do P-Delta e discretização de barras configuráveis, com o padrão de hoje (ADR 0050); depois a frente de normas liga no formato 7 e a interface na aba Configuração (Interface: P-Delta ligado e tolerância na aba Configuração; iterações e discretização esperam o campo no núcleo)
- [x] Normas (issue #100, ADR 0051): limites de esbeltez de barras tracionadas e comprimidas, com dispensa para barra pré-tensionada (`MemberDesign.Pretensioned`), e força e rigidez mínimas das contenções, com a diagonal como contenção. Revisto para a NBR 8800:2024 no PR da v0.4 (5.2.8.1, 5.3.7.1 e 4.12, só contenção nodal)

## Pendências levadas para as próximas fases

- **v0.3** (interface, lotes B e C de 05/12): laje como placa única do formato 7, com a malha só no cálculo (como no CYPE 3D); critérios de contraventamento e tirantes.
- **v0.3** (interface, aprovado pelo João em 05/12): corte por linha desenhada na planta e vistas com nome no navegador do projeto, guardados no próprio `.reacao` (itens 6 e 8; espera o formato 9, issue #95).
- **v0.3** (interface): Verificar com a lista oficial `ModelValidator.Checks` do Motor (#70) no lugar da lista da interface (ADR 0027); placa como objeto do formato 7 pela tela (editar o contorno e refazer a malha); grupos de flecha; seleção por janela de panos, apoios e cascas; escolher perfil deitado pela tela.
- [x] **v0.4** (vem da frente de normas da v0.2): redução de cargas variáveis da NBR 6120 nos esforços de pilares e fundações (`Nbr6120Reduction`: prumadas do modelo e força normal reduzida piso a piso). Falta a tela que pede o uso de cada piso e mostra os esforços reduzidos (issue #137).
- [x] **v0.4** (ADR 0019, feito na ADR 0052): infraestrutura da trilha de cálculo (`Reacao.Codes.Trail`) e cadastro único de bibliografia (`Data/bibliografia.json`).
- [x] **v0.4**, Normas (ADR 0052): NBR 8800:2024 — compressão com barra composta (5.3.6: espaçamento das presilhas, ligações e N_e,m), flexo-torção da dupla cantoneira (5.3.5.2), flexão de perfil I (Anexo D) e cortante (5.4.3.1); NBR 14762:2010 — compressão (9.7.2, MLE), limites e barras compostas (9.7.4, 9.7.5, 9.6.3); viga mista biapoiada (Anexo L).
- [x] **v0.4**, Normas (ADR 0053): viga alveolar (castelada e celular) por método próprio, pela abertura da NBR 8800 (F.2).
- [x] **v0.4**, Normas (PR #133, segunda parte): tração (5.2), flexocompressão (5.5.1.2), cantoneira simples (5.3.5.4), alma esbelta (Anexo E); NBR 14762 com distorcional (9.7.3), MSE e seção assimétrica; viga mista semicompacta, contínua (momento negativo e distorção), com fôrma de aço e cisalhamento longitudinal da laje; flambagem lateral da viga alveolar.
- [x] **v0.4**, Normas (PR #161, terceira parte): flexão de todas as seções do Anexo D (I monossimétrico, eixo de menor inércia, U, T, dupla cantoneira, sólidas, tubos e caixões) e contenção de torção de vigas (4.12.3.6 e 4.12.3.7).
- [x] **v0.4**, Normas (PR #161, quarta parte): Anexo E para monossimétrico e caixão, cortante de todas as seções e enrijecedores (5.4.3), torção (5.5.2), área líquida (5.2.4), cantoneira de abas desiguais com flexo-torção, FLT com M_cr de análise (D.2.1), k_ℓ da Tabela 9 (NBR 14762), e na viga mista M_cr da distorção, flecha, treliça mista, laje alveolar e pré-laje.
- [x] **v0.4**, Normas (PR #161, quinta parte, ADR 0054): faixas finitas para N_dist e N_ℓ (NBR 14762), barra composta por análise (5.3.6.4), torção com empenamento (Vlasov) e ligações mistas (Anexo O).
- **v0.4**, falta: ligar o dimensionamento à interface (aba de verificações por barra, frente de interface).
- [x] **v0.4**, Normas (PR #161, sexta parte): NBR 14762 além da compressão (9.6, 9.8, 9.9), faixas finitas sob flexão, NBR 8800 forças localizadas (5.7) e barras de seção variável (Anexo G).
- [x] **v0.4**, Normas (PR #161, sétima parte): NBR 14762 com MLE na flexão, shear lag (9.4), terças com painel (Anexo F) e vigas mistas (Anexo G); conector em perfil U (L.8.2.2) e fadiga (Anexo H) da NBR 8800.
- [x] **v0.4**, Normas (PR #161, oitava parte, ADR 0055): ligações metálicas do Reacao.Codes — NBR 8800:2024, Seção 6 (rigidez, soldas com centro instantâneo de rotação, parafusos, atrito, efeito alavanca, furos e distâncias, pinos, elementos de ligação, rasgamento, pressão de contato e bases de pilares) e NBR 14762:2010, Seção 10 (soldas, parafusos, rasgamento e parafusos auto-atarraxantes).
- **Depois:** ligação à interface (issue #137) e, na v0.8, a frente de ligações monta ligações completas (viga-pilar, emendas, bases) sobre estas verificações e devolve a rigidez ao modelo.
- [x] **v0.7**, Motor (pedido do consolidador): P-δ dentro do vão nos esforços de 2ª ordem, pela linha elástica da viga-coluna em cada barra.
- [x] **v0.7**, Motor (pedido do consolidador, issue #102 item 3): combinações com tirantes reaproveitam as fatorações da anterior (por conjunto de barras desligadas) e as matrizes de cada barra ficam guardadas entre resoluções.
- [x] **v0.7**, Motor (7.1b, parede no cálculo): malha da parede no plano vertical (quadriláteros, aberturas, ligação às barras) e base apoiada entre os apoios lançados.
- [x] **v0.7**, Motor (pedido do consolidador): numeração estável dos nós da malha das placas (n·100 000 + 1 em diante).
- [x] **v0.7**, Motor (pedido do consolidador): barras de treliça, de seção variável e com empenamento impedido sob a placa divididas nos nós da malha.
- [x] **v0.7**, Motor (7.1a, ADR 00195): laje-objeto de contorno ortogonal (L, T, U) e com aberturas retangulares malhada com quadriláteros no cálculo (a retangular sem aberturas já saía assim desde a issue #98).
- [x] **v0.7**, Motor (7.2c, parte 1, ADR 00196): caso sísmico com qualquer espectro de projeto (`IDesignSpectrum`), direções com fator e somadas por SRSS ou 100/30, modos por CQC; falta o `Nbr15421Spectrum` (Normas) e gravar o caso no arquivo (Formato).
- [x] **v0.7**, Motor (7.2c, parte 2): os casos sísmicos gravados (formato 16) são calculados junto com a análise modal (`AnalysisRunner.RunModal`), um estado `ResultKind.Seismic` por caso, no grupo dos casos; falta o `Nbr15421Spectrum` (Normas), e a tela de criar o caso sísmico (Interface).
- [x] **v0.8**, Motor (pedido do consolidador, deformada do exemplo completo): com imperfeição geométrica, a deformada e os diagramas chegam à ponta das barras que ficaram mais curtas no cálculo (`IResultState.MemberLength`); antes metade da cobertura sumia da deformada.
- [x] **v0.8**, Motor (ADR 0132, item 3, parte 1): tipo de laje no modelo de análise: nervurada bidirecional como casca com espessura de membrana pelo concreto e de flexão pela seção T; regiões maciças e capitéis com a espessura deles. Faltam as unidirecionais (grelha de barras T e capa), alveolar e steel deck, e o rebaixo.
- [x] **v0.8**, Motor (ADR 0132, item 3, parte 2): nervurada 1D, treliçada (1D e 2D) e vigotas como grelha de barras T no eixo de cada nervura, a cada entre-eixo, mais a capa em casca; as nervuras param nas aberturas e nas regiões maciças; `AnalysisModel.PlateRibs` dá as barras de cada laje. Faltam alveolar e steel deck por faixa e o rebaixo.
- [x] **v0.8**, Motor (ADR 0132, item 3, parte 3): alveolar e steel deck como faixas biapoiadas (0,40 m por padrão, formato 21), com a inércia por metro e o peso do catálogo; a pressão da placa vai às faixas pela largura que cada uma leva, e a capa entra como peso. Falta o rebaixo.
- [x] **v0.8**, Motor (ADR 0132, item 3, parte 4): o rebaixo desloca os elementos da região na normal da laje e liga os nós do degrau ao plano por corpo rígido; a malha passa pelos cantos das regiões (maciça, capitel, rebaixo); o fator de rigidez da placa (formato 33, NBR 6118 15.7.3) reduz a espessura de flexão para t·∛f.
- [x] **v0.7**, Motor (7.2c, Cd): quando o espectro traz `Cd` (e `I`) nos parâmetros (`SpectrumKeys`), os deslocamentos do caso sísmico saem multiplicados por Cd/I; esforços e reações não mudam. A Normas grava as chaves no `Source` do `Nbr15421Spectrum`.
- [x] **v0.7**, Motor (7.2c, parte 1, ADR 00196): caso sísmico com qualquer espectro de projeto (`IDesignSpectrum`), direções com fator e somadas por SRSS ou 100/30, modos por CQC.
- [x] **v0.7**, Motor (7.2c, parte 2): os casos sísmicos gravados (formato 16) são calculados junto com a análise modal (`AnalysisRunner.RunModal`), um estado `ResultKind.Seismic` por caso, no grupo dos casos; falta a tela de criar o caso sísmico (Interface).
- [x] **v0.7**, Normas (7.2c): `Nbr15421Spectrum` em `Reacao.Codes.Seismic`, espectro de projeto de 6.3 e Tabela 3 da NBR 15421:2006.
- [x] **v0.7**, Normas: steel deck pelo Anexo N da NBR 8800:2024 (`Nbr8800CompositeSlab`): flecha da fôrma, momento positivo, m-k e cortante vertical; seção da fôrma pelo catálogo de lajes.
- [x] **v0.7**, Normas: faixa de steel deck do modelo (formato 21) ligada ao Anexo N (`Nbr8800CompositeSlabStrip`): chapa pelo nome na placa, esforços da faixa por metro, resultado no formato das barras para a aba de verificações e a apostila. Falta a tela pedir chapa, f_ck, f_y e m-k (Interface B).
- [x] **v0.7**, Normas (7.2b): forças horizontais equivalentes da NBR 15421:2006 (`EquivalentLateralForce`, 9.1 a 9.3), com peso efetivo de 8.7.2; falta a tela (Interface B).

## v0.2 — concluída (tag `V0.2.0`, 04/12/2026)

Duas frentes em paralelo, uma conversa cada (ADR 0015), e a ponte com o OpenSees depois do esqueleto da interface (ADR 0017). Sem dimensionamento nesta fase.

### Interface (`Reacao.App`, Avalonia)

- [x] Projeto `Reacao.App`, janela principal, faixa de abas pelo fluxo de trabalho, painéis acopláveis, temas claro e escuro, PT-BR e EN-US (ADR 0020; registro único de comandos com os módulos futuros apagados, busca de comandos com Ctrl+K, preferências do usuário fora do `.reacao`; 39 testes, 4 com a janela em headless)
- [x] Abrir e salvar `.reacao`; desfazer e refazer (projeto `Reacao.Editor`: documento imutável, histórico com transações e ponte sem perda para o modelo do núcleo; Novo, Abrir, Salvar, Salvar como, exemplo de galpão embutido, pergunta antes de descartar alterações; 79 testes entre Editor e App)
- [x] Vista 3D com linhas ou perfis reais; planta, elevação e cortes; várias vistas e cubo de vista (cena e câmera em `Reacao.Editor/Scene`, sem dependência de tela; desenho em Skia pelo Avalonia; perfis extrudados a partir das cotas do catálogo; planta por nível, elevação por pórtico, corte por plano X, o resto apagado; cubo de vistas, triedro, grade, símbolos de apoio, números de nós, pré-seleção com descrição na barra de status, coordenadas do cursor; vistas em abas e lado a lado; ortográfica e perspectiva na tecla P; 35 testes novos entre Editor e App). O OpenGL fica para quando o tamanho do modelo pedir (ADR 0020, notas do item 3)
- [x] Seleção por janela, cruzada e filtro; snap, ortogonal, grade e eixos; entrada de coordenadas (clique, Shift acrescenta, Ctrl alterna; janela da esquerda para a direita e cruzada da direita para a esquerda; filtro por nós e barras; Tudo, Inverter, Mesma seção, Limpar; snap em nós, meio de barras e grade, ortogonal no plano da vista, F3, F7 e F8; coordenadas absolutas, no plano da vista, relativas e polares; resumo da seleção no painel Propriedades; Apagar com cascata e a ferramenta Nó como primeiros usos, com desfazer; 37 testes novos entre Editor e App). Eixos estruturais e níveis com nome dependem do formato (issue #28)
- [x] Criar e editar nós, barras, apoios e cargas; mover, copiar, espelhar, matriz e medir (ferramentas Barra, encadeada, com seção e material escolhidos no painel Propriedades; Apoio; Carga nodal e Carga em barra no caso ativo, escolhido no rodapé do painel Projeto, com setas e valores nas vistas; Mover, Copiar, Espelhar e Matriz com ponto base e destino ou deslocamento digitado, levando apoios e cargas e reaproveitando nós coincidentes; Medir; cada ação é um passo do desfazer; 16 testes novos entre Editor e App)
- [x] Inspetor do modelo, propriedades com edição em lote e tabelas editáveis de nós, barras e cargas (painel Projeto: linhas que selecionam nós, barras, apoios e as barras de cada seção ou material, e que ativam casos; painel Propriedades: coordenadas e apoio dos nós, seção pelo catálogo completo, material, giro, ligações e comportamento das barras, em lote, com "vários" quando diferem; documento Tabelas com nós, barras, cargas do caso ativo, casos com natureza e classes de γ e ψ da NBR 8681, e combinações escritas como "1,25 G + 1,5 Q" ou geradas pela NBR 8681 do Reacao.Codes; cada célula é um passo do desfazer; 22 testes novos entre Editor e App)
- [x] Escolha de seção e material pelo catálogo (`Reacao.Catalogs`): seção no catálogo completo, com busca, pelo inspetor (item 6); material entre os em uso e os aços e concretos usuais
- [x] Rodar a análise e mostrar deformada, reações e diagramas por caso, combinação ou envoltória; extremos e sondas (Calcular, F5, em segundo plano com andamento na barra de status; resultados por caso, combinação e envoltória das combinações; deformada pela linha elástica do motor, com ampliação; diagramas de N, Vy, Vz, T, My e Mz, momentos do lado tracionado; reações; sonda no cursor; extremos selecionando as barras; resultados marcados como desatualizados quando o modelo muda e de volta ao desfazer; 13 testes novos entre Editor e App, com a viga biapoiada de Gere e Goodno)
- [x] Mensagens da verificação do modelo apontando o elemento na tela (painel Mensagens embaixo das vistas, com erros, avisos e observações da verificação e do cálculo; clicar numa mensagem seleciona os elementos citados)
- [x] Aba Critérios: dados gerais do projeto (no núcleo desde o formato 4, ADR 0047; antes num bloco provisório, ADR 0021), norma de ações e combinações com nível do perfil, opções, coeficientes de cada caso e coeficientes trocados no nível especialista, conferência dos critérios no painel Mensagens, e equações das combinações da NBR 8681 com as combinações do projeto e a origem de cada coeficiente (12 testes novos entre Editor e App)
- [x] Cadastro de perfis do usuário (comando Perfis do usuário na aba Modelo): formato, designação e cotas em milímetros, com contorno e propriedades calculados na hora pelas mesmas seções dos catálogos; gravados em `perfis-usuario.json` ao lado das preferências, no formato de `docs/catalogos.md`, e oferecidos na escolha de seção, na ferramenta Barra e no desenho em perfil real (ADR 0022; atende a pendência "Tela de cadastro de perfil do usuário" do catálogo; 14 testes novos entre Editor e App)
- [x] Seletor de motor e tela de comparação (issue #46): documento Motores de cálculo com Reação, OpenSees e Comparação e o painel do OpenSees (situação da instalação, caminho do Python, versão nova e instalar ou atualizar só depois de mostrar os termos e o usuário aceitar); Calcular (F5) pelo motor escolhido, cancelável; resultados do OpenSees nas vistas com deformada, reações, diagramas, sondas e extremos (`AnalysisResult.FromEngine`) e o motor com a versão na barra de status; modo bloqueado com a lista do que não tem equivalente, apontando os elementos; documento Comparação com quadro por grandeza, maiores desvios que selecionam o elemento, tolerância editável sem rodar de novo, "Por que difere?" e as mensagens no painel (ADR 0023; o motor oficial vai no documento desde o formato 5, com desfazer, e só o caminho do Python fica nas preferências; 16 testes novos entre Editor e App, um com o OpenSeesPy de verdade)
- [x] Melhorias da avaliação do João (03/12, ADR 0024):
  - bugs: o nível Especialista não deixa mais a caixa em branco; coeficiente adotado com vírgula e justificativa antes do valor; o orto trava também em Z na vista 3D;
  - painel Projeto com setinhas: nós por ligação (engastados, rotulados, semirrígidos, com apoio, soltos), barras por comportamento, apoios por tipo, cada eixo e cada nível, com seleção;
  - símbolos de ligação nas pontas das barras (quadrado engastada, bolinha rotulada, triângulo semirrígida) e ligação semirrígida com rigidez no inspetor;
  - escolha de seção como no CYPE: fabricação → formato com desenho → série → perfil, com a ficha do perfil;
  - carga em barra visual (tipo, eixos globais ou locais, direção e sentido por botões, trapezoidal, pontual, momento, temperatura, prévia), cor por caso e gerenciador de casos com a natureza explicada;
  - apoios por botões com desenho e apoio personalizado (livre, fixo ou elástico por grau de liberdade);
  - aba Configuração (ex-Critérios): unidades de exibição (kN/tf/kgf, m/cm/mm), análise, aço, concreto, materiais, perfis do usuário e biblioteca; balão "?" nas opções da norma;
  - gerador de eixos e níveis (nomenclatura e espaçamentos "3x6 5"), eixos desenhados nas vistas, cruzamentos atraem o cursor e as plantas, elevações e cortes levam o nome do nível ou do eixo.
- [x] Camadas (formato 6, ADR 0026): gerenciador na aba Modelo (criar com a seleção, ver, renomear, cor da paleta, pôr seleção, selecionar, apagar, mostrar todas), grupo Camadas no painel Projeto, campo Camada no inspetor; camada escondida sai do desenho, do clique e do snap; barras na cor da camada com o botão "Cores das camadas"; objeto apagado sai da camada; 5 testes novos entre Editor e App, um com a janela sem tela
- [x] Deformada em cores e sonda no pórtico deformado (ADR 0025): escala contínua de |u| do azul ao vermelho com legenda na unidade escolhida e botão "Escala de cores"; mouse sobre a deformada marca o ponto e mostra |u|, ux, uy e uz; ao longo do eixo da barra a sonda de esforços também mostra |u|; 4 testes novos entre Editor e App, um com a janela sem tela
- [x] Segunda avaliação de 03/12, itens 1, 2 e 5 (ADR 0027): tipo de barra (pórtico, treliça, contraventamento só tração, escora só compressão) na ferramenta Barra, campo Esforço axial no inspetor e barras por tipo no painel Projeto; página Materiais do modelo com o tipo do material (formato 6) e sem as listas repetidas; Verificar com a varredura (✓ por verificação, problemas e observações); 6 testes novos entre Editor e App
- [x] Segunda avaliação de 03/12, item 4 (ADR 0028): carga nodal com momentos, deslocamento prescrito nos apoios, alongamento imposto em barra, cargas na seleção no inspetor (listar, apagar no caso ativo ou em todos, copiar para outro caso), duplicar caso e descrição do caso (formato 6), força concentrada em barra desenhada; corrigido o sinal da temperatura; 7 testes novos entre Editor e App (cargas sobre placas vão com o item 6; panos dependem do Motor)
- [x] Segunda avaliação de 03/12, item 6 (ADR 0029): ferramenta Laje por cliques no contorno (espessura, material, tamanho da malha; quadriláteros com 4 cantos, triângulos nos outros; nós aproveitados e barras divididas nos nós da malha, com aviso das barras carregadas que não se dividem) e carga em placa (pressão vertical ou normal nas cascas escolhidas por janela), alerta de placa solta; 7 testes novos entre Editor e App, um calculando o galpão com a placa
- [x] Revisão de 04/12 (motor gráfico e testes de validação): diagramas e Extremos passam pelas seções de mudança do carregamento, deformada com gradiente de temperatura, seta de carga que troca de sinal, linha elástica guardada por estado (a atualização do desenho de resultados cai de ~0,5 s para ~10 ms num pórtico de 410 barras) e três testes endurecidos; 4 testes novos
- [x] Ligar `AnalysisModel.Build` ao Calcular e à ponte OpenSees (PR #79) (placas como entidade do formato 7, panos e disposição considerada hoje só entram nos testes; a ferramenta Laje da ADR 0029 grava cascas e calcula; ver `docs/limitacoes.md`, Interface)
- [x] Segunda avaliação de 03/12, item 3 (ADR 0030): janela "Tipo de barra" (formato 7) com tipo para verificação, considerar no dimensionamento e só verificar, flambagem (K ou comprimento), flambagem lateral (Lb ou travamentos por mesa, Cb), flecha limite total e ativa, disposição da seção (pontos 1 a 9, deslocamentos, considerar no cálculo); várias barras de uma vez, aplicando só os campos mudados; 5 testes novos entre Editor e App
- [x] Panos de carga e modelo de análise no Calcular (ADR 0031): ferramenta Pano (contorno por cliques, uma ou duas direções, carga no caso ativo, lista com somar carga e apagar, desenho tracejado na vista e as cargas que ele manda às barras); pano selecionável (clique, painel Projeto → Elementos → Panos, inspetor com distribuição e carga, Delete); o Calcular (Reação e OpenSees) passa pelo `AnalysisModel` do núcleo, então panos e a disposição "considerar no cálculo" entram no resultado; 9 testes novos, com equilíbrio q × área
- [x] Contorno real das seções e perfil deitado (issue #25, ADR 0032): as vistas desenham o `SectionProperties.Contour` do catálogo (raios de laminação e de dobra, mesas inclinadas, furos; os perfis dos catálogos e as seções de concreto paramétricas) e giram o perfil deitado (`Section.AxisOnLocalY`) no mesmo sentido do `Section.Bounds` do catálogo; seções sem contorno continuam como antes; 9 testes novos (envolvente igual ao `Bounds` em pé e deitado)

### Normas, critérios e cargas (`Reacao.Codes`)

Guia de uso em `docs/normas.md`; decisões nas ADRs 0040 a 0050.

- [x] Projeto `Reacao.Codes` e interface de norma plugável (`IDesignCode`, `IActionRules`, `CodeRegistry`; ADR 0041)
- [x] Natureza dos casos de carga (permanente, variável, vento, temperatura, excepcional, sismo), ocorrência e grupos de cargas (ADR 0040)
- [x] Combinações da NBR 8681: ELU normal, especial ou de construção e excepcional; ELS quase permanente, frequente e rara (ADR 0042)
- [x] Coeficientes γ e ψ como dados, cada valor com item e tabela de origem (NBR 8681:2025, Tabelas 1 a 7 e notas da Tabela 6, conferidas contra o texto)
- [x] NBR 8681: redução de ψ2 em incêndio, silos e reservatórios com fatores 1,0 e fatores de fadiga (Tabela 7)
- [x] Cargas de uso e pesos de materiais da NBR 6120:2019 como dados consultáveis (Tabela 10, 190 linhas; Tabela 1, 64 linhas; conferidas contra o texto)
- [x] NBR 6120:2019: componentes construtivos como dados consultáveis (Tabelas 2 a 9, 192 linhas: alvenarias, divisórias, revestimentos, telhas, telhados, enchimentos, forros e tubos; conferidas contra o texto)
- [x] NBR 6120:2019, seção 6: divisórias sem posição definida, guarda-corpos, coberturas, garagens, impacto em pilares, empilhadeiras, helipontos, pisos industriais, porta-paletes e redução de cargas variáveis (Tabelas 11 a 19, com as regras de aplicação)
- [x] NBR 6120:2019, anexos normativos: materiais de armazenagem (Tabela A.1), pontes rolantes (Anexo C) e empoçamento progressivo (Anexo D)
- [x] Permanentes favoráveis por ação (equilíbrio de 5.1.7 e sucção de vento) e CSV com temperatura, alongamento, recalque e cargas em cascas
- [x] Aplicar a redução de cargas variáveis nos esforços de pilares e fundações (`Nbr6120Reduction`, v0.4)
- [x] Imperfeições globais como casos de carga, com a inclinação como dado de entrada (ADR 0044)
- [x] Perfis de critérios por projeto, em três níveis (básico, avançado, especialista), com aviso de desvio da norma (ADR 0045)
- [x] Importar cargas de tabela (CSV): nodais, em barras (com temperatura e alongamento), recalques e cargas em cascas (ADR 0043)
- [x] Formato `.reacao` versão 2 (natureza, grupos, combinações geradas e critérios), com migração da versão 1 (ADR 0040)
- [x] Formato `.reacao` versão 3: eixos estruturais, níveis com nome e orientação do perfil na seção, com migração da versão 2 e ponte do editor (ADR 0046, issues #28 e #25)
- [x] Formato `.reacao` versão 4: dados gerais do projeto (`ProjectInfo`) no núcleo, com migração da versão 3 e do bloco provisório "projeto" da interface (ADR 0047, issue #42)
- [x] Formato `.reacao` versão 5: motor oficial da análise (Reação, OpenSees ou Comparação) no projeto e nos dados do memorial, com migração da versão 4 (ADR 0048, issue #55)
- [x] Formato `.reacao` versão 6: tipo do material (γg do peso próprio pelo material, com a opção do projeto como sobrescrita), descrição do caso e camadas, com migração da versão 5 e ponte do editor; ajuda PT/EN de cada opção e coeficiente da NBR 8681 para o botão "?" (ADR 0049)
- [x] Formato `.reacao` versão 7: propriedades de projeto da barra (flambagem, travamentos e Cb, flechas limites, tipo, considerar e só verificar), grupos de flecha, disposição da seção, configurações de P-Delta, modal e flambagem, placas e panos de carga, com o modelo de análise que malha as placas, divide as barras e distribui os panos (ADR 0050)
- [x] Pares de contraventamento no arquivo (issue #101, item 2; formato 12, ADR 0056): gravados, lidos com validação e levados pelo documento do editor; a tela declara e desfaz o par (Propriedades de duas barras tirante, PR #146).
- [x] Iterações do P-Delta e discretização de barras nas configurações de análise (ADR 0050). O motor já aceita: `PDeltaAnalysis.Run(..., tolerance, maxIterations)` (padrão 50) e `PanelMesher.SubdivideMembers(modelo, divisões)` para dividir as barras no modelo de análise. Falta a frente de Normas levar os dois ao formato 7 (`AnalysisSettings` e `AnalysisModel.Build`) e a Interface pôr na aba Configuração. (PRs #199, #234 e #249)
- [x] Dados do memorial básico: modelo, critérios, casos e combinações, com a origem de cada coeficiente (ADR 0045); a apresentação fica para a apostila do cálculo (ADR 0019)
- [x] **v0.7**, Normas (10.2a): apostila do cálculo nos três níveis da ADR 0019 (`ApostilaDocument` em `Codes/Memorial`): resumido (dados, critérios e quadro de aproveitamentos), técnico (mais ações, combinações e a verificação que governa por extenso) e apostila (todas as verificações, comentários didáticos e bibliografia), em HTML com passos que abrem e fecham. Falta a tela de gerar e abrir (10.2b, Interface B).
- [x] **v0.7**, Normas (10.2a, parte 2): análise explicada com uma barra de exemplo na apostila: `MemberWalkthroughBuilder.Explain` (Solver) tira do resultado a rigidez local, B, os deslocamentos e os esforços nas pontas (`MemberWalkthrough`, Core), e `ApostilaDocument.Analysis` escreve os passos com Logan e Martha. A tela escolhe a barra (10.2b, Interface B).
- [x] **v0.7**, Normas: ficha de verificação no estilo do CYPE 3D (`CheckSheet` em `Codes/Design`): cabeçalho com seção, material, propriedades e flambagem; por verificação o item da norma, a situação, o critério (texto e LaTeX), a combinação e o x que governam, o bloco "onde:" com os esforços e cada grandeza, e os subpassos. A tela é da Interface B.

### Ponte OpenSees (`Reacao.OpenSees`)

Dois motores e três modos: Reação, OpenSees e comparação (ADR 0017). O OpenSees é externo: o usuário instala, o Reação gera o script, roda e compara. Como foi feito: ADR 0080; documentação em `docs/opensees/`.

- [x] Projeto `Reacao.OpenSees`: localizar Python e OpenSeesPy, versão instalada, versão nova no PyPI, instalar e atualizar só depois do aceite dos termos de uso
- [x] Exportador do modelo para script do OpenSeesPy (barras, apoios, molas, rótulas, ligações semirrígidas, trechos rígidos, restrições, cargas, massas), com tabela de correspondência pública (`docs/opensees/correspondencia.md`) e recusa do que não tem equivalente
- [x] Executor em processo separado (tempo limite, cancelamento, erros como diagnósticos) e leitor dos resultados nas convenções do Reação
- [x] Comparador: deslocamentos, reações, esforços nas pontas, períodos e modos (MAC), com tolerância por grandeza e destaque dos maiores desvios
- [x] Catálogo das diferenças de formulação conhecidas, com explicação e referência (`docs/opensees/diferencas-de-formulacao.md`)
- [x] Versão dos dois motores registrada em todo resultado e comparação; dados da seção "Verificação cruzada" para a trilha de cálculo (ADR 0019)
- [x] Job semanal do CI com o OpenSeesPy mais recente (pórticos SMF e Gu e Huang pela ponte), com issue automático se falhar
- [x] Conferir no exemplar as referências do catálogo marcadas "citada de memória" e pôr as páginas (Cook, Malkus e Plesha, cap. 9, p. 272–292; McGuire, Gallagher e Ziemian, cap. 9, p. 242–268; issue #49, PR #58)
- [x] Cascas e sólidos na exportação: quadrilátero como ASDShellQ4 (mais próximo do Reação que o ShellMITC4; diferença de formulação de 10⁻⁴ explicada no catálogo) e tetraedro de 4 nós (igual em todos os algarismos); triângulo, placa fina, tetraedro de 10 nós e hexaedro continuam bloqueados (ADR 0081)
- [x] Flambagem: K e K + Kg extraídos do OpenSees (`printA`, transformações Linear e PDelta) e autovalores resolvidos no Reação; treliça igual em 10⁻¹³, pilar mostra o P-δ que falta ao OpenSees (+21,6% com 1 elemento, +0,32% com 8) (ADR 0081)
- [x] Rótula com carga concentrada ou parcial (nó duplicado), apoio inclinado (molas de penalidade nos eixos do apoio, reação recalculada pelo equilíbrio) e treliça só de tração ou só de compressão (material bilinear) (ADR 0081)
- [x] Rodar modelos pelo executável do OpenSees (Tcl), além do OpenSeesPy: script Tcl do mesmo modelo de comandos; testado com executável simulado (Tcl de verdade + OpenSeesPy), Tcl e Python iguais em 10⁻¹⁰; o OpenSees.exe oficial ainda não foi rodado
- [x] Seletor de motor e tela de comparação na interface (issue #46, feito pela frente de interface no PR #56)
- [x] 2ª ordem com tirantes (issue #101, item 3): tirante como `Truss` bilinear, peso aos nós; galpão de exemplo com diferença de 2,2·10⁻³ (1,3·10⁻³ com treliça comum), no catálogo ("tirante-segunda-ordem") e em `docs/estudo-opensees.md`. Flambagem com barras de um só sentido segue bloqueada
- [x] Pendências de exportação (pedido do consolidador, 08/12): carga trapezoidal e triangular (#152); Timoshenko e semirrígida com carga concentrada ou parcial (#160); liberação ou mola de força normal, cortante ou torção e rótula com mola (#166); seção variável e empenamento impedido (#169); diagramas ao longo da barra (#173); massa consistente com trecho rígido e inércia de torção do Reação (#175); flambagem com P-δ dentro da barra (#179)
- [ ] Ainda bloqueados, com o motivo medido nas limitações: base elástica, tetraedro de 10 nós e hexaedro (#171), nó dependente de duas restrições
- [x] Espectro, histórico no tempo e grandes deslocamentos pela ponte (tipo de análise novo em cada um; caminho de grandes deslocamentos já medido no #112) (espectro e histórico na 7.3a, grandes deslocamentos no #263)
- [ ] Teste no Windows com o OpenSeesPy e com o OpenSees.exe (precisa da máquina do João)
- [x] Roteiro 4.5c (issue #101, 2ª ordem com tirantes): já entregue nos PRs #108 e #112; nada novo na ponte
- [x] Roteiro 6.7: diagramas ao longo da barra no comparador (`ComparedQuantity.DiagramForce` e `DiagramMoment`, `ComparisonOptions.DiagramDivisions`), ligados no modo Comparação da ponte; a tela ainda não os pede (Interface)
- [x] Roteiro 7.3a, espectro: `SpectrumRequest` pela ponte (OpenSeesPy, `responseSpectrumAnalysis` modo a modo, combinação no Reação com as mesmas regras); pórticos plano e espacial iguais em 10⁻¹³
- [x] Roteiro 7.3a, histórico no tempo: `TimeHistoryRequest` pela ponte (integração direta de Newmark com Rayleigh, aceleração da base e caso de carga com função do tempo; compara os picos); pórticos plano e espacial iguais em 10⁻¹³. Só massa concentrada das barras e excitação nula em t = 0; falta a superposição modal
- [x] Roteiro 7.3b, grandes deslocamentos: `LargeDisplacementRequest` pela ponte (Corotational e corotTruss, Newton em passos iguais; compara deslocamentos, reações e esforço normal); balanço plano igual em 10⁻⁸ e galpão com tirantes em 10⁻⁶ (tolerância do Newton)
- [x] Roteiro 7.3c, primeira parte: nó dependente de duas restrições pela ponte (multiplicadores de Lagrange na estática e nos grandes deslocamentos; igual ao Reação). Base elástica em barra pela ponte (molas concentradas em 128 trechos, estática de 1ª ordem; desvio de 10⁻⁵ a 5·10⁻⁴, catalogado). Hexaedro pela ponte como `SSPbrick` (diferença catalogada: deslocamentos e períodos até 10⁻³, reações do engaste até 2%). O tetraedro de 10 nós segue bloqueado: o elemento do OpenSees 3.8 não passa no teste da placa
- [x] Grandes deslocamentos pela ponte com carga de barra e peso próprio: forças de engastamento aos nós na geometria inicial, como no Reação (galpão com o ELU 02 inteiro e pórtico com rótula)
- [x] Momentos, temperatura e variação de comprimento imposta em barra pela ponte, na estática de 1ª ordem: forças de engastamento aos nós e de volta às pontas no resultado, com rótula, mola de rotação e cortante (Timoshenko); conferem com o Reação em 10⁻⁹
- [x] Tirante e escora em 2ª ordem pela ponte com a rigidez geométrica N/L (barra de seção agregada com transformação PDelta; a `corotTruss` foi medida e descartada): a escora deixa de bloquear e o tirante passa a dar a mesma diferença da treliça comum
- [x] Rotações sem rigidez no espaço: o script trava as rotações de flexão do nó em que só chegam barras rotuladas (achado ao testar o espectro; antes a modal do OpenSees dava modos espúrios)
- [x] Espectro, histórico no tempo, grandes deslocamentos e base elástica pelo executável Tcl (roteiro 7.3a a 7.3c): iguais ao Python em 10⁻¹⁰ com o executável simulado; o OpenSees.exe oficial segue sem teste (10.4)
- [x] Força concentrada e carga no lado de casca pela ponte: cargas nodais equivalentes iguais às do Reação
- [x] Casca sobre base elástica (radier) pela ponte, em Python e Tcl: molas que somam a matriz consistente de Winkler; a placa livre recalca q/k em 10⁻¹²
- [x] Aviso quando o OpenSees que rodou é anterior à versão validada (3.8.0): a 3.4 aplica a carga de um trecho na barra inteira, sem avisar (medido no Windows do João)
- [x] Modal, espectro e histórico no tempo com tirantes e escoras pela ponte (Python e Tcl): a barra trabalha nos dois sentidos, como no Reação; o galpão de exemplo confere em 10⁻⁷
- [x] Histórico no tempo com carga concentrada ou parcial em barra de Timoshenko, com ligação semirrígida ou de seção variável: os esforços nas pontas saíam sem as forças de engastamento; agora voltam com a função do tempo
- [x] Espectro com modo de período além do último ponto: a ponte dava resposta nula nesse modo (`-useLast` ignorado pelo OpenSees 3.8); agora vale o último valor, como no Reação

## v0.1 — concluída (tag `V0.1.0`, 01/12/2026)

- [x] Estrutura do repositório, convenções e testes automáticos
- [x] Modelo de nós e barras, apoios, molas e rótulas
- [x] Solver linear pelo método da rigidez direta
- [x] Resultados: deslocamentos, reações, esforços e diagramas
- [x] Verificação do modelo e detecção de mecanismos
- [x] Modelo único 3D: pórtico e treliça espaciais, com o plano XZ como caso particular (ADR 0004; benchmarks Logan 3.8, 4.5, 5.7 e 5.8)
- [x] Elemento completo: deformação por cortante (Timoshenko), liberações de força e momento, ligações semirrígidas, trechos rígidos, empenamento impedido por barra
- [x] Cargas na barra: trapezoidal e parcial, momento concentrado e distribuído
- [x] Apoios inclinados e recalques
- [x] Temperatura (uniforme e gradiente) e variação de comprimento imposta
- [x] Validação externa: 12 casos AFNOR SSLL (manual de verificação do Robot), 5 exemplos do Hibbeler e 3 problemas de Castillo (Ftool)
- [x] Base elástica de Winkler por barra, constante ou linear (AFNOR SSLL15 e SSLL16; estacas por Hetényi e Reese–Matlock)
- [x] Validação com fontes publicadas: AFNOR SSLL04, 10 e 13, Code_Aster, Kleinlogel e estacas
- [x] SAP2000 Analysis Verification Examples: os 30 exemplos do grupo de barras
- [x] Estudo comparativo com o OpenSeesPy (cálculo e desempenho): docs/estudo-opensees.md
- [x] OpenSees: os 10 pórticos SMF de Elkady e Lignos (2 a 20 andares), 78 modos conferindo em até 0,03%
- [x] OpenSees: exemplos de Gu e Huang (caps. 2, 4.1, 4.2 e 11), estático, modal e histórico no tempo linear e bilinear
- [x] Barra de seção variável (inércia linear, parabólica ou cúbica; SAP2000 1-006)
- [x] Barras só de tração ou só de compressão (SAP2000 1-012)
- [x] Temperatura variando ao longo do eixo (SAP2000 1-002, caso 2)
- [x] Análise de 2ª ordem P-Delta, adiantada da v0.4 (SAP2000 1-016; ADR 0005)
- [x] Flambagem linear e análise modal, adiantadas da v0.7 (SAP2000 1-014, 1-017, 1-019 e 1-021; Cook; Logan 16.3, 16.5 e 16.6; ADR 0005)
- [x] Diafragma rígido, massas nodais por direção e fatores de participação modal (ADR 0006)
- [x] Espectro de resposta (SRSS, CQC, ABS, 10%), histórico no tempo (modal e direto) e regime harmônico (ADR 0006)
- [x] Construção em etapas, rótulas plásticas evento a evento e grandes deslocamentos corrotacionais (ADR 0006)
- [x] Protensão por cargas equivalentes e cargas móveis por linhas de influência (ADR 0006)
- [x] P-Delta com barras de um só sentido; máximos dos diagramas
- [x] Grandes deslocamentos em pórtico espacial (corrotacional com rotações finitas)
- [x] Base elástica sem tração (descolamento)
- [x] Cascas, primeira etapa: quadrilátero plano MITC4 com membrana de modos incompatíveis (ADR 0007)
- [x] Cascas: elemento empenado, placa fina, esforços recuperados nos nós (viga torcida, hemisfério, RFEM 0073)
- [x] Cascas: elemento triangular (CST + MITC3)
- [x] Cascas: base elástica de Winkler por área
- [x] Manual antigo do SAP2000: exemplos 10, 14, 15 e 18
- [x] Guia de validação do Advance Design (GRAITEC 2.1): 85 dos 90 casos de análise rodados (59 novos e 26 já cobertos pela AFNOR; 5 sem dados no texto); dois erros do motor corrigidos (rotações travadas em barras pequenas no modelo plano; massa da viga de Timoshenko) e inércia de rotação opcional (ADR 0012, decisões 60 a 62)
- [x] Exemplos resolvidos do McKenzie (Examples in Structural Analysis, 2ª ed.): 46 exemplos dos capítulos 3, 4, 5, 7, 8 e 9; correção na análise com rótulas plásticas ao formar o mecanismo (ADR 0012, decisão 63); os problemas propostos do livro ficam para outra rodada
- [x] Exemplos e problemas de cascas do Farshad (Design and Analysis of Shell Structures, 1992): 13 casos (abóbada, reservatórios, cúpulas, flexão de borda, guarda-chuva de paraboloides hiperbólicos, chaminé, tubo com carga em anel, flambagem de cilindro, anel e arco); rigidez de carga da pressão seguidora na flambagem (ADR 0012, decisão 64); erros do livro listados em `docs/benchmarks.md`
- [x] Casca em grelha de madeira do Bend and Break (TU Delft, grupo 2, 2024): fator de flambagem 1,909 contra 1,91 do SCIA, modo nas bordas livres
- [x] Martha (Métodos Básicos da Análise de Estruturas): os 23 exemplos do Método das Forças (pórticos, treliça e grelhas) e 13 casos dos capítulos 6 a 8 (Método dos Deslocamentos, barras inextensíveis e Cross)
- [x] Pfeil (Estruturas de Aço): treliça de cobertura 8.7.1, rigidez de contraventamento 7.6.6 e colapso plástico da viga contínua 11.3.1/11.4.1
- [x] Hibbeler (Resistência dos Materiais, 7ª ed.): amostra de 30 problemas dos caps. 4, 12 e 13 (carga axial hiperestática e temperatura, deflexão, vigas hiperestáticas, Euler)
- [x] Deslocamento ao longo da barra com trecho rígido (ADR 0012, decisão 65)
- [x] Registro único de limitações e pendências: `docs/limitacoes.md`
- [x] Pendências práticas zeradas e médias atacadas (ADR 0012, decisões 66 a 69): anel de barras explicado pelos apoios, aviso da pressão seguidora, cortante no perímetro de controle das cascas, amolecimento regularizado nas fibras e no cortante das cascas em camadas
- [x] Segunda rodada nas médias (ADR 0012, decisões 70 a 77): GMRES nos isoladores, barra variável em grandes deslocamentos, torção e cortante não lineares nas fibras, fluência de 2ª ordem, cascas em camadas em triângulos, no histórico no tempo e em grandes deslocamentos, sólidos plásticos no histórico, fluência de cascas e sólidos, punção pelo perímetro na laje fissurada
- [x] Terceira rodada nas médias (ADR 0012, decisões 78 a 81): ruptura frágil em triângulos pela energia, torção e cortante não lineares nas fibras com grandes deslocamentos, cascas em camadas nas etapas, flambagem com rigidez de carga não simétrica (e aviso de flutter)
- [x] Quarta rodada (ADR 0012, decisões 82 a 84): flambagem não simétrica esparsa para modelos grandes, fluência das cascas em camadas e fissura distribuída de direção fixa nos sólidos com controle de deslocamento.
- [x] Quinta rodada (ADR 0012, decisões 85 a 87): elemento de fibras formulado em forças com rótula de comprimento físico; fissura girante com esmagamento nos sólidos; divisão do passo, amortecimento e tangente não simétrica na análise plástica dos sólidos.
- [x] Escopo do motor congelado (ADR 0016): novas formulações só por erro, por módulo do roteiro ou por projeto real; médios e pesados passam à lista de pesquisa. Próximo: revisão do PR #3, publicação da v0.1, depois v0.2 e frente de concreto C1.
- [x] Correções da auditoria técnica de 02/12/2026 (16 achados: autovalores, validação de entradas, jacobianos, dinâmica, face curva do tetraedro de 10 nós e recuperação nodal por grupo), com testes de regressão em `AuditTests`; banco de validação completo passando. Segunda auditoria (40 itens): 15 já corrigidos na primeira, 20 corrigidos agora e 5 documentados como escolhas de formulação; 838 testes passando.
- [x] Motor pronto para a interface de lajes e paredes (ADR 0008): malha automática de painéis (quatro lados e contorno ortogonal com aberturas), divisão das barras nos nós da malha, viga excêntrica sob a laje, tensões nas faces
- [x] Cargas em casca: variável entre os nós, empuxo hidrostático, força concentrada dentro do elemento e carga em linha nos lados
- [x] Base elástica de casca sem tração (sapata e radier que descolam)
- [x] Ortotropia em qualquer direção, no quadrilátero e no triângulo, com dilatação térmica
- [x] Esforço de membrana das cascas na rigidez da análise modal, harmônica e de histórico no tempo; histórico direto com matrizes esparsas
- [x] SAP2000, cascas: exemplos 2-008, 2-009, 2-010, 2-013 e 2-017
- [x] Grandes deslocamentos em casca (corrotacional, quadrilátero e triângulo): equivalentes dos exemplos 2-018 e 2-019 e faixa em balanço de Sze, Liu e Lo
- [x] Controle por comprimento de arco (passa de pontos limite, em barras e cascas)
- [x] Rótula plástica com interação N–M
- [x] Cargas móveis em várias faixas (presença simultânea; um só veículo com carga distribuída nas demais faixas)
- [x] SAP2000 2-014 (gradiente de temperatura em placa anular)
- [x] Flambagem lateral com torção: momento crítico elástico com empenamento, contenções e altura da carga (ADR 0009)
- [x] Arquivo de modelo `.reacao` (JSON versionado; ADR 0009)
- [x] Malha de triângulos para painel de contorno qualquer (Delaunay), com aberturas e pontos obrigatórios
- [x] Protensão em laje (cabo sobre linha de nós, com atrito) e reação por metro em linha de apoio
- [x] Análise harmônica e grandes deslocamentos com matrizes esparsas
- [x] Casca com espessura de flexão diferente da de membrana (laje nervurada por rigidez equivalente)
- [x] Cascas: temperatura, rigidez geométrica (flambagem e P-Delta), massa consistente e ortotropia
- [x] Fatoração em perfil (skyline) com renumeração de Cuthill-McKee
- [x] Armazenamento esparso da montagem e da redução
- [x] Autovalores para modelos grandes (iteração de subespaços)
- [x] Benchmarks Hibbeler caps. 15 e 16 (15.1 a 15.5, 16.1 e 16.2: todos os exemplos dos dois capítulos)
- [x] Combinações de casos e envoltórias (ADR 0010)
- [x] Fatores de rigidez por barra e por casca (ADR 0010)
- [x] Massa a partir das cargas (ADR 0010)
- [x] Esforço resultante num corte de cascas e barras (ADR 0010)
- [x] Restrições gerais: igualdade de graus de liberdade e corpo rígido (ADR 0010)
- [x] Ligações não lineares (folga, gancho, mola por pontos e p-y, amortecedor, elastoplástica, pêndulo com atrito), estática não linear e histórico no tempo não linear (ADR 0011)
- [x] Elementos sólidos: hexaedro de 8 nós com modos incompatíveis, tetraedros de 4 e de 10 nós, malha de blocos, cargas de face, massa e tensões (ADR 0011)
- [x] Solver iterativo (gradientes conjugados precondicionados) como opção da análise linear (ADR 0011)
- [x] Cabo com catenária elástica na análise de grandes deslocamentos (ADR 0011)
- [x] Fluência e retração pelo módulo efetivo ajustado pela idade (ADR 0011)
- [x] Superfícies de influência em tabuleiro de cascas (ADR 0011)
- [x] Seções de fibras (aço bilinear, concreto parábola-retângulo) e plasticidade distribuída em pórticos planos (ADR 0011)
- [x] Não linearidade do material em cascas: seção em camadas com von Mises, concreto com fissura rotativa e armadura distribuída (ADR 0011)
- [x] Ataque às limitações (ADR 0012): combinação como caso único para as análises não lineares; protensão em barra com excentricidade nos dois eixos e cabo por várias barras; grandes deslocamentos com cargas nas barras e cascas, temperatura, restrições (igualdade, corpo rígido e diafragma com rotação finita) e apoio inclinado; tangente rápida nas cascas corrotacionais; flambagem lateral de viga-coluna e de seção monossimétrica; base de um só sentido em 2ª ordem, vibração e flambagem; sólidos com temperatura, tensões nos nós e rigidez geométrica (flambagem e 2ª ordem); solver iterativo que acusa mecanismo; cabo vertical; histórico não linear a partir do equilíbrio estático
- [x] SAP2000 2-012, 2-015 e 2-020 com os dados reunidos pelo João em planilha
- [x] AFNOR: SSLP01 e 02, SSLS02, 03, 06 a 09 e 24, SSLV07, SDLL05, SDLS01 e 03 (manual de verificação do Robot)
- [x] Exemplos de outros programas: SP 22 de 15 pavimentos (manual do ETABS) e pilar com mola de giro (API do RFEM)
- [x] Limites menores: média dos elementos no nó, esforço de membrana interpolado na flambagem de cascas, superfície de influência com uma só fatoração, cabo de protensão no plano das cascas
- [x] Rodada dos itens práticos (ADR 0012, decisões 16 a 18): grandes deslocamentos com ligação semirrígida, rótula, gradiente de temperatura, base elástica e barras de um só sentido; comprimento de arco com temperatura e deslocamento imposto; caso de rigidez completo na vibração, no espectro, na harmônica e no histórico
- [x] Fibras com descarga (carregamento cíclico), flexão oblíqua e pórtico espacial; rótula de fibras com interação N–M nos dois eixos e encruamento (ADR 0012, decisões 19 e 20)
- [x] Fluência e retração integradas à construção em etapas, com mudança de esquema estático (ADR 0012, decisão 21)
- [x] Sólidos em grandes deslocamentos; pressão seguidora em cascas; isolador de pêndulo com atrito biaxial e normal variável; ligação com degradação de resistência (ADR 0012, decisões 22 a 25)
- [x] Resíduos e primeiro item pesado (ADR 0012, decisões 30 a 35): plasticidade de von Mises em sólidos; grandes deslocamentos com seção variável, cortante e liberação de cortante; fibras com 2ª ordem e cortante; fluência em etapas para cascas e sólidos; atrito do isolador variável com a pressão; construção em etapas com grandes deslocamentos
- [x] Fecho dos itens 9, 18 e 20 (ADR 0012, decisões 36 a 40): fibras na análise de grandes deslocamentos (grandes rotações, arco, etapas); colapso com fibras sem lentidão; cascas, sólidos, temperatura, recalque e pressão seguidora por etapa; Drucker–Prager; plasticidade dos sólidos com grandes deslocamentos
- [x] Item 3 e pontos abertos dos itens 9, 18 e 20 (ADR 0012, decisões 41 a 49): cascas em camadas com história, triângulos, modelo misto, amolecimento à tração e cortante transversal limitado (punção); sólidos plásticos e cascas em camadas junto com ligações; Drucker–Prager com encruamento e amolecimento; barras com fibras divididas pela análise; retirada gradual e fluência nas etapas com grandes deslocamentos
- [x] Rodada dos práticos e dos médios 7, 8 e 13 (ADR 0012, decisões 50 a 59): amolecimento regularizado; retração em cascas e sólidos; deslocamentos ao longo da barra (com fluência); barras divididas com cargas no vão, estações e base distribuída; trecho rígido com giro finito; peso próprio e nós novos nas etapas; armadura em direção global e triângulos fissurados; tangente completa do isolador; fluência com fissuração nas fibras; punção pela NBR 6118
- [x] Hexaedro com modos incompatíveis em grandes deslocamentos; pressão em face de sólido; atrito do isolador variável com a velocidade; degradação de rigidez e carregamento cíclico estático nas ligações (ADR 0012, decisões 26 a 29)
- [x] Catálogo de seções e materiais (`Reacao.Catalogs`): seções paramétricas, 5.258 perfis cadastrados só por formato e cotas (Gerdau, ArcelorMittal, Isoeste, Meincol, Aço Cearense e as séries das NBR 6355, 15980, 5884 e 15279), aços e concretos, ponte para o núcleo; biblioteca em três níveis, fabricação, formato e série (ADR 0013 e 0014, `docs/catalogos.md`)
- [x] Cargas que citam nó, barra, casca ou sólido de outro modelo são recusadas (comparação pelo objeto, não pelo número; issue #4)

### Catálogo — pendências para as próximas versões

- [x] Trilho: inclinação lateral do boleto (1:16 no TR50, 1:40 no TR57 e TR68; o TR45 traz só duas larguras, fica vertical), raio secundário do coroamento (TR57 e TR68) e torção pela seção real (função de Prandtl, `SaintVenantTorsion`). Fica de fora o raio secundário da alma (R 76,2 no TR57, R 203,2 no TR68): erro de até 2,5 % nas propriedades contra as tabelas da NBR 7590
- [x] Conferir as séries CE, CVE e VE contra o texto da NBR 15279: as 41 linhas conferem com as Tabelas B.1 a B.3 (20/12/2026); chapas corrigidas para 4,75 e 6,35 mm, como na norma
- [x] Raios de laminação de fábrica para cantoneiras métricas e U e I padrão americano: ficam os equivalentes, calibrados pela massa (decisão do João em 22/12/2026: os fabricantes não publicam os raios, que são calculados) e J com a contribuição das concordâncias. Em 08/12: os catálogos da pasta não trazem os raios (pedido ao João); o J com concordâncias já vale nos I de mesas paralelas (El Darwish e Johnston). Para mesas inclinadas, U e cantoneiras não há fórmula publicada à mão: a do I aplicada ao IPN fica 10 % abaixo e ao UPN 20 % a 30 % acima das tabelas europeias, e a função de Prandtl por diferenças finitas não é precisa em parede fina (pede elementos finitos com malha ajustada ao contorno)
- [ ] Séries para os formatos já prontos e sem dados: Z simples, cantoneira enrijecida e cartola de almas inclinadas (faltam tabelas de fabricante brasileiro). Em 08/12 a pasta só tem tabelas da biblioteca do CYPE de origem argentina (Z, prontuário IAS) ou genéricas (ômega com enrijecedor, cantoneira dobrada de abas desiguais): pedido ao João pelo consolidador
- [x] Perfis T laminados: série Gerdau com as bitolas da NBR 15980:2011, Tabela A.6, conferida contra a tabela da Gerdau (A, Ix e centroide). Cantoneiras de abas desiguais: a NBR 15980 só padroniza abas iguais (Tabela A.1) e nenhum catálogo brasileiro da pasta traz abas desiguais laminadas; fica a série europeia (EN 10056-1) que já está no catálogo
- [x] Perfis soldados fora das tabelas da NBR 5884:2013: séries PS (item 5.1.4) e PSM (item 5.2.2) como seções paramétricas do grupo Soldado (`PS d x bf x tw x tf`, `PSM d x bfs x tfs x bfi x tfi x tw`, em mm). A designação da norma (série, altura e massa, seção 6) não volta às cotas; o catálogo usa as cotas
- [x] 4.6a, cantoneiras de abas desiguais: nenhum fabricante brasileiro publica a série laminada e a NBR 15980 só padroniza abas iguais. Por decisão do João (19/12), além da europeia (EN 10056-1) entra a americana: 76 bitolas da AISC (`aisc-cantoneiras.json`, origem "EUA"), conferidas contra a Tabela 1-7 do Manual da AISC, 16ª ed.
- [x] Seções de concreto paramétricas (retangular, circular, T, L e I) na biblioteca, no grupo Concreto, montadas pelas cotas, com designação que volta às cotas (ADR 0060; 18 casos de teste novos). Pedido da interface para a nova escolha de seção
- [x] Seções de concreto vazadas: caixão retangular e tubo circular, parede única (ADR 0060, acréscimo de 04/12)
- [x] Aço de armadura CA-25, CA-50 e CA-60 (NBR 7480) com fyk, Es e diâmetros nominais de barras e fios, para a C1
- [x] Seções de concreto com mísula: `ConcreteSections.Interpolate` dá a seção em qualquer ponto entre duas seções do mesmo formato, para `Member.SectionStations` (ADR 00192). O formato do arquivo é com Normas e a tela com a Interface
- [x] Seções de concreto: caixão celular ou de paredes diferentes (`CellularBoxSection`, formato `concreto-caixao`, designação `Caixão 300x180 lajes 25 20 almas 30 células 2`): lajes superior e inferior e almas com espessuras próprias, n células iguais; torção por Bredt de várias células na linha média
- [x] 4.6b: seções de concreto por cota nas mísulas. `ConcreteSections.HaunchStations` dá, pela seção do vão, o comprimento e a altura a mais de cada mísula, as seções e posições para `Member.Section`, `SectionStations` e `SectionAtEnd` (ADR 00192), com pontos dentro da mísula porque a inércia não varia linearmente com a altura. A tela é o 4.6c, da Interface (o caixão celular segue na linha própria)
- [x] `CoreAdapters.ToCoreMaterial` preenche o tipo do material (ADR 0049, decisão 1): aço → `Steel`, concreto → `CastInPlaceConcrete` ou, com `precast: true`, `PrecastConcrete`
- [x] `CoreAdapters.ToCoreSection` preenche `Section.Bounds` (ADR 0050, formato 7) a partir do centroide: em pé, x da seção no y local e y no z local; deitado, giro de 90° (x da seção no z local, y no −y local). Pedido da janela Tipo de barra (ADR 0030)
- [x] Seção composta (`CompositeSection`): perfil-base + disposição + ligação + dados adicionais, para todas as linhas da tabela "Disposições por família de perfil" do consolidador; propriedades pelo contorno montado, J e Cw pela ligação (caixão fechado por Bredt, demais pela soma das peças), peça isolada e lista de disposições por formato. Testes contra AISC (Exemplos D.6 e E.5) e Maia (UFMG, Tabela 4.1)
- [x] Seção composta completa: linha média ramificada e de várias células (`ThinWalledGraph`) para as peças que trabalham juntas; perfis diferentes na mesma seção; I monossimétrico; U de capa, mísula, alveolares, laje homogeneizada, T duplo, cantoneiras pelos vértices e em caixa formadas a frio; madeira (seções paramétricas e peças compostas)
- [x] Áreas de cisalhamento (`ShearAreas.Of`, pela energia da tensão de cisalhamento: fluxo na linha média nos perfis de parede fina, faixas de Jourawski no contorno nas maciças e compostas); `ToCoreSection(..., shearDeformation: true)` as leva à seção do núcleo (padrão desligado, para não mudar resultados: ligar por padrão é decisão do consolidador)
- [x] Tela de cadastro de perfil do usuário (v0.2, ADR 0022)
- [x] 4.5d, issue #140: ligação soldada descontínua (`CompositeConnection.IntermittentWeld`) em todas as disposições que já ofereciam solda contínua e peças separadas, com os dados do cordão em `CompositeData` (comprimento do trecho, espaçamento centro a centro e perna do filete). As peças trabalham separadas na torção e no empenamento (`CompositeSection.ActsTogether`); a janela de seção mostra os campos só com essa ligação
- [x] 5.3a: quantitativos (`Reacao.Catalogs.Quantities`): por seção e material, número de barras, comprimento, volume (e volume de concreto), peso, massa e área de pintura pelo perímetro externo do contorno do catálogo; barras de seção variável integradas entre as seções. A tabela e o CSV são o 5.3b, da Interface
- [x] 4.6d, alumínio: 530 perfis da Aluminum Association (cantoneiras, I, U e tubos; `aluminio-aa.json`, origem "EUA"), conferidos contra a tabela; massa linear com 2700 kg/m³. Ligas e verificação do alumínio ficam em aberto
- [x] 4.6d, madeira: classes D20 a D60 das folhosas da NBR 7190-1:2022 (`TimberClasses`, fc0k, fv0k, E0,med e densidade a 12 %) e `ToCoreMaterial` com G informado pelo usuário. As coníferas esperam a norma na pasta
- [x] Verificação de barras de madeira pela NBR 7190-1:2022 (`TimberMemberDesigner`, ADR 0202): k_mod pelo critério (`timber.loadClass`, `timber.moistureClass`, `timber.glued`), tração, compressão, esbeltez, flexão simples e oblíqua, flexotração, flexocompressão, estabilidade (k_c), cisalhamento e estabilidade lateral da viga retangular; seções maciças retangulares e circulares. Falta ligar na tela da verificação (Interface)
- [x] 6.4a, Z simples: série Comiaço (24 perfis, `comiaco.json`, origem Brasil), com h e b da tabela do fabricante e ri = t. Cantoneira enrijecida e cartola de almas inclinadas seguem sem tabela brasileira
- [x] Desenho das seções de concreto em perfil real: retangular, circular, T, L, I, vazadas, caixão celular e as estações da mísula por cota já saem do contorno do catálogo (`ConcreteSections.TryParse` em `FindAll`); teste `ConcreteOutlineTests` e limitação "Desenho em perfil real" encerrada
- [x] Perfis do usuário com material: campos `material` (aço, alumínio, madeira, concreto) e `classe` (D20 a D60) da família, `CatalogProfile.Material` e `TimberClass`, massa linear pela densidade do material. A janela de cadastro oferece o material e a classe da madeira (Interface A)
- [x] Componentes de laje (ADR 0132): `Data/lajes.json` e `SlabCatalog` (treliças TB ArcelorMittal e TR Gerdau, cubetas Atex, alveolares TATU e BPM, steel deck MBP e Metform; vigotas e enchimentos pelo usuário) e `CapacityTable` para as tabelas vão × sobrecarga ou momento do fabricante. Faltam as tabelas de geometria do steel deck e das cubetas
- [x] Componentes de laje, parte 2: 18 cubetas Atex com entre-eixo, nervura e vazio por altura (consumo de concreto para qualquer capa) e steel deck SD 73/850 com a geometria da nervura e as massas
- [x] Steel deck MF-50 e MF-75 com as propriedades da chapa do catálogo da Metform (área, inércia, módulo efetivo e centro de gravidade por espessura)
- [x] Propriedades nos eixos principais para cantoneira e T fletidos (pedido para a fachada de Normas): fibras extremas, `W1`, `W2` e o coeficiente de monossimetria `BetaW` (AISC 360-22, comentário de F10), pelo contorno real
- [x] Documentos do João em 22/12: classes coníferas C14 a C50 (NBR 7190-1:2022, Tabela 3), 42 enchimentos genéricos (lajota e EPS) e conferência das treliças TR pelo Gibi de Lajes Treliçadas da Gerdau, SD 73/850 como genérica; steel deck MBP pelo site (SD-50 com propriedades físicas, SD-67/900 com a geometria). Cantoneira enrijecida e cartola inclinada seguem sem tabela brasileira
- [x] 5.3a, ligações: `ConnectionQuantities` soma as ligações gravadas no modelo (chapas e enrijecedores por espessura e aço com massa, parafusos e chumbadores por diâmetro e classe, solda por perna com volume e massa) e lista as que não se leem
- [x] Conferência geral do catálogo antes da v1.0: propriedades recalculadas pela geometria contra todas as tabelas do repositório e a base inteira de cantoneiras da AISC; nenhum erro de transcrição; desvios sistemáticos explicados em catalogos.md e limitacoes.md
