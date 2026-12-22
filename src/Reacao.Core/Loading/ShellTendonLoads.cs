using Reacao.Core.Model;

namespace Reacao.Core.Loading;

/// <summary>
/// Cabo de protensão numa laje ou parede de cascas: passa pelos nós de <paramref name="Path"/> (uma linha da malha),
/// afastado do plano médio de <paramref name="Eccentricities"/> (um valor por nó) na direção
/// <paramref name="Normal"/> (vetor unitário global; numa laje, o eixo Z para cima, com excentricidade negativa
/// quando o cabo passa abaixo do plano médio). <paramref name="JackingForce"/> é a força na ancoragem ativa, que é
/// o primeiro nó do caminho.
/// </summary>
public sealed record ShellTendon(IReadOnlyList<Node> Path, Vector3 Normal, IReadOnlyList<double> Eccentricities, double JackingForce)
{
    /// <summary>Coeficiente de atrito μ entre o cabo e a bainha (por radiano de desvio).</summary>
    public double CurvatureFriction { get; init; }

    /// <summary>Perda por ondulação parasita k, por unidade de comprimento.</summary>
    public double Wobble { get; init; }

    /// <summary>Fração das demais perdas (deformação imediata, fluência, retração, relaxação), de 0 a 1.</summary>
    public double OtherLosses { get; init; }

    /// <summary>Cravação da ancoragem (m); precisa de <see cref="AxialRigidity"/>.</summary>
    public double AnchorSlip { get; init; }

    /// <summary>Rigidez axial do cabo, Ep·Ap (kN), para a cravação.</summary>
    public double AxialRigidity { get; init; }

    /// <summary>Macaco nas duas pontas: cada trecho fica com a maior força das duas ancoragens.</summary>
    public bool BothEnds { get; init; }

    /// <summary>
    /// Cabo no plano das cascas (viga-parede, alma de viga modelada com cascas): para cada nó do caminho, os nós da
    /// malha alinhados com ele na direção <see cref="Normal"/>. A força de cada ponto do cabo é repartida entre os
    /// dois nós vizinhos dessa linha (regra da alavanca), em vez de ir ao nó do caminho com um momento, porque a
    /// casca não tem rigidez confiável ao giro em torno da própria normal.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Node>>? Columns { get; init; }
}

/// <summary>
/// Cargas equivalentes da protensão nas cascas (método das cargas equivalentes: Lin e Burns, Design of Prestressed
/// Concrete Structures; ABNT NBR 6118:2023, itens 9.6.3.3.2.2 e 11.3.3.5).
/// </summary>
public static class ShellTendonLoads
{
    /// <summary>
    /// Cargas equivalentes de um cabo em cascas: o cabo é a poligonal pelos pontos nó + excentricidade·normal; em
    /// cada ponto a força do cabo sobre o concreto é a diferença das trações dos dois trechos (nas ancoragens, a
    /// tração do único trecho), aplicada no ponto do cabo e levada ao nó com o momento da excentricidade. O conjunto
    /// é autoequilibrado. A força em cada trecho cai por atrito, P = P0·exp(−μ·α − k·s), com α o desvio angular
    /// acumulado (ABNT NBR 6118:2014, item 9.6.3.3.2.2, forma exponencial); a cravação δ recua a força perto da ancoragem
    /// até o comprimento w em que a área entre a curva de atrito e o seu espelho vale Ep·Ap·δ (item 9.6.3.3.2.3).
    /// Devolve a força em cada trecho.
    /// </summary>
    public static IReadOnlyList<double> AddTo(LoadCase loadCase, ShellTendon tendon)
    {
        var count = tendon.Path.Count;
        if (count < 2 || tendon.Eccentricities.Count != count)
        {
            throw new ArgumentException("O cabo precisa de pelo menos dois nós e de uma excentricidade por nó.", nameof(tendon));
        }

        var normal = tendon.Normal.Normalized();
        var points = tendon.Path
            .Select((n, i) => new Vector3(n.X, n.Y, n.Z) + normal * tendon.Eccentricities[i])
            .ToArray();
        var directions = new Vector3[count - 1];
        var lengths = new double[count - 1];
        for (var i = 0; i + 1 < count; i++)
        {
            var d = points[i + 1] - points[i];
            lengths[i] = d.Length;
            if (lengths[i] <= 0)
            {
                throw new ArgumentException("Dois pontos seguidos do cabo coincidem.", nameof(tendon));
            }

            directions[i] = d * (1 / lengths[i]);
        }

        // Força no meio de cada trecho, de cada ancoragem ativa: atrito e cravação; com macaco nas duas pontas, a maior.
        var forces = FromAnchor(tendon, directions, lengths, reverse: false);
        if (tendon.BothEnds)
        {
            var other = FromAnchor(tendon, directions, lengths, reverse: true);
            for (var i = 0; i < forces.Length; i++)
            {
                forces[i] = Math.Max(forces[i], other[i]);
            }
        }

        for (var i = 0; i < forces.Length; i++)
        {
            forces[i] *= 1 - tendon.OtherLosses;
        }

        for (var i = 0; i < count; i++)
        {
            var force = Vector3.Zero;
            if (i < count - 1)
            {
                force += directions[i] * forces[i];
            }

            if (i > 0)
            {
                force -= directions[i - 1] * forces[i - 1];
            }

            if (tendon.Columns is { } columns)
            {
                // Posição de cada nó da linha, medida do nó do caminho na direção da normal.
                var origin = new Vector3(tendon.Path[i].X, tendon.Path[i].Y, tendon.Path[i].Z);
                var line = columns[i]
                    .Select(n => (Node: n, S: Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - origin, normal)))
                    .OrderBy(x => x.S)
                    .ToList();
                var e = tendon.Eccentricities[i];
                if (line.Count < 2 || e < line[0].S - 1e-9 || e > line[^1].S + 1e-9)
                {
                    throw new ArgumentException($"O cabo sai da linha de nós informada no ponto {i + 1} do caminho.", nameof(tendon));
                }

                var upper = Math.Max(1, line.FindIndex(x => x.S >= e - 1e-12));
                var (below, above) = (line[upper - 1], line[upper]);
                var share = (e - below.S) / (above.S - below.S);
                loadCase.Add(new NodalLoad(below.Node, force.X * (1 - share), force.Y * (1 - share), force.Z * (1 - share)));
                loadCase.Add(new NodalLoad(above.Node, force.X * share, force.Y * share, force.Z * share));
                continue;
            }

            var moment = Vector3.Cross(normal * tendon.Eccentricities[i], force);
            loadCase.Add(new NodalLoad(tendon.Path[i], force.X, force.Y, force.Z, moment.X, moment.Y, moment.Z));
        }

