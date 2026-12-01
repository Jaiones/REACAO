using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Variáveis de história de uma fibra (o significado de cada uma é da lei do material).</summary>
internal readonly record struct FiberState(double A, double B, double C);

/// <summary>
/// Lei tensão × deformação uniaxial de uma fibra (tração positiva), com descarga: o aço guarda a deformação plástica
/// (encruamento cinemático, com efeito Bauschinger) e o concreto guarda a maior compressão atingida e a deformação
/// residual, descarregando com o módulo inicial.
/// </summary>
public abstract record UniaxialMaterial
{
    /// <summary>
    /// Verdadeiro = a fibra flui e retrai quando a barra recebe propriedades de fluência (construção em etapas com
    /// grandes deslocamentos). Vale para o concreto (<see cref="Concrete"/> e <see cref="NoTension"/>); o aço e a lei
    /// elástica não fluem, a menos que se escreva <c>with { Creeps = true }</c>.
    /// </summary>
    public bool Creeps { get; init; }

    /// <summary>Módulo inicial (tangente na origem), que converte a tensão em deformação de fluência.</summary>
    internal double InitialModulus => Evaluate(0, default).Tangent;

    internal abstract (double Stress, double Tangent, FiberState State) Evaluate(double strain, FiberState committed);

    /// <summary>Resposta de uma fibra virgem (carregamento crescente a partir do zero).</summary>
    internal (double Stress, double Tangent) Evaluate(double strain)
    {
        var (stress, tangent, _) = Evaluate(strain, default);
        return (stress, tangent);
    }

    /// <summary>Tensões ao longo de uma história de deformações (cada valor parte do estado deixado pelo anterior).</summary>
    public IReadOnlyList<double> StressHistory(IEnumerable<double> strains)
    {
        var state = default(FiberState);
        var result = new List<double>();
        foreach (var strain in strains)
        {
            var (stress, _, next) = Evaluate(strain, state);
            state = next;
            result.Add(stress);
        }

        return result;
    }

    public static UniaxialMaterial Elastic(double modulus) => new ElasticLaw(modulus);

    /// <summary>
    /// Aço bilinear: módulo E até a tensão de escoamento fy, depois encruamento com a razão dada (0 = patamar). Na
    /// descarga volta com o módulo E; o encruamento é cinemático (a faixa elástica tem sempre 2·fy), conforme o
    /// algoritmo de retorno de Simo e Hughes, Computational Inelasticity, 1998, cap. 1.
    /// </summary>
    public static UniaxialMaterial ElasticPlastic(double modulus, double yieldStress, double hardeningRatio = 0) =>
        new BilinearLaw(modulus, yieldStress, hardeningRatio);

    /// <summary>
    /// Concreto com diagrama parábola-retângulo na compressão (ABNT NBR 6118:2014, item 8.2.10.1, com n = 2): tensão
    /// de pico <paramref name="strength"/> (positiva; use 0,85·fcd no dimensionamento ou fcm na avaliação), deformação
    /// ε_c2 no início do patamar e ε_cu no esmagamento, depois do qual a fibra não resiste. Na tração é elástico com
    /// o módulo tangente inicial até <paramref name="tensileStrength"/> e depois fissura. Com
    /// <paramref name="tensileUltimateStrain"/> nulo a tensão cai a zero de uma vez (para sempre); com um valor
    /// positivo, cai em linha reta até zero nessa deformação (amolecimento, que representa a contribuição do concreto
    /// entre fissuras), e a descarga de uma fibra fissurada volta em linha reta à origem.
    /// Na descarga da compressão a tensão cai pela reta de módulo inicial até zero, deixando deformação residual; na
    /// recarga volta pela mesma reta até a envoltória.
    /// </summary>
    public static UniaxialMaterial Concrete(
        double strength, double peakStrain = 0.002, double ultimateStrain = 0.0035, double tensileStrength = 0,
        double tensileUltimateStrain = 0) =>
        new ConcreteLaw(strength, peakStrain, ultimateStrain, tensileStrength, tensileUltimateStrain) { Creeps = true };

    /// <summary>
    /// Concreto com amolecimento à tração regularizado pela energia de fratura <paramref name="fractureEnergy"/>
    /// (força por comprimento; da ordem de 0,1 kN/m): em cada elemento de casca em camadas a deformação em que a
    /// tensão de tração chega a zero é 2·Gf/(ft·h), com h o tamanho do elemento, de modo que a energia gasta para
    /// abrir a fissura não depende da malha (modelo da faixa de fissuração; Bažant e Oh, "Crack band theory for
    /// fracture of concrete", Matériaux et Constructions, 1983, citado de memória). Nas fibras de barras, h é o
    /// comprimento que cada ponto de integração representa (L/6 nas pontas e 2L/3 no meio do elemento).
    /// </summary>
    public static UniaxialMaterial ConcreteWithFractureEnergy(
        double strength, double tensileStrength, double fractureEnergy, double peakStrain = 0.002, double ultimateStrain = 0.0035)
    {
        if (tensileStrength <= 0 || fractureEnergy <= 0)
        {
            throw new ArgumentException("Resistência à tração e energia de fratura positivas.");
        }

        return new ConcreteLaw(strength, peakStrain, ultimateStrain, tensileStrength, 2 * fractureEnergy / tensileStrength)
        {
            FractureEnergy = fractureEnergy,
            Creeps = true,
        };
    }

    /// <summary>A lei ajustada a um elemento de tamanho <paramref name="size"/> (regularização do amolecimento).</summary>
    internal virtual UniaxialMaterial ForLength(double size) => this;

    /// <summary>Material elástico só na compressão (concreto fissurado sem resistência à tração, estádio II).</summary>
    public static UniaxialMaterial NoTension(double modulus) => new NoTensionLaw(modulus) { Creeps = true };

    private sealed record NoTensionLaw(double Modulus) : UniaxialMaterial
    {
        internal override (double, double, FiberState) Evaluate(double strain, FiberState committed) =>
            strain <= 0 ? (Modulus * strain, Modulus, committed) : (0, 0, committed);
    }

