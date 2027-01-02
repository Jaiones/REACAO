using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Terça ou longarina em perfil I parafusada pela mesa na mesa da tesoura, da viga ou do pilar (m): dois parafusos por ponta,
/// um de cada lado da alma.
/// </summary>
/// <param name="Grade">Parafuso.</param>
/// <param name="Diameter">Diâmetro.</param>
/// <param name="Gauge">Entre os dois parafusos, na largura da mesa da terça.</param>
/// <param name="Lever">Do eixo do apoio aos parafusos, ao longo da terça.</param>
public sealed record FlangePurlinLayout(string Grade, double Diameter, double Gauge, double Lever)
{
    /// <summary>Do furo à ponta da terça.</summary>
    public double EndDistance => Lever - PurlinLayout.Gap;
}

/// <summary>
/// Verificação da terça I parafusada pela mesa, pela NBR 8800:2024: parafusos ao corte, à tração e combinados (6.3.3), pressão de
/// contato e distâncias (6.3.3.3, 6.3.9, 6.3.11), alma da terça sobre o apoio (5.7.3 e 5.7.4) e à flexão pela cortante lateral
/// (5.4.2.2); as duas mesas puxadas pelos parafusos vão pelo T equivalente da EN 1993-1-8:2005 (6.2.4, com ℓ_eff da
/// Tabela 6.4), que já inclui o efeito de alavanca.
/// </summary>
// shortcut: a terça assenta direto na mesa; no beiral e na cumeeira, onde a chapa de topo ou de extremidade passa da mesa, ela pede calço, que não é gerado.
public static class FlangePurlinDesign
{
    private const string Prefix = "ligacao.terca-i";

    private static readonly (string Grade, double Diameter)[] Bolts =
        [(PurlinDesign.Grade, 0.0127), ("ASTM F3125 A325", 0.016), ("ASTM F3125 A325", 0.020), ("ASTM F3125 A325", 0.024)];

    /// <summary>Os degraus que cabem nas duas mesas: distâncias às bordas (Tabela 16), porca fora do raio da alma e 3·d entre furos.</summary>
    public static IEnumerable<FlangePurlinLayout> Ladder(Member purlin, Member support)
    {
        var (p, s) = (Shape(purlin), Shape(support));
        static double Up(double x) => Math.Ceiling(x / 0.005 - 1e-9) * 0.005;
        foreach (var (grade, d) in Bolts)
        {
            var edge = Nbr8800Connections.MinEdgeDistance(d);
            // Meia porca sextavada entre vértices: 0,95·d.
            var nut = 0.95 * d;
            var gauge = Up(Math.Max(3 * d, p.Tw + 2 * (Radius(purlin) + nut)));
            var lever = Up(Math.Max(PurlinLayout.Gap + edge, s.Tw / 2 + Radius(support) + nut));
            if ((p.Bf - gauge) / 2 >= edge - 1e-9 && s.Bf / 2 - lever >= edge - 1e-9)
            {
                yield return new(grade, d, gauge, lever);
            }
        }
    }

    /// <summary>O primeiro degrau que passa; senão o último, e a verificação mostra o que falta. Nulo quando nenhum parafuso cabe.</summary>
    public static FlangePurlinLayout? Size(Member purlin, Member support, double n, double vWeb, double vLat) =>
        Ladder(purlin, support).ToList() is { Count: > 0 } ladder ? ladder.Find(l => Check(purlin, support, l, n, vWeb, vLat).Verdict is { Ok: true }) ?? ladder[^1] : null;

