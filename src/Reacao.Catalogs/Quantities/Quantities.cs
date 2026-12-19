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
                var stations = m.SectionProfile();
                var scale = m.Length / stations[^1].Position; // posições na barra deformável
                length += m.Length;
                for (var i = 0; i + 1 < stations.Count; i++)
                {
                    var (a, b) = (stations[i], stations[i + 1]);
                    var dx = (b.Position - a.Position) * scale;
                    volume += (a.Section.Area + b.Section.Area) / 2 * dx; // exato quando a área varia linear entre seções vizinhas (mísulas por cota)
                    if (!concrete && Perimeter(a.Section) is { } pa && Perimeter(b.Section) is { } pb)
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