    private sealed record ElasticLaw(double Modulus) : UniaxialMaterial
    {
        internal override (double, double, FiberState) Evaluate(double strain, FiberState committed) => (Modulus * strain, Modulus, committed);
    }

    /// <summary>Estado: A = deformação plástica, B = tensão de recuo (centro da faixa elástica).</summary>
    private sealed record BilinearLaw(double Modulus, double YieldStress, double Ratio) : UniaxialMaterial
    {
        internal override (double, double, FiberState) Evaluate(double strain, FiberState committed)
        {
            var trial = Modulus * (strain - committed.A);
            var relative = trial - committed.B;
            var excess = Math.Abs(relative) - YieldStress;
            if (excess < -1e-12 * YieldStress)
            {
                return (trial, Modulus, committed);
            }

            // Fibra parada sobre o escoamento (incremento nulo): vale a rigidez de carga, que é a continuação mais
            // provável; se ela descarregar, a iteração seguinte volta ao módulo elástico.
            excess = Math.Max(excess, 0);

            var hardening = Ratio > 0 ? Ratio * Modulus / (1 - Ratio) : 0.0;
            var slip = excess / (Modulus + hardening) * Math.Sign(relative);
            return (trial - Modulus * slip, Ratio * Modulus, new FiberState(committed.A + slip, committed.B + hardening * slip, 0));
        }
    }

    /// <summary>
    /// Estado: A = maior compressão atingida (deformação, negativa), B = deformação residual, C = maior deformação de
    /// tração atingida depois de fissurar, medida de B (zero = não fissurou).
    /// </summary>
    private sealed record ConcreteLaw(double Strength, double PeakStrain, double UltimateStrain, double TensileStrength, double TensileUltimateStrain = 0) : UniaxialMaterial
    {
        public double FractureEnergy { get; init; }

        internal override UniaxialMaterial ForLength(double size)
        {
            if (FractureEnergy <= 0)
            {
                return this;
            }

            // A deformação final não pode ficar abaixo da de fissuração: elemento grande demais para a energia dada
            // vira ruptura quase frágil (e o resultado volta a depender da malha).
            var cracking = TensileStrength * PeakStrain / (2 * Strength);
            return this with { TensileUltimateStrain = Math.Max(2 * FractureEnergy / (TensileStrength * size), 1.001 * cracking) };
        }

        internal override (double, double, FiberState) Evaluate(double strain, FiberState committed)
        {
            var initial = 2 * Strength / PeakStrain;
            if (strain < committed.A)
            {
                // Envoltória de compressão.
                var c = -strain;
                double stress, tangent;
                if (c > UltimateStrain)
                {
                    (stress, tangent) = (0, 0);
                }
                else if (c >= PeakStrain)
                {
                    (stress, tangent) = (-Strength, 0);
                }
                else
                {
                    var r = 1 - c / PeakStrain;
                    (stress, tangent) = (-Strength * (1 - r * r), 2 * Strength * r / PeakStrain);
                }

                return (stress, tangent, new FiberState(strain, strain - stress / initial, committed.C));
            }

            if (strain < committed.B)
            {
                // Descarga e recarga pela reta de módulo inicial.
                return (initial * (strain - committed.B), initial, committed);
            }

            var opening = strain - committed.B;
            var tension = initial * opening;
            if (TensileStrength <= 0)
            {
                // Exatamente no fechamento da fissura vale o módulo de compressão (rigidez inicial da seção virgem).
                return (0, opening <= 0 ? initial : 0, committed);
            }

            if (committed.C == 0 && tension <= TensileStrength)
            {
                return (tension, initial, committed);
            }

            // Fissurado: envoltória descendente até ε_tu (ou queda imediata) e descarga em linha reta para a origem.
            var cracking = TensileStrength / initial;
            double Envelope(double x) => TensileUltimateStrain > cracking && x < TensileUltimateStrain
                ? TensileStrength * (TensileUltimateStrain - x) / (TensileUltimateStrain - cracking)
                : 0.0;
            if (opening >= committed.C)
            {
                var falling = TensileUltimateStrain > cracking && opening < TensileUltimateStrain
                    ? -TensileStrength / (TensileUltimateStrain - cracking)
                    : 0.0;
                return (Envelope(Math.Max(opening, cracking)), falling, committed with { C = Math.Max(opening, cracking) });
            }

            var secant = Envelope(committed.C) / committed.C;
            return (secant * opening, secant, committed);
        }
    }
}

/// <summary>
/// Fibra de uma seção: cotas z e <see cref="Y"/> a partir do eixo de referência (eixos locais da barra), área e
/// material. Com todas as fibras em y = 0 a seção serve à flexão num plano só.
/// </summary>
public sealed record Fiber(double Z, double Area, UniaxialMaterial Material)
{
    /// <summary>Cota y local da fibra (flexão oblíqua).</summary>
    public double Y { get; init; }
}

/// <summary>
/// Seção discretizada em fibras para flexão (num plano ou oblíqua) com esforço normal: deformação
/// ε(y, z) = ε0 − κ·z − χ·y (κ positiva comprime o lado +z; χ positiva comprime o lado +y), N = Σσ·A,
/// M = −Σσ·A·z e M_lateral = −Σσ·A·y. Referência: Spacone, Filippou e Taucer, "Fibre beam-column model for
/// non-linear analysis of R/C frames", Earthquake Engineering and Structural Dynamics, 1996.
/// </summary>
public sealed class FiberSection
{
    public FiberSection(IEnumerable<Fiber> fibers)
    {
        Fibers = fibers.ToList();
        if (Fibers.Count == 0)
        {
            throw new ArgumentException("A seção precisa de pelo menos uma fibra.", nameof(fibers));
        }

        IsBiaxial = Fibers.Any(f => f.Y != 0);
    }

    public IReadOnlyList<Fiber> Fibers { get; }

    /// <summary>Verdadeiro quando há fibras fora do plano y = 0 (a seção resiste à flexão nos dois planos).</summary>
    public bool IsBiaxial { get; }

