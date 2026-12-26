namespace Reacao.Interop.Ifc;

/// <summary>Pilar proposto pela planta de arquitetura (m): posição em planta, base no piso do pavimento e topo no de cima.</summary>
public sealed record IfcProposedColumn(string Storey, double X, double Y, double Bottom, double Top);

/// <summary>Viga proposta sobre o eixo de uma parede (m), na cota do topo dos pilares do pavimento.</summary>
public sealed record IfcProposedBeam(string Storey, double X1, double Y1, double X2, double Y2, double Z);

/// <summary>
/// Lançamento inicial de pilares e vigas pelos eixos das paredes do IFC de arquitetura: pilar nas pontas, encontros e
/// cruzamentos dos eixos (e no meio, quando o vão passa de <see cref="Propose"/> maxSpan), viga sobre cada eixo entre dois
/// pilares. É só geometria para uma proposta que o usuário aprova item a item: seção, material e apoio vêm de quem chama,
/// e nada é dimensionado aqui.
/// </summary>
public sealed record IfcStructureLayout(IReadOnlyList<IfcProposedColumn> Columns, IReadOnlyList<IfcProposedBeam> Beams)
{
    /// <summary>Distância (m) abaixo da qual dois pontos de pilar viram um só.</summary>
    private const double Merge = 0.05;

    /// <param name="plan">Planta lida por <see cref="IfcPlanCut.Read"/>.</param>
    /// <param name="maxSpan">Maior vão entre pilares sobre o mesmo eixo (m).</param>
    /// <param name="topHeight">Pé-direito do último pavimento, que não tem pavimento acima para dar o topo (m).</param>
    /// <param name="storeys">Pavimentos a lançar (nome); nulo = todos com paredes.</param>
    public static IfcStructureLayout Propose(IfcPlan plan, double maxSpan = 5.0, double topHeight = 3.0, IReadOnlyCollection<string>? storeys = null)
    {
        if (!(maxSpan > 0) || !(topHeight > 0))
            throw new ArgumentOutOfRangeException(nameof(maxSpan), "Vão máximo e pé-direito precisam ser positivos.");
        var columns = new List<IfcProposedColumn>();
        var beams = new List<IfcProposedBeam>();
        var levels = plan.Storeys.ToList();
        foreach (var group in plan.Walls.GroupBy(w => w.Storey))
        {
            if (storeys is not null && !storeys.Contains(group.Key))
                continue;
            var i = levels.FindIndex(s => s.Name == group.Key);
            var bottom = i < 0 ? 0 : levels[i].Elevation;
            var top = i >= 0 && i + 1 < levels.Count && levels[i + 1].Elevation > bottom + 0.5 ? levels[i + 1].Elevation : bottom + topHeight;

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

            foreach (var (a, b, _) in axes)
            {
                var len = double.Hypot(b.X - a.X, b.Y - a.Y);
                if (len < Merge)
                    continue;
                var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
                var along = points.Select(p => (P: p, S: (p.X - a.X) * ux + (p.Y - a.Y) * uy, D: Math.Abs(-(p.X - a.X) * uy + (p.Y - a.Y) * ux)))
                    .Where(x => x.D < Merge && x.S > -Merge && x.S < len + Merge).OrderBy(x => x.S).Select(x => x.S).ToList();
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
                    beams.Add(new IfcProposedBeam(group.Key, at[j - 1].X, at[j - 1].Y, at[j].X, at[j].Y, top));
            }

            columns.AddRange(points.Select(p => new IfcProposedColumn(group.Key, p.X, p.Y, bottom, top)));
        }

        return new IfcStructureLayout(columns, beams);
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
