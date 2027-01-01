# Diagnósticos: códigos, argumentos e elementos

Toda mensagem do motor ao usuário (aviso do verificador do modelo, observação de uma análise ou erro) tem um
diagnóstico (`Reacao.Core.Diagnostics.Diagnostic`):

- `Code`: código estável, que escolhe a frase de cada idioma. Um código não muda de sentido; texto novo ganha
  código novo.
- `Arguments`: os valores que entram na frase, por nome (os marcadores `{nome}` das tabelas). Inteiros, números
  reais (`double`, sem unidade: as unidades são as do modelo), textos ou listas de inteiros.
- `Entities`: os elementos a apontar, por tipo (`Node`, `Member`, `Shell`, `Solid`, `Support`, `Link`) e número.
- `Message`: o texto em português de sempre, que vale como reserva quando o código ainda não tem tradução.

Onde aparece:

| Origem | Como chegar ao diagnóstico |
|---|---|
| Verificação do modelo | `ModelIssue.Diagnostic` (o `ModelIssue.Code` continua a ser a categoria, ver o fim deste arquivo) |
| Observações das análises | `AnalysisResult.Diagnostics`, `CombinedResult.Diagnostics`, `ModalResult.Diagnostics`, `BucklingResult.Diagnostics` (na mesma ordem de `Notes`, que traz os textos) |
| Exceções | `exceção.GetDiagnostic()` (extensão em `DiagnosticExceptions`); `InvalidModelException.Diagnostic` e `MechanismException.Diagnostic` também como propriedade |

A exceção continua do mesmo tipo e com o mesmo texto; o diagnóstico vai em `Exception.Data`. Exceção sem código
próprio devolve um código genérico pelo tipo (tabela "Genéricos").

Os diagnósticos da ponte com o OpenSees têm tabela própria, em [opensees/diagnosticos.md](opensees/diagnosticos.md).

Esta tabela é a fonte do dicionário PT-BR/EN-US da interface. O teste `DiagnosticTests.Codigos_documentados`
confere que todo código usado no núcleo e no solver está aqui e que todo código daqui é usado.

## Genéricos

| Código | Argumentos | Elementos | PT-BR | EN-US |
|---|---|---|---|---|
| `ERRO_ARGUMENTO` | — | — | (texto da exceção) | (exception text) |
| `ERRO_NAO_SUPORTADO` | — | — | (texto da exceção) | (exception text) |
| `ERRO_CALCULO` | — | — | (texto da exceção) | (exception text) |
| `ERRO` | — | — | (texto da exceção) | (exception text) |
| `NOTA` | — | — | (texto da observação) | (note text) |
| `MODELO_INVALIDO` | `erros` | todos os dos erros | O modelo tem {erros} erro(s). | The model has {erros} error(s). |
| `MECANISMO` | `grau` | Node | Mecanismo detectado: o nó não tem rigidez em {grau}. Verifique apoios, rótulas e ligações. | Mechanism detected: the node has no stiffness in {grau}. Check supports, releases and connections. |

`grau` é `Ux`, `Uy`, `Uz`, `Rx`, `Ry` ou `Rz`.

## Verificação do modelo