    /// <summary>
    /// A ponta de uma terça com a normal <paramref name="n"/>, a cortante na alma <paramref name="vWeb"/> (nos dois sentidos: apoio
    /// e arrancamento) e a cortante lateral <paramref name="vLat"/>, em valor absoluto (kN). A lateral age no eixo da terça e
    /// tomba a ponta: um parafuso puxa e a borda oposta da mesa apoia.
    /// </summary>
    public static CalcStep Check(Member purlin, Member support, FlangePurlinLayout l, double n, double vWeb, double vLat, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        (n, vWeb, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(vLat));
        var (p, s) = (Shape(purlin), Shape(support));
        var (gp, gs) = (ConnectionMaterials.Steel(purlin.Material), ConnectionMaterials.Steel(support.Material));
        var bolt = ConnectionMaterials.Bolt(l.Grade);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: terça em perfil I parafusada pela mesa" };
        var group = new BoltGroup(l.Diameter, l.Grade, 2, 1, l.Gauge, 0, (p.Bf - l.Gauge) / 2, Math.Min(l.EndDistance, s.Bf / 2 - l.Lever), ThreadsInShearPlane: true);
        Parts.Spacing(root, group, Math.Min(p.Tf, s.Tf), Prefix);

        var arm = (l.Gauge + p.Bf) / 2;
        var tilt = vLat * p.D / 2;
        var t = vWeb / 2 + tilt / arm;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.tracao",
            Title = "Tração no parafuso mais puxado",
            Formula = "F_t = V/2 + V_lat·(d/2)/z",
            Value = t,
            Unit = "kN",
            Symbols = new[]
            {
                new TrailSymbol("V", vWeb, "kN", "cortante na alma, como arrancamento"), new TrailSymbol("V_lat", vLat, "kN", "cortante lateral, no eixo da terça"),
                new TrailSymbol("z", arm, "m", "do parafuso à borda oposta da mesa"),
            },
        });
        var v = Math.Sqrt(n * n + vLat * vLat) / 2;
        var vRd = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1, force: v);
        var tRd = Nbr8800Connections.BoltTension(l.Diameter, bolt, force: t);
        root.Add(vRd.Trail.Titled("Parafuso ao corte"));
        root.Add(tRd.Trail.Titled("Parafuso à tração"));
        root.Add(Nbr8800Connections.BoltInteraction(t, tRd.Resistance, v, vRd.Resistance));
        var clear = Math.Min(group.EndDistance, group.EdgeDistance) - Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width / 2;
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, p.Tf, gp, force: v).Trail.Titled("Pressão de contato na mesa da terça"));
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, s.Tf, gs, force: v).Trail.Titled("Pressão de contato na mesa do apoio"));

        // T equivalente, um lado da alma: metade das expressões da Tabela 6.2 para os dois lados, com a fileira no fim da peça.
        void Stub(string name, string key, double m, double e, double length, double tf, SteelGrade g, double bolts, double force)
        {
            var nn = Math.Min(e, 1.25 * m);
            var mpl = 0.25 * length * tf * tf * g.Fy / Nbr8800.GammaA1;
            var sum = bolts * tRd.Resistance;
            var fRd = new[] { 2 * mpl / m, (mpl + nn * sum) / (m + nn), sum }.Min();
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.{key}",
                Title = name,
                Formula = "F_Rd = mín(2·M_pl/m; (M_pl + n·ΣF_t,Rd)/(m + n); ΣF_t,Rd), M_pl = 0,25·ℓ_eff·t_f²·f_y/γ_a1",
                Value = fRd,
                Unit = "kN",
                Norm = new NormReference("EN 1993-1-8", "2005", "6.2.4", "Tabelas 6.2 e 6.4"),
                Symbols = new[]
                {
                    new TrailSymbol("F", force, "kN", "tração de um lado da alma"), new TrailSymbol("m", m, "m", "do parafuso à face da alma, menos 0,8·r"),
                    new TrailSymbol("n", nn, "m", "mín(borda; 1,25·m)"), new TrailSymbol("ℓ_eff", length, "m", "comprimento efetivo"), new TrailSymbol("t_f", tf, "m", "espessura da mesa"),
                },
                Verdict = new TrailVerdict(force <= fRd, force / fRd),
            });
        }

        var (mp, ep) = ((l.Gauge - p.Tw) / 2 - 0.8 * Radius(purlin), (p.Bf - l.Gauge) / 2);
        var e1 = l.EndDistance;
        Stub("Mesa da terça à flexão (T equivalente)", "mesa-terca", mp, ep,
            new[] { 2 * Math.PI * mp, Math.PI * mp + 2 * e1, 4 * mp + 1.25 * ep, 2 * mp + 0.625 * ep + e1 }.Min(), p.Tf, gp, 1, t);
        var (ms, es) = (l.Lever - s.Tw / 2 - 0.8 * Radius(support), s.Bf / 2 - l.Lever);
        // Os dois parafusos, ou só o mais puxado, na mesa do apoio, que segue dos dois lados.
        var alone = Math.Min(2 * Math.PI * ms, 4 * ms + 1.25 * es);
        var both = Math.Min(2 * alone, Math.Min(2 * Math.PI * ms + 2 * l.Gauge, 4 * ms + 1.25 * es + l.Gauge));
        Stub("Mesa do apoio à flexão (T equivalente), parafuso mais puxado", "mesa-apoio", ms, es, alone, s.Tf, gs, 1, t);
        Stub("Mesa do apoio à flexão (T equivalente), os dois parafusos", "mesa-apoio-2", ms, es, both, s.Tf, gs, 2, vWeb);

        // Alma da terça na ponta, apoiada na metade da mesa do apoio.
        var bearing = s.Bf / 2 - PurlinLayout.Gap;
        root.Add(Nbr8800LocalForces.WebYielding(p, gp, bearing, 0, p.Tf + Radius(purlin), vWeb).Titled("Escoamento local da alma da terça"));
        root.Add(Nbr8800LocalForces.WebCrippling(p, gp, bearing, 0, vWeb).Titled("Enrugamento da alma da terça"));
        var width = bearing + p.D / 2;
        var roll = vLat * (p.D / 2 - p.Tf);
        var mRd = width * p.Tw * p.Tw / 4 * gp.Fy / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.alma",
            Title = "Alma da terça à flexão pela cortante lateral",
            Formula = "M_Rd = b·t_w²/4·f_y/γ_a1; M_Sd = V_lat·(d/2 − t_f)",
            Value = mRd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[]
            {
                new TrailSymbol("M_Sd", roll, "kN·m", ""), new TrailSymbol("b", width, "m", "apoio mais d/2, espalhando a 45° até o eixo"), new TrailSymbol("t_w", p.Tw, "m", "espessura da alma"),
            },
            Verdict = new TrailVerdict(roll <= mRd, roll / mRd),
        });
        return Parts.Close(root);
    }

    /// <summary>Perfil I de catálogo: terça que vai por esta ligação e apoio que a recebe.</summary>
    internal static bool Fits(Member m) => new[] { "d", "bf", "tf", "tw" }.All(n => ConnectionChecks.Dimension(m, n) is not null);

    private static double Radius(Member m) => ConnectionChecks.Dimension(m, "r") ?? 0;

    private static ISection Shape(Member m)
    {
        double D(string n) => ConnectionChecks.Dimension(m, n) ?? throw new ArgumentException($"A barra {m.Id} precisa de perfil I de catálogo.");
        var (d, bf, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));
        return new ISection(d, bf, tf, tw, d - 2 * tf - 2 * Radius(m), m.Section.Area, m.Section.InertiaY, m.Section.InertiaZ, m.Section.TorsionConstant, 0, 0);
    }
}
