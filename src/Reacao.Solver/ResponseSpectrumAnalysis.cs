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
public sealed record ResponseSpectrum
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
        ResponseSpectrum spectrum,
        GroundDirection direction,
        ModalCombination combination = ModalCombination.Cqc,
        double damping = 0.05)
    {
        var model = modal.Model ?? throw new ArgumentException("O resultado modal não veio de ModalAnalysis.Run.", nameof(modal));
        var responses = new List<AnalysisResult>();
        var accelerations = new List<double>();
        foreach (var mode in modal.Modes)
        {
            var sa = spectrum.At(mode.Period);
            var amplitude = mode.Participation[(int)direction] * sa / mode.Eigenvalue;
            var q = mode.Vector.Select(v => v * amplitude).ToArray();
            responses.Add(ModalAnalysis.Recover(model, modal.Stiffness, q));
            accelerations.Add(sa);
        }

        return new ResponseSpectrumResult(modal.Modes, responses, accelerations, combination, damping);
    }
}
