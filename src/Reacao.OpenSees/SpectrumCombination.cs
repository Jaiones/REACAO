using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>
/// Combinação das respostas modais do espectro, com as mesmas regras do <see cref="ResponseSpectrumResult"/> do motor
/// (SRSS, CQC com amortecimento igual nos modos, soma absoluta e método dos 10%), aplicada às respostas de cada modo de
/// qualquer um dos motores. Cada motor entra com as próprias frequências. Referências: Chopra, Dynamics of Structures
/// (cap. 13); Wilson, Der Kiureghian e Bayo (1981) para a CQC; U.S. NRC Regulatory Guide 1.92 para os 10%.
/// </summary>
public static class SpectrumCombination
{
    /// <summary>
    /// Resposta combinada, no formato de <see cref="EngineStaticResult"/>: deslocamentos, reações e esforços nas pontas
    /// (valores positivos). Entram só os nós, apoios e barras presentes em todos os modos.
    /// </summary>
    /// <param name="modes">Resposta máxima de cada modo, com sinal.</param>
    /// <param name="omegas">Frequência angular de cada modo.</param>
    public static EngineStaticResult Combine(
        SpectrumRequest request,
        IReadOnlyList<(IReadOnlyDictionary<int, NodeDisplacement> Displacements, IReadOnlyDictionary<int, SupportReaction> Reactions, IReadOnlyDictionary<int, MemberEndForces> EndForces)> modes,
        IReadOnlyList<double> omegas)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (modes.Count == 0 || modes.Count != omegas.Count)
        {
            throw new ArgumentException("Uma resposta e uma frequência por modo.");
        }

        Dictionary<int, T> Each<T>(Func<int, IReadOnlyDictionary<int, T>> table, Func<T, double[]> values, Func<int, double[], T> create)
        {
            var result = new Dictionary<int, T>();
            foreach (var id in table(0).Keys.Where(id => Enumerable.Range(1, modes.Count - 1).All(k => table(k).ContainsKey(id))))
            {
                var perMode = Enumerable.Range(0, modes.Count).Select(k => values(table(k)[id])).ToArray();
                result[id] = create(id, Enumerable.Range(0, perMode[0].Length)
                    .Select(c => Combine(perMode.Select(m => m[c]).ToArray(), omegas, request.Combination, request.Damping)).ToArray());
            }

            return result;
        }

        return new EngineStaticResult(
            request.Name,
            Each(k => modes[k].Displacements, d => new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz }, (id, v) => new NodeDisplacement(id, v[0], v[1], v[2], v[3], v[4], v[5])),
            Each(k => modes[k].Reactions, d => new[] { d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz }, (id, v) => new SupportReaction(id, v[0], v[1], v[2], v[3], v[4], v[5])),
            Each(k => modes[k].EndForces, f => new[] { f.FxI, f.FyI, f.FzI, f.MxI, f.MyI, f.MzI, f.FxJ, f.FyJ, f.FzJ, f.MxJ, f.MyJ, f.MzJ },
                (id, v) => new MemberEndForces(id, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11])));
    }

    /// <summary>Combina os valores máximos de uma grandeza, um por modo.</summary>
    public static double Combine(IReadOnlyList<double> r, IReadOnlyList<double> omegas, ModalCombination combination, double damping)
    {
        var n = r.Count;
        switch (combination)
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
                        // A frequência em Hz é ω/2π nos dois modos: a razão de 10% vale igual com ω.
                        if (Math.Abs(omegas[j] - omegas[i]) <= 0.1 * Math.Min(omegas[i], omegas[j]))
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
                        sum += Correlation(omegas[i], omegas[j], damping) * r[i] * r[j];
                    }
                }

                return Math.Sqrt(Math.Max(sum, 0));
            }
        }
    }

    private static double Correlation(double wi, double wj, double z)
    {
        if (wi == wj)
        {
            return 1.0;
        }

        var r = wj / wi;
        return 8 * z * z * (1 + r) * Math.Pow(r, 1.5) / (Math.Pow(1 - r * r, 2) + 4 * z * z * r * Math.Pow(1 + r, 2));
    }
}