| Código | Categoria | Argumentos | Elementos | PT-BR | EN-US |
|---|---|---|---|---|---|
| `MODELO_VAZIO` | `MODELO_VAZIO` | — | — | O modelo não tem barras, cascas nem sólidos. | The model has no members, shells or solids. |
| `SEM_APOIOS` | `SEM_APOIOS` | — | — | O modelo não tem apoios. | The model has no supports. |
| `PARTE_SEM_APOIO` | `PARTE_SEM_APOIO` | `barras` | Member (até 20) | As barras não chegam a nenhum apoio: essa parte fica solta e o cálculo vai acusar mecanismo. | The members do not reach any support: this part is loose and the analysis will report a mechanism. |
| `CASO_FORA_DAS_COMBINACOES` | `CASO_FORA_DAS_COMBINACOES` | `caso` | — | O caso tem cargas, mas não entra em nenhuma combinação: fica fora das verificações. | The load case has loads but is in no combination: it is left out of the design checks. |
| `NO_COORDENADA_INVALIDA` | `NO_INVALIDO` | — | Node | O nó tem coordenada que não é um número finito ou é maior que 10 000 000 m. | The node has a coordinate that is not a finite number or exceeds 10,000,000 m. |
| `NO_FORA_DO_PLANO` | `FORA_DO_PLANO` | — | Node | O nó está fora do plano XZ (Y ≠ 0) num modelo plano. | The node is off the XZ plane (Y ≠ 0) in a plane model. |
| `NOS_COINCIDENTES` | `NOS_COINCIDENTES` | — | Node, Node | Os nós estão na mesma posição. | The nodes are at the same position. |
| `NO_SOLTO` | `NO_SOLTO` | — | Node | O nó não está ligado a nenhuma barra nem casca. | The node is not connected to any member or shell. |
| `BARRAS_SOBREPOSTAS` | `BARRAS_SOBREPOSTAS` | — | Node, Node | Há mais de uma barra entre os nós. | There is more than one member between the nodes. |
| `NO_SOBRE_BARRA` | `BARRAS_SOBREPOSTAS` | — | Node, Member | O nó está sobre a barra, mas a barra não passa por ele: os dois não se ligam no cálculo. | The node lies on the member, but the member does not pass through it: they are not connected in the analysis. |
| `BARRAS_COMPOSTAS_POUCO_DIVIDIDAS` | `BARRAS_COMPOSTAS_POUCO_DIVIDIDAS` | `trechos` | Member (até 20) | As barras trabalham coladas, em eixos diferentes, com {trechos} trecho(s) no vão: a flecha sai exagerada e o esforço normal, baixo. Divida o vão em pelo menos 8 trechos, com nós comuns a todas elas. | The members act together on different axes with {trechos} piece(s) in the span: the deflection comes out too large and the axial force too small. Divide the span into at least 8 pieces with nodes shared by all of them. |
| `CASCA_EM_MODELO_PLANO` | `CASCA_INVALIDA` | — | Shell | A casca está num modelo plano: cascas só entram no modelo espacial. | The shell is in a plane model: shells are only allowed in the space model. |
| `CASCA_ESPESSURA` | `CASCA_INVALIDA` | — | Shell | A casca precisa de espessura positiva. | The shell needs a positive thickness. |
| `CASCA_ESPESSURA_E_G` | `CASCA_INVALIDA` | — | Shell | A casca precisa de espessura, E e G positivos. | The shell needs positive thickness, E and G. |
| `CASCA_POISSON_INVALIDO` | `CASCA_INVALIDA` | `nu` | Shell | A casca tem E e G incompatíveis com material isotrópico (−1 < ν < 0,5; ν = {nu}). | The shell has E and G incompatible with an isotropic material (−1 < ν < 0.5; ν = {nu}). |
| `CASCA_ORTOTROPIA_INVALIDA` | `CASCA_INVALIDA` | — | Shell | A casca tem material ortotrópico inválido (módulos positivos, ν12²·E2/E1 < 1). | The shell has an invalid orthotropic material (positive moduli, ν12²·E2/E1 < 1). |
| `CASCA_FATOR_DE_RIGIDEZ` | `CASCA_INVALIDA` | — | Shell | A casca tem fator de rigidez nulo ou negativo. | The shell has a zero or negative stiffness modifier. |
| `CASCA_ESPESSURA_DE_FLEXAO` | `CASCA_INVALIDA` | — | Shell | A casca tem espessura de flexão nula ou negativa. | The shell has a zero or negative bending thickness. |
| `CASCA_DIRECAO_DO_MATERIAL` | `CASCA_INVALIDA` | — | Shell | A direção do material da casca é nula ou normal ao elemento. | The shell material direction is null or normal to the element. |
| `CASCA_DEGENERADA` | `CASCA_INVALIDA` | — | Shell | A casca precisa de nós diferentes e área positiva. | The shell needs distinct nodes and a positive area. |
| `CASCA_JACOBIANO` | `CASCA_INVALIDA` | `jacobiano` | Shell | A casca tem canto reentrante, degenerado ou invertido (jacobiano mínimo {jacobiano} do médio). Corrija a ordem dos nós ou divida o elemento. | The shell has a reentrant, degenerate or inverted corner (minimum Jacobian {jacobiano} of the mean). Fix the node order or split the element. |
| `CASCA_EMPENADA` | `CASCA_EMPENADA` | `empenamento` | Shell | A casca não é plana (os nós saem {empenamento} do plano médio): o resultado perde precisão. Divida em elementos menores. | The shell is warped (nodes {empenamento} off the mean plane): results lose accuracy. Split into smaller elements. |
| `SOLIDO_EM_MODELO_PLANO` | `SOLIDO_INVALIDO` | — | Solid | O sólido está num modelo plano: sólidos só entram no modelo espacial. | The solid is in a plane model: solids are only allowed in the space model. |
| `SOLIDO_MATERIAL_INVALIDO` | `SOLIDO_INVALIDO` | — | Solid | O sólido precisa de E e G positivos e compatíveis com material isotrópico (−1 < ν < 0,5). | The solid needs positive E and G compatible with an isotropic material (−1 < ν < 0.5). |
| `SOLIDO_DEGENERADO` | `SOLIDO_INVALIDO` | — | Solid | O sólido tem nós repetidos ou volume negativo (confira a ordem dos nós). | The solid has repeated nodes or negative volume (check the node order). |
| `SOLIDO_JACOBIANO` | `SOLIDO_INVALIDO` | `jacobiano` | Solid | O sólido tem jacobiano nulo ou negativo num nó ou ponto de integração (mínimo {jacobiano} do ideal). | The solid has a zero or negative Jacobian at a node or integration point (minimum {jacobiano} of the ideal). |
| `RESTRICAO_POUCOS_NOS` | `RESTRICAO_INVALIDA` | `tipo`, `nome` | — | A restrição "{nome}" ({tipo}) precisa de pelo menos dois nós diferentes. | Constraint "{nome}" ({tipo}) needs at least two distinct nodes. |
| `RESTRICAO_DEPENDENCIA_DUPLA` | `RESTRICAO_INVALIDA` | `tipo`, `nome` | Node | O nó depende de mais de um nó no mesmo grau de liberdade (restrição "{nome}"). | The node depends on more than one node in the same degree of freedom (constraint "{nome}"). |
| `RESTRICAO_DEPENDENTE_APOIADO` | `RESTRICAO_INVALIDA` | `tipo`, `nome` | Node | O nó dependente (restrição "{nome}") tem apoio ou mola no grau de liberdade que a restrição governa: apoie o primeiro nó da restrição. | The dependent node (constraint "{nome}") has a support or spring in a constrained degree of freedom: support the first node instead. |
| `RESTRICAO_DIAFRAGMA_E_OUTRA` | `RESTRICAO_INVALIDA` | — | Node | O nó está num diafragma e em outra restrição nos mesmos graus de liberdade. | The node is in a diaphragm and in another constraint for the same degrees of freedom. |
| `RESTRICAO_ENCADEADA` | `RESTRICAO_INVALIDA` | — | Node | O nó é o primeiro de uma restrição e depende de outra: restrições encadeadas não são aceitas. | The node is the first node of a constraint and depends on another one: chained constraints are not allowed. |
| `GRUPO_DE_ESTACAS_INVALIDO` | `GRUPO_DE_ESTACAS_INVALIDO` | `grupo`, `motivo` | — | Grupo de estacas {grupo}: {motivo} | Pile group {grupo}: {motivo} |
| `ESTACAS_SEM_GRUPO` | `ESTACAS_SEM_GRUPO` | `quantidade` | — | {quantidade} apoios com mola vertical sob laje ou casca são calculados como molas independentes. Se forem estacas, o efeito de grupo não está considerado, e a estaca mais carregada pode sair menor do que é: crie um grupo de estacas com esses apoios. | {quantidade} supports with vertical springs under a slab or shell are analysed as independent springs. If they are piles, the group effect is not considered, and the most loaded pile may come out lower than it is: create a pile group with these supports. |
| `DIAFRAGMA_POUCOS_NOS` | `DIAFRAGMA_INVALIDO` | `nome` | — | O diafragma "{nome}" precisa de pelo menos dois nós. | Diaphragm "{nome}" needs at least two nodes. |
| `DIAFRAGMA_NO_REPETIDO` | `DIAFRAGMA_INVALIDO` | `nome` | Node | O nó está em mais de um diafragma (ou repetido no diafragma "{nome}"). | The node is in more than one diaphragm (or repeated in diaphragm "{nome}"). |
| `DIAFRAGMA_FORA_DA_COTA` | `DIAFRAGMA_INVALIDO` | `nome` | Node | O nó não está na cota do diafragma "{nome}". | The node is not at the elevation of diaphragm "{nome}". |
| `DIAFRAGMA_APOIO_INCLINADO` | `DIAFRAGMA_INVALIDO` | `nome` | Node | O nó do diafragma "{nome}" tem apoio inclinado. | The node of diaphragm "{nome}" has an inclined support. |
| `DIAFRAGMA_APOIO_NO_PLANO` | `DIAFRAGMA_INVALIDO` | `nome` | Node | O nó do diafragma "{nome}" tem apoio em Ux, Uy ou Rz; só o nó de referência pode ter. | The node of diaphragm "{nome}" has a support in Ux, Uy or Rz; only the reference node may. |
| `BARRA_COMPRIMENTO_NULO` | `BARRA_COMPRIMENTO_NULO` | — | Member | A barra tem comprimento nulo. | The member has zero length. |
| `BARRA_AREA_OU_E` | `PROPRIEDADE_INVALIDA` | — | Member | A barra precisa de área e módulo de elasticidade positivos. | The member needs positive area and modulus of elasticity. |
| `BARRA_LIGACAO_INVALIDA` | `LIGACAO_INVALIDA` | — | Member | A barra tem rigidez de ligação negativa ou indefinida. | The member has a negative or undefined connection stiffness. |
| `BARRA_FATOR_DE_RIGIDEZ` | `PROPRIEDADE_INVALIDA` | — | Member | A barra tem fator de rigidez nulo ou negativo. | The member has a zero or negative stiffness modifier. |
| `BARRA_VARIAVEL_AREA` | `PROPRIEDADE_INVALIDA` | — | Member | A barra de seção variável precisa de área positiva em todas as seções. | The tapered member needs a positive area at every section. |
| `BARRA_VARIAVEL_POSICAO` | `PROPRIEDADE_INVALIDA` | — | Member | As seções intermediárias da barra precisam estar em ordem, em posições diferentes, dentro da barra. | The intermediate sections of the member must be in order, at distinct positions, inside the member. |
| `BARRA_VARIAVEL_COM_BASE` | `COMBINACAO_NAO_SUPORTADA` | — | Member | A barra combina seção variável com base elástica, o que ainda não é suportado. Divida a barra em trechos prismáticos. | The member combines a tapered section with an elastic foundation, not yet supported. Split it into prismatic segments. |
| `BARRA_BASE_NEGATIVA` | `PROPRIEDADE_INVALIDA` | — | Member | A barra tem rigidez de base elástica negativa. | The member has a negative elastic foundation stiffness. |
| `BARRA_GIRO_EM_MODELO_PLANO` | `FORA_DO_PLANO` | — | Member | A barra tem giro de seção, que não cabe num modelo plano. | The member has a section rotation, not allowed in a plane model. |
| `BARRA_TRECHO_RIGIDO_FORA_DO_PLANO` | `FORA_DO_PLANO` | — | Member | A barra tem trecho rígido fora do plano XZ num modelo plano. | The member has a rigid offset off the XZ plane in a plane model. |
| `BARRA_LIBERACAO_NAS_DUAS_PONTAS` | `LIBERACAO_NAS_DUAS_PONTAS` | `esforco` | Member | A barra tem {esforco} liberado nas duas extremidades e ficaria solta nessa direção. Libere em uma só. | The member has {esforco} released at both ends and would be loose in that direction. Release it at one end only. |
| `BARRA_LIBERACOES_INSTAVEIS` | `LIBERACOES_INSTAVEIS` | — | Member | A barra tem a flexão liberada nas duas extremidades e o cortante liberado numa delas, no mesmo plano: giraria solta. | The member has bending released at both ends and shear released at one, in the same plane: it would spin freely. |
| `BARRA_MECANISMO_INTERNO` | `LIBERACOES_INSTAVEIS` | — | Member | As liberações da barra deixam a própria barra solta (mecanismo interno). Reveja as ligações das extremidades. | The member releases leave the member itself loose (internal mechanism). Review the end connections. |
| `BARRA_SEM_IY` | `PROPRIEDADE_INVALIDA` | — | Member | A barra de pórtico precisa de momento de inércia Iy positivo. | The frame member needs a positive moment of inertia Iy. |
| `BARRA_SEM_IZ` | `PROPRIEDADE_INVALIDA` | — | Member | A barra de pórtico precisa de momento de inércia Iz positivo. | The frame member needs a positive moment of inertia Iz. |
| `BARRA_VARIAVEL_SEM_IZ` | `PROPRIEDADE_INVALIDA` | — | Member | A barra de pórtico precisa de momento de inércia Iz positivo em todas as seções. | The frame member needs a positive moment of inertia Iz at every section. |
| `BARRA_SEM_J_OU_G` | `PROPRIEDADE_INVALIDA` | — | Member | A barra de pórtico precisa de constante de torção J e módulo transversal G positivos. | The frame member needs positive torsion constant J and shear modulus G. |
| `BARRA_SEM_CW` | `PROPRIEDADE_INVALIDA` | — | Member | A barra declara empenamento impedido, mas a seção não tem constante de empenamento Cw. | The member declares restrained warping, but the section has no warping constant Cw. |
| `BARRA_AREA_DE_CISALHAMENTO_NEGATIVA` | `PROPRIEDADE_INVALIDA` | — | Member | A barra tem área de cisalhamento negativa. | The member has a negative shear area. |
| `BARRA_TIMOSHENKO_SEM_G` | `PROPRIEDADE_INVALIDA` | — | Member | A barra usa área de cisalhamento (viga de Timoshenko) e precisa do módulo transversal G. | The member uses a shear area (Timoshenko beam) and needs the shear modulus G. |
| `APOIO_EIXOS_INVALIDOS` | `EIXOS_DE_APOIO_INVALIDOS` | — | Node, Support | Os eixos do apoio precisam formar uma matriz 3×3 ortonormal. | The support axes must form an orthonormal 3×3 matrix. |
| `MOLA_EM_GRAU_FIXO` | `MOLA_EM_GRAU_FIXO` | `graus` | Node, Support | O apoio tem mola num grau que também está fixo: o grau fixo vale e a mola não entra no cálculo (aviso). | The support has a spring on a direction that is also fixed: the fixity governs and the spring is not used (warning). |
| `APOIO_INCLINADO_FORA_DO_PLANO` | `FORA_DO_PLANO` | — | Node, Support | No modelo plano, o apoio inclinado precisa manter o eixo y' igual ao Y global. | In a plane model, the inclined support must keep its y' axis equal to the global Y. |
| `CARGA_FORA_DO_MODELO` | `CARGA_FORA_DO_MODELO` | `caso`, `carga`, `numero` | Node, Member, Shell ou Solid | Caso "{caso}": {carga} cita o elemento {numero}, que não pertence a este modelo. | Load case "{caso}": {carga} refers to element {numero}, which is not in this model. |
| `CARGA_PESO_PROPRIO_NAO_FINITO` | `CARGA_NAO_FINITA` | `caso` | — | Caso "{caso}": o fator do peso próprio não é um número finito. | Load case "{caso}": the self-weight factor is not a finite number. |
| `CARGA_NAO_FINITA` | `CARGA_NAO_FINITA` | `caso`, `carga`, `indice`, `propriedade` | — | Caso "{caso}": {carga} nº {indice} tem {propriedade} que não é um número finito. | Load case "{caso}": {carga} no. {indice} has {propriedade} that is not a finite number. |
| `CARGA_FORA_DO_PLANO` | `CARGA_FORA_DO_PLANO` | `grau` | Node | Há carga com componente fora do plano XZ ({grau}) num modelo plano. Use o modelo espacial. | There is a load component off the XZ plane ({grau}) in a plane model. Use the space model. |

