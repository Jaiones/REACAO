using Reacao.Core.Model;
using static Reacao.Solver.LinearStaticAnalysis;

namespace Reacao.Solver;

/// <summary>
/// Conferência de estabilidade que vale para muitas combinações de uma vez. K + K_g(N) só cresce (na ordem das matrizes
/// simétricas) quando cada esforço normal e cada membrana crescem no sentido da tração: se ela é positiva definida para uma
/// envoltória mais comprimida que todas, é para cada combinação coberta. A envoltória é alargada com folga conforme as
/// combinações chegam; a que ela não cobre é conferida sozinha.
/// </summary>
internal sealed class StabilityBound(StructuralModel model)
{
    /// <summary>Parte do maior esforço somada à folga (barra quase descarregada numa combinação e não na outra).</summary>
    private const double Floor = 0.05;

    /// <summary>Folga em fração do esforço da combinação; cai à metade quando a envoltória larga não é estável.</summary>
    private double _margin = 1;

    private readonly Member[] _members = [.. model.Members.OrderBy(m => m.Id)];
    private readonly object _gate = new();
    private double[]? _confirmed;

    /// <summary>Fatorações feitas para conferir (cada uma custa uma resolução do sistema inteiro).</summary>
    internal int Confirmations { get; private set; }
    // Envoltória (mínimo por barra e por casca) da 1ª ordem das combinações que ainda vão chegar; nula depois que não se confirmou.
    private double[]? _expected;

    /// <summary>Verdadeiro quando a rigidez com estes esforços é positiva definida; falso = não se sabe, confira a combinação.</summary>
    public bool Covers(LoadCase loadCase, CaseData data, FactorCache shared, Linear.Cholesky nearby,
        IReadOnlyDictionary<int, double> axial, IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)> membrane,
        IReadOnlyDictionary<int, ShellForces[]> membraneNodes)
    {
        return Covers(loadCase, data, shared, nearby, Lowest(axial, membrane, membraneNodes));
    }

    /// <summary>O mesmo com a normal de cada barra e a menor membrana principal de cada casca já no vetor.</summary>
    public bool Covers(LoadCase loadCase, CaseData data, FactorCache shared, Linear.Cholesky nearby, double[] lowest)
    {
        lock (_gate)
        {
            if (Inside(lowest))
            {
                return true;
            }

            if (_margin < 0.1)
            {
                return false;
            }

            // As combinações que ainda vêm entram na mesma envoltória: uma fatoração cobre todas, em vez de uma por
            // combinação que chega fora dela. Se essa envoltória não for estável, segue-se só com a desta.
            if (_expected is { } expected && expected.Length == lowest.Length && !Inside(expected))
            {
                if (Confirm(Wider(Wider(_confirmed, expected), lowest), loadCase, data, shared, nearby))
                {
                    return true;
                }

                _expected = null;
            }

            if (Confirm(Wider(_confirmed, lowest), loadCase, data, shared, nearby))
            {
                return true;
            }

            _margin /= 2;
            return false;
        }
    }

    /// <summary>Avisa os esforços de 1ª ordem de uma combinação que ainda vai ser conferida.</summary>
    public void Expect(double[] lowest)
    {
        lock (_gate)
        {
            if (_expected is null)
            {
                _expected = (double[])lowest.Clone();
                return;
            }

            for (var i = 0; i < lowest.Length; i++)
            {
                _expected[i] = Math.Min(_expected[i], lowest[i]);
            }
        }
    }

    /// <summary><paramref name="bound"/> (se houver) alargada para cobrir <paramref name="lowest"/> com a folga.</summary>
    private double[] Wider(double[]? bound, double[] lowest)
    {
        var wider = new double[lowest.Length];
        var bars = model.Members.Count;
        var (barFloor, shellFloor) = (Floor * Largest(lowest.AsSpan(0, bars)), Floor * Largest(lowest.AsSpan(bars)));
        for (var i = 0; i < wider.Length; i++)
        {
            wider[i] = Math.Min(bound?[i] ?? double.PositiveInfinity, lowest[i] - _margin * Math.Abs(lowest[i]) - _margin * (i < bars ? barFloor : shellFloor));
        }

        return wider;
    }

    private bool Inside(double[] lowest)
    {
        for (var i = 0; i < lowest.Length; i++)
        {
            if (_confirmed is null || !(lowest[i] >= _confirmed[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static double Largest(ReadOnlySpan<double> values)
    {
        var largest = 0.0;
        foreach (var v in values)
        {
            largest = Math.Max(largest, Math.Abs(v));
        }

        return largest;
    }

    /// <summary>Normal de cada barra e, por casca, a menor membrana principal nos nós (quadrilátero) ou no centro.</summary>
    private double[] Lowest(IReadOnlyDictionary<int, double> axial, IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)> membrane,
        IReadOnlyDictionary<int, ShellForces[]> membraneNodes)
    {
        var values = new double[model.Members.Count + model.Shells.Count];
        var k = 0;
        foreach (var m in _members)
        {
            values[k++] = axial[m.Id];
        }

        foreach (var s in model.Shells)
        {
            var c = membrane[s.Id];
            values[k++] = membraneNodes[s.Id] is { Length: 4 } nodes ? nodes.Min(n => Principal(n.Nx, n.Ny, n.Nxy)) : Principal(c.Nx, c.Ny, c.Nxy);
        }

        return values;
    }

    internal static double Principal(double nx, double ny, double nxy) => (nx + ny) / 2 - Math.Sqrt((nx - ny) * (nx - ny) / 4 + nxy * nxy);

    private bool Confirm(double[] bound, LoadCase loadCase, CaseData data, FactorCache shared, Linear.Cholesky nearby)
    {
        var axial = _members.Select((m, i) => (m.Id, N: bound[i])).ToDictionary(x => x.Id, x => x.N);
        // Mesma membrana nas duas direções e sem distorção, constante na casca: abaixo de qualquer uma com essa principal.
        var membrane = model.Shells.Select((s, i) => (s.Id, N: bound[axial.Count + i])).ToDictionary(x => x.Id, x => (x.N, x.N, 0.0));
        Confirmations++;
        RunOnce(model, loadCase, new SolveOptions { Case = data, Shared = shared, AxialForces = axial, ShellMembrane = membrane, AssembleOnly = true }, out var snapshot);
        if (snapshot.Stiffness.Size != nearby.Size || !Linear.Definiteness.Confirm(snapshot.Stiffness, nearby))
        {
            return false;
        }

        _confirmed = bound;
        return true;
    }
}
