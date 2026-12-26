namespace Reacao.Interop.Ifc;

/// <summary>Pilar proposto pela planta de arquitetura (m): posição em planta, base no piso do pavimento e topo no de cima.</summary>
public sealed record IfcProposedColumn(string Storey, double X, double Y, double Bottom, double Top);

/// <summary>
/// Viga proposta sobre o eixo de uma parede (m), na cota do topo dos pilares do pavimento; <see cref="WallThickness"/> é a
/// espessura da parede embaixo, para a largura da viga caber nela.
/// </summary>
public sealed record IfcProposedBeam(string Storey, double X1, double Y1, double X2, double Y2, double Z, double WallThickness)
{
    public double Length => double.Hypot(X2 - X1, Y2 - Y1);
}

/// <summary>Laje proposta num pano fechado por vigas (m): contorno em planta na cota das vigas, menor e maior vão.</summary>
public sealed record IfcProposedSlab(string Storey, IReadOnlyList<(double X, double Y)> Outline, double Z, double ShortSpan, double LongSpan);

/// <summary>
/// Lançamento inicial de pilares, vigas e lajes pelos eixos das paredes do IFC de arquitetura: pilar nas pontas, encontros e
/// cruzamentos dos eixos (e no meio, quando o vão passa de maxSpan), viga sobre cada eixo entre dois pilares, laje em cada
/// pano fechado por vigas. Pilares de um pavimento vão para a prumada dos de baixo quando estão perto; o que não tem pilar
/// embaixo vira aviso. É só geometria para uma proposta que o usuário aprova item a item: seção, material e apoio vêm de
/// quem chama, e nada é dimensionado aqui.
/// </summary>
public sealed record IfcStructureLayout(IReadOnlyList<IfcProposedColumn> Columns, IReadOnlyList<IfcProposedBeam> Beams,
    IReadOnlyList<IfcProposedSlab> Slabs, IReadOnlyList<string> Warnings)
{
    /// <summary>Distância (m) abaixo da qual dois pontos de pilar viram um só.</summary>
    private const double Merge = 0.05;

    /// <summary>Altura (m) abaixo da qual as paredes do último pavimento são mureta, não andar.</summary>
    private const double Parapet = 1.5;

    /// <summary>Menor vão (m) de um pano para virar laje; abaixo é fresta entre paredes.</summary>
    private const double MinSlabSpan = 0.6;

    /// <param name="plan">Planta lida por <see cref="IfcPlanCut.Read"/>.</param>
    /// <param name="maxSpan">Maior vão entre pilares sobre o mesmo eixo (m).</param>
    /// <param name="topHeight">Pé-direito do último pavimento quando as paredes dele não dizem a altura (m).</param>
    /// <param name="storeys">Pavimentos a lançar (nome); nulo = todos com paredes.</param>
    /// <param name="align">Distância (m) até a qual o pilar vai para a prumada do pilar de baixo.</param>
    /// <param name="maxSlabSpan">Menor vão de laje acima do qual a proposta avisa (m).</param>
    public static IfcStructureLayout Propose(IfcPlan plan, double maxSpan = 5.0, double topHeight = 3.0, IReadOnlyCollection<string>? storeys = null,
        double align = 0.3, double maxSlabSpan = 6.0)
    {
        if (!(maxSpan > 0) || !(topHeight > 0) || !(align >= 0) || !(maxSlabSpan > 0))
            throw new ArgumentOutOfRangeException(nameof(maxSpan), "Vão máximo, pé-direito, alinhamento e vão de laje precisam ser positivos.");
        var columns = new List<IfcProposedColumn>();
        var beams = new List<IfcProposedBeam>();
        var slabs = new List<IfcProposedSlab>();
        var warnings = new List<string>();
        var levels = plan.Storeys.ToList();
        List<(double X, double Y)> below = [];
        List<IfcProposedBeam> beamsBelow = [];
        var done = new List<(string Name, double Bottom, double Top, List<IfcProposedBeam> Beams)>();
        foreach (var group in plan.Walls.GroupBy(w => w.Storey).OrderBy(g => levels.FindIndex(s => s.Name == g.Key)))
        {
            if (storeys is not null && !storeys.Contains(group.Key))
                continue;
            var i = levels.FindIndex(s => s.Name == group.Key);
            var bottom = i < 0 ? 0 : levels[i].Elevation;
            var height = group.Max(w => w.Height);
            var last = !(i >= 0 && i + 1 < levels.Count && levels[i + 1].Elevation > bottom + 0.5);
            // Último pavimento só com mureta (platibanda sobre a cobertura): não leva pilar.
            if (last && height is > 0 and < Parapet)
            {
                warnings.Add($"Paredes do {group.Key} com até {F(height)} m de altura (platibanda): sem pilares nem vigas.");
                continue;
            }

            var top = !last ? levels[i + 1].Elevation : bottom + (height > 0 ? height : topHeight);

            var axes = group.Select(w => (A: (X: w.X1, Y: w.Y1), B: (X: w.X2, Y: w.Y2), w.Thickness)).ToList();
            // Ponta que encosta noutra parede (encontro em T ou L) vai até o eixo dela, senão o pilar fica na face.
            for (var k = 0; k < axes.Count; k++)
                axes[k] = (Snap(axes[k].A, axes[k].Thickness, axes, k), Snap(axes[k].B, axes[k].Thickness, axes, k), axes[k].Thickness);

            var points = new List<(double X, double Y)>();
            void Add((double X, double Y) p)
            {
                if (!points.Any(q => double.Hypot(q.X - p.X, q.Y - p.Y) < Merge))
                    points.Add(p);
            }

            foreach (var (a, b, _) in axes)
            {
                Add(a);
                Add(b);
            }

            for (var k = 0; k < axes.Count; k++)
                for (var m = k + 1; m < axes.Count; m++)
                    if (Cross(axes[k].A, axes[k].B, axes[m].A, axes[m].B) is { } x)
                        Add(x);

            // Prumada: pilar de baixo perto de um eixo deste pavimento vira ponto do eixo (projetado nele).
            foreach (var p in below)
                foreach (var (a, b, _) in axes)
                    if (Project(p, a, b) is { } q && double.Hypot(q.X - p.X, q.Y - p.Y) <= align)
                        Add(q);

            var storeyBeams = new List<IfcProposedBeam>();
            foreach (var (a, b, t) in axes)
            {
                var len = double.Hypot(b.X - a.X, b.Y - a.Y);
                if (len < Merge)
                    continue;
                var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
                var along = points.Select(p => (S: (p.X - a.X) * ux + (p.Y - a.Y) * uy, D: Math.Abs(-(p.X - a.X) * uy + (p.Y - a.Y) * ux)))
                    .Where(x => x.D < Merge && x.S > -Merge && x.S < len + Merge).Select(x => x.S).Order().ToList();
                var stations = new List<double>();
                for (var j = 0; j < along.Count; j++)
                {
                    if (j > 0)
                    {
                        var parts = (int)Math.Ceiling((along[j] - along[j - 1]) / maxSpan - 1e-9);
                        for (var n = 1; n < parts; n++)
                            stations.Add(along[j - 1] + (along[j] - along[j - 1]) * n / parts);
                    }

                    stations.Add(along[j]);
                }

                var at = stations.Select(s => (X: a.X + ux * s, Y: a.Y + uy * s)).ToList();
                at.ForEach(Add);
                for (var j = 1; j < at.Count; j++)
                    if (double.Hypot(at[j].X - at[j - 1].X, at[j].Y - at[j - 1].Y) >= Merge)
                        storeyBeams.Add(new IfcProposedBeam(group.Key, at[j - 1].X, at[j - 1].Y, at[j].X, at[j].Y, top, t));
            }

            // O que sobra fora de prumada, perto de um pilar de baixo, vai para ele (a viga acompanha); o resto vira aviso.
            (double X, double Y) Plumb((double X, double Y) p) =>
                below.Where(q => double.Hypot(q.X - p.X, q.Y - p.Y) <= align).OrderBy(q => double.Hypot(q.X - p.X, q.Y - p.Y))
                    .Select(q => ((double X, double Y)?)q).FirstOrDefault() ?? p;
            points = points.Select(Plumb).Distinct().ToList();
            storeyBeams = storeyBeams.Select(x => (A: Plumb((x.X1, x.Y1)), B: Plumb((x.X2, x.Y2)), Beam: x))
                .Where(x => double.Hypot(x.B.X - x.A.X, x.B.Y - x.A.Y) >= Merge)
                .Select(x => x.Beam with { X1 = x.A.X, Y1 = x.A.Y, X2 = x.B.X, Y2 = x.B.Y }).ToList();
            storeyBeams = Unique(storeyBeams, points);
            if (below.Count > 0)
                foreach (var p in points.Where(p => !below.Any(q => double.Hypot(q.X - p.X, q.Y - p.Y) < Merge)))
                {
                    if (beamsBelow.Any(b => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2))))
                    {
                        warnings.Add($"Pilar em ({F(p.X)}; {F(p.Y)}) do {group.Key} nasce sobre viga do pavimento de baixo (sem pilar na prumada).");
                        continue;
                    }

                    // Sem nada embaixo o pilar ficaria solto: desce pelos pavimentos de baixo até achar viga ou a base.
                    var reached = done[0].Name;
                    for (var j = done.Count - 1; j >= 0; j--)
                    {
                        columns.Add(new IfcProposedColumn(done[j].Name, p.X, p.Y, done[j].Bottom, done[j].Top));
                        if (j > 0 && done[j - 1].Beams.Any(b => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2))))
                        {
                            reached = done[j].Name;
                            break;
                        }
                    }

                    warnings.Add($"Pilar em ({F(p.X)}; {F(p.Y)}) do {group.Key} não tem pilar nem viga embaixo: a proposta desce o pilar até o {reached}.");
                }

            columns.AddRange(points.Select(p => new IfcProposedColumn(group.Key, p.X, p.Y, bottom, top)));
            beams.AddRange(storeyBeams);
            foreach (var face in Faces(storeyBeams))
            {
                var (shortSpan, longSpan) = Spans(face);
                // Fresta entre paredes paralelas (shaft, parede dupla) não é laje.
                if (shortSpan < MinSlabSpan)
                    continue;
                slabs.Add(new IfcProposedSlab(group.Key, face, top, shortSpan, longSpan));
                if (shortSpan > maxSlabSpan)
                    warnings.Add($"Laje do {group.Key} com menor vão de {F(shortSpan)} m (acima de {F(maxSlabSpan)} m): falta viga ou pilar no meio do pano.");
            }

            below = points;
            beamsBelow = storeyBeams;
            done.Add((group.Key, bottom, top, storeyBeams));
        }

        return new IfcStructureLayout(columns, beams, slabs, warnings);
    }

    /// <summary>
    /// Vigas sem repetição: cada uma é cortada nos pilares que ficam no meio dela (paredes no mesmo alinhamento que se
    /// sobrepõem dariam vigas uma por cima da outra) e os trechos iguais viram um só, com a parede mais grossa.
    /// </summary>
    private static List<IfcProposedBeam> Unique(List<IfcProposedBeam> beams, List<(double X, double Y)> points)
    {
        var pieces = new List<IfcProposedBeam>();
        foreach (var b in beams)
        {
            var (ux, uy) = ((b.X2 - b.X1) / b.Length, (b.Y2 - b.Y1) / b.Length);
            var cuts = points.Where(p => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2)))
                .Select(p => (p.X - b.X1) * ux + (p.Y - b.Y1) * uy).Where(t => t > Merge && t < b.Length - Merge)
                .Append(0).Append(b.Length).Order().ToList();
            for (var k = 1; k < cuts.Count; k++)
                pieces.Add(b with
                {
                    X1 = b.X1 + ux * cuts[k - 1], Y1 = b.Y1 + uy * cuts[k - 1], X2 = b.X1 + ux * cuts[k], Y2 = b.Y1 + uy * cuts[k],
                });
        }

        bool Same(IfcProposedBeam a, IfcProposedBeam b) =>
            (Near(a.X1, a.Y1, b.X1, b.Y1) && Near(a.X2, a.Y2, b.X2, b.Y2)) || (Near(a.X1, a.Y1, b.X2, b.Y2) && Near(a.X2, a.Y2, b.X1, b.Y1));
        var unique = new List<IfcProposedBeam>();
        foreach (var b in pieces.Where(x => x.Length >= Merge).OrderByDescending(x => x.WallThickness))
            if (!unique.Any(u => Same(u, b)))
                unique.Add(b);
        return unique;
    }

    private static bool Near(double x1, double y1, double x2, double y2) => double.Hypot(x2 - x1, y2 - y1) < Merge;

    private static string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>Pé da perpendicular no trecho, ou nulo se cai fora dele.</summary>
    private static (double X, double Y)? Project((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var len = double.Hypot(b.X - a.X, b.Y - a.Y);
        if (len < Merge)
            return null;
        var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
        var s = (p.X - a.X) * ux + (p.Y - a.Y) * uy;
        return s < 0 || s > len ? null : (a.X + ux * s, a.Y + uy * s);
    }

    private static bool OnSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b) =>
        Project(p, a, b) is { } q && double.Hypot(q.X - p.X, q.Y - p.Y) < Merge;

    /// <summary>
    /// Panos fechados pelas vigas: faces do grafo plano, sem a face de fora (área negativa). Em cada nó a volta segue pela
    /// vizinha logo antes, no sentido anti-horário, da que chegou. shortcut: vigas que se cruzam sem nó não fecham pano; os
    /// pontos de pilar já caem nos cruzamentos dos eixos.
    /// </summary>
    internal static List<List<(double X, double Y)>> Faces(IReadOnlyList<IfcProposedBeam> beams)
    {
        var nodes = new List<(double X, double Y)>();
        int Node(double x, double y)
        {
            var k = nodes.FindIndex(q => double.Hypot(q.X - x, q.Y - y) < Merge);
            if (k >= 0)
                return k;
            nodes.Add((x, y));
            return nodes.Count - 1;
        }

        var edges = beams.Select(b => (Node(b.X1, b.Y1), Node(b.X2, b.Y2))).Where(e => e.Item1 != e.Item2)
            .Select(e => e.Item1 < e.Item2 ? e : (e.Item2, e.Item1)).Distinct().ToList();
        // Viga com ponta solta não fecha pano: sai antes, senão a volta passa por ela e repete cantos.
        for (var pruned = true; pruned;)
        {
            var degree = edges.SelectMany(e => new[] { e.Item1, e.Item2 }).CountBy(n => n).ToDictionary();
            pruned = edges.RemoveAll(e => degree[e.Item1] < 2 || degree[e.Item2] < 2) > 0;
        }

        var around = nodes.Select((_, k) => edges.SelectMany(e => e.Item1 == k ? [e.Item2] : e.Item2 == k ? new[] { e.Item1 } : [])
            .OrderBy(o => Math.Atan2(nodes[o].Y - nodes[k].Y, nodes[o].X - nodes[k].X)).ToList()).ToList();
        var used = new HashSet<(int, int)>();
        var faces = new List<List<(double X, double Y)>>();
        foreach (var start in edges.SelectMany(e => new[] { e, (e.Item2, e.Item1) }))
        {
            if (used.Contains(start))
                continue;
            var loop = new List<int>();
            var (u, v) = start;
            while (used.Add((u, v)))
            {
                loop.Add(u);
                var ring = around[v];
                var w = ring[(ring.IndexOf(u) - 1 + ring.Count) % ring.Count];
                (u, v) = (v, w);
            }

            if ((u, v) != start || loop.Count < 3)
                continue;
            // Cantos no meio de um lado reto (pilar intermediário) saem do contorno da laje.
            var poly = loop.Select(n => nodes[n]).ToList();
            poly = poly.Where((p, k) => !OnSegment(p, poly[(k - 1 + poly.Count) % poly.Count], poly[(k + 1) % poly.Count])).ToList();
            if (poly.Count >= 3 && poly.Distinct().Count() == poly.Count && Area(poly) > 1e-3)
                faces.Add(poly);
        }

        return faces;
    }

    private static double Area(List<(double X, double Y)> p) =>
        p.Select((a, k) => a.X * p[(k + 1) % p.Count].Y - p[(k + 1) % p.Count].X * a.Y).Sum() / 2;

    /// <summary>Menor e maior vão do pano: lados do retângulo envolvente alinhado ao lado mais comprido.</summary>
    private static (double Short, double Long) Spans(List<(double X, double Y)> p)
    {
        var (a, b) = Enumerable.Range(0, p.Count).Select(k => (p[k], p[(k + 1) % p.Count]))
            .MaxBy(e => double.Hypot(e.Item2.X - e.Item1.X, e.Item2.Y - e.Item1.Y));
        var len = double.Hypot(b.X - a.X, b.Y - a.Y);
        var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
        var s = p.Select(q => (q.X - a.X) * ux + (q.Y - a.Y) * uy).ToList();
        var t = p.Select(q => -(q.X - a.X) * uy + (q.Y - a.Y) * ux).ToList();
        var (l1, l2) = (s.Max() - s.Min(), t.Max() - t.Min());
        return (Math.Min(l1, l2), Math.Max(l1, l2));
    }

    /// <summary>Leva a ponta ao eixo da parede mais perto que ela encosta de lado (dentro da meia espessura das duas mais a folga).</summary>
    private static (double X, double Y) Snap((double X, double Y) p, double thickness,
        List<((double X, double Y) A, (double X, double Y) B, double Thickness)> axes, int self)
    {
        var best = p;
        var bestD = double.MaxValue;
        for (var k = 0; k < axes.Count; k++)
        {
            if (k == self)
                continue;
            var (a, b, t) = axes[k];
            var len = double.Hypot(b.X - a.X, b.Y - a.Y);
            if (len < Merge)
                continue;
            var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
            // Só ponta ao lado da outra parede (encontro); ponta além da ponta dela é canto e já fica onde está.
            var s = (p.X - a.X) * ux + (p.Y - a.Y) * uy;
            if (s < -Merge || s > len + Merge)
                continue;
            s = Math.Clamp(s, 0, len);
            var q = (X: a.X + ux * s, Y: a.Y + uy * s);
            var d = double.Hypot(p.X - q.X, p.Y - q.Y);
            if (d <= (thickness + t) / 2 + Merge && d < bestD)
                (best, bestD) = (q, d);
        }

        return best;
    }

    /// <summary>Cruzamento de dois trechos (com a folga nas pontas); nulo se paralelos ou fora.</summary>
    private static (double X, double Y)? Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        var (rx, ry, sx, sy) = (b.X - a.X, b.Y - a.Y, d.X - c.X, d.Y - c.Y);
        var den = rx * sy - ry * sx;
        var (lr, ls) = (double.Hypot(rx, ry), double.Hypot(sx, sy));
        if (Math.Abs(den) < 1e-9 * lr * ls)
            return null;
        var t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / den;
        var u = ((c.X - a.X) * ry - (c.Y - a.Y) * rx) / den;
        var (et, eu) = (Merge / lr, Merge / ls);
        return t < -et || t > 1 + et || u < -eu || u > 1 + eu ? null : (a.X + t * rx, a.Y + t * ry);
    }
}
