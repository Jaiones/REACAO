using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Editor.Results;

public static partial class SlabChecks
{
    /// <summary>
    /// Trecho de um corte transversal da laje dentro de uma faixa: a posição do corte, a faixa e a largura que cada casca
    /// ocupa nela (no corte da face do apoio, o peso dela na reta pelos dois cortes vizinhos, que pode ser negativo). Edges: cascas dos dois lados de cada
    /// divisa da faixa, vazio na borda da laje.
    /// </summary>
    private sealed record StripCut(double Station, int BandIndex, (double From, double To, string Kind) Band, IReadOnlyList<(ShellElement Shell, double Width)> Shells, double Width,
        (IReadOnlyList<ShellElement> From, IReadOnlyList<ShellElement> To) Edges)
    {
        /// <summary>No corte da face do apoio, as estações dos dois cortes que dão a reta e o peso de cada uma; nos outros, a própria.</summary>
        public IReadOnlyList<(double Station, double Weight)> Line { get; init; } = [(Station, 1)];
    }

    /// <summary>
    /// Cortes de uma laje protendida perpendiculares à direção x ou y das barras, repartidos nas faixas de pilar e centrais
    /// (<see cref="Strips"/>) (<see cref="Plate.DesignAxes"/>). Na malha regular há um corte no meio de
    /// cada fileira de cascas; na de triângulos, um a cada meia malha, com cada casca pesada pelo comprimento cortado. A
    /// casca que passa de uma faixa para outra entra em cada uma só com a parte dela. Em cada face de pilar ou de viga que cruza
    /// a faixa entra mais um corte, com a reta pelos dois cortes do vão mais perto dela: o momento negativo cresce até ali.
    /// </summary>
    private sealed class StripCuts
    {
        /// <summary>Direção do vão e a transversal, viradas para o lado positivo dos eixos globais.</summary>
        public Vector3 Axis { get; }
        public Vector3 Cross { get; }
        public List<StripCut> Cuts { get; } = [];

        /// <summary>Linhas de pilares na direção do vão.</summary>
        public List<double> Supports { get; }

        /// <summary>Centro de cada pilar (ao longo e através) e meia largura, pelo menor lado, a favor da segurança.</summary>
        private readonly List<(double Along, double Across, double Half)> _columns;

        /// <summary>Faces de apoio de cada faixa: a coordenada e o lado do vão (+1 ou −1).</summary>
        public IReadOnlyList<IReadOnlyList<(double At, int Side)>> Faces { get; }