    /// <summary>
    /// Torção não linear (opcional): lei momento de torção (kN·m) × giro por unidade de comprimento (rad/m), somada
    /// à seção sem acoplamento com as fibras, como o agregador de seção do OpenSees (McKenna, Fenves e Scott; Marini e
    /// Spacone, "Analysis of reinforced concrete elements including shear effects", ACI Structural Journal, 2006). Por
    /// exemplo <c>UniaxialMaterial.ElasticPlastic(G·J, T_rd)</c>. Nula = torção elástica com G·J da barra.
    /// </summary>
    public UniaxialMaterial? TorsionLaw { get; init; }

    /// <summary>
    /// Cortante não linear em z local (opcional): lei cortante (kN) × distorção média γ, sem acoplamento com as
    /// fibras (agregador de seção). O módulo inicial da lei é a rigidez G·As que define a deformação por cortante do
    /// elemento. Nula = cortante elástico com a área de cisalhamento da seção da barra (ou viga de Euler-Bernoulli).
    /// </summary>
    public UniaxialMaterial? ShearLawZ { get; init; }

    /// <summary>Cortante não linear em y local (opcional), como <see cref="ShearLawZ"/>.</summary>
    public UniaxialMaterial? ShearLawY { get; init; }

    private FiberSection Same(IEnumerable<Fiber> fibers) =>
        new(fibers) { TorsionLaw = TorsionLaw, ShearLawZ = ShearLawZ, ShearLawY = ShearLawY };

    /// <summary>
    /// Retângulo de largura b (em y) e altura h (em z) centrado no eixo, em camadas iguais ao longo da altura. Com
    /// <paramref name="layersAcross"/> maior que 1 a largura também é dividida, para flexão oblíqua.
    /// </summary>
    public static FiberSection Rectangle(double width, double height, UniaxialMaterial material, int layers = 40, int layersAcross = 1)
    {
        var fibers = new List<Fiber>();
        var area = width * height / (layers * layersAcross);
        for (var i = 0; i < layers; i++)
        {
            for (var j = 0; j < layersAcross; j++)
            {
                fibers.Add(new Fiber(-height / 2 + (i + 0.5) * height / layers, area, material)
                {
                    Y = layersAcross == 1 ? 0 : -width / 2 + (j + 0.5) * width / layersAcross,
                });
            }
        }

        return new FiberSection(fibers);
    }

    /// <summary>A mesma seção com mais fibras (por exemplo, as barras de armadura).</summary>
    public FiberSection With(params Fiber[] more) => Same(Fibers.Concat(more));

    /// <summary>
    /// A seção com o amolecimento das fibras ajustado ao comprimento <paramref name="length"/> do trecho de barra que
    /// o ponto de integração representa (regularização pela energia de fratura; Coleman e Spacone, "Localization
    /// issues in force-based frame elements", J. Struct. Eng., 2001, citado de memória). Sem energia de fratura nas
    /// fibras, devolve a própria seção.
    /// </summary>
    internal FiberSection ForLength(double length)
    {
        var adjusted = Fibers.Select(f => f with { Material = f.Material.ForLength(length) }).ToList();
        return adjusted.Zip(Fibers).All(p => ReferenceEquals(p.First.Material, p.Second.Material)) ? this : Same(adjusted);
    }

    /// <summary>Seções regularizadas dos três pontos de Gauss-Lobatto de um elemento de comprimento L (pesos L/6, 2L/3, L/6).</summary>
    internal FiberSection[] ForPoints(double elementLength) =>
        new[] { 1.0 / 6, 2.0 / 3, 1.0 / 6 }.Select(w => ForLength(w * elementLength)).ToArray();

    /// <summary>Esforços e rigidez tangente [[∂N/∂ε0, ∂N/∂κ], [∂M/∂ε0, ∂M/∂κ]] para a deformação dada (seção virgem).</summary>
    public (double N, double M, double[,] Tangent) Response(double axialStrain, double curvature)
    {
        var (forces, d) = Evaluate(axialStrain, curvature, 0, null, null);
        return (forces[0], forces[1], new[,] { { d[0, 0], d[0, 1] }, { d[1, 0], d[1, 1] } });
    }

    /// <summary>Flexão oblíqua da seção virgem: esforço normal, os dois momentos e a rigidez tangente 3 × 3.</summary>
    public (double N, double M, double LateralMoment, double[,] Tangent) Response(double axialStrain, double curvature, double lateralCurvature)
    {
        var (forces, d) = Evaluate(axialStrain, curvature, lateralCurvature, null, null);
        return (forces[0], forces[1], forces[2], d);
    }

    /// <summary>
    /// Esforços [N, M, M_lateral] e rigidez tangente a partir do estado guardado de cada fibra (nulo = virgem); o
    /// estado novo de cada fibra é gravado em <paramref name="trial"/>.
    /// </summary>
    internal (double[] Forces, double[,] Tangent) Evaluate(
        double axialStrain, double curvature, double lateralCurvature, FiberState[]? committed, FiberState[]? trial,
        double[]? freeStrain = null, double[]? stresses = null)
    {
        var forces = new double[3];
        var d = new double[3, 3];
        for (var i = 0; i < Fibers.Count; i++)
        {
            var fiber = Fibers[i];
            // Deformação mecânica: a total menos a livre (fluência e retração da fibra).
            var (stress, tangent, state) = fiber.Material.Evaluate(
                axialStrain - curvature * fiber.Z - lateralCurvature * fiber.Y - (freeStrain is null ? 0 : freeStrain[i]),
                committed is null ? default : committed[i]);
            if (stresses is not null)
            {
                stresses[i] = stress;
            }

            if (trial is not null)
            {
                trial[i] = state;
            }

            double[] b = { 1, -fiber.Z, -fiber.Y };
            for (var r = 0; r < 3; r++)
            {
                forces[r] += stress * fiber.Area * b[r];
                for (var c = 0; c < 3; c++)
                {
                    d[r, c] += tangent * fiber.Area * b[r] * b[c];
                }
            }
        }

        return (forces, d);
    }

    /// <summary>
    /// Momento para uma curvatura, com o esforço normal dado: a deformação do eixo é achada por bissecção (o esforço
    /// normal cresce com ela), o que funciona também com as fibras no patamar.
    /// </summary>
    public double Moment(double curvature, double axial = 0) => Moments(curvature, 0, axial).M;

