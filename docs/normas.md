# Normas, critérios e cargas (`Reacao.Codes`)

Guia de uso para quem consome a camada de normas (a interface, principalmente). Decisões nas ADRs 0040 a 0045.

> **Situação dos dados.** NBR 8681:2025 (Tabelas 1 a 7) e NBR 6120:2019 (Tabelas 1 a 19 e Anexos A, C e D) estão conferidas contra o texto das normas. O que ficou de fora de cada uma está no campo `fonte` do arquivo de dados e na ADR 0041.

## Fluxo

```csharp
// 1. Classificar os casos (núcleo)
pp.Nature = LoadNature.Permanent;
sc.Nature = LoadNature.Variable;
model.AddLoadGroup("Vento", LoadGroupRelation.Alternative, v0, v90, v180, v270);

// 2. Critérios do projeto
var code = Nbr8681.Edition2025;                 // ou CodeRegistry.Find("NBR8681:2025")
model.Criteria = code.NewCriteria();            // nível básico
model.Criteria.Options[Nbr8681.OptionKeys.Structure] = "metalica";
model.Criteria.Options[Nbr8681.OptionKeys.Use] = "uso-sem-predominancia";

// 3. Imperfeições globais (opcional; a inclinação é dado de entrada)
NotionalLoads.CreateForGravityCases(model, 0.003);

// 4. Gerar, mostrar as observações e gravar no modelo
var set = code.Actions.Generate(model, model.Criteria);
foreach (var issue in set.Issues) { /* Error, Deviation ou Note; issue.Id é estável */ }
set.ApplyTo(model);                             // troca as geradas, mantém as do usuário

// 5. Resolver (Reacao.Solver) e montar o memorial
var results = CombinationAnalysis.Run(model, model.Combinations);
var memorial = MemorialBuilder.Build(model);
```

## Para montar as telas

| Necessidade | Onde está |
| --- | --- |
| Normas disponíveis | `CodeRegistry.All` |
| Classes para a lista de escolha de cada caso | `IActionRules.PermanentClasses`, `VariableClasses`, `PsiClasses` (`Selectable` indica as que o usuário escolhe) |
| Opções de cada nível do perfil | `IActionRules.Options` (chave, descrição, valores, padrão, nível mínimo) |
| Coeficientes que o especialista pode trocar | `IActionRules.OverridableCoefficients` (chave, valor, origem e `Help`) |
| Ajuda do botão "?" (PT e EN, com o item da norma) | `CriteriaOption.Help` e `Coefficient.Help` (`HelpText.Pt`, `En`, `Source`, `For(cultura)`); descrição em inglês das classes em `ActionClass.DescriptionEn` |
| Coeficientes de cada caso | `IActionRules.Describe` |
| Classes de ações excepcionais (incêndio) | `IActionRules.ExceptionalClasses` |
| Fatores de fadiga ψ1,fad e ciclos (Tabela 7) | `Nbr8681.Edition2025.FatigueFactors`, `FatigueFactorFor` |
| Conferir os critérios sem gerar | `IActionRules.Check` |
| Cargas de uso, pesos específicos e componentes construtivos (alvenarias, telhados, forros…) | `Nbr6120.Edition2019.SearchUseLoads`, `SearchMaterialWeights`, `SearchComponents` |
| Regras da seção 6: divisórias, guarda-corpos, cobertura, garagem, impacto, empilhadeira, heliponto, pisos, porta-paletes | `Nbr6120.Edition2019.Rules` (`PartitionAllowance`, `BarrierForces`, `RoofLiveLoad`, `GarageCategoryForHeight`, `ColumnImpact`, `ForkliftClasses`, `HelipadWheels`, `IndustrialFloors`, `PalletRackLoad`) |
| Materiais de armazenagem (Anexo A) | `Nbr6120.Edition2019.SearchStoredMaterials` |
| Pontes rolantes e empoçamento (Anexos C e D) | `Nbr6120.Edition2019.Rules.Annexes` (`EstimatedCraneSelfWeight`, `CraneVerticalImpact`, `CraneLongitudinalForce`, `CraneTransverseForce`, `CraneJointAction`, `CraneFatigue`, `PondingCheck`) |
| Redução de cargas variáveis por pavimento (6.12) | `Nbr6120.Edition2019.Rules.ReductionMultipliers` com `FloorUse.From(useLoad)`; nos pilares e fundações, `Nbr6120Reduction.ColumnStacks` e `.Reduce` |
| Redução de cargas variáveis por pavimento (6.12) | `Nbr6120.Edition2019.Rules.ReductionMultipliers` com `FloorUse.From(useLoad)` |
| Posições de ponte rolante (Anexo C) | `Nbr6120Crane.AddPositions`: casos por posição num grupo alternativo, com impacto (C.1) e forças horizontais (C.2) |
| Abrir arquivo antigo e mostrar o que mudou | `ModelFile.Load(path, out migration)` |
| Importar cargas de planilha | `LoadTableCsv.Import` |

