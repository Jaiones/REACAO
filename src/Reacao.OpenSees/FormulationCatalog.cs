using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>
/// Referência bibliográfica de uma explicação: livro (autor, edição, capítulo, página) ou artigo. Segue o modelo da
/// referência a norma (<c>NormReference</c>) e passa ao cadastro único de bibliografia quando ele existir
/// (ADR 0019, item 5).
/// </summary>
/// <param name="Id">Identificador estável, para a mesma fonte aparecer sempre igual.</param>
/// <param name="Source">Editora ou, em artigo, periódico e volume.</param>
/// <param name="Chapter">Capítulo, seção ou equação.</param>
/// <param name="Pages">Página ou intervalo; nulo quando ainda falta conferir no exemplar.</param>
/// <param name="Verified">
/// Verdadeiro quando o capítulo e a página foram conferidos no exemplar (ou já constam de <c>docs/referencias.md</c>);
/// falso = citada de memória, a conferir.
/// </param>
public sealed record BookReference(
    string Id,
    string Authors,
    string Title,
    string? Edition,
    string Source,
    int Year,
    string? Chapter,
    string? Pages,
    bool Verified)
{
    /// <summary>Referência por extenso, como vai para a bibliografia.</summary>
    public override string ToString()
    {
        static string Sentence(string text) => text.EndsWith('.') ? text : text + ".";
        var work = Sentence(Edition is null ? Title : $"{Title}, {Edition}");
        var place = $"{Source}, {Year}{(Chapter is null ? string.Empty : ", " + Chapter)}{(Pages is null ? string.Empty : ", p. " + Pages)}";
        return $"{Sentence(Authors)} {work} {place}{(Verified ? string.Empty : " (citada de memória; conferir)")}.";
    }
}

/// <summary>
/// Diferença de formulação conhecida entre os dois motores: o que cada um faz, por que os números podem diferir,
/// quanto se espera e onde ler. É a parte didática da comparação (ADR 0017, item 4).
/// </summary>
/// <param name="Id">Identificador estável (também o do passo na trilha de cálculo: <c>opensees.diferenca.&lt;id&gt;</c>).</param>
/// <param name="Reacao">O que o Reação faz.</param>
/// <param name="OpenSees">O que o OpenSees faz (e o que a ponte exporta).</param>
/// <param name="ExpectedEffect">Tamanho esperado do desvio e de que depende.</param>
/// <param name="Affects">Grandezas em que o desvio aparece.</param>
public sealed record FormulationDifference(
    string Id,
    string TitlePtBr,
    string TitleEnUs,
    string Reacao,
    string OpenSees,
    string ExplanationPtBr,
    string ExplanationEnUs,
    string ExpectedEffect,
    IReadOnlyList<ComparedQuantity> Affects,
    IReadOnlyList<BookReference> References)
{
    /// <summary>Identificador do passo correspondente na trilha de cálculo (ADR 0019).</summary>
    public string StepId => "opensees.diferenca." + Id;
}