    /// <summary>Os dois momentos para um par de curvaturas, com o esforço normal dado (seção virgem).</summary>
    public (double M, double LateralMoment) Moments(double curvature, double lateralCurvature, double axial = 0)
    {
        double Normal(double strain) => Response(strain, curvature, lateralCurvature).N;
        double lo = -1e-6, hi = 1e-6;
        while (Normal(lo) > axial)
        {
            lo *= 2;
            if (lo < -1e3)
            {
                throw new InvalidOperationException("A seção não resiste a este esforço normal de compressão nesta curvatura.");
            }
        }

        while (Normal(hi) < axial)
        {
            hi *= 2;
            if (hi > 1e3)
            {
                throw new InvalidOperationException("A seção não resiste a este esforço normal de tração nesta curvatura.");
            }
        }

        for (var iteration = 0; iteration < 200; iteration++)
        {
            var mid = (lo + hi) / 2;
            if (Normal(mid) < axial)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var response = Response((lo + hi) / 2, curvature, lateralCurvature);
        return (response.M, response.LateralMoment);
    }
}

/// <summary>Opções da análise de pórtico com seções de fibras.</summary>
public sealed record FiberFrameOptions
{
    /// <summary>Número de elementos em que cada barra é dividida.</summary>
    public int Divisions { get; init; } = 8;

    /// <summary>Número de passos de cada trecho do carregamento.</summary>
    public int Steps { get; init; } = 20;

    /// <summary>
    /// Nó de controle: quando informado, a análise é por controle de deslocamento (o fator de carga é incógnita) e
    /// segue além da carga máxima; nulo = controle de carga até o fator 1.
    /// </summary>
    public Node? ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 = Ux, 1 = Uy, 2 = Uz, 3 = Rx, 4 = Ry, 5 = Rz.</summary>
    public int ControlComponent { get; init; } = 2;

    /// <summary>Deslocamento de controle no fim da análise (com sinal).</summary>
    public double TargetDisplacement { get; init; }

    /// <summary>
    /// Carregamento cíclico: valores a visitar em sequência, cada trecho em <see cref="Steps"/> passos — deslocamentos
    /// de controle quando há <see cref="ControlNode"/>, fatores de carga quando não há. Nulo = um trecho só, até
    /// <see cref="TargetDisplacement"/> (ou até o fator de carga 1).
    /// </summary>
    public IReadOnlyList<double>? Path { get; init; }

    /// <summary>
    /// Rótulas plásticas de comprimento definido: para as barras listadas, a seção de fibras vale só nos trechos de
    /// comprimento (início, fim) a partir de cada extremidade, e o resto da barra fica elástico. É a rótula com
    /// interação N–M (nos dois eixos, se a seção for biaxial) e com o encruamento do material das fibras. Barras
    /// não listadas têm fibras no comprimento todo.
    /// </summary>
    public IReadOnlyDictionary<Member, (double AtStart, double AtEnd)>? HingeZones { get; init; }

    /// <summary>
    /// Efeitos de 2ª ordem (P-Δ e P-δ): a rigidez geométrica de cada elemento entra com o esforço normal das suas
    /// seções. Vale para deslocamentos moderados; com a barra dividida em vários elementos, capta a flambagem
    /// inelástica e a amplificação dos momentos.
    /// </summary>
    public bool SecondOrder { get; init; }

    public double Tolerance { get; init; } = 1e-8;
    public int MaxIterations { get; init; } = 60;
}

/// <summary>Estado convergido de um passo da análise com fibras.</summary>
/// <param name="Sections">Por barra: esforço normal e momento (flexão em z local) nas seções de integração, do início ao fim.</param>
public sealed record FiberStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, IReadOnlyList<(double X, double N, double M)>> Sections)
{
    /// <summary>Por barra: momento da flexão em y local (flexão oblíqua) nas mesmas seções de <see cref="Sections"/>.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<double>> LateralMoments { get; init; } = new Dictionary<int, IReadOnlyList<double>>();
}

/// <summary>
/// Plasticidade distribuída em pórticos planos e espaciais: cada barra é dividida em elementos de viga (deslocamento
/// axial linear e transversais cúbicos nos dois planos; torção elástica) com a seção de fibras integrada em três
/// pontos de Gauss-Lobatto (as duas pontas e o meio), de modo que as seções mais solicitadas são amostradas. Cada
/// fibra guarda a sua história, o que permite descarga e carregamento cíclico. Não linearidade só do material;
/// deslocamentos pequenos. O elemento é formulado em deslocamentos: dentro de cada elemento o equilíbrio vale em
/// média, e a carga de colapso converge por cima com o refinamento (cerca de 1,4% acima com 24 elementos por barra e
/// 0,4% com 96). Barras sem seção de fibras ficam elásticas. Cargas nos nós e uniformes nas barras.
/// </summary>
public static class FiberFrameAnalysis
{
    private const int Dof = 6;
    private const int DenseLimit = 600;
    private static readonly double[] Points = { -1, 0, 1 };
    private static readonly double[] Weights = { 1.0 / 3, 4.0 / 3, 1.0 / 3 };

    private sealed class Element
    {
        public required Member Member { get; init; }
        public required int A { get; init; }
        public required int B { get; init; }
        public required double Start { get; init; }
        public FiberSection? Section { get; init; }

        /// <summary>Seção de cada ponto de integração, com o amolecimento regularizado pelo comprimento do ponto.</summary>
        public FiberSection[] Points { get; set; } = Array.Empty<FiberSection>();
        public FiberState[][] Committed { get; set; } = Array.Empty<FiberState[]>();
        public FiberState[][] Trial { get; set; } = Array.Empty<FiberState[]>();

        /// <summary>Estado das leis de torção e de cortante (z e y) da seção, constantes no elemento.</summary>
        public FiberState[] SpringCommitted { get; } = new FiberState[3];
        public FiberState[] SpringTrial { get; } = new FiberState[3];
    }

