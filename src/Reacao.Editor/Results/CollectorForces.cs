using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Normal das vigas coletoras que o diafragma rígido esconde (Tamboli, 3. ed., cap. 7, forças de transferência; AISC 360-22,
/// I7, diafragmas e coletores). No cálculo, a força que fecha o equilíbrio do nó vem do vínculo do diafragma; na obra ela chega
/// pela viga. Em cada linha de vigas com contraventamento: R_i = o que falta em cada nó ao longo da linha, a laje entrega
/// q = ΣR_i/L por igual ao longo dela, e a normal sobe R_i em cada nó e cai q por metro, com zero nas pontas da linha.
/// </summary>
/// <remarks>
/// shortcut: só as linhas com contraventamento de barras, e a laje ligada em todo o comprimento delas; pórtico rígido, parede e
/// viga que só empurra o piso na fachada ficam de fora. Ampliar quando um projeto com parede ou laje em faixa pedir.
/// </remarks>
internal sealed class CollectorForces
{
    private static readonly ConditionalWeakTable<ResultSet, Lazy<CollectorForces>> Cache = new();

    private readonly List<(double Ux, double Uy, List<(Member Beam, bool Forward)> Beams, List<(Node Node, List<Member> Members, bool Supported)> Nodes, HashSet<int> InDiaphragm)> _lines = [];
    private readonly HashSet<int> _beams = [];
    private readonly Dictionary<string, IResultState> _states = [];
    private readonly Dictionary<string, LoadCombination> _combinations = [];
    private readonly ConcurrentDictionary<string, Lazy<Dictionary<int, (double Start, double Slope)>>> _forces = new();

    public static CollectorForces Of(ResultSet set) => Cache.GetValue(set, s => new(() => new CollectorForces(s))).Value;

    /// <summary>Viga em que a força entra na verificação: as de aço; na de concreto, a laje moldada junto leva a força.</summary>
    public static bool Applies(Member m) => m.Material.Kind is MaterialKind.Steel or MaterialKind.Unspecified && m.Behavior != MemberBehavior.Truss && m.AxialLimit == AxialLimit.None;

    private CollectorForces(ResultSet set)
    {
        if (set.Model is not { } model || model.Diaphragms.Count == 0)
            return;
        var touching = model.Members.SelectMany(m => new[] { (Node: m.Start.Id, Member: m), (Node: m.End.Id, Member: m) }).ToLookup(t => t.Node, t => t.Member);
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        foreach (var (d, _, _, ux, uy, beams) in HiddenCollectors.Lines(model))
        {
            var inside = d.Nodes.Select(n => n.Id).ToHashSet();
            double At(Node n) => n.X * ux + n.Y * uy;
            var ordered = beams.Where(b => Applies(b) && !HiddenCollectors.IsBrace(model, b) && !_beams.Contains(b.Id))
                .Select(b => (Beam: b, Forward: At(b.End) > At(b.Start))).OrderBy(b => Math.Min(At(b.Beam.Start), At(b.Beam.End))).ToList();
            while (ordered.Count > 0)
            {
                // Trecho seguido de vigas: a ponta de uma é o começo da outra.
                var run = new List<(Member Beam, bool Forward)> { ordered[0] };
                ordered.RemoveAt(0);
                while (ordered.FindIndex(b => First(b) == Last(run[^1])) is >= 0 and var k)
                {
                    run.Add(ordered[k]);
                    ordered.RemoveAt(k);
                }

                _beams.UnionWith(run.Select(b => b.Beam.Id));
                int[] ids = [First(run[0]), .. run.Select(Last)];
                _lines.Add((ux, uy, run, ids.Select(id => (model.GetNode(id), touching[id].ToList(), supported.Contains(id))).ToList(), inside));
            }
        }

        if (_lines.Count == 0)
            return;
        foreach (var s in set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null))
            _states[s.Name] = s.State!;
        foreach (var c in model.Combinations)
            _combinations[c.Name] = c;

        static int First((Member Beam, bool Forward) b) => b.Forward ? b.Beam.Start.Id : b.Beam.End.Id;
        static int Last((Member Beam, bool Forward) b) => b.Forward ? b.Beam.End.Id : b.Beam.Start.Id;
    }

    /// <summary>Esforços da combinação no trecho <paramref name="member"/> do modelo de análise, com a normal de coletora.</summary>
    public InternalForces Add(InternalForces f, string combination, int member, double x) =>
        _beams.Contains(member) && _states.ContainsKey(combination)
        && _forces.GetOrAdd(combination, c => new(() => Solve(c))).Value.TryGetValue(member, out var n)
            ? f with { N = f.N + n.Start + n.Slope * x }
            : f;

    private Dictionary<int, (double Start, double Slope)> Solve(string combination)
    {
        var state = _states[combination];
        var loads = new Dictionary<int, (double X, double Y)>();
        if (_combinations.TryGetValue(combination, out var terms))
            foreach (var (c, factor) in terms.Terms)
                foreach (var l in c.NodalLoads)
                    loads[l.Node.Id] = loads.GetValueOrDefault(l.Node.Id) is var p ? (p.X + factor * l.Fx, p.Y + factor * l.Fy) : default;
        var result = new Dictionary<int, (double, double)>();
        foreach (var (ux, uy, beams, nodes, inside) in _lines)
        {
            // R_i ao longo da linha: o que o piso dá ao nó para fechar o equilíbrio das barras, da carga e do apoio.
            var missing = nodes.Select(n =>
            {
                if (!inside.Contains(n.Node.Id))
                    return 0;
                var (x, y) = loads.GetValueOrDefault(n.Node.Id);
                foreach (var m in n.Members)
                {
                    var start = m.Start.Id == n.Node.Id;
                    var (f, axes) = (state.InternalForcesAt(m.Id, start ? 0 : m.Length), m.LocalAxes());
                    double On(int i) => (start ? 1 : -1) * (f.N * axes[0, i] - f.Vy * axes[1, i] - f.Vz * axes[2, i]);
                    x += On(0);
                    y += On(1);
                }

                if (n.Supported)
                {
                    var r = state.Reaction(n.Node.Id);
                    (x, y) = (x + r.Fx, y + r.Fy);
                }

                return -(x * ux + y * uy);
            }).ToList();
            var q = missing.Sum() / beams.Sum(b => b.Beam.Length);
            var axial = 0.0;
            for (var i = 0; i < beams.Count; i++)
            {
                axial += missing[i];
                var after = axial - q * beams[i].Beam.Length;
                result[beams[i].Beam.Id] = beams[i].Forward ? (axial, -q) : (after, q);
                axial = after;
            }
        }

        return result;
    }
}