Valores de argumentos que são palavras:

- `esforco`: `N` (normal), `Vy`, `Vz` (cortantes), `T` (torção).
- `tipo`: `igualdade` ou `corpo_rigido`.
- `carga` (texto em português, nome do tipo de carga): `carga nodal`, `recalque`, `carga uniforme`,
  `carga distribuída`, `carga concentrada`, `momento concentrado`, `momento distribuído`, `temperatura`,
  `variação de comprimento`, `pressão`, `força concentrada`, `carga no lado`, `carga de face`,
  `temperatura em barra`, `pressão em casca`, `temperatura em casca`, `força concentrada em casca`,
  `carga no lado da casca`, `temperatura em sólido`, `pressão em sólido`.
- `propriedade`: nome da propriedade da carga no código (por exemplo `Fx`, `Value`).

## Observações das análises

| Código | Argumentos | Elementos | PT-BR | EN-US |
|---|---|---|---|---|
| `ANALISE_NAO_LINEAR` | — | — | Análise não linear (barras de um só sentido ou base elástica que descola): os resultados deste caso não podem ser somados aos de outros casos. | Nonlinear analysis (one-way members or uplifting foundation): results of this case cannot be added to other cases. |
| `PDELTA_NAO_SOMAVEL` | `iteracoes` | — | Análise de 2ª ordem (P-Delta), {iteracoes} iteração(ões): os resultados deste caso não podem ser somados aos de outros casos. | Second-order (P-Delta) analysis, {iteracoes} iteration(s): results of this case cannot be added to other cases. |
| `PDELTA_TIRANTES_MANTIDOS` | `barras`, `compressao` | Member | Barras só de tração que estavam frouxas e ficaram ligadas na 2ª ordem, porque sem elas a compressão tirava a rigidez de um nó (na flambagem uma delas estica). Maior compressão nelas: {compressao} kN. O travamento que elas dão vale só se existirem na obra, ligadas e sem folga: confira. | Tension-only members that were slack and were kept active in the second-order analysis, because without them compression removed the stiffness of a node (one of them stretches in the buckled shape). Largest compression in them: {compressao} kN. The restraint they give holds only if they exist on site, connected and without slack: check. |
| `BARRAS_DESLIGADAS` | `barras` | Member (cada uma) | Barras desligadas por não resistirem ao esforço: {barras}. | Members switched off for not resisting the force: {barras}. |
| `BARRAS_UM_SENTIDO_NEUTRAS` | `barras` | Member (cada uma) | Barras de um só sentido praticamente sem esforço, que ficaram ligadas com um esforço contrário muito pequeno porque o estado delas oscilava: {barras}. | One-way members with practically no force, kept active with a very small force in the opposite direction because their state kept alternating: {barras}. |
| `PARES_COM_MEIA_RIGIDEZ` | `barras` | Member (cada uma) | Pares de contraventamento com as duas barras no sentido que não resistem: ficam ativas com metade da rigidez axial ({barras}). | Bracing pairs with both members in the sense they do not resist: they stay active with half the axial stiffness ({barras}). |
| `BARRAS_DESCOLADAS` | `barras` | Member (cada uma) | Barras com trechos descolados da base elástica: {barras}. | Members with segments lifted off the elastic foundation: {barras}. |
| `CASCAS_DESCOLADAS` | `cascas`, `total` | Shell (cada uma) | Cascas descoladas da base elástica: {cascas} de {total} elementos com base. | Shells lifted off the elastic foundation: {cascas} of {total} elements on foundation. |
| `TEMPERATURA_SEM_EFEITO_BARRA` | — | Member | A carga de temperatura na barra não tem efeito: o material não tem coeficiente de dilatação térmica. | The temperature load on the member has no effect: the material has no thermal expansion coefficient. |
| `TEMPERATURA_SEM_EFEITO_CASCA` | — | Shell | A carga de temperatura na casca não tem efeito: o material não tem coeficiente de dilatação térmica. | The temperature load on the shell has no effect: the material has no thermal expansion coefficient. |
| `RECALQUE_IGNORADO` | `grau` | Node | O deslocamento imposto em {grau} foi ignorado: esse grau de liberdade não tem apoio fixo nem mola. | The imposed displacement in {grau} was ignored: that degree of freedom has no fixed support or spring. |
| `MOMENTO_IGNORADO` | — | Node | Um momento aplicado no nó foi ignorado: nenhuma barra transmite momento a esse nó nessa direção. | A moment applied to the node was ignored: no member transmits moment to it in that direction. |
| `ROTACOES_TRAVADAS` | `quantidade` | — | {quantidade} rotação(ões) de nó sem rigidez foram travadas automaticamente. | {quantidade} node rotation(s) without stiffness were locked automatically. |
| `MASSA_ROTACAO_TRAVADA` | — | — | A inércia de rotação em nós cujas rotações foram travadas foi desprezada: nenhuma barra dá rigidez a essa rotação. | Rotary inertia at nodes whose rotations were locked was neglected: no member stiffens that rotation. |
| `GEOMETRICA_ROTACAO_TRAVADA` | — | — | A rigidez geométrica nas rotações travadas foi desprezada: nenhuma barra dá rigidez a essa rotação. | Geometric stiffness at locked rotations was neglected: no member stiffens that rotation. |
| `GRADIENTES_CONJUGADOS` | `iteracoes`, `incognitas` | — | Sistema resolvido por gradientes conjugados precondicionados em {iteracoes} iterações ({incognitas} incógnitas). | System solved by preconditioned conjugate gradients in {iteracoes} iterations ({incognitas} unknowns). |
| `MAL_CONDICIONADO` | `grau`, `algarismos` | Node | O nó perde {algarismos} algarismos em {grau}: quase mecanismo ou rigidezes muito desproporcionais ligadas a ele. | The node loses {algarismos} digits in {grau}: near-mechanism or very disproportionate stiffnesses connected to it. |
| `COMBINACAO_APROXIMADA` | `caso`, `combinacao` | — | O caso "{caso}" teve comportamento não linear: a superposição na combinação "{combinacao}" é só aproximada. | Load case "{caso}" behaved nonlinearly: superposition in combination "{combinacao}" is only approximate. |
| `MODAL_RIGIDEZ_DO_CASO` | `caso` | — | Rigidez com os esforços do caso "{caso}" (P-Delta). | Stiffness includes the forces of load case "{caso}" (P-Delta). |
| `MODAL_POUCOS_MODOS` | `modos` | — | O modelo só tem {modos} modo(s) com massa. | The model has only {modos} mode(s) with mass. |
| `FLAMBAGEM_SEM_MEMBRANA` | — | — | Nenhuma barra ou casca tem esforço de membrana neste caso de carga: não há flambagem a calcular. | No member or shell has membrane force in this load case: there is no buckling to compute. |
| `MODULO_TANGENTE_SEM_FY` | — | — | Barras comprimidas sem f_y no material ficaram com o módulo elástico na carga crítica inelástica. | Compressed members without f_y in the material kept the elastic modulus in the inelastic critical load. |
| `FLAMBAGEM_SEM_FATOR_POSITIVO` | — | — | Nenhum fator de flambagem positivo: os esforços deste caso não flambam a estrutura. A flambagem lateral de uma viga só aparece com a barra dividida em dois ou mais trechos. | No positive buckling factor: the forces of this case do not buckle the structure. Lateral-torsional buckling of a beam only shows with the member split into two or more segments. |
| `FLAMBAGEM_FATOR_NAO_CONFIRMADO` | — | — | Existe um fator de flambagem menor que o primeiro achado: a busca não chegou a ele neste modelo. Não use o fator desta análise; peça mais modos ou divida o modelo. | There is a buckling factor lower than the first one found: the search did not reach it in this model. Do not use the factor of this analysis; ask for more modes or split the model. |
| `FLAMBAGEM_FATOR_NAO_SIMETRICO` | `modo`, `assimetria`, `simetrizado`, `fator` | — | Modo {modo}: a rigidez da pressão seguidora não é simétrica ({assimetria}); fator recalculado com a matriz completa: {simetrizado} → {fator}. | Mode {modo}: the follower-pressure stiffness is not symmetric ({assimetria}); factor recomputed with the full matrix: {simetrizado} → {fator}. |
| `FLAMBAGEM_FLUTTER` | `modo`, `simetrizado` | — | Modo {modo}: com a rigidez completa não há autovalor real perto de {simetrizado}; a instabilidade é dinâmica (flutter) e o fator é só indicativo. | Mode {modo}: with the full stiffness there is no real eigenvalue near {simetrizado}; the instability is dynamic (flutter) and the factor is only indicative. |
| `HISTORICO_PASSO_GRANDE` | — | — | O passo passa de um décimo do período que domina a resposta: a integração alonga o período e pode perder o pico. | The time step exceeds a tenth of the period that governs the response: the integration lengthens the period and may miss the peak. |
| `HISTORICO_PASSO_MAIOR_QUE_REGISTRO` | — | — | O registro dado tem pontos mais juntos que o passo: os picos entre dois passos ficam de fora. | The given record has points closer than the time step: peaks between two steps are missed. |