/// <summary>
/// Catálogo das diferenças de formulação conhecidas entre o Reação e o OpenSees. O mesmo conteúdo, por extenso, está
/// em <c>docs/opensees/diferencas-de-formulacao.md</c>. Os números citados vêm de <c>docs/estudo-opensees.md</c> e de
/// <c>docs/benchmarks.md</c>.
/// </summary>
public static class FormulationCatalog
{
    private static readonly BookReference Logan41 = new("logan-2007-4.1", "LOGAN, D. L.", "A First Course in the Finite Element Method", "4ª ed.", "Thomson", 2007, "seção 4.1 (viga de Timoshenko, eq. 4.1.15o, Exemplo 4.5)", null, true);
    private static readonly BookReference Cook133 = new("cook-1989-13.3", "COOK, R. D.; MALKUS, D. S.; PLESHA, M. E.", "Concepts and Applications of Finite Element Analysis", "3ª ed.", "Wiley", 1989, "seção 13.3 (massa consistente e concentrada, eqs. 13.3-1 a 13.3-3)", null, true);
    private static readonly BookReference Cook142 = new("cook-1989-14.2", "COOK, R. D.; MALKUS, D. S.; PLESHA, M. E.", "Concepts and Applications of Finite Element Analysis", "3ª ed.", "Wiley", 1989, "seções 14.1 e 14.2 (rigidez de tensões, eq. 14.2-9)", null, true);
    private static readonly BookReference Cook145 = new("cook-1989-14.5", "COOK, R. D.; MALKUS, D. S.; PLESHA, M. E.", "Concepts and Applications of Finite Element Analysis", "3ª ed.", "Wiley", 1989, "seção 14.5 (flambagem, eqs. 14.5-2 a 14.5-5)", null, true);
    private static readonly BookReference Cook9 = new("cook-1989-9", "COOK, R. D.; MALKUS, D. S.; PLESHA, M. E.", "Concepts and Applications of Finite Element Analysis", "3ª ed.", "Wiley", 1989, "cap. 9, Constraints (9.1 transformações, 9.2 multiplicadores de Lagrange, 9.3 penalidade)", "272–292", true);
    private static readonly BookReference TimoshenkoGere = new("timoshenko-gere-1961-1", "TIMOSHENKO, S. P.; GERE, J. M.", "Theory of Elastic Stability", "2ª ed.", "McGraw-Hill", 1961, "cap. 1, Beam-columns (vigas-coluna), a partir da p. 1", null, true);
    private static readonly BookReference McGuire = new("mcguire-2000-9", "McGUIRE, W.; GALLAGHER, R. H.; ZIEMIAN, R. D.", "Matrix Structural Analysis", "2ª ed.", "Wiley", 2000, "cap. 9, Geometric Nonlinear and Elastic Critical Load Analysis", "242–268", true);
    private static readonly BookReference Crisfield = new("crisfield-1990", "CRISFIELD, M. A.", "A consistent co-rotational formulation for non-linear, three-dimensional, beam-elements", null, "Computer Methods in Applied Mechanics and Engineering, v. 81, n. 2", 1990, null, "131–150", true);
    private static readonly BookReference BatheDvorkin = new("bathe-dvorkin-1985", "BATHE, K.-J.; DVORKIN, E. N.", "A four-node plate bending element based on Mindlin/Reissner plate theory and a mixed interpolation", null, "International Journal for Numerical Methods in Engineering, v. 21, n. 2", 1985, null, "367–383", true);
    private static readonly BookReference DvorkinBathe = new("dvorkin-bathe-1984", "DVORKIN, E. N.; BATHE, K.-J.", "A continuum mechanics based four-node shell element for general non-linear analysis", null, "Engineering Computations, v. 1, n. 1", 1984, null, "77–88", true);
    private static readonly BookReference Spacone = new("spacone-1996", "SPACONE, E.; FILIPPOU, F. C.; TAUCER, F. F.", "Fibre beam–column model for non-linear analysis of R/C frames: Part I. Formulation", null, "Earthquake Engineering and Structural Dynamics, v. 25, n. 7", 1996, null, "711–725", true);
    private static readonly BookReference Neuenhofer = new("neuenhofer-filippou-1997", "NEUENHOFER, A.; FILIPPOU, F. C.", "Evaluation of nonlinear frame finite-element models", null, "Journal of Structural Engineering (ASCE), v. 123, n. 7", 1997, null, "958–966", true);
    private static readonly BookReference Hetenyi = new("hetenyi-1946", "HETÉNYI, M.", "Beams on Elastic Foundation", null, "University of Michigan Press", 1946, "cap. II (viga de comprimento infinito) e cap. III (viga de comprimento finito)", null, false);
    private static readonly BookReference WilsonTaylor = new("wilson-1973", "WILSON, E. L.; TAYLOR, R. L.; DOHERTY, W. P.; GHABOUSSI, J.", "Incompatible displacement models", null, "Numerical and Computer Methods in Structural Mechanics, Academic Press", 1973, null, "43–57", false);
    private static readonly BookReference McGann = new("mcgann-2015", "McGANN, C. R.; ARDUINO, P.; MACKENZIE-HELNWEIN, P.", "A stabilized single-point finite element formulation for three-dimensional dynamic analysis of saturated soils", null, "Computers and Geotechnics, v. 66", 2015, null, "126–141", false);
    private static readonly BookReference ScottFenves = new("scott-fenves-2006", "SCOTT, M. H.; FENVES, G. L.", "Plastic hinge integration methods for force-based beam–column elements", null, "Journal of Structural Engineering (ASCE), v. 132, n. 2", 2006, null, "244–252", true);