        return forces;
    }

    /// <summary>Força no meio de cada trecho, a partir da ancoragem do início (ou do fim): atrito e cravação.</summary>
    private static double[] FromAnchor(ShellTendon tendon, Vector3[] directions, double[] lengths, bool reverse)
    {
        var n = lengths.Length;
        var order = reverse ? Enumerable.Range(0, n).Reverse().ToArray() : Enumerable.Range(0, n).ToArray();
        var forces = new double[n];
        var middle = new double[n]; // distância da ancoragem ao meio do trecho
        double angle = 0, distance = 0;
        for (var k = 0; k < n; k++)
        {
            var i = order[k];
            if (k > 0)
            {
                angle += Math.Acos(Math.Clamp(Vector3.Dot(directions[order[k - 1]], directions[i]), -1, 1));
            }

            middle[i] = distance + lengths[i] / 2;
            forces[i] = tendon.JackingForce * Math.Exp(-tendon.CurvatureFriction * angle - tendon.Wobble * middle[i]);
            distance += lengths[i];
        }

        var slip = tendon.AnchorSlip * tendon.AxialRigidity;
        if (!(slip > 0))
        {
            return forces;
        }

        // Força da curva de atrito à distância s (constante por trecho, pelo meio dele) e área perdida até w.
        double At(double s)
        {
            var k = Array.FindIndex(order, i => middle[i] + lengths[i] / 2 >= s);
            return forces[order[k < 0 ? n - 1 : k]];
        }

        double Area(double w) => order.TakeWhile(i => middle[i] - lengths[i] / 2 < w)
            .Sum(i => 2 * Math.Max(0, forces[i] - At(w)) * (Math.Min(w, middle[i] + lengths[i] / 2) - (middle[i] - lengths[i] / 2)));
        if (Area(distance) <= slip)
        {
            // A cravação chega à outra ponta: espelho no cabo todo e a sobra igual ao longo dele.
            var end = At(distance);
            var rest = (slip - Area(distance)) / distance;
            return forces.Select(f => 2 * end - f - rest).ToArray();
        }

        double lo = 0, hi = distance;
        for (var iteration = 0; iteration < 100; iteration++)
        {
            var mid = (lo + hi) / 2;
            if (Area(mid) < slip) lo = mid; else hi = mid;
        }

        var w = (lo + hi) / 2;
        var fw = At(w);
        return forces.Select((f, i) => middle[i] < w ? Math.Min(f, 2 * fw - f) : f).ToArray();
    }
}