Os avisos da verificação do modelo (gravidade `Warning`) também entram nas observações da análise estática, com o
mesmo diagnóstico.

## Erros das análises

| Código | Argumentos | Elementos | PT-BR | EN-US |
|---|---|---|---|---|
| `RIGIDEZ_NAO_POSITIVA` | — | — | A matriz de rigidez não é positiva definida. | The stiffness matrix is not positive definite. |
| `ESTRUTURA_INSTAVEL` | — | — | Estrutura instável. | Unstable structure. |
| `MATRIZ_SINGULAR` | — | — | Matriz singular. | Singular matrix. |
| `MATRIZ_NAO_POSITIVA` | — | — | A matriz tem diagonal nula ou negativa: o sistema não é positivo definido. | The matrix has a zero or negative diagonal: the system is not positive definite. |
| `ITERATIVO_NAO_CONVERGIU` | — | — | O solver iterativo não convergiu: a estrutura pode ser um mecanismo ou estar mal condicionada. | The iterative solver did not converge: the structure may be a mechanism or ill-conditioned. |
| `AUTOVALORES_NAO_CONVERGIU` | — | — | O cálculo de autovalores não convergiu. | The eigenvalue computation did not converge. |
| `SUBESPACOS_NAO_CONVERGIU` | `analise`, `incognitas`, `limite` | — | A iteração de subespaços da {analise} não convergiu e o modelo tem {incognitas} incógnitas, acima do limite da solução completa ({limite}). | Subspace iteration of the {analise} did not converge and the model has {incognitas} unknowns, above the full-solution limit ({limite}). |
| `CONJUNTO_ATIVO_OSCILANDO` | — | — | A análise com barras de um só sentido ou base que descola não convergiu: o conjunto ativo ficou oscilando. | The analysis with one-way members or uplifting foundation did not converge: the active set kept oscillating. |
| `MODAL_SEM_MASSA` | — | — | O modelo não tem massa: informe a massa específica dos materiais ou massas nos nós. | The model has no mass: set the material density or nodal masses. |
| `PDELTA_PERDA_DE_RIGIDEZ` | `iteracao`, `grau` | Node | A estrutura perdeu a rigidez na iteração {iteracao} da análise de 2ª ordem (nó, {grau}): a compressão passa da carga crítica de flambagem. | The structure lost stiffness at iteration {iteracao} of the second-order analysis (node, {grau}): compression exceeds the critical buckling load. |
| `PDELTA_PERDA_DE_RIGIDEZ_ESTADO` | `iteracao`, `grau` | Node | A estrutura perdeu a rigidez na iteração {iteracao} da análise de 2ª ordem (nó, {grau}): flambagem ou mecanismo criado por barras de um só sentido ou base que descolou. | The structure lost stiffness at iteration {iteracao} of the second-order analysis (node, {grau}): buckling or a mechanism from one-way members or uplifted foundation. |
| `PDELTA_NAO_CONVERGIU` | — | — | A análise P-Delta não convergiu. | The P-Delta analysis did not converge. |
| `GRANDES_SINGULAR` | `passo`, `passos` | — | A rigidez tangente ficou singular no passo {passo}: ponto limite ou mecanismo. Use a análise por comprimento de arco. | The tangent stiffness became singular at step {passo}: limit point or mechanism. Use the arc-length analysis. |
| `GRANDES_SOLIDO_INVERTIDO` | `passo`, `passos`, `ponto`, `detF`, `minimo` | Solid | A análise de grandes deslocamentos parou no passo {passo} de {passos}: o sólido ficou esmagado ou invertido no ponto {ponto} (det F = {detF}, menor aceito {minimo}). | The large-displacement analysis stopped at step {passo} of {passos}: the solid was crushed or inverted at point {ponto} (det F = {detF}, minimum {minimo}). |
| `GRANDES_NAO_CONVERGIU` | `passo`, `passos` | — | A análise de grandes deslocamentos não convergiu no passo {passo} de {passos}. Aumente o número de passos. | The large-displacement analysis did not converge at step {passo} of {passos}. Increase the number of steps. |
| `GRANDES_TOLERANCIA_ABAIXO_DO_ARREDONDAMENTO` | `tolerancia`, `residuo`, `sugestao` | — | A análise de grandes deslocamentos não fecha com a tolerância {tolerancia}: o resíduo parou em {residuo} da escala das forças, no arredondamento desta malha. Use tolerância de {sugestao} ou maior. | The large-displacement analysis cannot close with tolerance {tolerancia}: the residual stalled at {residuo} of the force scale, at the round-off of this mesh. Use a tolerance of {sugestao} or larger. |
| `GRANDES_EQUILIBRIO_INSTAVEL` | `passo`, `passos`, `fatorEstavel`, `fator`, `direcoes` | — | Equilíbrio instável no passo {passo}: a carga passou da crítica entre {fatorEstavel} e {fator} da carga do caso ({direcoes} direção(ões) de flambagem); o resultado não vale. Ponha uma imperfeição inicial ou use o comprimento de arco. | Unstable equilibrium at step {passo}: the load went past the critical one between {fatorEstavel} and {fator} of the case load ({direcoes} buckling direction(s)); the result is not valid. Add an initial imperfection or use the arc-length analysis. |
| `PDELTA_RIGIDEZ_UNICA` | — | — | 2ª ordem com uma rigidez geométrica só, a da combinação de referência em P-Delta: este caso se soma aos outros. | Second order with a single geometric stiffness, from the reference combination in P-Delta: this case is added to the others. |
| `PDELTA_PERTO_DA_CRITICA` | `amplificacao`, `fatorCritico` | — | A 2ª ordem multiplicou o maior deslocamento horizontal por {amplificacao}: a carga está perto da crítica (fator de flambagem ≈ {fatorCritico}); confira a flambagem. | Second order multiplied the largest horizontal displacement by {amplificacao}: the load is close to the critical one (buckling factor ≈ {fatorCritico}); check buckling. |
| `ETAPAS_GRANDES_SINGULAR` | `onde` | — | A rigidez tangente ficou singular {onde}: mecanismo ou ponto limite. | The tangent stiffness became singular {onde}: mechanism or limit point. |
| `ETAPAS_GRANDES_SOLIDO_INVERTIDO` | `onde`, `ponto`, `detF`, `minimo` | Solid | A construção em etapas com grandes deslocamentos parou {onde}: o sólido ficou esmagado ou invertido no ponto {ponto} (det F = {detF}). | Staged construction with large displacements stopped {onde}: the solid was crushed or inverted at point {ponto} (det F = {detF}). |
| `ETAPAS_GRANDES_NAO_CONVERGIU` | `onde` | — | A construção em etapas com grandes deslocamentos não convergiu {onde}. Aumente o número de passos por etapa. | Staged construction with large displacements did not converge {onde}. Increase the steps per stage. |
| `ARCO_SINGULAR` | `passo` | — | A rigidez tangente ficou singular no passo {passo} da análise por comprimento de arco. | The tangent stiffness became singular at step {passo} of the arc-length analysis. |
| `ARCO_NAO_CONVERGIU` | — | — | A análise por comprimento de arco não convergiu mesmo reduzindo o passo. | The arc-length analysis did not converge even with step reduction. |
| `ARCO_SOLIDO_INVERTIDO` | `ponto`, `detF`, `minimo` | Solid | A análise por comprimento de arco parou: o sólido ficou esmagado ou invertido no ponto {ponto} (det F = {detF}). | The arc-length analysis stopped: the solid was crushed or inverted at point {ponto} (det F = {detF}). |
| `CASCA_DEGENERADA_DEFORMADA` | — | Shell | A casca ficou degenerada na geometria deformada (nós alinhados ou sobrepostos). | The shell became degenerate in the deformed geometry (aligned or overlapping nodes). |
| `FLT_SEM_ESFORCO` | — | — | A viga não tem momento fletor My nem esforço normal neste caso de carga. | The beam has no bending moment My nor axial force in this load case. |
| `FLT_VIGA_NAO_CONTIDA` | — | — | A viga não está contida: faltam contenções ao deslocamento lateral ou à torção. | The beam is not restrained: lateral or torsional restraints are missing. |
| `FLT_SEM_FLAMBAGEM` | — | — | Este carregamento não provoca flambagem lateral. | This loading does not cause lateral-torsional buckling. |
| `CAMADAS_VON_MISES_SEM_RAIZ` | — | — | O retorno à superfície de von Mises da camada não achou raiz: confira a resistência e o encruamento do material. | The von Mises return mapping of the layer found no root: check the material strength and hardening. |
| `CAMADAS_COLAPSO` | `fator` | — | A rigidez tangente ficou singular no fator de carga {fator}: carga de colapso. Use o controle de deslocamento. | The tangent stiffness became singular at load factor {fator}: collapse load. Use displacement control. |
| `CAMADAS_NAO_CONVERGIU` | `passo`, `passos`, `fator` | — | A análise de cascas em camadas não convergiu no passo {passo} de {passos} (fator de carga {fator}). | The layered shell analysis did not converge at step {passo} of {passos} (load factor {fator}). |
| `FIBRAS_COMPRESSAO_EXCEDIDA` | — | — | A seção não resiste a este esforço normal de compressão nesta curvatura. | The section cannot resist this compressive axial force at this curvature. |
| `FIBRAS_TRACAO_EXCEDIDA` | — | — | A seção não resiste a este esforço normal de tração nesta curvatura. | The section cannot resist this tensile axial force at this curvature. |
| `FIBRAS_FLEXIBILIDADE_SINGULAR` | — | — | Flexibilidade singular no elemento formulado em forças. | Singular flexibility in the force-based element. |
| `FIBRAS_ELEMENTO_NAO_CONVERGIU` | — | — | O elemento formulado em forças não convergiu. | The force-based element did not converge. |
| `FIBRAS_COLAPSO` | `passo` | — | A análise com fibras não convergiu no passo {passo}: carga de colapso. Use o controle de deslocamento. | The fiber analysis did not converge at step {passo}: collapse load. Use displacement control. |
| `FIBRAS_NAO_CONVERGIU` | `passo` | — | A análise com fibras não convergiu no passo {passo}, mesmo dividindo o passo. | The fiber analysis did not converge at step {passo}, even with step subdivision. |
| `HARMONICA_PIVO_NULO` | — | — | A fatoração da rigidez dinâmica achou pivô nulo: pode ser ressonância ou falha numérica. Afaste a frequência ou acrescente amortecimento. | The dynamic stiffness factorization found a zero pivot: possibly resonance or a numerical failure. Shift the frequency or add damping. |
| `HARMONICA_SINGULAR_AMORTECIDA` | — | — | A rigidez dinâmica é singular mesmo com amortecimento: a resposta é ilimitada nessa frequência. | The dynamic stiffness is singular even with damping: the response is unbounded at this frequency. |
| `HARMONICA_RESSONANCIA` | — | — | A frequência da excitação coincide com uma frequência natural e não há amortecimento (ressonância). | The excitation frequency matches a natural frequency and there is no damping (resonance). |
| `LIGACOES_MECANISMO` | `passo`, `passos`, `fator` | — | A estrutura ficou sem rigidez no passo {passo} de {passos} (fator de carga {fator}): as ligações chegaram ao patamar e formou-se um mecanismo. | The structure lost stiffness at step {passo} of {passos} (load factor {fator}): the links reached their plateau and formed a mechanism. |
| `LIGACOES_NAO_CONVERGIU` | `passo`, `passos` | — | A análise não linear com ligações não convergiu no passo {passo} de {passos}. | The nonlinear link analysis did not converge at step {passo} of {passos}. |
| `HISTORICO_CARGA_INICIAL_MECANISMO` | — | — | A estrutura não tem rigidez para a carga estática inicial do histórico (mecanismo). | The structure has no stiffness for the initial static load of the time history (mechanism). |
| `HISTORICO_CARGA_INICIAL_NAO_CONVERGIU` | — | — | O equilíbrio estático inicial do histórico não linear não convergiu. | The initial static equilibrium of the nonlinear time history did not converge. |
| `HISTORICO_MATRIZ_NAO_POSITIVA` | `instante` (só nas ligações) | — | A matriz efetiva da integração não é positiva definida (instante {instante}). | The effective integration matrix is not positive definite (time {instante}). |
| `HISTORICO_NAO_CONVERGIU` | `instante` | — | O histórico não linear não convergiu no instante {instante}. Reduza o passo de tempo. | The nonlinear time history did not converge at time {instante}. Reduce the time step. |
| `HISTORICO_SEM_MASSA_SEM_RIGIDEZ` | — | — | Os graus de liberdade sem massa não têm rigidez própria: a carga inicial neles não tem equilíbrio estático. | The massless degrees of freedom have no stiffness: the initial load on them has no static equilibrium. |
| `PUSHOVER_RECUO_IMPOSSIVEL` | — | — | A rótula que perdeu resistência não responde ao carregamento: não há como descarregar a estrutura. | The hinge that lost strength does not respond to the loading: the structure cannot be unloaded. |
| `PUSHOVER_CARGA_CONSTANTE_PLASTIFICA` | — | Member | A carga constante já leva a rótula além do escoamento: a análise de rótulas aceita só carga constante elástica. Use a análise com fibras. | The constant load already takes the hinge beyond yield: the hinge analysis accepts only an elastic constant load. Use the fiber analysis. |
| `FISSURA_GMRES_NAO_CONVERGIU` | — | — | GMRES não convergiu na tangente da fissura distribuída. | GMRES did not converge on the smeared-crack tangent. |
| `PLASTICIDADE_COLAPSO` | `fator` | — | A estrutura ficou sem rigidez no fator de carga {fator}: a plastificação chegou à carga de colapso. | The structure lost stiffness at load factor {fator}: plasticity reached the collapse load. |
| `PLASTICIDADE_NAO_CONVERGIU` | `fator` | — | A análise elastoplástica de sólidos não convergiu no fator de carga {fator}. Aumente o número de passos. | The elastoplastic solid analysis did not converge at load factor {fator}. Increase the number of steps. |
| `COMBINACAO_CASO_AUSENTE` | `combinacao`, `caso` | — | A combinação "{combinacao}" usa o caso "{caso}", que não está na lista de casos do modelo. | Combination "{combinacao}" uses load case "{caso}", which is not in the model's load case list. |