## Opções da NBR 8681

| Chave | Valores (padrão primeiro) | Nível |
| --- | --- | --- |
| `estrutura` | `pelo-material` (classe do peso próprio pelo tipo do material dos elementos), ou sobrescrita do modelo inteiro: `metalica`, `pre-moldada-ou-madeira`, `moldada-no-local`. O antigo `nao-informada` é lido como `pelo-material` | básico |
| `uso` | vazio (adota a mais desfavorável), `uso-sem-predominancia`, `uso-com-predominancia`, `uso-deposito` | básico |
| `permanentes` | `separadas`, `agrupadas` | avançado |
| `variaveis` | `separadas`, `conjuntas` (exige `permanentes = agrupadas`) | avançado |
| `familias` | `todas`, ou lista de `elu-normal`, `elu-especial`, `elu-excepcional`, `els-quase-permanente`, `els-frequente`, `els-rara` | avançado |
| `permanentes-favoraveis` | `auto` (padrão: por ação com 2 a 4 permanentes independentes, em bloco acima), `sim` (em bloco), `por-acao` (cada permanente favorável ou não, para equilíbrio e sucção de vento), `nao` | avançado |
| `subconjuntos` | `sim`, `nao` | avançado |
| `psi0-efetivo-especial` | `psi0`, `psi2` | avançado |
| `psi0-efetivo-excepcional` | `psi2`, `psi0` | avançado |
| `imperfeicoes` | `elu`, `nao` | avançado |
| `reducao-psi2-incendio` | `nao`, `sim` (vale para o caso excepcional com classe `incendio`) | avançado |
| `limite` | `2000` | avançado |

## Modelo de análise (formato 7)

Placas, panos de carga e disposição da seção "considerada no cálculo" não vão direto ao solver. Antes do cálculo, monte `AnalysisModel.Build(model)` e calcule com `.Model`:

- os panos viram cargas distribuídas nas barras (`PanelLoadDistribution`);
- a disposição vira trecho rígido;
- as placas são malhadas e as barras sob elas divididas.

Use `AnalysisModel.IsNeeded(model)` para saber se é preciso. As barras divididas aparecem em `MemberPieces`, com a fração de cada trecho, e as cascas de cada placa em `PlateShells`. As propriedades de projeto da barra (`Member.Design`) e os grupos de flecha (`StructuralModel.DeflectionGroups`) são dados para a NBR 8800 (v0.4); o solver os ignora.

## Peso próprio pelo material (formato 6)

Cada `Material` tem `Kind` (`Steel`, `CastInPlaceConcrete`, `PrecastConcrete`, `Timber`, `Aluminum`, `Masonry`, `Other` ou não informado). Com `estrutura = pelo-material`, o γg do caso de peso próprio sai da Tabela 1 pelo tipo dos materiais com peso: aço e alumínio → estrutura metálica; pré-moldado e madeira → pré-moldada ou de madeira; moldado no local → moldada no local; alvenaria → elementos construtivos em geral. O caso de peso próprio é um só, então um modelo com tipos diferentes usa o maior coeficiente entre eles e recebe `PP_MATERIAIS_MISTOS`; para separar, ponha o peso de cada material num caso permanente próprio com a classe dele. Elemento com peso e sem tipo leva à linha de maior coeficiente, com `PP_SEM_TIPO`.

## Códigos das observações

