using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;

namespace Reacao.Catalogs.Quantities;

/// <summary>
/// Quantitativo de um grupo de barras com a mesma seção e o mesmo material (unidades do núcleo: kN e m).
/// </summary>
/// <param name="Section">Nome da seção (o da barra inicial, nas barras de seção variável).</param>
/// <param name="Material">Nome do material.</param>
/// <param name="Count">Número de barras.</param>
/// <param name="Length">Soma dos comprimentos deformáveis, em m (o mesmo comprimento do peso próprio).</param>
/// <param name="Volume">Volume, em m³: integral da área ao longo das barras (vale para qualquer material).</param>
/// <param name="Weight">Peso, em kN: volume vezes o peso específico do material (zero se o material não tem peso).</param>
/// <param name="PaintArea">
/// Área de pintura, em m²: perímetro externo do contorno do catálogo vezes o comprimento. Nula no concreto e quando a
/// seção não tem contorno no catálogo (seção digitada).
/// </param>
public sealed record QuantityLine(string Section, string Material, int Count, double Length, double Volume, double Weight, double? PaintArea)
{
    /// <summary>Volume de concreto, em m³; zero nos outros materiais.</summary>
    public double ConcreteVolume => IsConcrete ? Volume : 0;

    /// <summary>Massa, em kg (peso dividido por g = 9,80665 m/s²).</summary>
    public double Mass => Weight / Quantities.Gravity * 1000;

    internal bool IsConcrete { get; init; }
}

/// <summary>Peças iguais da lista de material: seção, material, comprimento de uma peça (m), quantidade e massa total (kg).</summary>
public sealed record PieceLine(string Section, string Material, double Length, int Count, double Mass);

/// <summary>
/// Quantitativos das barras (subdemanda 5.3a): comprimento, volume, peso e área de pintura por seção e material. A
/// tabela e a exportação CSV são da Interface (5.3b).
/// </summary>
public static class Quantities
{
    /// <summary>Aceleração da gravidade padrão, m/s².</summary>
    public const double Gravity = 9.80665;

    /// <summary>
    /// Agrupa as barras por seção e material, na ordem em que aparecem. <paramref name="shapeOf"/> acha o contorno de
    /// uma seção do núcleo (a Interface passa o que reabre as compostas); o padrão procura o perfil simples nos
    /// catálogos pela designação gravada ou pelo nome.
    /// </summary>
    public static IReadOnlyList<QuantityLine> Of(IEnumerable<Member> members, Func<Section, ISectionShape?>? shapeOf = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        shapeOf ??= DefaultShape;
        var perimeters = new Dictionary<Section, double?>();
        double? Perimeter(Section s)
        {
            if (!perimeters.TryGetValue(s, out var p))
                perimeters[s] = p = shapeOf(s)?.Properties.Contour is { } c ? OuterPerimeter(c) : null;
            return p;
        }

        var lines = new List<QuantityLine>();
        foreach (var group in members.GroupBy(m => (m.Section.Name, m.Material.Name)))
        {
            double length = 0, volume = 0, paint = 0;
            var hasPaint = true;
            var material = group.First().Material;
            var concrete = material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;
            foreach (var m in group)
            {
                length += m.Length;
                volume += VolumeOf(m);
                foreach (var (a, b, dx) in Segments(m))
                {
                    if (!concrete && Perimeter(a) is { } pa && Perimeter(b) is { } pb)
                        paint += (pa + pb) / 2 * dx;
                    else
                        hasPaint = false;
                }
            }

            lines.Add(new QuantityLine(group.Key.Item1, group.Key.Item2, group.Count(), length, volume, volume * material.UnitWeight,
                hasPaint ? paint : null) { IsConcrete = concrete });
        }

        return lines;
    }

    // Trechos da barra entre seções vizinhas, com o comprimento na barra deformável.
    private static IEnumerable<(Section A, Section B, double Dx)> Segments(Member m)
    {
        var stations = m.SectionProfile();
        var scale = m.Length / stations[^1].Position;
        for (var i = 0; i + 1 < stations.Count; i++)
            yield return (stations[i].Section, stations[i + 1].Section, (stations[i + 1].Position - stations[i].Position) * scale);
    }

    /// <summary>Volume da barra, em m³; exato quando a área varia linear entre seções vizinhas (mísulas por cota).</summary>
    public static double VolumeOf(Member m) => Segments(m).Sum(x => (x.A.Area + x.B.Area) / 2 * x.Dx);