`analise` é o nome da análise em português ("análise modal", "flambagem"); `onde` é um trecho de frase em
português ("na etapa X, fator 0,5"). Os dois ficam como texto até ganharem código próprio.

## Verificações (`ModelValidator.Checks`)

Lista fixa do que a verificação confere, para a interface marcar ✓ ou ✗: uma verificação falhou quando algum
`ModelIssue` traz uma das suas categorias (`ValidationCheck.Failed`). Os códigos de diagnóstico de cada uma estão em
`ValidationCheck.Diagnostics` e na tabela acima. "Quando": no modelo (`Validate`), em cada caso de carga
(`ValidateLoadCase`) ou só na análise (o solver acha ao montar cargas e matrizes; `BARRA_MECANISMO_INTERNO`, da
verificação de ligações, também só aparece na análise). Mecanismos da estrutura inteira não estão na lista: saem como
erro da análise.

| Verificação | PT-BR | EN-US | Quando | Categorias |
|---|---|---|---|---|
| `ELEMENTOS` | Modelo com barras, cascas ou sólidos | Model has members, shells or solids | modelo | `MODELO_VAZIO` |
| `APOIOS` | Modelo com apoios | Model has supports | modelo | `SEM_APOIOS`, `PARTE_SEM_APOIO` |
| `COORDENADAS` | Coordenadas dos nós | Node coordinates | modelo | `NO_INVALIDO` |
| `NOS_COINCIDENTES` | Nós coincidentes | Coincident nodes | modelo | `NOS_COINCIDENTES` |
| `NOS_SOLTOS` | Nós sem elemento | Nodes without elements | modelo | `NO_SOLTO` |
| `MODELO_PLANO` | Nós, barras e apoios no plano do modelo plano | Nodes, members and supports in the plane of a plane model | modelo | `FORA_DO_PLANO` |
| `GEOMETRIA_DAS_BARRAS` | Comprimento e sobreposição das barras | Member length and overlap | modelo | `BARRA_COMPRIMENTO_NULO`, `BARRAS_SOBREPOSTAS`, `NO_SOBRE_BARRA`, `BARRAS_COMPOSTAS_POUCO_DIVIDIDAS` |
| `PROPRIEDADES_DAS_BARRAS` | Seção, material e base elástica das barras | Member section, material and elastic foundation | modelo | `PROPRIEDADE_INVALIDA`, `COMBINACAO_NAO_SUPORTADA` |
| `LIGACOES_DAS_BARRAS` | Ligações e liberações das barras | Member end connections and releases | modelo | `LIGACAO_INVALIDA`, `LIBERACAO_NAS_DUAS_PONTAS`, `LIBERACOES_INSTAVEIS` |
| `CASCAS` | Cascas | Shells | modelo | `CASCA_INVALIDA`, `CASCA_EMPENADA` |
| `SOLIDOS` | Sólidos | Solids | modelo | `SOLIDO_INVALIDO` |
| `EIXOS_DOS_APOIOS` | Eixos dos apoios inclinados | Inclined support axes | modelo | `EIXOS_DE_APOIO_INVALIDOS` |
| `MOLAS_DOS_APOIOS` | Molas dos apoios em graus soltos | Support springs on free directions | modelo | `MOLA_EM_GRAU_FIXO` |
| `RESTRICOES` | Igualdades e corpos rígidos | Equal-DOF and rigid-body constraints | modelo | `RESTRICAO_INVALIDA` |
| `ESTACAS` | Estacas em grupo | Pile groups | modelo | `GRUPO_DE_ESTACAS_INVALIDO`, `ESTACAS_SEM_GRUPO` |
| `DIAFRAGMAS` | Diafragmas rígidos | Rigid diaphragms | modelo | `DIAFRAGMA_INVALIDO` |
| `COMBINACOES` | Casos com carga nas combinações | Loaded cases in the combinations | modelo | `CASO_FORA_DAS_COMBINACOES` |
| `CARGAS` | Cargas dos casos | Load case loads | caso de carga | `CARGA_FORA_DO_MODELO`, `CARGA_NAO_FINITA` |
| `CARGAS_NO_PLANO` | Cargas no plano do modelo plano | Loads in the plane of a plane model | análise | `CARGA_FORA_DO_PLANO` |