    public static IReadOnlyList<FiberStep> Run(
        StructuralModel model, LoadCase loadCase, IReadOnlyDictionary<Member, FiberSection> sections, FiberFrameOptions? options = null)
    {
        options ??= new FiberFrameOptions();
        var foreign = Core.Validation.ModelValidator.ValidateLoadCase(model, loadCase);
        if (foreign.Count > 0)
        {
            throw new InvalidModelException(foreign);
        }

        var plane = model.Space == ModelSpace.PlaneXZ;
        if (model.Shells.Count + model.Solids.Count > 0 || model.HasConstraints)
        {
            throw new NotSupportedException("A análise com fibras vale para pórticos (planos ou espaciais), sem cascas, sólidos nem restrições entre nós.");
        }

        if (loadCase.IncludeSelfWeight || loadCase.DistributedLoads.Count + loadCase.PointLoads.Count + loadCase.PointMoments.Count
            + loadCase.DistributedMoments.Count + loadCase.TemperatureLoads.Count + loadCase.Elongations.Count + loadCase.SupportDisplacements.Count > 0)
        {
            throw new NotSupportedException("A análise com fibras aceita cargas nos nós e cargas uniformes nas barras.");
        }

        // Malha: nós do modelo e nós internos das barras, com seis graus de liberdade globais por nó.
        var position = new List<Vector3>();
        var nodeIndex = new Dictionary<int, int>();
        foreach (var n in model.Nodes.OrderBy(n => n.Id))
        {
            nodeIndex[n.Id] = position.Count;
            position.Add(new Vector3(n.X, n.Y, n.Z));
        }

        var elements = new List<Element>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            if (m.Behavior != MemberBehavior.Frame || m.ConnectionAtStart != EndConnection.Rigid || m.ConnectionAtEnd != EndConnection.Rigid
                || m.SectionAtEnd is not null || !m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero || m.Foundation is { IsActive: true })
            {
                throw new NotSupportedException($"Barra {m.Id}: a análise com fibras aceita barras de pórtico prismáticas com ligações rígidas.");
            }

            sections.TryGetValue(m, out var section);
            (double AtStart, double AtEnd)? zone = options.HingeZones is not null && options.HingeZones.TryGetValue(m, out var z) ? z : null;
            var start = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var end = new Vector3(m.End.X, m.End.Y, m.End.Z);
            var previous = nodeIndex[m.Start.Id];
            for (var i = 1; i <= options.Divisions; i++)
            {
                int next;
                if (i == options.Divisions)
                {
                    next = nodeIndex[m.End.Id];
                }
                else
                {
                    next = position.Count;
                    position.Add(start + (end - start) * ((double)i / options.Divisions));
                }

                var middle = m.Length * (i - 0.5) / options.Divisions;
                var inZone = zone is not { } limits || middle < limits.AtStart || middle > m.Length - limits.AtEnd;
                var element = new Element
                {
                    Member = m, A = previous, B = next, Start = m.Length * (i - 1) / options.Divisions, Section = inZone ? section : null,
                };
                if (element.Section is { } fibers)
                {
                    element.Points = fibers.ForPoints(m.Length / options.Divisions);
                    element.Committed = Enumerable.Range(0, 3).Select(_ => new FiberState[fibers.Fibers.Count]).ToArray();
                    element.Trial = Enumerable.Range(0, 3).Select(_ => new FiberState[fibers.Fibers.Count]).ToArray();
                }

                elements.Add(element);
                previous = next;
            }
        }

        var size = Dof * position.Count;
        var restrained = new bool[size];
        var springs = new double[size];
        if (plane)
        {
            for (var n = 0; n < position.Count; n++)
            {
                restrained[Dof * n + 1] = restrained[Dof * n + 3] = restrained[Dof * n + 5] = true;
            }
        }

        foreach (var s in model.Supports)
        {
            if (s.Axes is not null)
            {
                throw new NotSupportedException("A análise com fibras não aceita apoios inclinados.");
            }

            var a = Dof * nodeIndex[s.Node.Id];
            for (var c = 0; c < Dof; c++)
            {
                if (s.Fixes[c])
                {
                    restrained[a + c] = true;
                }
                else if (!restrained[a + c])
                {
                    springs[a + c] = s.Springs[c];
                }
            }
        }

        // Cargas de referência.
        var reference = new double[size];
        foreach (var nl in loadCase.NodalLoads)
        {
            var a = Dof * nodeIndex[nl.Node.Id];
            var values = new[] { nl.Fx, nl.Fy, nl.Fz, nl.Mx, nl.My, nl.Mz };
            for (var c = 0; c < Dof; c++)
            {
                reference[a + c] += values[c];
            }
        }

        var uniform = loadCase.UniformLoads.ToLookup(l => l.Member);
        var axes = model.Members.ToDictionary(m => m.Id, m => m.LocalAxes());
        foreach (var e in elements)
        {
            var r = axes[e.Member.Id];
            var length = (position[e.B] - position[e.A]).Length;
            foreach (var load in uniform[e.Member])
            {
                if (load.Projected)
                {
                    throw new NotSupportedException("A análise com fibras não aceita carga por comprimento projetado.");
                }

                // Carga por comprimento nos eixos locais.
                var q = new double[3];
                if (load.Direction is LoadDirection.LocalX or LoadDirection.LocalY or LoadDirection.LocalZ)
                {
                    q[load.Direction == LoadDirection.LocalX ? 0 : load.Direction == LoadDirection.LocalY ? 1 : 2] = load.Value;
                }
                else
                {
                    var g = load.Direction == LoadDirection.GlobalX ? 0 : load.Direction == LoadDirection.GlobalY ? 1 : 2;
                    for (var i = 0; i < 3; i++)
                    {
                        q[i] = r[i, g] * load.Value;
                    }
                }

                // Forças nodais consistentes: dw/dx = −θy e dv/dx = +θz.
                var fl = new double[12];
                for (var c = 0; c < 3; c++)
                {
                    fl[c] = fl[6 + c] = q[c] * length / 2;
                }

                fl[4] = -q[2] * length * length / 12;
                fl[10] = q[2] * length * length / 12;
                fl[5] = q[1] * length * length / 12;
                fl[11] = -q[1] * length * length / 12;
                AddToGlobal(reference, fl, r, e.A, e.B);
            }
        }

