using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Placa de base da perna de cantoneira (torre treliçada), pelo mesmo caminho da base de tubo (<see cref="TubeBaseDesign"/>):
/// área efetiva em volta das abas (SCI P358 item 7, verificações 1 a 4, com a cantoneira no lugar da parede do tubo), pressão
/// de contato do concreto (NBR 8800 6.6.5, A₂ = A₁), espessura mínima com γ_a1, arrancamento todo nos quatro chumbadores com a
/// placa em flexão entre cada chumbador e a aba mais próxima (6.7.2.2), filete em volta da cantoneira (6.2.5) e chumbadores à
/// tração e ao corte (6.3.3). Placa quadrada centrada no centroide da cantoneira; <see cref="TubeBaseLayout.Length"/> =
/// <see cref="TubeBaseLayout.Width"/>.
/// </summary>
public static class AngleBaseDesign
{
    private const string Prefix = "ligacao.base-cantoneira";
    private const string AnchorSteel = "ASTM A36";

    /// <summary>Dorsos das abas a partir do centroide (m): (até o dorso da aba maior, até o dorso da menor).</summary>
    private static (double Leg, double Outer) Backs(BraceSection s)
    {
        var t = s.Thickness;
        // s.Eccentricity é a distância do dorso da aba maior ao centroide; a do dorso da menor, pela mesma conta trocada.
        var other = (s.Depth * t * t / 2 + (s.Width - t) * t * (t + (s.Width - t) / 2)) / (t * (s.Width + s.Depth - t));
        return (s.Eccentricity, other);
    }

    /// <summary>Do centroide até a ponta mais distante das abas (m), nas duas direções da placa.</summary>
    public static double Reach(BraceSection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var (leg, outer) = Backs(s);
        // A aba maior corre ao longo da direção em que o dorso da menor fica a "outer" do centroide, e vice-versa.
        return Math.Max(s.Width - outer, s.Depth - leg);
    }

    /// <summary>
    /// Aba c da área efetiva em volta das duas abas: A = (t + 2c)·(b₁ + b₂ − t + 2c) − c² (as duas faixas se sobrepõem num
    /// quadrado c × c no canto de dentro), sem passar do retângulo cheio (b₁ + 2c)·(b₂ + 2c).
    /// </summary>
    public static double Outstand(BraceSection s, double area)
    {
        ArgumentNullException.ThrowIfNull(s);
        var (t, b1, b2) = (s.Thickness, s.Width, s.Depth);
        double Area(double c) => Math.Min((t + 2 * c) * (b1 + b2 - t + 2 * c) - c * c, (b1 + 2 * c) * (b2 + 2 * c));
        double lo = 0, hi = 1;
        if (Area(0) >= area)
        {
            return 0;
        }

        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = Area(mid) < area ? (mid, hi) : (lo, mid);
        }

