using Reacao.Catalogs.Profiles;

namespace Reacao.Catalogs.Sections;

/// <summary>
/// Áreas efetivas de cisalhamento pela energia da tensão de cisalhamento: As = V² / ∫ τ² dA.
/// <list type="bullet">
/// <item>Perfis de parede fina (I, U, L, T, tubos, formados a frio): fluxo de cisalhamento na linha média
/// (<see cref="ThinWalledGraph"/>), As = V² / ∫ q²/t ds; dá A/2 no tubo circular fino.</item>
/// <item>Seções maciças (retângulo, círculo, concreto, madeira, barras, trilho) e compostas: distribuição de Jourawski,
/// τ = V·Q/(I·b), em faixas do contorno real, As = I² / ∫ Q²/b dy; dá 5A/6 no retângulo e 9A/10 no círculo.</item>
/// </list>
/// Timoshenko e Goodier, Teoria da Elasticidade; Gere, Mecânica dos Materiais, cap. 5; citados de memória.
/// <para>
/// shortcut: nas compostas e nas maciças a faixa supõe τ uniforme na largura e ignora o produto de inércia; trocar
/// pela solução de elasticidade plana quando a verificação pedir mais precisão.
/// </para>
/// </summary>
public static class ShearAreas
{
    private const int Strips = 2000;

    /// <summary>Áreas de cisalhamento para força na direção x e na direção y da seção (m²).</summary>
    public static (double X, double Y) Of(ISectionShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape is CatalogProfile profile && IsThinWalled(profile))
        {
            var g = new ThinWalledGraph();
            foreach (var (a, b, t) in CompositeSection.MidLineOf(profile)) g.Add(a, b, t);
            var r = g.Solve();
            return (r.ShearAreaX, r.ShearAreaY);
        }
        return Of(shape.Properties);
    }

    private static bool IsThinWalled(CatalogProfile p) =>
        p.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.MonosymmetricI
            or ProfileShape.TaperedFlangeChannel or ProfileShape.Angle or ProfileShape.Tee
            or ProfileShape.RectangularTube or ProfileShape.CircularTube
        || p.Section is ColdFormedSectionBase;

    /// <summary>Áreas de cisalhamento pelas faixas do contorno (seções maciças); zero sem contorno.</summary>
    public static (double X, double Y) Of(SectionProperties p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Contour is null) return (0, 0);
        var loops = p.Contour.Loops.Select(l => l.Points.ToArray()).ToList();
        return (Along(loops.Select(l => l.Select(q => (q.Y, q.X)).ToArray()).ToList()), Along(loops));
    }

    /// <summary>Área de cisalhamento para força em y: faixas horizontais.</summary>
    private static double Along(List<(double X, double Y)[]> loops)
    {
        double y0 = loops.Min(l => l.Min(q => q.Y)), y1 = loops.Max(l => l.Max(q => q.Y));
        var h = (y1 - y0) / Strips;
        var b = new double[Strips];
        var y = new double[Strips];
        double area = 0, sy = 0;
        for (var k = 0; k < Strips; k++)
        {
            y[k] = y0 + (k + 0.5) * h;
            b[k] = Width(loops, y[k]);
            area += b[k] * h;
            sy += b[k] * y[k] * h;
        }
        var yc = sy / area;
        double inertia = 0, energy = 0, q = 0;
        for (var k = Strips - 1; k >= 0; k--)
        {
            var d = y[k] - yc;
            inertia += b[k] * (d * d * h + h * h * h / 12);
            var half = b[k] * d * h / 2; // momento estático até o meio da faixa
            q += half;
            if (b[k] > 0) energy += q * q / b[k] * h;
            q += half;
        }
        return energy > 0 ? inertia * inertia / energy : 0;
    }

    /// <summary>Largura total do contorno na altura y (os furos descontam pela regra par-ímpar).</summary>
    private static double Width(List<(double X, double Y)[]> loops, double y)
    {
        var xs = new List<double>();
        foreach (var l in loops)
            for (var i = 0; i < l.Length; i++)
            {
                var (a, c) = (l[i], l[(i + 1) % l.Length]);
                if (a.Y <= y != c.Y <= y)
                    xs.Add(a.X + (y - a.Y) / (c.Y - a.Y) * (c.X - a.X));
            }
        xs.Sort();
        var w = 0.0;
        for (var i = 0; i + 1 < xs.Count; i += 2) w += xs[i + 1] - xs[i];
        return w;
    }
}