    /// <summary>
    /// Lista de peças para corte e compra: peças iguais (mesma seção, material e comprimento, ao milímetro) somadas.
    /// Uma peça definida à mão (<paramref name="pieces"/>, barras em cadeia) conta como uma peça só, com a soma dos
    /// comprimentos e a seção da primeira barra; as outras barras são uma peça cada.
    /// </summary>
    public static IReadOnlyList<PieceLine> Pieces(IEnumerable<Member> members, IEnumerable<IReadOnlyList<int>>? pieces = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        var byId = members.ToDictionary(m => m.Id);
        var items = new List<(string Section, string Material, double Length, double Mass)>();
        var used = new HashSet<int>();
        foreach (var chain in pieces ?? [])
        {
            var list = chain.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            if (list.Count == 0)
                continue;
            used.UnionWith(list.Select(m => m.Id));
            items.Add((list[0].Section.Name, list[0].Material.Name, list.Sum(m => m.Length), list.Sum(m => VolumeOf(m) * m.Material.UnitWeight)));
        }

        foreach (var m in byId.Values.Where(m => !used.Contains(m.Id)))
            items.Add((m.Section.Name, m.Material.Name, m.Length, VolumeOf(m) * m.Material.UnitWeight));

        return items
            .GroupBy(x => (x.Section, x.Material, Mm: Math.Round(x.Length * 1000)))
            .Select(g => new PieceLine(g.Key.Section, g.Key.Material, g.Key.Mm / 1000, g.Count(), g.Sum(x => x.Mass) / Gravity * 1000))
            .OrderBy(l => l.Section, StringComparer.Ordinal).ThenBy(l => l.Material, StringComparer.Ordinal).ThenByDescending(l => l.Length)
            .ToList();
    }

    /// <summary>
    /// Massa de aço das barras, em kg: as de material tipo aço ou com nome de aço do catálogo (sem tipo); concreto e
    /// madeira ficam de fora.
    /// </summary>
    public static double SteelMass(IEnumerable<Member> members) => members
        .Where(m => m.Material.Kind == MaterialKind.Steel
                    || (m.Material.Kind == MaterialKind.Unspecified && Materials.SteelGrades.Find(m.Material.Name) is not null))
        .Sum(m => VolumeOf(m) * m.Material.UnitWeight) / Gravity * 1000;

    /// <summary>
    /// Área em planta para a taxa de aço por m²: área do contorno convexo das pontas das barras projetadas no plano XY
    /// (Z vertical), em m². Zero quando as barras não cobrem área (todas numa linha).
    /// shortcut: contorno convexo; num prédio em L conta o canto vazio, trocar pela área das lajes quando houver.
    /// </summary>
    public static double PlanArea(IEnumerable<Member> members)
    {
        var points = members.SelectMany(m => new[] { (m.Start.X, m.Start.Y), (m.End.X, m.End.Y) })
            .Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (points.Count < 3)
            return 0;
        static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<(double X, double Y)>();
        foreach (var pass in new[] { points, Enumerable.Reverse(points).ToList() })
        {
            var start = hull.Count;
            foreach (var p in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 1e-12)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            hull.RemoveAt(hull.Count - 1);
        }

        double area = 0;
        for (var i = 0; i < hull.Count; i++)
        {
            var (a, b) = (hull[i], hull[(i + 1) % hull.Count]);
            area += a.X * b.Y - b.X * a.Y;
        }

        return Math.Abs(area) / 2;
    }

    /// <summary>
    /// Perímetro dos laços externos do contorno (os furos ficam de fora: o interior de um tubo não é pintado).
    /// shortcut: nas compostas, as faces encostadas entre peças contam como pintadas; descontar quando a tela pedir.
    /// </summary>
    public static double OuterPerimeter(SectionContour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        double total = 0;
        foreach (var loop in contour.Loops.Where(l => !l.IsHole))
            for (var i = 0; i < loop.Points.Count; i++)
            {
                var (p, q) = (loop.Points[i], loop.Points[(i + 1) % loop.Points.Count]);
                total += Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            }

        return total;
    }

    private static ISectionShape? DefaultShape(Section s) => s.Profile is { Arrangement: not null }
        ? null
        : ProfileCatalogs.FindAll(s.Profile?.Designation ?? s.Name).FirstOrDefault();
}