        if (plane && Enumerable.Range(0, position.Count).Any(n => reference[Dof * n + 1] != 0 || reference[Dof * n + 3] != 0 || reference[Dof * n + 5] != 0))
        {
            throw new NotSupportedException("Carga fora do plano numa análise plana.");
        }

        var free = Enumerable.Range(0, size).Where(d => !restrained[d]).ToArray();
        var freeIndex = Enumerable.Repeat(-1, size).ToArray();
        for (var i = 0; i < free.Length; i++)
        {
            freeIndex[free[i]] = i;
        }

        var u = new double[size];
        var sectionState = new Dictionary<int, List<(double X, double N, double M)>>();
        var lateralState = new Dictionary<int, List<double>>();
        var initialTangent = new Dictionary<FiberSection, double[,]>();

        (SparseMatrix K, double[] Internal) Assemble()
        {
            var k = new SparseMatrix(size);
            var inner = new double[size];
            sectionState.Clear();
            lateralState.Clear();
            foreach (var e in elements)
            {
                var m = e.Member;
                var r = axes[m.Id];
                var length = (position[e.B] - position[e.A]).Length;
                // Deslocamentos locais (u, v, w, θx, θy, θz) de cada ponta.
                var local = new double[12];
                for (var block = 0; block < 4; block++)
                {
                    var offset = Dof * (block < 2 ? e.A : e.B) + 3 * (block % 2);
                    for (var i = 0; i < 3; i++)
                    {
                        local[3 * block + i] = r[i, 0] * u[offset] + r[i, 1] * u[offset + 1] + r[i, 2] * u[offset + 2];
                    }
                }

                var fl = new double[12];
                var kl = new double[12, 12];
                var factors = m.Modifiers ?? new StiffnessModifiers();
                var ea = m.Material.ElasticModulus * m.Section.Area * factors.Axial;
                var ei = m.Material.ElasticModulus * m.Section.InertiaY * factors.BendingY;
                var eiz = m.Material.ElasticModulus * m.Section.InertiaZ * factors.BendingZ;
                var gj = m.Material.ShearModulus * m.Section.TorsionConstant * factors.Torsion;
                if (!sectionState.TryGetValue(m.Id, out var states))
                {
                    sectionState[m.Id] = states = new List<(double, double, double)>();
                    lateralState[m.Id] = new List<double>();
                }

                // Torção: elástica, ou pela lei da seção (giro por unidade de comprimento constante no elemento).
                var twist = (local[9] - local[3]) / length;
                var torque = gj * twist;
                var torsionTangent = gj;
                if (e.Section?.TorsionLaw is { } torsionLaw)
                {
                    (torque, torsionTangent, e.SpringTrial[0]) = torsionLaw.Evaluate(twist, e.SpringCommitted[0]);
                    torsionTangent = Math.Max(torsionTangent, 1e-6 * torsionLaw.InitialModulus);
                }

                fl[3] -= torque;
                fl[9] += torque;
                kl[3, 3] += torsionTangent / length;
                kl[9, 9] += torsionTangent / length;
                kl[3, 9] -= torsionTangent / length;
                kl[9, 3] -= torsionTangent / length;

                // Deformação por cortante (elástica): funções de forma interdependentes da viga de Timoshenko, com
                // Φ = 12·E·I/(G·As·L²) pela rigidez inicial da seção (Przemieniecki, Theory of Matrix Structural
                // Analysis, 1968, cap. 5). Sem área de cisalhamento na seção, Φ = 0 (viga de Euler-Bernoulli).
                var shearModulus = m.Material.ShearModulus;
                var lawZ = e.Section?.ShearLawZ;
                var lawY = e.Section?.ShearLawY;
                var rigidityZ = lawZ?.InitialModulus ?? shearModulus * m.Section.ShearAreaZ * factors.ShearZ;
                var rigidityY = lawY?.InitialModulus ?? shearModulus * m.Section.ShearAreaY * factors.ShearY;
                double Phi(double bending, double rigidity) => rigidity > 0 ? 12 * bending / (rigidity * length * length) : 0.0;
                double[,]? start0 = null;
                if (e.Section is { } fiberSection)
                {
                    if (!initialTangent.TryGetValue(fiberSection, out start0))
                    {
                        initialTangent[fiberSection] = start0 = fiberSection.Evaluate(0, 0, 0, null, null).Tangent;
                    }
                }

                var phiZ = Phi(start0 is null ? ei : start0[1, 1], rigidityZ);
                var phiY = Phi(start0 is null || !e.Section!.IsBiaxial ? eiz : start0[2, 2], rigidityY);
                foreach (var (phi, rigidity, law, slot, translation, rotation, sign) in new[]
                {
                    (phiZ, rigidityZ, lawZ, 1, 2, 4, -1.0),
                    (phiY, rigidityY, lawY, 2, 1, 5, 1.0),
                })
                {
                    if (phi == 0)
                    {
                        continue;
                    }

                    // γ = Φ/(1 + Φ)·[(t2 − t1)/L − (φ1 + φ2)/2], com φ = sinal·θ a inclinação da seção.
                    var bs = new double[12];
                    var factor = phi / (1 + phi);
                    bs[translation] = -factor / length;
                    bs[translation + 6] = factor / length;
                    bs[rotation] = bs[rotation + 6] = -factor * sign / 2;
                    var gamma = 0.0;
                    for (var i = 0; i < 12; i++)
                    {
                        gamma += bs[i] * local[i];
                    }

                    var shear = rigidity * gamma;
                    var shearTangent = rigidity;
                    if (law is not null)
                    {
                        (shear, shearTangent, e.SpringTrial[slot]) = law.Evaluate(gamma, e.SpringCommitted[slot]);
                        shearTangent = Math.Max(shearTangent, 1e-6 * rigidity);
                    }

                    for (var i = 0; i < 12; i++)
                    {
                        fl[i] += length * shear * bs[i];
                        for (var j = 0; j < 12; j++)
                        {
                            kl[i, j] += length * shearTangent * bs[i] * bs[j];
                        }
                    }
                }

                var axialSum = 0.0;
                for (var g = 0; g < 3; g++)
                {
                    var xi = Points[g];
                    // ε0 = (u2 − u1)/L; κ = w″ e χ = v″ pelas funções de Hermite (corrigidas pelo cortante).
                    var b = new double[3, 12];
                    b[0, 0] = -1 / length;
                    b[0, 6] = 1 / length;
                    b[1, 2] = 6 * xi / (length * length * (1 + phiZ));
                    b[1, 4] = -(3 * xi - 1 - phiZ) / (length * (1 + phiZ));
                    b[1, 8] = -6 * xi / (length * length * (1 + phiZ));
                    b[1, 10] = -(3 * xi + 1 + phiZ) / (length * (1 + phiZ));
                    b[2, 1] = 6 * xi / (length * length * (1 + phiY));
                    b[2, 5] = (3 * xi - 1 - phiY) / (length * (1 + phiY));
                    b[2, 7] = -6 * xi / (length * length * (1 + phiY));
                    b[2, 11] = (3 * xi + 1 + phiY) / (length * (1 + phiY));
                    var strain = new double[3];
                    for (var row = 0; row < 3; row++)
                    {
                        for (var i = 0; i < 12; i++)
                        {
                            strain[row] += b[row, i] * local[i];
                        }
                    }

                    double[] forces;
                    double[,] d;
                    if (e.Section is not { } section)
                    {
                        forces = new[] { ea * strain[0], ei * strain[1], eiz * strain[2] };
                        d = new[,] { { ea, 0, 0 }, { 0, ei, 0 }, { 0, 0, eiz } };
                    }
                    else
                    {
                        (forces, d) = e.Points[g].Evaluate(strain[0], strain[1], strain[2], e.Committed[g], e.Trial[g]);
                        var d0 = start0!;

                        if (!section.IsBiaxial)
                        {
                            // Seção com as fibras num plano só: a flexão no outro plano fica elástica.
                            forces[2] = eiz * strain[2];
                            d[2, 2] = eiz;
                        }

                        // Piso na rigidez tangente (não altera as forças): mantém o sistema regular quando todas as
                        // fibras da seção estão no patamar.
                        for (var i = 0; i < 3; i++)
                        {
                            d[i, i] = Math.Max(d[i, i], 1e-6 * (i == 2 && !section.IsBiaxial ? eiz : d0[i, i]));
                        }
                    }

                    axialSum += Weights[g] / 2 * forces[0];
                    states.Add((e.Start + (xi + 1) / 2 * length, forces[0], forces[1]));
                    lateralState[m.Id].Add(forces[2]);
                    var weight = Weights[g] * length / 2;
                    for (var i = 0; i < 12; i++)
                    {
                        for (var row = 0; row < 3; row++)
                        {
                            if (b[row, i] == 0)
                            {
                                continue;
                            }

                            fl[i] += weight * b[row, i] * forces[row];
                            for (var j = 0; j < 12; j++)
                            {
                                for (var column = 0; column < 3; column++)
                                {
                                    kl[i, j] += weight * b[row, i] * d[row, column] * b[column, j];
                                }
                            }
                        }
                    }
                }

                if (options.SecondOrder && axialSum != 0)
                {
                    // Rigidez geométrica consistente nos dois planos, com o esforço normal médio do elemento
                    // (tração positiva): N/(30·L)·[36, 3L, −36, 3L; 3L, 4L², −3L, −L²; …] em (t1, φ1, t2, φ2).
                    foreach (var (translation, rotation, sign) in new[] { (2, 4, -1.0), (1, 5, 1.0) })
                    {
                        int[] dofs = { translation, rotation, translation + 6, rotation + 6 };
                        double[] signs = { 1, sign, 1, sign };
                        double l2 = length * length, c = axialSum / (30 * length);
                        double[,] kg =
                        {
                            { 36, 3 * length, -36, 3 * length },
                            { 3 * length, 4 * l2, -3 * length, -l2 },
                            { -36, -3 * length, 36, -3 * length },
                            { 3 * length, -l2, -3 * length, 4 * l2 },
                        };
                        for (var i = 0; i < 4; i++)
                        {
                            for (var j = 0; j < 4; j++)
                            {
                                var value = c * kg[i, j] * signs[i] * signs[j];
                                kl[dofs[i], dofs[j]] += value;
                                fl[dofs[i]] += value * local[dofs[j]];
                            }
                        }
                    }
                }

                AddToGlobal(inner, fl, r, e.A, e.B);
                // K global = Tᵀ·kl·T, bloco 3 × 3 a bloco.
                for (var bi = 0; bi < 4; bi++)
                {
                    var oi = Dof * (bi < 2 ? e.A : e.B) + 3 * (bi % 2);
                    for (var bj = 0; bj < 4; bj++)
                    {
                        var oj = Dof * (bj < 2 ? e.A : e.B) + 3 * (bj % 2);
                        for (var i = 0; i < 3; i++)
                        {
                            for (var j = 0; j < 3; j++)
                            {
                                var sum = 0.0;
                                for (var p = 0; p < 3; p++)
                                {
                                    for (var q = 0; q < 3; q++)
                                    {
                                        sum += r[p, i] * kl[3 * bi + p, 3 * bj + q] * r[q, j];
                                    }
                                }

                                if (sum != 0)
                                {
                                    k[oi + i, oj + j] += sum;
                                }
                            }
                        }
                    }
                }
            }

            for (var dof = 0; dof < size; dof++)
            {
                if (springs[dof] != 0)
                {
                    inner[dof] += springs[dof] * u[dof];
                    k[dof, dof] += springs[dof];
                }
            }

            return (k, inner);
        }