`DADOS_A_CONFERIR`, `SEM_NATUREZA`, `PADRAO_GAMMA`, `PP_MATERIAIS_MISTOS`, `PP_SEM_TIPO`, `PADRAO_PSI`, `PSI_EFETIVO_EXCEPCIONAL`, `REDUCAO_INCENDIO_SEM_EFEITO` (observações); `DESVIO_COEFICIENTE`, `DESVIO_SEM_FAVORAVEIS`, `DESVIO_SEM_SUBCONJUNTOS`, `DESVIO_FAMILIAS` (desvios); `NORMA`, `NIVEL`, `OPCAO_DESCONHECIDA`, `OPCAO_INVALIDA`, `CLASSE_DESCONHECIDA`, `COEFICIENTE_DESCONHECIDO`, `COEFICIENTE_INVALIDO`, `IMPERFEICAO`, `LIMITE` (erros); no memorial, também `SEM_CRITERIOS` e `COMBINACOES_DESATUALIZADAS`.

## Tabela de cargas (CSV)

```
Caso;Natureza;Tipo;Alvo;Direção;Valor;Valor2;Posição;Posição2;Projetada
Alvenaria;permanente;uniforme;2;Z;-6,5;;;;
Alvenaria;;pontual;2;Z;-12,5;;1,5;;
SC;variavel;nodal;3;FZ;-8;;;;
Vento 90;vento;distribuida;1;X;1,2;2,4;0;4;
```

Tipos: `nodal` (direção FX, FY, FZ, MX, MY, MZ); `uniforme`, `distribuida`, `pontual`, `momento`, `momento-distribuido` (direção X, Y, Z globais ou LX, LY, LZ locais); `temperatura` (U, GY, GZ); `alongamento`; `recalque` (UX a RZ, só em nó apoiado); `pressao-casca` (LZ, X, Y, Z); `temperatura-casca` (U, G). Unidades e sinais do modelo (`docs/convencoes.md`).

## Como cadastrar ou conferir valores de norma

1. Edite o arquivo em `src/Reacao.Codes/Data` (um por norma e edição). Cada linha tem chave, descrição curta própria, valor, `item` e `tabela`. Não copie texto da norma.
2. Depois de conferir todas as linhas contra a norma, troque `"conferencia": "pendente"` por `"conferida"`, ajuste o campo `fonte` e atualize o teste que trava a situação.
3. Edição nova de uma norma: arquivo novo com outro `id` e registro no `CodeRegistry`.

## Dimensionamento em aço (v0.4, ADRs 0052 e 0053)

Cada verificação devolve um resultado com a trilha (`CalcStep`, ADR 0019): fórmula, símbolos, valor, item da norma, livros e conclusão. Use `trilha.ToText()` para conferir no console e `trilha.Find("id")` para achar um passo.