        public StripCuts(StructuralModel document, Plate plate, IReadOnlyList<ShellElement> shells, char direction)
        {
            var (x, y, _) = plate.DesignAxes();
            (Axis, Cross) = direction == 'x' ? (Positive(x), Positive(y)) : (Positive(y), Positive(x));
            _columns = document.Nodes.Where(n => OnPlane(plate, n))
                .Select(n => (Node: n, Members: document.Members.Where(m => (m.Start == n || m.End == n) && IsColumn(document, m)).ToList()))
                .Where(c => c.Members.Count > 0)
                .Select(c => (Along(P(c.Node)), Across(P(c.Node)), c.Members.Max(m => m.Section.Bounds is { } b ? Math.Min(b.YMax - b.YMin, b.ZMax - b.ZMin) / 2 : 0)))
                .ToList();
            Supports = _columns.Select(c => Math.Round(c.Along, 6)).Distinct().Order().ToList();
            var outline = shells.Select(s => (Shell: s, Points: s.Nodes.Select(n => (S: Along(P(n)), C: Across(P(n)))).ToArray())).ToList();
            var bands = Strips(_columns.Select(c => c.Across), outline.Min(s => s.Points.Min(p => p.C)), outline.Max(s => s.Points.Max(p => p.C)));
            var (min, max) = (outline.Min(s => s.Points.Min(p => p.S)), outline.Max(s => s.Points.Max(p => p.S)));
            // Malha regular: todo lado de casca corre numa das duas direções.
            var regular = outline.All(s => s.Points.Select((p, i) => (A: p, B: s.Points[(i + 1) % s.Points.Length]))
                .All(e => Math.Min(Math.Abs(e.A.S - e.B.S), Math.Abs(e.A.C - e.B.C)) < 1e-6));
            var count = (int)Math.Clamp(Math.Ceiling((max - min) / (plate.MeshSize / 2)), 1, 500);
            var stations = regular
                ? outline.Select(s => Math.Round(s.Points.Average(p => p.S), 6)).Distinct().Order().ToList()
                : Enumerable.Range(0, count).Select(i => min + (i + 0.5) * (max - min) / count).ToList();
            foreach (var station in stations)
            {
                var chords = outline.Select(s => (s.Shell, Chord: Chord(s.Points, station))).Where(s => s.Chord is not null).Select(s => (s.Shell, s.Chord!.Value.From, s.Chord.Value.To)).ToList();
                foreach (var (index, band) in bands.Index())
                {
                    // Corte dentro de um pilar da faixa fica de fora: o momento negativo e a tensão valem da face para fora.
                    if (_columns.Any(c => Math.Abs(c.Along - station) < c.Half - 1e-5 && c.Across >= band.From - 1e-9 && c.Across <= band.To + 1e-9))
                        continue;
                    var inside = chords.Select(c => (c.Shell, Width: Math.Min(c.To, band.To) - Math.Max(c.From, band.From))).Where(c => c.Width > 1e-9).ToList();
                    if (inside.Count > 0)
                        Cuts.Add(new StripCut(station, index, band, inside, inside.Sum(c => c.Width), (Beside(band.From), Beside(band.To))));

                    List<ShellElement> Beside(double edge)
                    {
                        var near = chords.Where(c => c.From <= edge + 1e-6 && c.To >= edge - 1e-6).ToList();
                        return near.All(c => c.From >= edge - 1e-6) || near.All(c => c.To <= edge + 1e-6) ? [] : [.. near.Select(c => c.Shell)];
                    }
                }
            }

            LastBand = bands.Count - 1;
            // Vigas que cruzam a faixa: as linhas perpendiculares ao vão que cobrem pelo menos metade da largura dela.
            var beams = document.Members.Where(m => m.Section.Bounds is not null && OnPlane(plate, m.Start) && OnPlane(plate, m.End) && Math.Abs(Along(P(m.Start)) - Along(P(m.End))) < 0.01)
                .Select(m => (At: Math.Round(Along(P(m.Start)), 2), Half: (m.Section.Bounds!.YMax - m.Section.Bounds.YMin) / 2,
                    From: Math.Min(Across(P(m.Start)), Across(P(m.End))), To: Math.Max(Across(P(m.Start)), Across(P(m.End))))).ToList();
            Faces = [.. bands.Select(band => (IReadOnlyList<(double At, int Side)>)[.. _columns.Where(c => c.Across >= band.From - 1e-9 && c.Across <= band.To + 1e-9).Select(c => (c.Along, c.Half))
                .Concat(beams.GroupBy(b => b.At).Where(g => g.Sum(b => Math.Max(0, Math.Min(b.To, band.To) - Math.Max(b.From, band.From))) >= (band.To - band.From) / 2)
                    .Select(g => (Along: g.Key, Half: g.Min(b => b.Half))))
                .SelectMany(c => new[] { (At: c.Along - c.Half, Side: -1), (At: c.Along + c.Half, Side: 1) }).Distinct()])];
            foreach (var (index, faces) in Faces.Index())
                foreach (var (at, side) in faces)
                    if (Span(index, at, side) is [var one, var two, ..] && side * (one.Station - at) > 1e-3 && Math.Abs(one.Width - two.Width) < 0.01 * one.Width
                        && side * (two.Station - one.Station) >= side * (one.Station - at) - 1e-6)
                    {
                        var t = (one.Station - at) / (two.Station - one.Station);
                        Cuts.Add(one with { Station = at, Shells = [.. one.Shells.Select(x => (x.Shell, x.Width * (1 + t))), .. two.Shells.Select(x => (x.Shell, -x.Width * t))],
                            Line = [(one.Station, 1 + t), (two.Station, -t)] });
                    }
        }

        // Cortes da faixa no vão que começa numa face, do mais perto ao mais longe, até a face seguinte.
        private List<StripCut> Span(int band, double face, int side)
        {
            var end = Faces[band].Where(f => f.Side == -side && side * (f.At - face) > 0).Select(f => side * f.At).DefaultIfEmpty(double.PositiveInfinity).Min();
            return [.. Cuts.Where(c => c.BandIndex == band && side * (c.Station - face) >= -1e-6 && side * c.Station <= end + 1e-6).OrderBy(c => side * c.Station)];
        }

