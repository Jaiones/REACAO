using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Direção global do movimento da base.</summary>
public enum GroundDirection
{
    X = 0,
    Y = 1,
    Z = 2,
}

/// <summary>Regra de combinação das respostas modais máximas.</summary>
public enum ModalCombination
{
    /// <summary>Raiz quadrada da soma dos quadrados.</summary>
    Srss,

    /// <summary>Combinação quadrática completa (Wilson, Der Kiureghian e Bayo, 1981), com amortecimento igual nos modos.</summary>
    Cqc,

    /// <summary>Soma dos valores absolutos.</summary>
    Absolute,

    /// <summary>Método dos 10% da NRC (Regulatory Guide 1.92): soma em dobro os modos com frequências a menos de 10%.</summary>
    TenPercent,
}

/// <summary>
/// Espectro de resposta de pseudoaceleração: pares (período, aceleração), interpolação linear entre os pontos e
/// valor constante fora da faixa. <see cref="Scale"/> multiplica as acelerações (por exemplo, g).
/// </summary>
public sealed record ResponseSpectrum : IDesignSpectrum
{
    /// <summary>
    /// Espectro por pontos (período, aceleração), interpolado linearmente e constante fora do intervalo. Conferido na
    /// criação: listas não vazias e do mesmo tamanho, períodos finitos, não negativos e estritamente crescentes,
    /// acelerações e escala finitas.
    /// </summary>
    public ResponseSpectrum(IReadOnlyList<double> Periods, IReadOnlyList<double> Accelerations, double Scale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(Periods);
        ArgumentNullException.ThrowIfNull(Accelerations);
        if (Periods.Count == 0 || Periods.Count != Accelerations.Count)
        {
            throw new ArgumentException("O espectro precisa de períodos e acelerações em listas não vazias e do mesmo tamanho.");
        }

        if (Periods.Any(t => !double.IsFinite(t) || t < 0) || Accelerations.Any(a => !double.IsFinite(a)) || !double.IsFinite(Scale))
        {
            throw new ArgumentException("O espectro tem período negativo ou valor (período, aceleração ou escala) que não é um número finito.");
        }

        for (var i = 1; i < Periods.Count; i++)
        {
            if (!(Periods[i] > Periods[i - 1]))
            {
                throw new ArgumentException($"Os períodos do espectro precisam ser estritamente crescentes (ponto {i + 1}: {Periods[i]} depois de {Periods[i - 1]}).");
            }
        }

        this.Periods = Periods.ToArray();
        this.Accelerations = Accelerations.ToArray();
        this.Scale = Scale;
    }

    public IReadOnlyList<double> Periods { get; }

    public IReadOnlyList<double> Accelerations { get; }

    public double Scale { get; init; }

    /// <summary>Espectro constante.</summary>
    public static ResponseSpectrum Constant(double acceleration) =>
        new(new[] { 0.0, 1.0 }, new[] { acceleration, acceleration });

    double IDesignSpectrum.Acceleration(double period) => At(period);

    public double At(double period)
    {
        if (period <= Periods[0])
        {
            return Scale * Accelerations[0];
        }

        for (var i = 1; i < Periods.Count; i++)
        {
            if (period <= Periods[i])
            {
                var t = (period - Periods[i - 1]) / (Periods[i] - Periods[i - 1]);
                return Scale * (Accelerations[i - 1] + t * (Accelerations[i] - Accelerations[i - 1]));
            }
        }

        return Scale * Accelerations[^1];
    }
}

/// <summary>
/// Resultado da análise por espectro de resposta. Cada grandeza é o valor máximo provável (sempre positivo),
/// combinado a partir das respostas de cada modo; grandezas combinadas não guardam sinal nem equilíbrio entre si.
/// </summary>
public sealed class ResponseSpectrumResult
{
    private readonly IReadOnlyList<VibrationMode> _modes;
    private readonly double _damping;

    internal ResponseSpectrumResult(
        IReadOnlyList<VibrationMode> modes,
        IReadOnlyList<AnalysisResult> modalResponses,
        IReadOnlyList<double> spectralAccelerations,
        ModalCombination combination,
        double damping)
    {
        _modes = modes;
        ModalResponses = modalResponses;
        SpectralAccelerations = spectralAccelerations;
        Combination = combination;
        _damping = damping;
    }

    /// <summary>Resposta máxima de cada modo (com sinal), na ordem dos modos.</summary>
    public IReadOnlyList<AnalysisResult> ModalResponses { get; }

    /// <summary>Aceleração espectral lida para cada modo.</summary>
    public IReadOnlyList<double> SpectralAccelerations { get; }