| Classe | O que faz | Itens |
| --- | --- | --- |
| `Nbr8800Compression.Resistance` | N_c,Rd de seção qualquer, com barra composta opcional (`BuiltUpMember`) | NBR 8800:2024, 5.3.2 a 5.3.6 |
| `Nbr8800Compression.SingleAngle` | Cantoneira simples conectada por uma aba | NBR 8800:2024, 5.3.5.4 |
| `Nbr8800Tension` | N_t,Rd, C_t, barra rosqueada e chapa com pino | NBR 8800:2024, 5.2 |
| `Nbr8800Combined.Interaction` | Força axial com momentos | NBR 8800:2024, 5.5.1.2 |
| `BuiltUpSections.DoubleAngleT` | Monta a dupla cantoneira em T | — |
| `Nbr14762.Compression` | N_c,Rd de perfil formado a frio, com barra composta (`ColdFormedBuiltUp`) e MSE (`EffectiveSectionData`) opcionais | NBR 14762:2010, 9.2.2.1, 9.7.2, 9.7.4 e 9.7.5 |
| `Nbr14762.Distortional` e `.DistortionalExemptionRatio` | Distorcional com N_dist informado; dispensa da Tabela 11 | NBR 14762:2010, 9.7.3 |
| `Nbr8800Flexure.Resistance` e `.Shear` | M_Rd (FLT, FLM, FLA; alma esbelta pelo Anexo E) e V_Rd de perfil I | NBR 8800:2024, Anexos D e E, 5.4.2 e 5.4.3 |
| `Nbr8800FlexureShapes` | M_Rd de I monossimétrico, eixo de menor inércia, T, dupla cantoneira, sólidas, tubos e caixões | NBR 8800:2024, Anexo D |
| `Nbr8800Shear` | V_Rd de tubos, caixões, T, dupla cantoneira, eixo de menor inércia e tubo circular | NBR 8800:2024, 5.4.3.2 a 5.4.3.6 |
| `Nbr8800Torsion` | T_Rd de tubos, interação com torção e verificação por tensões | NBR 8800:2024, 5.5.2 |
| `Nbr8800Flexure.Stiffeners` | Enrijecedores transversais | NBR 8800:2024, 5.4.3.1.3 |
| `Nbr8800Tension.NetArea` | Área líquida por cadeias de furos | NBR 8800:2024, 5.2.4 |
| `Nbr14762.LocalCoefficient` | k_ℓ da seção completa | NBR 14762:2010, Tabela 9 |
| `Nbr8800CompositeBeam.CriticalDistortionalMoment`, `.Deflection`, `.CompositeTruss`, `.HollowCoreLimits`, `.PrecastPlankLimits` | M_cr da distorção, flecha, treliça mista, laje alveolar e pré-laje | NBR 8800:2024, L.5.2, L.6.3.1.1.1-d, L.6.5, L.6.7, L.6.8 |
| `FiniteStrip` (`Reacao.Codes.Stability`) | Curva de assinatura, N_ℓ e N_dist por faixas finitas | NBR 14762:2010, 9.7.3 e C.2 (ADR 0054) |
| `BuiltUpAnalysis` e `Nbr8800Compression.ResistanceFromNe` | Barra composta com presilhas ou treliçado por análise | NBR 8800:2024, 5.3.6.4 |
| `WarpingTorsion` | Tensões de empenamento de perfil I (Vlasov) e verificação por tensões | NBR 8800:2024, 5.5.2.3 |
| `Nbr8800CompositeConnection` | Ligação mista: rigidez, momento resistente, rotação | NBR 8800:2024, Anexo O |
| `Nbr14762Members` | Tração, flexão (MSE), cortante, interação, I_ef, ligação de dois U e flexão composta | NBR 14762:2010, 9.6, 9.8 e 9.9 |
| `FiniteStrip.BendingMoments` | M_ℓ e M_dist por faixas finitas | NBR 14762:2010, 9.8.2 e C.2 |
| `Nbr8800LocalForces` | Forças localizadas em mesas e almas e enrijecedores | NBR 8800:2024, 5.7 |
| `Nbr8800Tapered` | Barras de seção variável | NBR 8800:2024, Anexo G |
| `Nbr14762EffectiveWidth` | MLE na flexão de U e Z | NBR 14762:2010, 9.2.2, 9.2.3 e 9.8.2 |
| `Nbr14762Special` | Shear lag, terças com painel e vigas mistas de perfis formados a frio | NBR 14762:2010, 9.4 e Anexos F e G |
| `Nbr8800CompositeBeam.ChannelConnector` | Conector em perfil U | NBR 8800:2024, L.8.2.2 |
| `Nbr8800Fatigue` | Fadiga | NBR 8800:2024, Anexo H |
| `Nbr8800.TorsionalBracing` | M_br e S_Tb da contenção de torção de vigas | NBR 8800:2024, 4.12.3.6 e 4.12.3.7 |
| `Nbr8800CompositeBeam.Resistance` | Viga mista: b, Q_Rd, M_Rd plástico ou elástico, η_i e mínimo, I_ef | NBR 8800:2024, Anexo L |
| `Nbr8800CompositeBeam.NegativeMoment`, `.DistortionalBuckling`, `.SlabLongitudinalShear`, `.DeckLimits`, `.StudLayout` | Momento negativo, distorção, costura da laje, fôrma de aço e conectores | NBR 8800:2024, L.5.3, L.6.4 a L.6.6, L.8 |
| `CastellatedBeam.Check` e `.LateralTorsional` | Viga alveolar em uma abertura e FLT pela seção líquida | Método próprio (ADR 0053), NBR 8800:2024, F.2 |
| `Nbr8800Connections` | Rigidez, soldas (com centro instantâneo), parafusos, atrito, efeito alavanca, furos, pinos, elementos de ligação, rasgamento e pressão de contato | NBR 8800:2024, 6.1.2 a 6.6 |
| `Nbr8800ColumnBase` | Bases de pilares: casos C1 a T3, placa de cisalhamento e arruelas soldadas | NBR 8800:2024, 6.7 |
| `Nbr14762Connections` | Soldas, parafusos, rasgamento e parafusos auto-atarraxantes de perfis formados a frio | NBR 14762:2010, Seção 10 |

Unidades: kN e m, como o núcleo. Os comprimentos da NBR 8800:2024 são os destravados (sem K); os da NBR 14762 são os efetivos K·L.