        double[] Solve(SparseMatrix k, double[] rhs)
        {
            if (free.Length <= DenseLimit)
            {
                var reduced = new double[free.Length, free.Length];
                for (var i = 0; i < free.Length; i++)
                {
                    foreach (var (column, value) in k.Row(free[i]))
                    {
                        if (freeIndex[column] >= 0)
                        {
                            reduced[i, freeIndex[column]] = value;
                        }
                    }
                }

                return DenseLu.Solve(reduced, rhs);
            }

            var sparse = new SparseMatrix(free.Length);
            for (var i = 0; i < free.Length; i++)
            {
                foreach (var (column, value) in k.Row(free[i]))
                {
                    if (freeIndex[column] >= 0)
                    {
                        sparse[i, freeIndex[column]] = value;
                    }
                }
            }

            return ComplexSkyline.Solve(sparse, null, rhs).Select(x => x.Real).ToArray();
        }

        var control = -1;
        if (options.ControlNode is { } controlNode)
        {
            if (options.ControlComponent is < 0 or > 5)
            {
                throw new ArgumentException("O componente de controle vai de 0 (Ux) a 5 (Rz).");
            }

            control = freeIndex[Dof * nodeIndex[controlNode.Id] + options.ControlComponent];
            if (control < 0)
            {
                throw new ArgumentException("O deslocamento de controle está impedido por apoio.");
            }
        }