    private static readonly BookReference Cype = new("cype-3d-tirantes", "CYPE INGENIEROS", "CYPE 3D: Memória de cálculo", null, "CYPE Ingenieros", 2020, "tirantes", null, false);

    /// <summary>Deformação por cortante: Timoshenko × Euler-Bernoulli.</summary>
    public static FormulationDifference Shear { get; } = new(
        "cortante",
        "Deformação por cortante: Timoshenko × Euler-Bernoulli",
        "Shear deformation: Timoshenko × Euler-Bernoulli",
        "Barra de Timoshenko quando a seção tem área de cisalhamento (Asy, Asz); sem ela, Euler-Bernoulli.",
        "O elasticBeamColumn é de Euler-Bernoulli; a ponte exporta ElasticTimoshenkoBeam para as barras com área de cisalhamento, que tem a mesma rigidez exata.",
        "A viga de Euler-Bernoulli supõe que a seção continua perpendicular ao eixo; a de Timoshenko acrescenta a distorção do cortante, que aumenta as flechas e redistribui esforços nas barras curtas e altas. Com a mesma área de cisalhamento os dois motores usam a mesma matriz e devem coincidir; desvio aqui indica área de cisalhamento ou módulo G diferente, não erro de um dos motores.",
        "Euler-Bernoulli beams keep sections normal to the axis; Timoshenko beams add shear distortion, which increases deflections and redistributes forces in short, deep members. With the same shear area both engines use the same matrix and should match.",
        "Nulo entre os motores (mesma formulação). Entre as duas teorias, a parcela do cortante é da ordem de Φ = 12·E·I/(G·As·L²) da flecha de flexão.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.EndForce, ComparedQuantity.EndMoment, ComparedQuantity.Period },
        new[] { Logan41 });

    /// <summary>2ª ordem: rigidez geométrica consistente × transformação P-Delta × corrotacional.</summary>
    public static FormulationDifference SecondOrder { get; } = new(
        "segunda-ordem",
        "2ª ordem: P-Delta com P-δ × elementos do OpenSees × corrotacional",
        "Second order: P-Delta with P-δ × OpenSees elements × corotational",
        "Rigidez geométrica consistente da barra, com o esforço normal iterado: inclui o efeito global (P-Δ, deslocamento relativo das pontas) e o local (P-δ, curvatura da barra entre os nós). Deslocamentos pequenos.",
        "A barra contínua, com ou sem área de cisalhamento, vai como ElasticTimoshenkoBeam com -geomNonlinear, que tem o P-Δ e o P-δ (sem essa opção, que falta nas versões antigas, o elemento fica na 1ª ordem). A barra com rótula, mola ou seção variável usa a transformação PDelta, que só tem o P-Δ da corda. A casca vai como ASDShellQ4 -corotational. A transformação Corotational é não linear completa (grandes deslocamentos) e também não tem o P-δ dentro de um elemento elástico.",
        "Na barra contínua sem cortante as duas formulações são a mesma. Com cortante, a rigidez geométrica do OpenSees tem a distorção nas funções de forma e a do Reação não. Na barra com rótula ou mola, o OpenSees despreza a perda de rigidez à flexão da barra comprimida entre os nós. Os dois convergem para a mesma solução quando as barras comprimidas são divididas; para comparar, divida-as em 4 ou mais.",
        "Continuous members without shear deformation use the same formulation. With shear, OpenSees includes the distortion in the shape functions of the geometric stiffness. Hinged or spring-ended members have only the chord P-Δ in OpenSees. Both converge to the same solution as compressed members are subdivided.",
        "Galpão de exemplo: 10⁻⁶. Prédio com cortante, uma barra por pilar: 1,4·10⁻⁴. Barra com rótula ou mola muito comprimida: até 14,5% com um elemento, 1,3% com 4 e 0,3% com 8 (pilar em balanço com P = 0,5·Pcr só com o P-Δ da corda, docs/estudo-opensees.md).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.ReactionMoment, ComparedQuantity.EndMoment, ComparedQuantity.EndForce },
        new[] { Cook142, TimoshenkoGere, McGuire, Crisfield });

