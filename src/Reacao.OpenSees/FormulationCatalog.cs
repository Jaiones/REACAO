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
    private static readonly BookReference Batoz = new("batoz-bathe-ho-1980", "BATOZ, J.-L.; BATHE, K.-J.; HO, L.-W.", "A study of three-node triangular plate bending elements", null, "International Journal for Numerical Methods in Engineering, v. 15, n. 12", 1980, null, "1771–1812", true);
    private static readonly BookReference Spacone = new("spacone-1996", "SPACONE, E.; FILIPPOU, F. C.; TAUCER, F. F.", "Fibre beam–column model for non-linear analysis of R/C frames: Part I. Formulation", null, "Earthquake Engineering and Structural Dynamics, v. 25, n. 7", 1996, null, "711–725", true);
    private static readonly BookReference Neuenhofer = new("neuenhofer-filippou-1997", "NEUENHOFER, A.; FILIPPOU, F. C.", "Evaluation of nonlinear frame finite-element models", null, "Journal of Structural Engineering (ASCE), v. 123, n. 7", 1997, null, "958–966", true);
    private static readonly BookReference ScottFenves = new("scott-fenves-2006", "SCOTT, M. H.; FENVES, G. L.", "Plastic hinge integration methods for force-based beam–column elements", null, "Journal of Structural Engineering (ASCE), v. 132, n. 2", 2006, null, "244–252", true);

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
        "2ª ordem: P-Delta com P-δ × transformação P-Delta × corrotacional",
        "Second order: P-Delta with P-δ × P-Delta transformation × corotational",
        "Rigidez geométrica consistente da barra, com o esforço normal iterado: inclui o efeito global (P-Δ, deslocamento relativo das pontas) e o local (P-δ, curvatura da barra entre os nós). Deslocamentos pequenos.",
        "A ponte exporta a transformação geométrica PDelta, que só tem o P-Δ da corda. A transformação Corotational é não linear completa (grandes deslocamentos) e também não tem o P-δ dentro de um elemento elástico.",
        "Com uma barra por pilar, o OpenSees despreza a perda de rigidez à flexão da barra comprimida entre os nós, e o Reação não. Os dois convergem para a mesma solução quando as barras comprimidas são divididas: o P-δ de uma barra vira P-Δ das barras menores. É a diferença esperada, não erro; para comparar, divida os pilares em 4 ou mais.",
        "With one element per column OpenSees ignores the loss of bending stiffness of the compressed member between nodes (P-δ); Reação includes it. Both converge to the same solution as compressed members are subdivided.",
        "Pilar em balanço com P = 0,5·Pcr (docs/estudo-opensees.md): com 1 elemento, o OpenSees erra −14,5% no deslocamento do topo e o Reação −0,35%; com 4, −1,3% e −0,002%; com 8, −0,3% e −0,0001%.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.ReactionMoment, ComparedQuantity.EndMoment, ComparedQuantity.EndForce },
        new[] { Cook142, TimoshenkoGere, McGuire, Crisfield });

    /// <summary>Flambagem linear: só o Reação tem.</summary>
    public static FormulationDifference Buckling { get; } = new(
        "flambagem",
        "Flambagem linear: o OpenSees não tem a análise de autovalores",
        "Linear buckling: OpenSees has no eigenvalue buckling analysis",
        "Autovalores de (K + λ·Kg)·φ = 0, com a rigidez geométrica dos esforços do caso de carga em análise linear.",
        "Não tem a análise. A carga crítica só sai de uma análise não linear incremental, que inclui as deformações anteriores à flambagem.",
        "A flambagem linear é uma análise própria do Reação; por isso o modo OpenSees fica bloqueado quando ela é pedida. A conferência independente possível é a 2ª ordem: perto da carga crítica os deslocamentos crescem sem limite nos dois motores.",
        "Linear buckling is specific to Reação; OpenSees mode is blocked when it is requested. Second-order analysis is the available cross-check.",
        "Sem comparação direta.",
        new[] { ComparedQuantity.BucklingFactor },
        new[] { Cook145, TimoshenkoGere });

    /// <summary>Massa das barras: consistente × concentrada.</summary>
    public static FormulationDifference Mass { get; } = new(
        "massa",
        "Massa das barras: consistente × concentrada",
        "Member mass: consistent × lumped",
        "Massa consistente com as funções de forma da barra (padrão) ou concentrada: metade da massa da barra em cada nó, só nas translações.",
        "Massa concentrada por padrão (-mass); consistente com -cMass. A ponte exporta a mesma opção escolhida no Reação.",
        "A massa consistente acopla translações e rotações e dá frequências por cima; a concentrada dá por baixo. As duas convergem com o refino. Na concentrada os dois motores têm a mesma matriz. Na consistente, as parcelas axial e de flexão são iguais; a inércia de torção da barra não: o Reação usa o momento polar de inércia da seção, ρ·(Iy + Iz), e o OpenSees usa a constante de torção J no lugar dele. Em seção circular (J = Iy + Iz) os dois coincidem; em perfil aberto, em que J é centenas de vezes menor, os modos de torção das barras saem em frequência muito mais alta no OpenSees. A ponte só exporta a massa consistente em barras contínuas, sem rótula, ligação semirrígida, cortante nem trecho rígido.",
        "Consistent mass couples translations and rotations and overestimates frequencies; lumped mass underestimates them; both converge with refinement. Lumped matrices are identical. In the consistent matrix, axial and bending terms are identical, but torsional inertia is not: Reação uses the polar moment of inertia, OpenSees uses the torsion constant J. They match for circular sections and differ for open sections.",
        "Concentrada: nulo. Consistente: nulo nos modos de flexão e axiais e em seção circular; em perfil aberto os modos de torção das barras mudam de lugar (balanço de 4 m do teste da ponte: 1º modo de torção a 75,8 rad/s no Reação, exato 75,3; no OpenSees ele sai da faixa dos primeiros modos).",
        new[] { ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { Cook133 });

    /// <summary>Cascas: MITC4 × DKT.</summary>
    public static FormulationDifference Shell { get; } = new(
        "casca",
        "Cascas: quadrilátero MITC4 × triângulo e placa fina DKT",
        "Shells: MITC4 quadrilateral × DKT triangle and thin plate",
        "Quadrilátero de Mindlin com interpolação mista do cortante (o mesmo princípio do MITC4), triângulo e opção de placa fina (Kirchhoff discreto).",
        "ShellMITC4 (quadrilátero espesso), ShellDKGQ e ShellDKGT (placa fina de Kirchhoff discreto, quadrilátero e triângulo).",
        "O MITC4 inclui a deformação por cortante transversal e evita o travamento por interpolação mista; os elementos DKT impõem a hipótese de Kirchhoff em pontos discretos e desprezam o cortante. Em placa fina os dois convergem para o mesmo resultado; em placa espessa o DKT fica mais rígido. No estudo comparativo o quadrilátero do Reação coincidiu com o ShellMITC4 em 10⁻¹³. Esta versão da ponte ainda não exporta cascas.",
        "MITC4 includes transverse shear and avoids locking by mixed interpolation; DKT elements impose Kirchhoff's hypothesis at discrete points. They converge for thin plates. Shells are not exported in this version of the bridge.",
        "Quadrilátero × ShellMITC4: 10⁻¹³ na placa apoiada do estudo. MITC4 × DKT: depende da relação vão/espessura e da malha.",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation },
        new[] { BatheDvorkin, DvorkinBathe, Batoz });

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
        "A ponte usa equalDOF, rigidDiaphragm e rigidLink com o tratamento Transformation, também exato, que aceita uma restrição por nó dependente e não aceita restrições encadeadas. Muitos modelos publicados ligam nós por molas elásticas muito rígidas (penalidade).",
        "A eliminação e a transformação impõem a restrição exatamente. A penalidade troca a restrição por uma mola rígida: sobra uma flexibilidade pequena e a matriz fica mal condicionada se a mola for rígida demais. Ao comparar o Reação com um modelo do OpenSees feito à mão com molas de 10⁹, espera-se desvio pequeno, que some quando a mola é enrijecida.",
        "Elimination and transformation enforce the constraint exactly. Penalty replaces it with a stiff spring, leaving a small flexibility. Published OpenSees models with 1e9 springs differ slightly from an exact constraint.",
        "Pela ponte: nulo. Contra os pórticos SMF originais (molas de 10⁹): até 0,02% nos quatro primeiros períodos e 0,05% nos demais (docs/benchmarks.md).",
        new[] { ComparedQuantity.Translation, ComparedQuantity.Period, ComparedQuantity.ModeShape },
        new[] { Cook9 });

    /// <summary>Todas as diferenças catalogadas.</summary>
    public static IReadOnlyList<FormulationDifference> All { get; } = new[] { Shear, SecondOrder, Buckling, Mass, Shell, Fibers, SemiRigid, Constraints };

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

        return list;
    }
}
