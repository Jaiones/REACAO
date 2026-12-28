using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Interop.Revit;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Armaduras dos pilares, vigas, lajes e fundações de concreto no pacote do Revit (ADR 0180, 10.1e), pela geometria de <see cref="ConcreteMemberDesigner"/>.</summary>
public static class RevitRebars
{
    /// <summary>
    /// O pacote com as armaduras gravadas ou, sem elas, as do detalhamento automático. Sem <paramref name="forces"/> (modelo não
    /// calculado) ou quando a peça não se detalha, ela vai sem armadura, com aviso.
    /// </summary>
    /// <param name="results">Resultados das cascas, para as lajes sem malha gravada; sem eles, só vão as malhas gravadas.</param>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model, IDesignForces? forces, ResultSet? results = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        package = Slabs(Foundations(package, model, forces, results), model, results);
        var concrete = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).ToList();
        if (concrete.Count == 0)
            return package;
        if (forces is null)
            return package with { Warnings = [.. package.Warnings, "Sem armaduras no pacote: calcule o modelo antes de exportar para o Revit."] };

        var (pieces, without) = (new List<(int Element, bool Column, IReadOnlyList<RebarPlacement> Bars)>(), new List<int>());
        foreach (var m in concrete)
        {
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            var found = column
                ? ConcreteMemberDesigner.ColumnRebars(model, m.Id, forces)
                : ConcreteMemberDesigner.BeamRebars(model, m.Id, forces);
            if (found is null)
            {
                without.Add(m.Id);
                continue;
            }

            // O trecho de uma peça arma o elemento do Revit, que tem o menor número dela.
            pieces.Add((RevitExchange.ElementOf(package, model, m.Id), column, found.Bars));
        }

        var marks = BeamMarks(package, pieces.Where(p => !p.Column).Select(p => (p.Element, p.Bars)));
        return package with
        {
            Rebars = [.. pieces.SelectMany(p => p.Column ? ColumnMarks(p.Bars).Select(b => RebarOf(p.Element, b))
                : Gathered([.. Together([.. p.Bars.Select(b => marks[(p.Element, KeyOf(b))] is var (mark, sides) ? Fitted(b, sides) with { Mark = mark } : b)]).Select(b => RebarOf(p.Element, b))])
                    .Select(b => b with { Bar = HostOf(package, b) }))],
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Barras de concreto sem detalhamento, sem armadura no pacote: {string.Join(", ", without)}."],
        };
    }

    /// <summary>
    /// O detalhamento recomeça em N1 a cada vão. Na viga inteira, que é a marca dela (V101) num nível, a posição é uma só para as barras
    /// iguais e nenhuma se repete com outra bitola ou medida; os estribos vêm depois das longitudinais. Com a posição vão os trechos dela, os
    /// menores entre as barras que o arredondamento juntou.
    /// </summary>
    private static Dictionary<(int Element, (RebarKind, double, string) Bar), (string Mark, IReadOnlyList<double> Sides)> BeamMarks(RevitPackage package, IEnumerable<(int Element, IReadOnlyList<RebarPlacement> Bars)> beams)
    {
        var bars = package.Bars.ToDictionary(b => b.Id);
        var marks = new Dictionary<(int, (RebarKind, double, string)), (string, IReadOnlyList<double>)>();
        foreach (var beam in beams.GroupBy(p => bars[p.Element] is { Mark.Length: > 0 } b ? (b.Mark, Math.Round(b.Start.Z, 2)) : ($"{p.Element}", 0)))
        {
            var numbers = beam.SelectMany(p => p.Bars).OrderBy(b => b.Kind != RebarKind.Longitudinal).GroupBy(KeyOf)
                .Select((g, i) => (g.Key, Mark: $"N{i + 1}", Sides: g.Select(SidesOf).Aggregate((a, b) => [.. a.Zip(b, Math.Min)]))).ToDictionary(p => p.Key, p => (p.Mark, p.Sides));
            foreach (var (element, placed) in beam)
            {
                foreach (var key in placed.Select(KeyOf))
                    marks[(element, key)] = numbers[key];
            }
        }

        return marks;
    }

    /// <summary>
    /// O detalhamento dá N1 a todas as longitudinais do lance, mesmo as que morrem nele ou desviam mais para emendar: cada medida vira uma posição, que
    /// é o que a tabela de ferros soma. Diferença de até 2,5 cm num trecho, do desvio de uma barra para a vizinha, não separa.
    /// </summary>
    internal static List<RebarPlacement> ColumnMarks(IReadOnlyList<RebarPlacement> bars)
    {
        static List<double> Sides(RebarPlacement b) => [.. b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length)];
        static bool Near(List<double> a, IEnumerable<double> b) => a.Zip(b).All(s => Math.Abs(s.First - s.Second) < 0.025);
        var positions = new List<RebarPlacement>();
        string MarkOf(RebarPlacement b)
        {
            var sides = Sides(b);
            var at = positions.FindIndex(p => p.Mark == b.Mark && p.Kind == b.Kind && p.Diameter == b.Diameter && p.Points.Count == b.Points.Count
                && (Near(Sides(p), sides) || Near(Sides(p), Enumerable.Reverse(sides))));
            if (at < 0)
            {
                at = positions.Count;
                positions.Add(b);
            }

            return $"N{at + 1}";
        }

        return [.. bars.OrderBy(b => b.Kind != RebarKind.Longitudinal).Select(b => b with { Mark = MarkOf(b) })];
    }

    /// <summary>Tipo, bitola e trechos em centímetros inteiros, iguais nos dois sentidos da barra. O aço sai da bitola.</summary>
    private static (RebarKind, double, string) KeyOf(RebarPlacement b) => (b.Kind, b.Diameter, Written(SidesOf(b)));

    private static string Written(IEnumerable<double> sides) => string.Join("-", sides.Select(s => Math.Round(s * 100)));

    /// <summary>Trechos da barra em metros, no sentido em que a posição é escrita.</summary>
    private static IReadOnlyList<double> SidesOf(RebarPlacement b)
    {
        List<double> sides = [.. b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length)];
        List<double> back = [.. Enumerable.Reverse(sides)];
        return string.CompareOrdinal(Written(sides), Written(back)) <= 0 ? sides : back;
    }

    /// <summary>
    /// A barra com os trechos da posição dela: milímetros de diferença entre duas iguais davam dois comprimentos (C=1097 e C=1098) na mesma posição.
    /// Só encurta, menos de 1 cm por trecho, com o meio no mesmo lugar.
    /// </summary>
    internal static RebarPlacement Fitted(RebarPlacement b, IReadOnlyList<double> sides)
    {
        if (b.Kind != RebarKind.Longitudinal || b.Points.Count < 2)
            return b;
        var own = SidesOf(b);
        if (own.Zip(sides).All(s => Math.Abs(s.First - s.Second) < 1e-6))
            return b;
        var forward = Math.Abs(own[0] - (b.Points[1] - b.Points[0]).Length) < 1e-9 && Math.Abs(own[^1] - (b.Points[^1] - b.Points[^2]).Length) < 1e-9;
        var wanted = forward ? sides : [.. sides.Reverse()];
        var points = new List<Vector3> { b.Points[0] };
        for (var i = 0; i < wanted.Count; i++)
            points.Add(points[^1] + (b.Points[i + 1] - b.Points[i]).Normalized() * wanted[i]);
        static Vector3 Center(IReadOnlyList<Vector3> p) => p.Aggregate(Vector3.Zero, (x, y) => x + y) * (1.0 / p.Count);
        var move = Center(b.Points) - Center(points);
        return b with { Points = [.. points.Select(p => p + move)] };
    }

    /// <summary>
    /// Trecho da viga que recebe a barra: o dela ou, se ela fica inteira além dele (o grampo da ponta do vão vizinho), o da mesma viga que mais a
    /// contém. O Revit avisa da barra que está fora do hospedeiro.
    /// </summary>
    internal static int HostOf(RevitPackage package, RevitRebar rebar)
    {
        const double Least = 0.05;
        if (rebar.Stirrup || package.Bars.FirstOrDefault(b => b.Id == rebar.Bar) is not { Mark.Length: > 0 } own)
            return rebar.Bar;
        double Inside(RevitBar beam)
        {
            var length = beam.Start.DistanceTo(beam.End);
            var at = rebar.Points.Select(p => ((p.X - beam.Start.X) * (beam.End.X - beam.Start.X) + (p.Y - beam.Start.Y) * (beam.End.Y - beam.Start.Y) + (p.Z - beam.Start.Z) * (beam.End.Z - beam.Start.Z)) / length).ToList();
            return Math.Min(at.Max(), length) - Math.Max(at.Min(), 0);
        }

        return Inside(own) >= Least ? own.Id : package.Bars.Where(b => b.Mark == own.Mark && Math.Abs(b.Start.Z - own.Start.Z) < 0.01).MaxBy(Inside)!.Id;
    }

    /// <summary>Sem resultados as malhas adotadas vão do mesmo jeito; só as esperas dependem da armadura calculada do pilar.</summary>
    private static RevitPackage Foundations(RevitPackage package, StructuralModel model, IDesignForces? forces, ResultSet? results)
    {
        var loads = LoadsAt(results);
        var slabs = package.Slabs.Select(s => s.Foundation && model.Foundations.Any(f => f.Id == s.Number && f.Bars is { Count: > 0 }) && ConcreteMemberDesigner.FoundationRebars(model, s.Number, forces) is { } found
            ? s with { Rebars = found.Bars.Where(b => !ConcreteMemberDesigner.IsLeverMark(b.Mark)).Select(b => RebarOf(s.Number, b)).ToList() } : s)
            .Select(s => s.Foundation && model.Foundations.FirstOrDefault(f => f.Id == s.Number) is { Columns: [var column] } ? s with { Loads = loads(column.Node) } : s).ToList();
        var without = slabs.Where(s => s is { Foundation: true, Rebars.Count: 0 }).Select(s => s.Number).ToList();
        return package with
        {
            Slabs = slabs,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Fundações sem armadura adotada, só com o concreto no pacote: {string.Join(", ", without)}."],
        };
    }

    /// <summary>O que o pilar aplica na fundação do nó nas combinações de serviço: o oposto da reação.</summary>
    private static Func<int, RevitFoundationLoads?> LoadsAt(ResultSet? results)
    {
        if (results is not { HasResults: true, Model: { } model })
            return _ => null;
        var service = new ResultDesignForces(results).Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToHashSet();
        var states = results.States.Where(s => s.Kind == ResultKind.Combination && service.Contains(s.Name)).Select(s => s.State).OfType<IResultState>().ToList();
        return node => model.Supports.Any(s => s.Node.Id == node)
            ? RevitFoundationLoads.Of(states.ConvertAll(s => s.Reaction(node)).ConvertAll(r => (r.Fz, -r.Mx, -r.My, -r.Fx, -r.Fy))) : null;
    }

    /// <summary>
    /// Malhas e negativos das lajes, como no módulo de concreto. A posição é uma só para as barras iguais de um pavimento, que vão
    /// juntas na mesma folha.
    /// </summary>
    private static RevitPackage Slabs(RevitPackage package, StructuralModel model, ResultSet? results)
    {
        if (package.Slabs.All(s => s.Foundation))
            return package;
        var set = results is { HasResults: true } ? results : null;
        var flexure = set is null ? [] : SlabChecks.Flexure(model, set).Where(r => r.Ok).ToDictionary(r => r.Plate);
        var ribbed = set is null ? new Dictionary<int, (double AsPerRib, double AsTopPerRib, double SolidTop, double SolidBottom, (double Bottom, double Top)? Cross)>() : SlabChecks.RibbedSteel(model, set);
        var moments = set is null ? null : SlabChecks.Moments(model, set);
        var marks = new Dictionary<(double Level, double Diameter, string Steel, string Shape), string>();
        var perLevel = new Dictionary<double, int>();
        string MarkOf(double level, RebarPlacement b)
        {
            var shape = string.Join("-", b.Points.Zip(b.Points.Skip(1), (p, q) => Math.Round((q - p).Length * 100)));
            var key = (level, b.Diameter, b.Steel, shape);
            if (!marks.TryGetValue(key, out var mark))
                marks[key] = mark = $"N{perLevel[level] = perLevel.GetValueOrDefault(level) + 1}";
            return mark;
        }

        var neighbours = flexure.ToDictionary(kv => kv.Key, kv => (kv.Value.AsBottomX, kv.Value.AsBottomY, kv.Value.AsTopX, kv.Value.AsTopY));
        var slabs = package.Slabs.Select(s =>
        {
            if (s.Foundation)
                return s;
            // A mesma escolha do módulo de concreto: a maior entre a de cálculo e a mínima, em cada direção e face.
            (double, double, double, double)? required = flexure.TryGetValue(s.Number, out var r) ? (r.AsBottomX, r.AsBottomY, r.AsTopX, r.AsTopY) : null;
            var found = ribbed.TryGetValue(s.Number, out var rib) ? ConcreteMemberDesigner.RibbedRebars(model, s.Number, rib.AsPerRib, rib.AsTopPerRib, rib.SolidTop, moments, neighbours, rib.SolidBottom, rib.Cross)
                : ConcreteMemberDesigner.SlabRebars(model, s.Number, required, moments, neighbours);
            // Laje rebaixada fica na folha do mesmo nível, e a tabela soma por posição.
            var top = s.Outline[0].Z;
            var level = Math.Round(package.Levels.MinBy(l => Math.Abs(l.Elevation - top))?.Elevation ?? top, 2);
            // Na laje aliviada a placa tem a espessura equivalente, e o piso do Revit, a altura total: o que falta fica embaixo, e as barras de baixo descem com a face.
            var plate = model.Plates.First(p => p.Id == s.Number);
            var (middle, drop) = (top - plate.Thickness / 2, s.Thickness - plate.Thickness);
            // As barras saem em volta do plano dos nós; com o topo ou a base da laje nele (formato 52), elas acompanham o concreto.
            var shift = middle - plate.Outline[0].Z;
            RevitRebar Lowered(RevitRebar r)
            {
                var down = r.Points.All(p => p.Z + shift < middle) ? drop : 0;
                return r with { Points = [.. r.Points.Select(p => p with { Z = p.Z + shift - down })] };
            }

            return s with { Rebars = found is null ? [] : found.Bars.Select(b => Lowered(RebarOf(s.Number, b) with { Mark = MarkOf(level, b) })).ToList() };
        }).ToList();
        var without = slabs.Where(s => s is { Foundation: false, Rebars.Count: 0 }).Select(s => s.Number).ToList();
        return package with
        {
            Slabs = slabs,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Lajes só com o concreto no pacote, sem malha gravada nem resultado calculado: {string.Join(", ", without)}."],
        };
    }

    private static RevitRebar RebarOf(int element, RebarPlacement b) => new(element, b.Mark, b.Kind != RebarKind.Longitudinal, b.Diameter, b.Steel,
        Uncranked(b).Select(PointOf).ToList(), PointOf(b.Direction), b.Count, b.Spacing, b.HookAngle * Math.PI / 180, b.Radius, b.Layer);

    /// <summary>
    /// Desvio de emenda que dobra em menos de 1 cm (1 ou 2 mm de lado): o Revit devolve a barra sem linha de eixo, então ela vai reta, no eixo do pé.
    /// </summary>
    internal static IReadOnlyList<Vector3> Uncranked(RebarPlacement b)
    {
        if (b.Kind != RebarKind.Longitudinal || b.Points.Count != 4 || (b.Points[2] - b.Points[1]).Length >= 0.01)
            return b.Points;
        var along = (b.Points[1] - b.Points[0]).Normalized();
        return [b.Points[0], b.Points[0] + along * Vector3.Dot(b.Points[3] - b.Points[0], along)];
    }

    /// <summary>
    /// Junta as barras soltas iguais, lado a lado e igualmente espaçadas num conjunto: a etiqueta do Revit mostra a quantidade
    /// do conjunto. No pilar as barras ficam no contorno e seguem soltas.
    /// </summary>
    internal static List<RebarPlacement> Together(IReadOnlyList<RebarPlacement> bars)
    {
        var list = new List<RebarPlacement>();
        // As barras vêm com os cantos primeiro; em ordem de posição, as vizinhas ficam seguidas.
        var inOrder = bars.GroupBy(b => b.Mark).SelectMany(g => g.OrderBy(b => b.Layer).ThenBy(b => Math.Round(b.Points[0].X, 6))
            .ThenBy(b => Math.Round(b.Points[0].Y, 6)).ThenBy(b => Math.Round(b.Points[0].Z, 6)));
        foreach (var bar in inOrder)
        {
            if (list is [.., var last] && bar is { Kind: RebarKind.Longitudinal, Count: 1 } && last.Kind == bar.Kind && last.Mark == bar.Mark
                && last.Diameter == bar.Diameter && last.Points.Count == bar.Points.Count)
            {
                var step = bar.Points[0] - (last.Points[0] + last.Direction * ((last.Count - 1) * last.Spacing));
                var same = Enumerable.Range(0, bar.Points.Count).All(i => (bar.Points[i] - last.Points[i] - (bar.Points[0] - last.Points[0])).Length < 1e-6)
                    && Enumerable.Range(1, bar.Points.Count - 1).All(i => Math.Abs(Vector3.Dot(bar.Points[i] - bar.Points[i - 1], step)) < 1e-6);
                if (same && step.Length > 1e-6 && (last.Count == 1 || (step - last.Direction * last.Spacing).Length < 1e-6))
                {
                    list[^1] = last with { Count = last.Count + 1, Spacing = step.Length, Direction = step.Normalized() };
                    continue;
                }
            }

            list.Add(bar);
        }

        return list;
    }

    /// <summary>
    /// Num conjunto só, as barras iguais da viga que cobrem o mesmo trecho e não ficam em passo igual: as costelas dos dois lados, viradas uma para a
    /// outra, e as que desviam das barras do pilar. A folha desenha cada conjunto uma vez, com a quantidade dele, que é a do Revit.
    /// </summary>
    internal static List<RevitRebar> Gathered(IReadOnlyList<RevitRebar> sets)
    {
        const double Same = 0.05, Fits = 0.005, Step = 0.02;
        var list = new List<List<RevitRebar>>();
        foreach (var set in sets)
        {
            if (!set.Stirrup && list.Find(g => Alike(g[0], set)) is { } group)
                group.Add(set);
            else
                list.Add([set]);
        }

        return [.. list.Select(g =>
        {
            if (g.Count == 1)
                return g[0];
            var places = g.SelectMany(BarsOf).Skip(1).ToList();
            return g[0] with { Count = places.Count + 1, Spacing = Step, Direction = RevitRebarFit.Normal(g[0].Points), Places = places };
        })];

        // As de cima e as de baixo podem ter a mesma marca e são desenhos diferentes; a costela, sem camada, vale em qualquer altura.
        bool Alike(RevitRebar a, RevitRebar b) => a.Bar == b.Bar && a.Mark == b.Mark && a.Layer == b.Layer && a.Diameter == b.Diameter && a.Steel == b.Steel
            && (a.Layer == 0 || Math.Abs(HeightOf(a) - HeightOf(b)) < 0.10)
            && Range(a, a) is var (from, to) && Range(b, a) is var (low, high) && Math.Max(Math.Abs(from - low), Math.Abs(to - high)) < Same
            && BarsOf(b).All(bar => RevitRebarFit.Between(a.Points, bar) is { Off: < Fits });

        static (RevitPoint First, RevitPoint Second) Longest(RevitRebar r) => r.Points.Zip(r.Points.Skip(1)).MaxBy(s => s.First.DistanceTo(s.Second));
        static double HeightOf(RevitRebar r) => Longest(r) is var (a, b) ? (a.Z + b.Z) / 2 : 0;

        // Do começo ao fim da barra, na direção do trecho mais comprido da primeira do grupo.
        static (double From, double To) Range(RevitRebar r, RevitRebar first)
        {
            var (a, b) = Longest(first);
            var length = a.DistanceTo(b);
            var at = r.Points.Select(p => ((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y) + (p.Z - a.Z) * (b.Z - a.Z)) / length).ToList();
            return (at.Min(), at.Max());
        }
    }

    private static IEnumerable<IReadOnlyList<RevitPoint>> BarsOf(RevitRebar r) => Enumerable.Range(0, r.Count)
        .Select(i => (IReadOnlyList<RevitPoint>)[.. r.Points.Select(p => new RevitPoint(p.X + r.Direction.X * r.Spacing * i, p.Y + r.Direction.Y * r.Spacing * i, p.Z + r.Direction.Z * r.Spacing * i))]);

    private static RevitPoint PointOf(Vector3 v) => new(v.X, v.Y, v.Z);
}