        var path = options.Path ?? new[] { control < 0 ? 1.0 : options.TargetDisplacement };
        var loadVector = free.Select(d => reference[d]).ToArray();
        var scale = Math.Max(reference.Max(Math.Abs), double.Epsilon);
        var results = new List<FiberStep>();
        var lambda = 0.0;
        var origin = 0.0;
        var forceScale = 0.0;
        double[] inner = Array.Empty<double>();

        // Leva o controle (ou o fator de carga) até o valor dado; se não convergir, devolve tudo ao estado anterior.
        bool Advance(double target)
        {
            var savedU = (double[])u.Clone();
            var savedLambda = lambda;
            if (control < 0)
            {
                lambda = target;
            }

            for (var iteration = 1; iteration <= options.MaxIterations; iteration++)
            {
                var (k, internalForces) = Assemble();
                inner = internalForces;
                var residual = free.Select(d => lambda * reference[d] - internalForces[d]).ToArray();
                var controlError = control < 0 ? 0.0 : target - u[free[control]];
                var reaction = Enumerable.Range(0, size).Where(d => restrained[d]).Select(d => Math.Abs(internalForces[d])).DefaultIfEmpty(0).Max();
                forceScale = Math.Max(forceScale, Math.Max(Math.Abs(lambda) * scale, reaction));
                if (iteration > 1 && residual.DefaultIfEmpty(0).Max(Math.Abs) <= options.Tolerance * forceScale
                    && Math.Abs(controlError) <= 1e-12 * Math.Max(1.0, Math.Abs(target)))
                {
                    // Passo aceito: o estado de cada fibra passa a ser o ponto de partida do passo seguinte.
                    foreach (var e in elements.Where(e => e.Section is not null))
                    {
                        for (var g = 0; g < 3; g++)
                        {
                            e.Trial[g].CopyTo(e.Committed[g], 0);
                        }

                        e.SpringTrial.CopyTo(e.SpringCommitted, 0);
                    }

                    return true;
                }

                // Newton que vai convergir fecha em poucas iterações; se ainda está longe, é melhor dividir o passo.
                if (iteration > 12 && residual.DefaultIfEmpty(0).Max(Math.Abs) > 1e-3 * forceScale)
                {
                    break;
                }

                double[] delta;
                try
                {
                    var byResidual = Solve(k, residual);
                    if (control < 0)
                    {
                        delta = byResidual;
                    }
                    else
                    {
                        // Controle de deslocamento: δu = δu_r + δλ·δu_t, com δλ tal que o nó de controle chegue ao alvo.
                        var byLoad = Solve(k, loadVector);
                        var change = (controlError - byResidual[control]) / byLoad[control];
                        lambda += change;
                        delta = byResidual.Select((x, i) => x + change * byLoad[i]).ToArray();
                    }
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                for (var i = 0; i < free.Length; i++)
                {
                    u[free[i]] += delta[i];
                }
            }

            savedU.CopyTo(u, 0);
            lambda = savedLambda;
            return false;
        }

        // Passo que não converge é dividido em dois, até dez vezes: com a descarga das fibras o Newton pode oscilar
        // entre a rigidez de carga e a de descarga quando o passo é grande.
        void Reach(double from, double to, int depth)
        {
            if (Advance(to))
            {
                return;
            }

            if (depth >= 10)
            {
                throw new InvalidOperationException(
                    control < 0
                        ? $"A análise com fibras não convergiu no passo {results.Count + 1}: a estrutura chegou à carga de colapso. Use o controle de deslocamento para seguir a curva."
                        : $"A análise com fibras não convergiu no passo {results.Count + 1}, mesmo dividindo o passo.");
            }

            var middle = (from + to) / 2;
            Reach(from, middle, depth + 1);
            Reach(middle, to, depth + 1);
        }

        foreach (var destination in path)
        {
            for (var step = 1; step <= options.Steps; step++)
            {
                Reach(origin + (destination - origin) * (step - 1) / options.Steps, origin + (destination - origin) * step / options.Steps, 0);
                var factor = lambda;
                var forcesNow = inner;
                var displacements = model.Nodes.ToDictionary(
                    n => n.Id,
                    n =>
                    {
                        var a = Dof * nodeIndex[n.Id];
                        return new NodeDisplacement(n.Id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
                    });
                var reactions = model.Supports.ToDictionary(
                    s => s.Node.Id,
                    s =>
                    {
                        var a = Dof * nodeIndex[s.Node.Id];
                        double R(int c) => s.Fixes[c] ? forcesNow[a + c] - factor * reference[a + c] : -springs[a + c] * u[a + c];
                        return new SupportReaction(s.Node.Id, R(0), R(1), R(2), R(3), R(4), R(5));
                    });
                results.Add(new FiberStep(
                    lambda, displacements, reactions,
                    sectionState.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(double, double, double)>)kv.Value.ToList()))
                {
                    LateralMoments = lateralState.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<double>)kv.Value.ToList()),
                });
            }

            origin = destination;
        }

        return results;
    }

    /// <summary>Soma ao vetor global as forças locais de um elemento (12 componentes), girando cada bloco de três.</summary>
    private static void AddToGlobal(double[] global, double[] local, double[,] r, int a, int b)
    {
        for (var block = 0; block < 4; block++)
        {
            var offset = Dof * (block < 2 ? a : b) + 3 * (block % 2);
            for (var i = 0; i < 3; i++)
            {
                for (var p = 0; p < 3; p++)
                {
                    global[offset + i] += r[p, i] * local[3 * block + p];
                }
            }
        }
    }
}