    public ModalCombination Combination { get; }

    /// <summary>Combina uma grandeza qualquer tirada da resposta de cada modo.</summary>
    public double Combine(Func<AnalysisResult, double> quantity) =>
        Combine(ModalResponses.Select(quantity).ToArray());

    public NodeDisplacement Displacement(int nodeId)
    {
        var v = CombineMany(r => { var d = r.Displacement(nodeId); return new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz }; });
        return new NodeDisplacement(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public SupportReaction Reaction(int nodeId)
    {
        var v = CombineMany(r => { var d = r.Reaction(nodeId); return new[] { d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz }; });
        return new SupportReaction(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var v = CombineMany(r => { var d = r.InternalForcesAt(memberId, x); return new[] { d.N, d.Vy, d.Vz, d.T, d.My, d.Mz }; });
        return new InternalForces(x, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    private double[] CombineMany(Func<AnalysisResult, double[]> quantities)
    {
        var perMode = ModalResponses.Select(quantities).ToArray();
        return Enumerable.Range(0, perMode[0].Length).Select(c => Combine(perMode.Select(m => m[c]).ToArray())).ToArray();
    }

    private double Combine(double[] r)
    {
        var n = r.Length;
        switch (Combination)
        {
            case ModalCombination.Absolute:
                return r.Sum(Math.Abs);
            case ModalCombination.Srss:
                return Math.Sqrt(r.Sum(v => v * v));
            case ModalCombination.TenPercent:
            {
                var sum = r.Sum(v => v * v);
                for (var i = 0; i < n; i++)
                {
                    for (var j = i + 1; j < n; j++)
                    {
                        var fi = _modes[i].Frequency;
                        var fj = _modes[j].Frequency;
                        if (Math.Abs(fj - fi) <= 0.1 * Math.Min(fi, fj))
                        {
                            sum += 2 * Math.Abs(r[i] * r[j]);
                        }
                    }
                }

                return Math.Sqrt(sum);
            }

            default:
            {
                var sum = 0.0;
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        sum += Correlation(_modes[i].AngularFrequency, _modes[j].AngularFrequency) * r[i] * r[j];
                    }
                }

                return Math.Sqrt(Math.Max(sum, 0));
            }
        }
    }

    /// <summary>Coeficiente de correlação da CQC para amortecimento igual nos dois modos.</summary>
    private double Correlation(double wi, double wj)
    {
        if (wi == wj)
        {
            return 1.0;
        }

        var r = wj / wi;
        var z = _damping;
        return 8 * z * z * (1 + r) * Math.Pow(r, 1.5)
            / (Math.Pow(1 - r * r, 2) + 4 * z * z * r * Math.Pow(1 + r, 2));
    }
}

/// <summary>
/// Análise sísmica por espectro de resposta: para cada modo, a deformada máxima é φ·Γ·Sa(T)/ω², e as respostas
/// modais são combinadas por SRSS, CQC, soma absoluta ou pelo método dos 10%.
/// Referências: Chopra, Dynamics of Structures (análise espectral, cap. 13); Wilson, Der Kiureghian e Bayo (1981)
/// para a CQC; U.S. NRC Regulatory Guide 1.92 para o método dos 10%. A ABNT NBR 15421 prevê a análise sísmica pelo
/// método espectral.
/// </summary>
public static class ResponseSpectrumAnalysis
{
    /// <param name="modal">Resultado da análise modal (todos os modos dele entram).</param>
    /// <param name="spectrum">Espectro de pseudoaceleração, já na unidade do modelo (use Scale para g).</param>
    /// <param name="direction">Direção do movimento da base.</param>
    /// <param name="damping">Fração do amortecimento crítico, usada na CQC.</param>
    public static ResponseSpectrumResult Run(
        ModalResult modal,
        IDesignSpectrum spectrum,
        GroundDirection direction,
        ModalCombination combination = ModalCombination.Cqc,
        double damping = 0.05)
    {
        var model = modal.Model ?? throw new ArgumentException("O resultado modal não veio de ModalAnalysis.Run.", nameof(modal));
        var responses = new List<AnalysisResult>();
        var accelerations = new List<double>();
        foreach (var mode in modal.Modes)
        {
            var sa = spectrum.Acceleration(mode.Period);
            var amplitude = mode.Participation[(int)direction] * sa / mode.Eigenvalue;
            var q = mode.Vector.Select(v => v * amplitude).ToArray();
            responses.Add(ModalAnalysis.Recover(model, modal.Stiffness, q));
            accelerations.Add(sa);
        }

        return new ResponseSpectrumResult(modal.Modes, responses, accelerations, combination, damping);
    }

    /// <summary>
    /// Caso sísmico: o espectro em cada direção com fator não nulo (análise espectral acima) e as direções somadas
    /// por SRSS ou pela regra dos 100/30 (<see cref="SeismicCase.Directions"/>).
    /// </summary>
    public static SeismicResult Run(ModalResult modal, SeismicCase seismic, ModalCombination combination = ModalCombination.Cqc)
    {
        ArgumentNullException.ThrowIfNull(seismic);
        var directions = new List<(GroundDirection, ResponseSpectrumResult)>();
        for (var d = 0; d < 3; d++)
        {
            var factor = seismic.Factors[d];
            if (factor != 0)
            {
                directions.Add(((GroundDirection)d, Run(modal, new Scaled(seismic.Spectrum, factor), (GroundDirection)d, combination, seismic.Damping)));
            }
        }

        if (directions.Count == 0)
        {
            throw new ArgumentException($"O caso sísmico \"{seismic.Name}\" não tem nenhuma direção com fator.", nameof(seismic));
        }

        return new SeismicResult(seismic, directions);
    }

    private sealed record Scaled(IDesignSpectrum Spectrum, double Factor) : IDesignSpectrum
    {
        public double Acceleration(double period) => Factor * Spectrum.Acceleration(period);
    }
}

/// <summary>
/// Resultado de um caso sísmico: a resposta de cada direção (já combinada entre os modos) e a soma das direções.
/// Como no <see cref="ResponseSpectrumResult"/>, cada grandeza é um máximo provável, sempre positivo.
/// Regras: SRSS das direções (Chopra, Dynamics of Structures, 4ª ed., seção 13.9) ou 100/30 (Rosenblueth e
/// Contreras, 1977).
/// </summary>
public sealed class SeismicResult : IResultState
{
    internal SeismicResult(SeismicCase seismic, IReadOnlyList<(GroundDirection Direction, ResponseSpectrumResult Result)> directions)
    {
        Case = seismic;
        Directions = directions;
    }

    public SeismicCase Case { get; }

    /// <summary>Resposta de cada direção que entrou.</summary>
    public IReadOnlyList<(GroundDirection Direction, ResponseSpectrumResult Result)> Directions { get; }

    /// <summary>Combina uma grandeza qualquer tirada da resposta de cada modo, nos modos e depois nas direções.</summary>
    public double Combine(Func<AnalysisResult, double> quantity) =>
        Sum(Directions.Select(d => d.Result.Combine(quantity)).ToArray());

    /// <summary>
    /// Fator dos deslocamentos: Cd/I quando o espectro informa Cd (<see cref="SpectrumParameterKeys"/>), senão 1. Os esforços e
    /// as reações não mudam.
    /// </summary>
    public double DisplacementFactor => SpectrumParameterKeys.DisplacementFactor(Case.Spectrum);

    public NodeDisplacement Displacement(int nodeId)
    {
        var f = DisplacementFactor;
        var v = Many(r => { var d = r.Displacement(nodeId); return new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz }; });
        return new NodeDisplacement(nodeId, f * v[0], f * v[1], f * v[2], f * v[3], f * v[4], f * v[5]);
    }

    public SupportReaction Reaction(int nodeId)
    {
        var v = Many(r => { var d = r.Reaction(nodeId); return new[] { d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz }; });
        return new SupportReaction(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var v = Many(r => { var d = r.InternalForcesAt(memberId, x); return new[] { d.N, d.Vy, d.Vz, d.T, d.My, d.Mz }; });
        return new InternalForces(x, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public ShellForces Shell(int shellId)
    {
        var v = Many(r => ShellParts.Select(p => r.Combine(a => p(a.Shell(shellId)))).ToArray());
        return new ShellForces(shellId, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
    }

    private static readonly Func<ShellForces, double>[] ShellParts =
        [s => s.Nx, s => s.Ny, s => s.Nxy, s => s.Mx, s => s.My, s => s.Mxy, s => s.Qx, s => s.Qy];

    private double[] Many(Func<ResponseSpectrumResult, double[]> quantities)
    {
        var perDirection = Directions.Select(d => quantities(d.Result)).ToArray();
        return Enumerable.Range(0, perDirection[0].Length).Select(c => Sum(perDirection.Select(p => p[c]).ToArray())).ToArray();
    }

    private double Sum(double[] r) => Case.Directions == DirectionCombination.Srss
        ? Math.Sqrt(r.Sum(v => v * v))
        : Enumerable.Range(0, r.Length).Max(i => r[i] + 0.3 * r.Where((_, j) => j != i).Sum());
}
