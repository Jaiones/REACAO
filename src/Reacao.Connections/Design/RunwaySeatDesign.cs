using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Reação da viga de rolamento no consolo (kN, positivos): maior força de cima para baixo, maior levantamento e maior
/// força horizontal (frenagem e força lateral da ponte), cada uma com a combinação de onde vem.
/// </summary>
public sealed record SeatForces(double Down, double Uplift, double Horizontal, string Combination);

/// <summary>
/// Viga de rolamento assentada na ponta do consolo (<see cref="ClassicTemplates.RunwaySeat"/>), pela NBR 8800:2024:
/// parafusos ao corte pela força horizontal (6.3.3.2), à tração pelo levantamento (6.3.3.1) e combinados (6.3.3.4),
/// espaçamentos e bordas (6.3.9 a 6.3.12), pressão de contato nas duas mesas (6.3.3.3), escoamento local (5.7.3) e
/// enrugamento (5.7.4) da alma da viga na ponta, e o par de enrijecedores do consolo sob a alma da viga como barra
/// comprimida (5.7.9.4 e 5.7.9.5). A alma do consolo fica com o enrijecedor; sem ele, 5.7.3 e 5.7.4 no consolo.
/// </summary>
public static class RunwaySeatDesign
{
    private const string Prefix = "ligacao.assento";

    /// <summary>
    /// Menor mesa do consolo (m) em que a linha de parafusos de cada viga cabe na metade dela, com a distância à borda da
    /// Tabela 16 dos dois lados. A troca pelo mais leve usa como piso: com W 310 x 23,8 (b_f = 101 mm) o assento não cabia.
    /// </summary>
    public static double MinimumFlange(double bolt = 0.020) => 2 * (2 * Nbr8800Connections.MinEdgeDistance(bolt) + ClassicTemplates.Gap);

    /// <summary>Menor mesa da viga (m) em que os dois parafusos de 20 mm do assento ficam a 2,7·d_b, com 30 mm até cada borda (<see cref="ClassicTemplates.RunwaySeat"/>).</summary>
    internal const double MinimumBeamFlange = 0.060 + 2.7 * 0.020;

    /// <summary>Verifica o assento com as forças da viga de rolamento na ponta (kN).</summary>
    public static CalcStep Check(StructuralModel model, GenericConnection g, SeatForces f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(f);
        var runway = model.Members.First(m => m.Id == g.SupportedMember);
        var bracket = model.Members.First(m => m.Id == g.SupportingMember);
        var bolts = g.Operations.OfType<BoltOperation>().First();
        var layout = bolts.Layout;
        var n = layout.Count;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {g.Id}: viga de rolamento no consolo" };

        var bolt = ConnectionMaterials.Bolt(layout.Grade);
        var (t, v) = (f.Uplift / n, f.Horizontal / n);
        var ft = Nbr8800Connections.BoltTension(layout.Diameter, bolt, force: t);
        var fv = Nbr8800Connections.BoltShear(layout.Diameter, bolt, layout.ThreadsInShearPlane, 1, force: v);
        root.Add(fv.Trail.Titled("Parafuso ao corte (força horizontal)"));
        if (t > 0)
        {
            root.Add(ft.Trail.Titled("Parafuso à tração (levantamento)"));
            root.Add(Nbr8800Connections.BoltInteraction(t, ft.Resistance, v, fv.Resistance));
        }

        var (sr, sb) = (Section(runway), Section(bracket));
        var (gr, gb) = (ConnectionMaterials.Steel(runway.Material), ConnectionMaterials.Steel(bracket.Material));
        Parts.Spacing(root, layout, Math.Min(sr.Tf, sb.Tf), Prefix);
        var hole = Nbr8800Connections.Hole(layout.Diameter, HoleKind.Standard).Width;
        // A força horizontal pode ir em qualquer sentido no plano: a menor distância livre até a borda.
        var clear = Math.Min(layout.EndDistance, layout.EdgeDistance) - hole / 2;
        root.Add(Nbr8800Connections.Bearing(clear, layout.Diameter, sr.Tf, gr, force: v).Trail.Titled("Pressão de contato na mesa da viga"));
        root.Add(Nbr8800Connections.Bearing(clear, layout.Diameter, sb.Tf, gb, force: v).Trail.Titled("Pressão de contato na mesa do consolo"));

        // Alma da viga na ponta: apoio ao longo da metade da mesa do consolo.
        var bearing = sb.Bf / 2 - ClassicTemplates.Gap;
        root.Add(Nbr8800LocalForces.WebYielding(sr, gr, bearing, 0, sr.Tf + Radius(runway), f.Down).Titled("Escoamento local da alma da viga"));
        root.Add(Nbr8800LocalForces.WebCrippling(sr, gr, bearing, 0, f.Down).Titled("Enrugamento da alma da viga"));

        // Consolo sob a alma da viga, a meia mesa da viga da ponta prolongada.
        var stiffener = g.Operations.OfType<StiffenerOperation>().FirstOrDefault(o => o.Member == bracket.Id);
        var load = sr.Bf;
        var fromEnd = g.Operations.OfType<ExtendOperation>().Where(o => o.Member == bracket.Id).Sum(o => o.Distance);
        if (stiffener is not null)
        {
            var width = (sb.Bf - sb.Tw) / 2;
            root.Add(Nbr8800LocalForces.Stiffener(sb, gb, width, stiffener.Thickness, atEnd: true, force: f.Down).Titled("Enrijecedores do consolo sob a viga"));
        }
        else
        {
            root.Add(Nbr8800LocalForces.WebYielding(sb, gb, load, fromEnd, sb.Tf + Radius(bracket), f.Down).Titled("Escoamento local da alma do consolo"));
            root.Add(Nbr8800LocalForces.WebCrippling(sb, gb, load, fromEnd, f.Down).Titled("Enrugamento da alma do consolo"));
        }

        return Parts.Close(root);
    }