## Categorias do verificador (`ModelIssue.Code`)

Códigos de sempre, mantidos para quem já filtra por eles; cada um reúne vários diagnósticos da tabela de
verificação: `MODELO_VAZIO`, `SEM_APOIOS`, `PARTE_SEM_APOIO`, `NO_INVALIDO`, `FORA_DO_PLANO`, `NOS_COINCIDENTES`, `NO_SOLTO`,
`BARRAS_SOBREPOSTAS`, `BARRAS_COMPOSTAS_POUCO_DIVIDIDAS`, `CASCA_INVALIDA`, `CASCA_EMPENADA`, `SOLIDO_INVALIDO`, `RESTRICAO_INVALIDA`,
`DIAFRAGMA_INVALIDO`, `BARRA_COMPRIMENTO_NULO`, `PROPRIEDADE_INVALIDA`, `LIGACAO_INVALIDA`,
`COMBINACAO_NAO_SUPORTADA`, `LIBERACAO_NAS_DUAS_PONTAS`, `LIBERACOES_INSTAVEIS`, `EIXOS_DE_APOIO_INVALIDOS`,
`CARGA_FORA_DO_MODELO`, `CARGA_NAO_FINITA`, `CARGA_FORA_DO_PLANO`, `CASO_FORA_DAS_COMBINACOES`.

## Ainda sem código próprio

As exceções de argumento (`ArgumentException`, cerca de 150 pontos: dados de entrada da API fora do domínio) e de recurso
não suportado (`NotSupportedException`, 40 pontos) saem com os códigos genéricos `ERRO_ARGUMENTO` e
`ERRO_NAO_SUPORTADO` e o texto em português. Ganham código próprio quando a interface precisar mostrá-las ao
usuário final (os dados que ela monta já passam pela verificação do modelo).