        return hi;
    }

    /// <summary>
    /// Espessura mínima no arrancamento: cada chumbador com um quarto da tração, a placa em balanço do chumbador até o ponto
    /// mais perto da cantoneira, numa largura espraiada a 45° (2 × braço, até metade da placa): t = √(4·M·γ_a1/(b·f_y)).
    /// </summary>
    public static double UpliftThickness(BraceSection s, TubeBaseLayout l, double tension, double fy, double gamma)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        var (leg, outer) = Backs(s);
        var t = s.Thickness;
        // Abas no plano da placa (u, v), com o dorso no canto (−outer, −leg): aba maior ao longo de u, menor ao longo de v.
        var bars = new[] { (U0: -outer, U1: s.Width - outer, V0: -leg, V1: t - leg), (U0: -outer, U1: t - outer, V0: -leg, V1: s.Depth - leg) };
        var a = l.Width / 2 - l.Edge;
        var lever = 0.0;
        foreach (var (u, v) in new[] { (a, a), (a, -a), (-a, a), (-a, -a) })
        {
            var near = bars.Min(r => Math.Sqrt(Math.Pow(Math.Max(Math.Max(r.U0 - u, u - r.U1), 0), 2) + Math.Pow(Math.Max(Math.Max(r.V0 - v, v - r.V1), 0), 2)));
            lever = Math.Max(lever, near);
        }

        if (lever <= 0)
        {
            return 0;
        }

        var width = Math.Min(2 * lever, l.Width / 2);
        return Math.Sqrt(4 * (tension / 4) * lever * gamma / (width * fy));
    }

    /// <summary>
    /// Forças axiais equivalentes a N (tração positiva) e aos momentos de uma combinação, como na base de tubo
    /// (<see cref="TubeBaseDesign.Equivalent"/>), com a pior posição da cantoneira para o sentido dos momentos:
    /// <list type="bullet">
    /// <item>concreto e solda: a tensão no ponto mais solicitado das abas, com as inércias em torno do centroide (o produto
    /// de inércia entra), vezes a área;</item>
    /// <item>chumbadores: quatro vezes a força do mais tracionado, com a compressão no dorso da aba, a borda mais perto do
    /// centroide; ou as duas linhas tracionadas, N/4 + M/(2a).</item>
    /// </list>
    /// </summary>
    public static (double Compression, double Anchors, double Weld) Equivalent(BraceSection s, TubeBaseLayout l, double n, double my, double mz)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        var (leg, outer) = Backs(s);
        var (t, b1, b2) = (s.Thickness, s.Width, s.Depth);
        var bars = new[] { (B: b1, H: t, U: b1 / 2 - outer, V: t / 2 - leg), (B: t, H: b2 - t, U: t / 2 - outer, V: (b2 + t) / 2 - leg) };
        var area = bars.Sum(x => x.B * x.H);
        var iu = bars.Sum(x => x.B * x.H * (x.B * x.B / 12 + x.U * x.U));
        var iv = bars.Sum(x => x.B * x.H * (x.H * x.H / 12 + x.V * x.V));
        var iuv = bars.Sum(x => x.B * x.H * x.U * x.V);
        var tips = new (double U, double V)[] { (-outer, -leg), (b1 - outer, -leg), (b1 - outer, t - leg), (t - outer, b2 - leg), (-outer, b2 - leg) };
        var (m, k) = (Math.Abs(my), Math.Abs(mz));
        // Sem saber de que lado do pilar ficam as abas, vale o pior dos sentidos.
        var bending = new[] { (m, k), (m, -k), (k, m), (k, -m) }
            .Max(x => tips.Max(p => Math.Abs((x.Item1 * iv - x.Item2 * iuv) * p.U + (x.Item2 * iu - x.Item1 * iuv) * p.V))) * area / (iu * iv - iuv * iuv);
        var span = l.Width - 2 * l.Edge;
        var c = Math.Min(leg, outer);
        var pry = (m + k + n * c) / (span + 2 * c);
        var both = n > 0 ? n / 4 + (m + k) / (2 * span) : 0;
        return (Math.Max(bending - n, 0), 4 * Math.Max(Math.Max(pry, both), 0), Math.Max(bending + n, 0));
    }

    /// <summary>
    /// Verifica a base com a reação de cada combinação. O momento da base engastada entra como força axial equivalente
    /// (<see cref="Equivalent"/>); na torre de pés rotulados ele não existe.
    /// </summary>
    public static CalcStep Check(BraceSection s, TubeBaseLayout l, BaseForces f, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(f);
        if (s.Shape != BraceShape.Angle)
        {
            throw new ArgumentException("A base de cantoneira é só para cantoneira simples.");
        }

        var (compression, tension, weldTension, shear) = (f.Compression, f.Tension, f.Tension, f.Shear);
        foreach (var m in f.Moments ?? [])
        {
            var e = Equivalent(s, l, m.N, m.My, m.Mz);
            (compression, tension, weldTension) = (Math.Max(compression, e.Compression), Math.Max(tension, e.Anchors), Math.Max(weldTension, e.Weld));
        }

        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: placa de base da perna de cantoneira" };
        var books = new[] { new BookReference("sci-p358", "item 7, com a cantoneira no lugar do tubo") };

        var a1 = l.Length * l.Width;
        var bearing = Nbr8800Connections.ConcreteBearing(l.Fck, a1, a1);
        root.Add(bearing.Trail);
        var fjd = bearing.Resistance;
        var required = Math.Max(compression, 1e-6) / fjd;
        var c = Outstand(s, required);
        var fits = (Reach(s) + c) / (l.Width / 2);
        root.Add(new CalcStep
        {
            Id = Prefix + ".area-efetiva",
            Title = "Área efetiva em volta das abas",
            Formula = "A_ef = (t + 2c)·(b₁ + b₂ − t + 2c) − c² = N_Sd/σ_c,Rd",
            Symbols = new[] { new TrailSymbol("A_ef", required, "m²", "área necessária"), new TrailSymbol("c", c, "m", "aba em volta da cantoneira") },
            Value = c,
            Unit = "m",
            Books = books,
            Comment = "A área efetiva precisa caber na placa, centrada no centroide da cantoneira.",
            Verdict = new TrailVerdict(fits <= 1, fits),
        });

        var tmin = TubeBaseDesign.MinThickness(c, fjd, plate.Fy, Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = Prefix + ".espessura",
            Title = "Espessura da placa",
            Formula = "t_p ≥ c·√(3·σ_c,Rd·γ_a1/f_y)",
            Symbols = new[] { new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel) },
            Value = tmin,
            Unit = "m",
            Books = books,
            Verdict = new TrailVerdict(l.Plate >= tmin - 1e-9, tmin / l.Plate),
        });

        if (tension > 0)
        {
            var uplift = UpliftThickness(s, l, tension, plate.Fy, Nbr8800.GammaA1);
            root.Add(new CalcStep
            {
                Id = Prefix + ".espessura-arrancamento",
                Title = "Espessura da placa no arrancamento",
                Formula = "t_p ≥ √(4·(T/4)·e·γ_a1/(b·f_y)), e = do chumbador à aba mais perto, b = 2e (45°) até metade da placa",
                Symbols = new[] { new TrailSymbol("T_Sd", tension, "kN", "arrancamento nos quatro chumbadores"), new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel) },
                Value = uplift,
                Unit = "m",
                Norm = Nbr8800.Ref("6.7.2.2"),
                Verdict = new TrailVerdict(l.Plate >= uplift - 1e-9, uplift / l.Plate),
            });
        }

        // Filete em volta da cantoneira (dorsos, faces de dentro e pontas): cortante e arrancamento no contorno todo.
        var length = 2 * (s.Width + s.Depth);
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, length, BracingDesign.Fw, force: Math.Sqrt(shear * shear + weldTension * weldTension)).Trail
            .Titled(weldTension > 0 ? "Solda da cantoneira na placa, à cortante e ao arrancamento" : "Solda da cantoneira na placa, à cortante"));

        var rod = BoltMaterial.Rod(ConnectionMaterials.Steel(AnchorSteel));
        var pulled = Nbr8800Connections.BoltTension(l.Anchor, rod, anchorRod: true, force: tension / 4);
        var sheared = Nbr8800Connections.BoltShear(l.Anchor, rod, force: shear / 4);
        root.Add(pulled.Trail.Titled("Chumbador à tração"));
        if (tension / 4 > 1e-6)
            root.Add(ConnectionChecks.ConePending(tension / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        root.Add(ConnectionChecks.AnchorShear(sheared.Trail, shear / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        if (tension > 0 && shear > 0)
        {
            root.Add(Nbr8800Connections.BoltInteraction(tension / 4, pulled.Resistance, shear / 4, sheared.Resistance).Titled("Chumbador à tração e ao corte"));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Escada: placa quadrada com os chumbadores além da ponta das abas (folga de 1,5·d para a porca), de 12,5 a 50 mm, com
    /// chumbadores de 16 a 32 mm; primeiro a espessura, depois o chumbador, por último o tamanho da placa.
    /// </summary>
    public static IEnumerable<TubeBaseLayout> Ladder(BraceSection s, double fck = 25e3, double weldLeg = 0.005)
    {
        ArgumentNullException.ThrowIfNull(s);
        var reach = Reach(s);
        foreach (var margin in new[] { 0.0, 0.05, 0.10, 0.15 })
        {
            foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025, 0.032 })
            {
                var edge = Math.Max(0.05, 2 * d);
                var side = Math.Ceiling(2 * (reach + 1.5 * d + edge + margin) / 0.05 - 1e-9) * 0.05;
                foreach (var t in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375, 0.0445, 0.050 })
                {
                    yield return new TubeBaseLayout(side, side, t, d, edge, weldLeg, fck);
                }
            }
        }
    }

    /// <summary>O primeiro degrau que passa, com filete de 5 mm e, se nenhum passar, de 6 e 8 mm; senão, o de menor aproveitamento.</summary>
    public static TubeBaseLayout Size(BraceSection s, BaseForces f)
    {
        ArgumentNullException.ThrowIfNull(f);
        TubeBaseLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in new[] { 0.005, 0.006, 0.008 }.Where(w => w <= s.Thickness + 1e-9 || w == 0.005).SelectMany(leg => Ladder(s, weldLeg: leg)))
        {
            var v = Check(s, l, f).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best!;
    }
}