    /// <summary>Barra de um só sentido em 2ª ordem: corda com rigidez geométrica N/L × barra de seção agregada com transformação PDelta.</summary>
    public static FormulationDifference TensionTie { get; } = new(
        "tirante-segunda-ordem",
        "Tirante e escora em 2ª ordem: rigidez geométrica N/L × barra de seção agregada com PDelta",
        "Tie and strut in second order: geometric stiffness N/L × aggregated-section member with PDelta",
        "A barra de um só sentido que trabalha entra no P-Delta como as outras, com a rigidez geométrica N/L da corda; a frouxa sai da estrutura e a carga dela vai aos nós.",
        "Na 2ª ordem a ponte exporta a barra de um só sentido como dispBeamColumn de seção agregada (força normal de material bilinear; flexão e torção com 10⁻¹² de E·A·L², só para tirar a singularidade) e transformação PDelta, que dá a mesma rigidez geométrica N/L. A Truss do OpenSees não tem rigidez geométrica, e a treliça corrotacional (corotTruss) é de grandes deslocamentos: junto com pórticos de transformação PDelta (linearizados), a deformação quadrática dela tensiona os tirantes do galpão de exemplo 3 a 4 vezes além do Reação; por isso nenhuma das duas é usada na 2ª ordem. Com tudo corrotacional (grandes deslocamentos), o OpenSees coincide com o Reação.",
        "A barra de um só sentido não acrescenta diferença: resta a da 2ª ordem dos pórticos (\"segunda-ordem\"). No pórtico com tirante, as forças e deslocamentos são os da diagonal como treliça comum em 10⁻¹⁰; no galpão de exemplo (ELU 02 em 2ª ordem, oito tirantes trabalhando), 10⁻⁶. Escora sobre mola: o P-Δ dela confere com o Reação em 10⁻⁹ (sem ele, a Truss erraria 6%).",
        "Tension- or compression-only members add no difference: what remains is the frames' second-order difference. Portal with a tie: same as a plain truss diagonal to 1e-10; example shed (ULS 02, second order, eight ties working): 1e-6. Strut on a spring: its P-Δ matches Reação to 1e-9 (a Truss would be 6% off).",
        "A da 2ª ordem dos pórticos: galpão de exemplo, ELU 02, 10⁻⁶.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.ReactionForce, ComparedQuantity.EndForce, ComparedQuantity.EndMoment },
        new[] { Cook142, Crisfield });

    /// <summary>Flambagem linear: rigidez geométrica consistente × elemento não linear do OpenSees.</summary>
    public static FormulationDifference Buckling { get; } = new(
        "flambagem",
        "Flambagem linear: rigidez geométrica consistente × elemento com P-δ do OpenSees",
        "Linear buckling: consistent geometric stiffness × OpenSees element with P-δ",
        "Autovalores de (K + λ·Kg)·φ = 0, com a rigidez geométrica consistente da barra (P-Δ e P-δ, funções de forma cúbicas) feita com os esforços normais do caso de carga em análise linear. Nesta comparação o Reação também usa só o normal (`RunAxialOnly`): a flambagem lateral e a por torção, que ele calcula, o OpenSees não tem.",
        "Não tem a análise de autovalores de flambagem. A ponte extrai do OpenSees a rigidez do modelo com a carga vezes 0, +1 e −1 (printA), nas barras contínuas e nas de Timoshenko com o ElasticTimoshenkoBeam e -geomNonlinear (P-δ dentro da barra), e toma Kg = (T(+1) − T(−1))/2; o Reação resolve os autovalores. Nas cascas a tangente do ASDShellQ4 -corotational (3.8) não traz a rigidez geométrica, mas a força interna traz: Kg sai por diferença central da força interna, no estado de membrana da 1ª ordem. Barras com rótula, mola ou seção variável ficam com a Kg só da corda.",
        "Na barra contínua sem cortante as duas Kg são a mesma, fletida ou não antes da flambagem: os fatores coincidem. Com cortante, a Kg do OpenSees tem a distorção nas funções de forma e a do Reação não: 5·10⁻³ no 4º modo de um prédio com uma barra por lado, 3·10⁻⁴ com quatro. Divida as barras para comparar. Nas cascas, os fatores se aproximam com a malha. Executável sem printA -ret: Kg só da corda. A extração é densa e vale até 6000 equações.",
        "Continuous members without shear deformation have the same geometric stiffness, so factors match. With shear, OpenSees includes the distortion in the shape functions: 5e-3 in the 4th mode of a building with one element per member, 3e-4 with four. Subdivide members to compare. Shell factors converge with the mesh.",
        "Barras contínuas sem cortante: 10⁻⁸. Com cortante, uma barra por lado: até 5·10⁻³ nos modos superiores. Parede em balanço comprimida com 8 cascas na largura: 3·10⁻⁴ no 1º fator e 3·10⁻³ no 2º. Galpão com mezanino: 2,4·10⁻³.",
        new[] { ComparedQuantity.BucklingFactor },
        new[] { Cook145, McGuire, TimoshenkoGere });