        /// <summary>
        /// Trechos entre cortes vizinhos da faixa em que se lê a cortante, com o ponto dela: o meio do trecho ou, no primeiro depois de uma face de apoio, a
        /// distância d da face (19.4.1). Mais perto da face que isso não conta. Next: o trecho seguinte, para a reta até o ponto.
        /// </summary>
        public IEnumerable<(StripCut A, StripCut B, double At, (StripCut A, StripCut B)? Next)> ShearPanels(int band, double d)
        {
            var cuts = Cuts.Where(c => c.BandIndex == band && c.Shells.All(x => x.Width > 0)).OrderBy(c => c.Station).ToList();
            var panels = cuts.Zip(cuts.Skip(1)).Where(p => !Faces[band].Any(f => f.At > p.First.Station + 1e-6 && f.At < p.Second.Station - 1e-6)).ToList();
            static double Middle((StripCut First, StripCut Second) p) => (p.First.Station + p.Second.Station) / 2;
            foreach (var p in panels.Where(p => !Faces[band].Any(f => f.Side * (Middle(p) - f.At) > -1e-6 && f.Side * (Middle(p) - f.At) < d)))
                yield return (p.First, p.Second, Middle(p), null);
            foreach (var (at, side) in Faces[band])
            {
                var near = panels.Where(p => side * (Middle(p) - at) > 0).OrderBy(p => side * Middle(p)).Take(2).ToList();
                if (near.Count == 2 && Span(band, at, side) is var span && span.Contains(near[1].First) && span.Contains(near[1].Second))
                    yield return (near[0].First, near[0].Second, at + side * d, near[1]);
            }
        }

        /// <summary>Cortante do vão da faixa entre dois cortes, pelo equilíbrio dela (kN): dMx/ds mais a diferença de Mxy entre as divisas, nula na borda da laje.</summary>
        public double Shear(StripCut a, StripCut b, IResultState state)
        {
            double Torsion(StripCut c)
            {
                double At(IReadOnlyList<ShellElement> shells) => shells.Count == 0 ? 0 : shells.Average(s =>
                    SlabChecks.Along(state.Shell(s.Id), s, Axis).Mxy * Math.Sign(Vector3.Dot(Vector3.Cross(s.LocalAxes().Z, Axis), Cross)));
                return At(c.Edges.To) - At(c.Edges.From);
            }

            return (Sum(b, state).M - Sum(a, state).M) / (b.Station - a.Station) + (Torsion(a) + Torsion(b)) / 2;
        }

        public int LastBand { get; }

        public double Along(Vector3 v) => Vector3.Dot(v, Axis);

        public double Across(Vector3 v) => Vector3.Dot(v, Cross);

        /// <summary>N e M do corte, na direção do vão, somados na largura (kN e kN·m).</summary>
        public (double N, double M) Sum(StripCut cut, IResultState state)
        {
            double n = 0, m = 0;
            foreach (var (shell, width) in cut.Shells)
            {
                var f = SlabChecks.Along(state.Shell(shell.Id), shell, Axis);
                (n, m) = (n + f.Nx * width, m + f.Mx * width);
            }

            return (n, m);
        }

        private static Vector3 P(Node n) => new(n.X, n.Y, n.Z);

        private static Vector3 Positive(Vector3 v) => v.X < -1e-9 || (Math.Abs(v.X) <= 1e-9 && v.Y < 0) ? v * -1 : v;

        // Trecho da casca (convexa) cortado em s; o lado que cai bem no corte conta para uma casca só.
        private static (double From, double To)? Chord((double S, double C)[] p, double s)
        {
            if (s < p.Min(q => q.S) - 1e-9 || s >= p.Max(q => q.S) - 1e-9)
                return null;
            double from = double.PositiveInfinity, to = double.NegativeInfinity;
            for (var i = 0; i < p.Length; i++)
            {
                var (a, b) = (p[i], p[(i + 1) % p.Length]);
                if (Math.Min(a.S, b.S) > s + 1e-9 || Math.Max(a.S, b.S) < s - 1e-9)
                    continue;
                var flat = Math.Abs(b.S - a.S) < 1e-9;
                foreach (var c in flat ? new[] { a.C, b.C } : [a.C + Math.Clamp((s - a.S) / (b.S - a.S), 0, 1) * (b.C - a.C)])
                    (from, to) = (Math.Min(from, c), Math.Max(to, c));
            }

            return to > from ? (from, to) : null;
        }
    }

    private static List<ShellElement> ShellsOf(StructuralModel analysis, Plate plate)
    {
        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        return analysis.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
    }
}