    /// <summary>A verificação na pior reação da viga de rolamento das combinações últimas; nula se não for assento.</summary>
    public static (string? Combination, CalcStep Trail)? Governing(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        if (g?.Template != nameof(ClassicTemplates.RunwaySeat))
        {
            return null;
        }

        var f = Reaction(model, forces, g);
        return (f.Combination.Length > 0 ? f.Combination : null, Check(model, g, f));
    }

    /// <summary>
    /// Reação do consolo na viga, em eixos globais, pela cortante na ponta (convenção: V e N são a resultante à esquerda da
    /// seção; na ponta final, a reação é a oposta): de cima para baixo, levantamento e horizontal.
    /// </summary>
    public static SeatForces Reaction(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        var runway = model.Members.First(m => m.Id == g.SupportedMember);
        var axes = runway.LocalAxes();
        var start = runway.Start.Id == g.Node;
        var (down, up, horizontal, name, worst) = (0.0, 0.0, 0.0, "", -1.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(runway.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var x = start ? s[0] : s[^1];
            var sign = start ? 1 : -1;
            // Força do apoio na viga, global: soma das componentes locais (x, y, z) pelos eixos da barra.
            var r = new double[3];
            for (var i = 0; i < 3; i++)
            {
                r[i] = sign * (-x.N * axes[0, i] + x.Vy * axes[1, i] + x.Vz * axes[2, i]);
            }

            var h = Math.Sqrt(r[0] * r[0] + r[1] * r[1]);
            (down, up, horizontal) = (Math.Max(down, r[2]), Math.Max(up, -r[2]), Math.Max(horizontal, h));
            var size = Math.Max(Math.Abs(r[2]), h);
            if (size > worst)
            {
                (name, worst) = (c.Name, size);
            }
        }

        return new SeatForces(down, up, horizontal, name);
    }

    private static double Radius(Member m) => ConnectionChecks.Dimension(m, "r") ?? 0;

    private static ISection Section(Member m)
    {
        double D(string n) => ConnectionChecks.Dimension(m, n) ?? throw new ArgumentException($"A barra {m.Id} precisa de perfil I de catálogo.");
        var (d, bf, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));
        // Só altura, mesas e alma entram em 5.7.3, 5.7.4 e 5.7.9.
        return new ISection(d, bf, tf, tw, d - 2 * tf - 2 * Radius(m), m.Section.Area, m.Section.InertiaY, m.Section.InertiaZ, m.Section.TorsionConstant, 0, 0);
    }
}