    /// <summary>Massa das barras: consistente × concentrada.</summary>
    public static FormulationDifference Mass { get; } = new(
        "massa",
        "Massa das barras: consistente × concentrada",
        "Member mass: consistent × lumped",
        "Massa consistente com as funções de forma da barra (padrão) ou concentrada: metade da massa da barra em cada nó, só nas translações.",
        "Massa concentrada por padrão (-mass); consistente com -cMass, que usa a constante de torção J no lugar do momento polar na inércia de torção. A ponte exporta a mesma opção escolhida no Reação e, na consistente, põe a diferença da inércia de torção, ρ·(Iy + Iz − A·J/A), num elemento auxiliar em paralelo (rigidez e massa de translação 10⁻¹² das da barra); o trecho rígido vai por nó e rigidLink, porque a massa do OpenSees não acompanha o -jntOffset.",
        "A massa consistente acopla translações e rotações e dá frequências por cima; a concentrada dá por baixo. As duas convergem com o refino. Com o elemento auxiliar da torção e o trecho rígido por nó, as matrizes dos dois motores são iguais, também em perfil aberto (em que J é centenas de vezes menor que Iy + Iz e, sem a correção, os modos de torção das barras sairiam em frequência muito mais alta no OpenSees). A massa consistente em barra com rótula, ligação semirrígida, cortante ou seção variável continua bloqueada.",
        "Consistent mass couples translations and rotations and overestimates frequencies; lumped mass underestimates them; both converge with refinement. OpenSees uses the torsion constant J for torsional inertia; the bridge adds the difference up to the polar moment in a parallel auxiliary element and models rigid offsets with nodes and rigidLink, so both matrices are identical.",
        "Nulo (10⁻⁸), na concentrada e na consistente, também nos modos de torção de perfil aberto (balanço de 4 m do teste da ponte: 75,8 rad/s nos dois motores, exato 75,3).",
        new[] { ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { Cook133 });

    /// <summary>Cascas: quadrilátero do Reação × ASDShellQ4.</summary>
    public static FormulationDifference Shell { get; } = new(
        "casca",
        "Cascas: membrana com modos incompatíveis e flexão MITC4 × ASDShellQ4",
        "Shells: incompatible-mode membrane and MITC4 bending × ASDShellQ4",
        "Quadrilátero plano: membrana com modos incompatíveis (QM6), flexão de Mindlin com interpolação mista do cortante (MITC4) e rigidez de rotação em torno da normal (drilling, Hughes–Brezzi). Massa concentrada ρ·t·A/4 nas translações.",
        "A ponte exporta o ASDShellQ4 (linear na 1ª ordem, -corotational na 2ª) com a seção ElasticMembranePlateSection: membrana com deformação assumida (EAS) e drilling próprio, flexão de Mindlin com cortante assumido. Das cascas do OpenSees 3.8 é a mais próxima do Reação; o ShellMITC4 tem membrana bilinear sem enriquecimento e fica mais longe nas chapas dobradas; o ShellDKGQ é de placa fina.",
        "Os dois elementos convergem para a mesma solução com o refino, mas não são iguais elemento a elemento. Em malha distorcida, deslocamentos, rotações e períodos diferem na quarta casa (placa plana e chapa dobrada dos testes da ponte: até 3·10⁻⁴). Em chapa dobrada engastada, a divisão da reação entre os nós do engaste difere até 2%, com a mesma resultante: o elemento junto ao apoio distribui a força de modo diferente. A diferença é de formulação, não erro. O triângulo do Reação (membrana de deformação constante e flexão MITC3) vai como ASDShellT3, que tem outra membrana: a diferença é maior que a do quadrilátero e cai com a malha (laje de 7 × 6 m só de triângulos: 2% nos deslocamentos e 1% nos períodos com 0,50 m; 0,8% e 0,4% com 0,25 m). Placa fina (DKT) não é exportada.",
        "Both elements converge with refinement but differ element by element. On distorted meshes displacements, rotations and periods differ in the fourth digit (up to 3e-4 in the bridge tests). On a clamped folded plate the split of the reaction among the clamped nodes differs up to 2%, with the same resultant.",
        "Testes da ponte (malha distorcida): deslocamentos e períodos até 3·10⁻⁴; reações nodais no engaste da chapa dobrada até 2% (resultante igual).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.ReactionForce, ComparedQuantity.ReactionMoment, ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { BatheDvorkin, DvorkinBathe });

    /// <summary>Seções de fibras: integração e lei do material.</summary>
    public static FormulationDifference Fibers { get; } = new(
        "fibras",
        "Seções de fibras: integração ao longo da barra, discretização da seção e lei do material",
        "Fiber sections: integration along the member, section discretization and material law",
        "Elemento formulado em forças com pontos de Gauss–Lobatto; concreto com a parábola-retângulo da NBR 6118.",
        "forceBeamColumn com a regra de integração escolhida; materiais Concrete01, Steel01 e muitos outros.",
        "A resposta de um elemento de fibras depende do número de pontos de integração ao longo da barra, do número de fibras da seção e da lei tensão–deformação. Com os mesmos pontos, as mesmas fibras e a mesma lei, os motores coincidem; a diferença vista no estudo veio só da lei do concreto depois do esmagamento (o Concrete01 mantém a tensão residual; a parábola-retângulo zera). Esta versão da ponte não exporta fibras.",
        "A fiber element's response depends on the integration points along the member, the number of fibers and the stress–strain law. With the same choices the engines match. Fibers are not exported in this version of the bridge.",
        "Aço bilinear: igual em todos os algarismos. Concreto armado: igual até o esmagamento; depois, até 2,4% no pushover do estudo.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.EndForce, ComparedQuantity.EndMoment },
        new[] { Spacone, Neuenhofer, ScottFenves });

    /// <summary>Ligação semirrígida: condensação × elemento formulado em forças.</summary>
    public static FormulationDifference SemiRigid { get; } = new(
        "ligacao-semirrigida",
        "Ligação semirrígida: condensação estática × elemento formulado em forças",
        "Semi-rigid connection: static condensation × force-based element",
        "A mola de rotação da ponta entra em série com a barra por condensação estática da matriz de rigidez.",
        "A ponte exporta um forceBeamColumn com integração definida ponto a ponto: três pontos de Gauss–Legendre com a seção elástica e, em cada ponta com mola, um ponto que só tem a flexibilidade da mola (rigidez de seção k·L, peso 1).",
        "As duas formas são exatas para a barra elástica com molas nas pontas: somar flexibilidades (formulação em forças) é o mesmo que condensar a rigidez. A carga uniforme na barra inteira também é integrada exatamente pelos três pontos de Gauss; carga concentrada ou parcial não seria, e por isso bloqueia a exportação. A alternativa usual no OpenSees, um nó duplicado com mola zeroLength e equalDOF, não foi usada porque encadeia restrições quando o nó já depende de outro.",
        "Both are exact for an elastic member with end springs: adding flexibilities equals condensing stiffness. Uniform load on the whole member is integrated exactly; point or partial loads would not be, so they block the export.",
        "Nulo (arredondamento).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.EndMoment, ComparedQuantity.Period },
        new[] { Neuenhofer, ScottFenves });

    /// <summary>Restrições entre nós: transformação × penalidade.</summary>
    public static FormulationDifference Constraints { get; } = new(
        "restricoes",
        "Restrições entre nós: eliminação exata × molas de penalidade",
        "Constraints between nodes: exact elimination × penalty springs",
        "Diafragma, igualdade de graus de liberdade e corpo rígido por eliminação dos graus dependentes (exata).",
        "A ponte usa equalDOF, rigidDiaphragm e rigidLink com o tratamento Transformation, também exato, que aceita uma restrição por nó dependente e não aceita restrições encadeadas; com um nó dependente de duas restrições (graus diferentes), as análises estáticas vão com multiplicadores de Lagrange, também exatos. Nas análises de vários passos (histórico no tempo e grandes deslocamentos), o nó mestre com apoio em parte dos graus que os dependentes usam também vai com multiplicadores de Lagrange: com Transformation o OpenSees 3.8 devolve errado o deslocamento desse mestre a partir do segundo passo, sem aviso. Muitos modelos publicados ligam nós por molas elásticas muito rígidas (penalidade).",
        "A eliminação e a transformação impõem a restrição exatamente. A penalidade troca a restrição por uma mola rígida: sobra uma flexibilidade pequena e a matriz fica mal condicionada se a mola for rígida demais. Ao comparar o Reação com um modelo do OpenSees feito à mão com molas de 10⁹, espera-se desvio pequeno, que some quando a mola é enrijecida.",
        "Elimination and transformation enforce the constraint exactly. Penalty replaces it with a stiff spring, leaving a small flexibility. Published OpenSees models with 1e9 springs differ slightly from an exact constraint.",
        "Pela ponte: nulo. Contra os pórticos SMF originais (molas de 10⁹): até 0,02% nos quatro primeiros períodos e 0,05% nos demais (docs/benchmarks.md).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { Cook9 });

    /// <summary>Base elástica de Winkler: matriz consistente × molas concentradas.</summary>
    public static FormulationDifference Foundation { get; } = new(
        "base-elastica",
        "Base elástica: matriz consistente × molas concentradas",
        "Elastic foundation: consistent matrix × lumped springs",
        "A barra sobre base de Winkler é um superelemento de 32 trechos, cada um com a matriz consistente da base (funções de forma cúbicas na flexão, lineares no eixo), condensado nas pontas; confere com as soluções de Hetényi em 10⁻⁴.",
        "O OpenSees não tem barra sobre base elástica. A ponte divide a barra em 128 elementos elásticos iguais e põe em cada nó uma mola zeroLength nos eixos locais com a base concentrada (k·h/2 de cada trecho vizinho; base variável em degraus, como nos 32 trechos do Reação). A mola do nó da ponta conta no esforço da ponta da barra.",
        "As molas concentradas convergem para a base contínua com o quadrado do trecho (h²); a matriz consistente também, mais depressa. Com 128 trechos, deslocamentos, reações e esforços nas pontas diferem de 10⁻⁵ a 5·10⁻⁴ da escala de cada grandeza (mais na estaca de solo rígido); a diferença é da discretização, não erro de um dos motores. Na flambagem o Reação usa a rigidez geométrica cúbica da barra sem a base, e a diferença é maior com barra comprida: divida a barra. Só a base que age nos dois sentidos passa pela ponte.",
        "Lumped springs converge to the continuous foundation with h²; the consistent matrix converges faster. With 128 segments, displacements, reactions and end forces differ by 1e-5 to 5e-4 of each quantity's scale.",
        "Com 128 trechos: viga com βL = 5 até 10⁻⁴; estaca inclinada com base crescente até 5·10⁻⁴ (testes da ponte).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.EndForce, ComparedQuantity.EndMoment },
        new[] { Hetenyi });

    /// <summary>Hexaedros: modos incompatíveis × SSPbrick.</summary>
    public static FormulationDifference Hexahedron { get; } = new(
        "hexaedro",
        "Hexaedros: modos incompatíveis × um ponto estabilizado (SSPbrick)",
        "Hexahedra: incompatible modes × stabilized single point (SSPbrick)",
        "Hexaedro de 8 nós com modos incompatíveis (Wilson, Taylor, Doherty e Ghaboussi, com a correção de Taylor, Beresford e Wilson), Gauss 2 × 2 × 2; massa concentrada HRZ.",
        "A ponte exporta o SSPbrick: um ponto de integração com estabilização de modos espúrios baseada em deformação assumida, que imita a resposta à flexão dos modos incompatíveis. Massa e peso próprio vão aos nós com as parcelas do Reação. Dos hexaedros do OpenSees 3.8 é o mais próximo; stdBrick e bbarBrick travam na flexão (16% a 22% num balanço).",
        "Os dois elementos passam no teste da placa e convergem para a mesma solução, mas não são iguais elemento a elemento. Num balanço de 8 × 2 × 3 blocos, os deslocamentos diferem em 7·10⁻⁴ e a divisão da reação entre os nós do engaste até 2%, com a mesma resultante, como nas cascas. A diferença é de formulação, não erro.",
        "Both elements pass the patch test and converge to the same solution but differ element by element. On an 8 × 2 × 3 cantilever displacements differ by 7e-4 and the split of the reaction among clamped nodes by up to 2%, with the same resultant.",
        "Balanço de 8 × 2 × 3 hexaedros: deslocamentos e períodos até 10⁻³; reações nodais no engaste até 2% (resultante igual).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.ReactionForce, ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { WilsonTaylor, McGann });

    /// <summary>Par de contraventamento com as duas diagonais no sentido proibido.</summary>
    public static FormulationDifference BracingPairs { get; } = new(
        "pares-contraventamento",
        "Pares de contraventamento: meia rigidez × duas diagonais frouxas",
        "Bracing pairs: half stiffness × both diagonals slack",
        "Quando as duas diagonais do par ficariam com o esforço que não resistem, continuam ativas com metade da rigidez axial cada (ADR 00191). O X mantém assim a rigidez lateral de uma diagonal.",
        "Não tem o conceito de par: cada diagonal é um material bilinear por si, e as duas saem quando encurtam.",
        "A carga vertical encurta os pilares e comprime as duas diagonais. No Reação elas levam uma parcela pequena dessa carga e a devolvem aos apoios; no OpenSees ficam com zero. É uma escolha de modelo, não erro de um dos motores: sem declarar os pares, os dois coincidem. Só vale nos casos com a observação PARES_COM_MEIA_RIGIDEZ.",
        "Gravity shortens the columns and compresses both diagonals. Reação keeps them active with half the axial stiffness; OpenSees lets both go slack. This is a modelling choice: without declared pairs both engines match. It only applies to cases with the PARES_COM_MEIA_RIGIDEZ note.",
        "Galpões de exemplo: até 3% nas forças das diagonais e nas reações do 20 × 18 m, até 5,5% no do mezanino; deslocamentos até 6·10⁻³.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.ReactionForce, ComparedQuantity.EndForce, ComparedQuantity.EndMoment },
        new[] { Cype });

    /// <summary>Todas as diferenças catalogadas.</summary>
    public static IReadOnlyList<FormulationDifference> All { get; } = new[] { Shear, SecondOrder, TensionTie, Buckling, Mass, Shell, Fibers, SemiRigid, Constraints, Foundation, Hexahedron, BracingPairs };

    /// <summary>
    /// As diferenças que se aplicam a este modelo e a estas análises: são as explicações possíveis de um desvio (e, sem
    /// desvio, o registro de que os dois motores foram comparados onde as formulações poderiam divergir).
    /// </summary>
    public static IReadOnlyList<FormulationDifference> Applicable(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(analyses);
        var list = new List<FormulationDifference>();
        var frames = model.Members.Where(m => m.Behavior == MemberBehavior.Frame).ToArray();
        if (frames.Any(m => m.Section.ShearAreaY > 0 || m.Section.ShearAreaZ > 0))
        {
            list.Add(Shear);
        }

        if (analyses.OfType<StaticAnalysis>().Any(s => s.SecondOrder))
        {
            list.Add(SecondOrder);
            if (model.Members.Any(m => m.AxialLimit != AxialLimit.None))
            {
                list.Add(TensionTie);
            }
        }

        if (analyses.OfType<BucklingRequest>().Any())
        {
            list.Add(Buckling);
        }

        if (analyses.OfType<ModalRequest>().Any(m => (m.Options ?? new ModalOptions()).MaterialMass && model.Members.Any(b => b.Material.MassDensity * b.Section.Area != 0)))
        {
            list.Add(Mass);
        }

        if (model.Shells.Count > 0)
        {
            list.Add(Shell);
        }

        static bool Spring(EndConnection c) => new[] { c.My, c.Mz }.Any(k => k > 0 && !double.IsPositiveInfinity(k));
        if (frames.Any(m => Spring(m.ConnectionAtStart) || Spring(m.ConnectionAtEnd)))
        {
            list.Add(SemiRigid);
        }

        if (model.HasConstraints)
        {
            list.Add(Constraints);
        }

        if (model.Members.Any(m => m.Foundation is { IsActive: true }))
        {
            list.Add(Foundation);
        }

        if (model.Solids.Any(s => s.IsHexahedron))
        {
            list.Add(Hexahedron);
        }

        if (model.BracingPairs.Count > 0 && analyses.OfType<StaticAnalysis>().Any())
        {
            list.Add(BracingPairs);
        }

        return list;
    }
}
