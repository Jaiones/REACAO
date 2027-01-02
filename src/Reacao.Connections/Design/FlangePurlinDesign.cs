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
/// Assento em tê soldado no banzo de tubo circular (m): chapa em pé de través no banzo e, em cima dela, a chapa deitada que recebe a mesa da terça I.
/// </summary>
/// <param name="Bolts">Parafusos da mesa da terça na chapa deitada.</param>
/// <param name="Plate">Espessura da chapa deitada.</param>
/// <param name="Stub">Espessura da chapa em pé, no plano da alma da terça.</param>
/// <param name="Weld">Perna dos filetes, no banzo e entre as chapas.</param>
/// <param name="Length">Comprimento das duas chapas ao longo da terça.</param>
/// <param name="Width">Largura da chapa deitada.</param>
public sealed record FlangeSeatLayout(FlangePurlinLayout Bolts, double Plate, double Stub, double Weld, double Length, double Width)
{
    /// <summary>Altura da chapa em pé acima do banzo: passa a porca e a chave.</summary>
    public const double Height = 0.060;
}

/// <summary>
/// Chapa entre as mesas do pilar I, rente às pontas delas, que recebe a mesa da longarina I do lado da alma (pilar de canto) (m).
/// </summary>
/// <param name="Bolts">Parafusos da mesa da longarina na chapa.</param>
/// <param name="Plate">Espessura da chapa.</param>
/// <param name="Weld">Perna do filete na face de dentro de cada mesa.</param>
/// <param name="Width">Largura da chapa, ao longo do pilar.</param>
public sealed record FlangeInfillLayout(FlangePurlinLayout Bolts, double Plate, double Weld, double Width);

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
        var s = Shape(support);
        return Check(purlin, l, n, vWeb, vLat, id, ConnectionMaterials.Steel(support.Material), s.Tf, s.Bf / 2, (s.Tw, Radius(support)), null);
    }

    /// <summary>A mesma ponta na chapa deitada do assento em tê (<see cref="FlangeSeatLayout"/>).</summary>
    public static CalcStep Check(Member purlin, FlangeSeatLayout l, double n, double vWeb, double vLat, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        return Check(purlin, l.Bolts, n, vWeb, vLat, id, ConnectionMaterials.Steel(PurlinDesign.Steel), l.Plate, l.Length / 2, null, l);
    }

    private static CalcStep Check(Member purlin, FlangePurlinLayout l, double n, double vWeb, double vLat, int id, SteelGrade gs, double tfs, double half, (double Tw, double R)? web, FlangeSeatLayout? seat)
    {
        (n, vWeb, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(vLat));
        var p = Shape(purlin);
        var gp = ConnectionMaterials.Steel(purlin.Material);
        var bolt = ConnectionMaterials.Bolt(l.Grade);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: terça em perfil I parafusada pela mesa" };
        var group = new BoltGroup(l.Diameter, l.Grade, 2, 1, l.Gauge, 0, (p.Bf - l.Gauge) / 2, Math.Min(l.EndDistance, half - l.Lever), ThreadsInShearPlane: true);
        Parts.Spacing(root, group, Math.Min(p.Tf, tfs), Prefix);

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
        root.Add(Nbr8800Connections.Bearing(clear, l.Diameter, tfs, gs, force: v).Trail.Titled("Pressão de contato na mesa do apoio"));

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
        if (web is { } w)
        {
            var (ms, es) = (l.Lever - w.Tw / 2 - 0.8 * w.R, half - l.Lever);
            // Os dois parafusos, ou só o mais puxado, na mesa do apoio, que segue dos dois lados.
            var alone = Math.Min(2 * Math.PI * ms, 4 * ms + 1.25 * es);
            var both = Math.Min(2 * alone, Math.Min(2 * Math.PI * ms + 2 * l.Gauge, 4 * ms + 1.25 * es + l.Gauge));
            Stub("Mesa do apoio à flexão (T equivalente), parafuso mais puxado", "mesa-apoio", ms, es, alone, tfs, gs, 1, t);
            Stub("Mesa do apoio à flexão (T equivalente), os dois parafusos", "mesa-apoio-2", ms, es, both, tfs, gs, 2, vWeb);
        }
        else if (seat is not null)
        {
            // A chapa em pé fica sob a alma da terça: um parafuso de cada lado, e a charneira vai junto do filete.
            var (ms, es) = ((l.Gauge - seat.Stub) / 2 - 0.8 * seat.Weld, (seat.Width - l.Gauge) / 2);
            var end = half - l.Lever;
            Stub("Chapa deitada do assento à flexão (T equivalente)", "assento", ms, es,
                new[] { 2 * Math.PI * ms, Math.PI * ms + 2 * end, 4 * ms + 1.25 * es, 2 * ms + 0.625 * es + end }.Min(), tfs, gs, 1, t);
        }

        // Alma da terça na ponta, apoiada na metade da mesa do apoio ou do assento.
        var bearing = half - PurlinLayout.Gap;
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

    /// <summary>A mesma ponta na chapa entre as mesas do apoio (<see cref="FlangeInfillLayout"/>).</summary>
    public static CalcStep Check(Member purlin, Member support, FlangeInfillLayout l, double n, double vWeb, double vLat, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        (n, vWeb, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(vLat));
        var (p, s, steel) = (Shape(purlin), Shape(support), ConnectionMaterials.Steel(PurlinDesign.Steel));
        var span = s.D - 2 * s.Tf;
        var root = Check(purlin, l.Bolts, n, vWeb, vLat, id, steel, l.Plate, span / 2, null, null);

        // Chapa biapoiada nas mesas, com a carga a Lever do eixo; a metade da largura leva o parafuso mais puxado, que já tem o tombamento.
        var (near, far) = (span / 2 - l.Bolts.Lever, span / 2 + l.Bolts.Lever);
        var t = vWeb / 2 + vLat * p.D / (l.Bolts.Gauge + p.Bf);
        var (m, mRd) = (t * near * far / span, l.Width / 2 * l.Plate * l.Plate / 4 * steel.Fy / Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.chapa",
            Title = "Chapa entre as mesas à flexão, por parafuso",
            Formula = "M_Sd = F_t·a·b/L; M_Rd = (B/2)·t²/4·f_y/γ_a1",
            Value = mRd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[]
            {
                new TrailSymbol("M_Sd", m, "kN·m", ""), new TrailSymbol("F_t", t, "kN", "tração no parafuso mais puxado"), new TrailSymbol("a", near, "m", "até a mesa mais perto"),
                new TrailSymbol("b", far, "m", "até a outra mesa"), new TrailSymbol("L", span, "m", "entre as mesas"), new TrailSymbol("B", l.Width, "m", "largura da chapa"), new TrailSymbol("t", l.Plate, "m", "espessura"),
            },
            Verdict = new TrailVerdict(m <= mRd, m / mRd),
        });

        // Filete na mesa mais perto: a parte da reação dela, a normal inteira e o pico do tombamento ao longo da largura (M/(B²/6)).
        var share = far / span;
        var cord = Math.Sqrt(Math.Pow(vWeb * share + 6 * vLat * p.D / 2 * share / l.Width, 2) + Math.Pow(vLat * share, 2) + n * n);
        root.Add(Nbr8800Connections.FilletWeld(l.Weld, Nbr8800Connections.FilletEffectiveLength(l.Width, l.Weld), BracingDesign.Fw, force: cord).Trail.Titled("Solda da chapa na mesa mais perto"));

        // A normal da longarina dobra a ponta da mesa do pilar, espalhada a 45° até a alma.
        var arm = (s.Bf - s.Tw) / 2;
        var (mf, mfRd) = (n * arm, (l.Width + 2 * arm) * s.Tf * s.Tf / 4 * ConnectionMaterials.Steel(support.Material).Fy / Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.mesa-pilar",
            Title = "Mesa do pilar à flexão pela normal da longarina",
            Formula = "M_Sd = N·(b_f − t_w)/2; M_Rd = (B + b_f − t_w)·t_f²/4·f_y/γ_a1",
            Value = mfRd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[] { new TrailSymbol("M_Sd", mf, "kN·m", ""), new TrailSymbol("N", n, "kN", "normal da longarina"), new TrailSymbol("t_f", s.Tf, "m", "mesa do pilar") },
            Verdict = new TrailVerdict(mf <= mfRd, mf / mfRd),
        });
        return Parts.Close(root);
    }

    /// <summary>A chapa entre as mesas mais fina que passa; senão a maior. Nulo quando nenhum parafuso cabe entre as mesas do apoio.</summary>
    public static FlangeInfillLayout? SizeInfill(Member purlin, Member support, double n, double vWeb, double vLat)
    {
        var (p, s) = (Shape(purlin), Shape(support));
        static double Up(double x) => Math.Ceiling(x / 0.005 - 1e-9) * 0.005;
        var ladder = new List<FlangeInfillLayout>();
        foreach (var t in Plates)
        {
            foreach (var (grade, d) in Bolts)
            {
                var edge = Nbr8800Connections.MinEdgeDistance(d);
                var (nut, weld) = (0.95 * d, Math.Min(Math.Max(0.005, Math.Ceiling(0.7 * t / 0.001) * 0.001), 0.012));
                var gauge = Up(Math.Max(3 * d, p.Tw + 2 * (Radius(purlin) + nut)));
                var lever = Up(PurlinLayout.Gap + edge);
                if ((p.Bf - gauge) / 2 >= edge - 1e-9 && s.D / 2 - s.Tf - lever >= Math.Max(edge, weld + nut) - 1e-9)
                {
                    ladder.Add(new(new(grade, d, gauge, lever), t, weld, Up(Math.Max(p.Bf, gauge + 2 * edge))));
                }
            }
        }

        return ladder.Count == 0 ? null : ladder.Find(l => Check(purlin, support, l, n, vWeb, vLat).Verdict is { Ok: true }) ?? ladder[^1];
    }

    private static readonly double[] Plates = [0.0095, 0.0127, 0.016, 0.019, 0.0222, 0.0254];

    /// <summary>
    /// O assento mais fino que passa com as pontas <paramref name="purlins"/> no nó <paramref name="node"/>; senão o maior, e a verificação
    /// mostra o que falta. Nulo quando nenhum parafuso cabe na mesa da terça.
    /// </summary>
    public static FlangeSeatLayout? SizeSeat(StructuralModel model, IDesignForces? forces, int node, IReadOnlyList<Member> purlins, Member chord, double factor)
    {
        ArgumentNullException.ThrowIfNull(purlins);
        var p = Shape(purlins[0]);
        static double Up(double x) => Math.Ceiling(x / 0.005 - 1e-9) * 0.005;
        // A chapa cobre o tubo inteiro: a parede resiste mais com β = 1.
        var across = PurlinTemplates.SeatWidth(model, node, purlins[0], chord);
        var ladder = new List<FlangeSeatLayout>();
        foreach (var t in Plates)
        {
            foreach (var (grade, d) in Bolts)
            {
                var edge = Nbr8800Connections.MinEdgeDistance(d);
                var (nut, weld) = (0.95 * d, Math.Max(0.005, Math.Ceiling(0.6 * t / 0.001) * 0.001));
                var gauge = Up(Math.Max(3 * d, Math.Max(p.Tw + 2 * (Radius(purlins[0]) + nut), t + 2 * (weld + nut))));
                var lever = Up(PurlinLayout.Gap + edge);
                if ((p.Bf - gauge) / 2 >= edge - 1e-9)
                {
                    ladder.Add(new(new(grade, d, gauge, lever), t, t, weld, Up(Math.Max(2 * (lever + edge), across)), Up(gauge + 2 * edge)));
                }
            }
        }

        if (ladder.Count == 0 || forces is null)
        {
            return ladder.FirstOrDefault();
        }

        var ends = purlins.Select(q => (Purlin: q, F: PurlinDesign.Governing(forces, q, node))).ToList();
        return ladder.Find(l => ends.All(e => Check(e.Purlin, l, factor * e.F.N, factor * e.F.VWeb, factor * e.F.VLat).Verdict is { Ok: true })
            && Tee(model, forces, node, purlins, chord, l, factor).Verdict is { Ok: true }) ?? ladder[^1];
    }

    /// <summary>
    /// A chapa em pé do assento, a solda dela no banzo e a parede do tubo, com as terças do nó somadas em cada combinação: a cortante
    /// lateral age no eixo da terça e a normal não equilibrada, na mesa dela.
    /// </summary>
    public static CalcStep Tee(StructuralModel model, IDesignForces forces, int node, IReadOnlyList<Member> purlins, Member chord, FlangeSeatLayout l, double factor = 1)
    {
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var steel = ConnectionMaterials.Steel(PurlinDesign.Steel);
        var b = Math.Min(l.Length, PurlinTemplates.SeatWidth(model, node, purlins[0], chord));
        var (latArm, axialArm) = (FlangeSeatLayout.Height + l.Plate + Shape(purlins[0]).D / 2, FlangeSeatLayout.Height + l.Plate);
        var root = new CalcStep { Id = $"{Prefix}.te", Title = "Assento em tê no banzo" };
        var fy = steel.Fy / Nbr8800.GammaA1;
        var (plate, cord) = ((U: 0.0, V: 0.0, Lat: 0.0, N: 0.0, Name: ""), 0.0);
        foreach (var (name, web, lat, axial) in PurlinDesign.Together(forces, purlins, node))
        {
            var (v, m, n) = (factor * web, factor * lat * latArm, factor * axial);
            var u = v / (b * l.Stub * fy) + m / (b * l.Stub * l.Stub / 4 * fy) + n * axialArm / (l.Stub * b * b / 4 * fy);
            if (u > plate.U)
            {
                plate = (u, v, factor * lat, n, name);
            }

            // Por cordão, no comprimento b: V/2, o binário de V_lat entre os dois e o pico de N·h ao longo dele (M/(b²/6), metade em cada).
            cord = Math.Max(cord, Math.Sqrt(Math.Pow(v / 2 + m / l.Stub + 3 * n * axialArm / b, 2) + Math.Pow(n / 2, 2)));
        }

        root.Add(new CalcStep
        {
            Id = $"{Prefix}.te.chapa",
            Title = "Chapa em pé do assento, junto ao banzo",
            Formula = "V/(b·t·f_y/γ_a1) + V_lat·h₁/(b·t²/4·f_y/γ_a1) + N·h₂/(t·b²/4·f_y/γ_a1) ≤ 1",
            Value = plate.U,
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[]
            {
                new TrailSymbol("V", plate.V, "kN", plate.Name), new TrailSymbol("V_lat", plate.Lat, "kN", ""), new TrailSymbol("N", plate.N, "kN", "normal que as duas terças não equilibram"),
                new TrailSymbol("h₁", latArm, "m", "até o eixo da terça"), new TrailSymbol("h₂", axialArm, "m", "até a mesa da terça"), new TrailSymbol("b", b, "m", "chapa sobre o banzo"), new TrailSymbol("t", l.Stub, "m", "espessura"),
            },
            Verdict = new TrailVerdict(plate.U <= 1, plate.U),
        });
        root.Add(Nbr8800Connections.FilletWeld(l.Weld, Nbr8800Connections.FilletEffectiveLength(b, l.Weld), BracingDesign.Fw, force: cord).Trail.Titled("Solda do assento no banzo, por cordão"));
        return PurlinDesign.WithWall(model, forces, chord, node, purlins, (l.Stub, l.Length, latArm, axialArm), root, factor);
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
