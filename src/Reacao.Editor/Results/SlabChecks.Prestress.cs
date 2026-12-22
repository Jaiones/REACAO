using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Pior tensão de uma laje protendida numa situação (ato ou combinação de serviço), nas cascas da laje e nas duas
/// direções, kN/m² (tração positiva).
/// </summary>
public sealed record PrestressedSlabRow(int Plate, string Name, string Combination, SlabStressCheck Check, double X, double Y, char Direction)
{
    public bool Ok => Check.Ok;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Tensões das lajes de concreto com cabos (formato 35) pelo <see cref="PrestressedSlabStresses"/>: o ato com 1,1 vez o
    /// caso dos cabos mais os casos com peso próprio, e cada combinação de serviço calculada com a protensão depois de
    /// todas as perdas (o caso dos cabos já vem com as imediatas; tira-se LongTermLosses da parcela dele). Os esforços
    /// das cascas trazem o isostático e o hiperestático juntos. Laje sem viga no plano conta como lisa (Nota 2 da Tabela
    /// 13.4). Uma linha por laje e situação, com a casca e a direção que governam.
    /// shortcut: o ato soma os casos com peso próprio inteiros; perdas progressivas e nível pelo pior cabo do caso.
    /// </summary>
    public static IReadOnlyList<PrestressedSlabRow> Prestressed(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedSlabRow>();
        if (set.Model is null)
            return rows;
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;

        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck)
                continue;
            var tendons = plate.Tendons!;
            var cases = tendons.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => (Losses: g.Max(t => t.LongTermLosses), Level: g.Min(t => t.Prestressing), Age: g.Min(t => t.TransferAge ?? 28)));
            var level = cases.Values.Min(v => v.Level); // Complete < Limited < Partial: o mais exigente
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var shells = set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            var flat = !document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Beam && OnPlane(plate, m.Start) && OnPlane(plate, m.End));

            // Esforços de uma soma de estados (estado, fator) em cada casca.
            IEnumerable<(ShellElement Shell, double Nx, double Ny, double Mx, double My)> Sum(IReadOnlyList<(Reacao.Solver.IResultState State, double Factor)> terms) =>
                shells.Select(s =>
                {
                    double nx = 0, ny = 0, mx = 0, my = 0;
                    foreach (var (state, k) in terms)
                    {
                        var f = state.Shell(s.Id);
                        (nx, ny, mx, my) = (nx + k * f.Nx, ny + k * f.Ny, mx + k * f.Mx, my + k * f.My);
                    }

                    return (s, nx, ny, mx, my);
                });

            void Worst(string combination, IEnumerable<(ShellElement Shell, double Nx, double Ny, double Mx, double My)> forces,
                Func<double, double, IEnumerable<SlabStressCheck>> check)
            {
                var worst = forces.SelectMany(f => new[] { ('x', f.Nx, f.Mx), ('y', f.Ny, f.My) }
                        .SelectMany(d => check(d.Item2, d.Item3).Select(c => (f.Shell, Direction: d.Item1, Check: c))))
                    .GroupBy(x => x.Check.Situation)
                    .Select(g => g.MaxBy(x => x.Check.Utilization));
                foreach (var (shell, direction, c) in worst)
                    rows.Add(new PrestressedSlabRow(plate.Id, plate.Name ?? "", combination, c,
                        shell.Nodes.Average(n => n.X), shell.Nodes.Average(n => n.Y), direction));
            }

            // Ato: 1,1·cabos + casos com peso próprio.
            var transfer = cases.Keys.Select(c => (State: StateOf(c, ResultKind.Case), Factor: 1.1))
                .Concat(document.LoadCases.Where(c => c.IncludeSelfWeight && !cases.ContainsKey(c.Name)).Select(c => (State: StateOf(c.Name, ResultKind.Case), Factor: 1.0)))
                .ToList();
            if (transfer.All(t => t.State is not null))
            {
                var age = cases.Values.Min(v => v.Age);
                Worst("ato", Sum([.. transfer.Select(t => (t.State!, t.Factor))]), (n, m) => [PrestressedSlabStresses.Transfer(n, m, plate.Thickness, fck, age)]);
            }

            foreach (var combination in document.Combinations.Where(c => c.Kind is CombinationKind.ServiceQuasiPermanent or CombinationKind.ServiceFrequent or CombinationKind.ServiceRare))
            {
                if (StateOf(combination.Name, ResultKind.Combination) is not { } state)
                    continue;
                var terms = new List<(Reacao.Solver.IResultState, double)> { (state, 1.0) };
                foreach (var (loadCase, factor) in combination.Terms.Where(t => cases.ContainsKey(t.Case.Name)))
                {
                    if (StateOf(loadCase.Name, ResultKind.Case) is { } tendon)
                        terms.Add((tendon, -factor * cases[loadCase.Name].Losses));
                }

                Worst(combination.Name, Sum(terms), (n, m) => PrestressedSlabStresses.Service(n, m, plate.Thickness, fck, level, combination.Kind, flat));
            }
        }

        return rows;
    }
}
