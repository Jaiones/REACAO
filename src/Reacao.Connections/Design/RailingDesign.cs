using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Placa do montante de guarda-corpo sobre a mesa da viga (m): placa quadrada de lado <paramref name="Side"/> e espessura
/// <paramref name="Plate"/>, quatro parafusos nos cantos a <paramref name="Edge"/> das bordas e filete em volta do montante.
/// </summary>
public sealed record RailPostLayout(double Side, double Plate, double Diameter, double Edge, double WeldLeg)
{
    /// <summary>Distância entre as duas linhas de parafusos (braço do binário).</summary>
    public double Lever => Side - 2 * Edge;

    /// <summary>Montante soldado direto na mesa, sem placa nem parafusos (lado nulo).</summary>
    public bool Welded => Side == 0;

    /// <summary>Montante soldado direto na mesa com filete de perna <paramref name="leg"/>.</summary>
    public static RailPostLayout Weld(double leg) => new(0, 0, 0, 0, leg);
}

/// <summary>Esforços na base do montante: maiores tração, cortante e momento das combinações últimas (kN, kN·m).</summary>
public sealed record RailPostForces(string Combination, double Tension, double Shear, double Moment);

/// <summary>
/// Montante tubular (CHS ou RHS) de guarda-corpo parafusado na mesa de cima da viga por uma placa soldada nele
/// ("Railing post connection" do Revit), pela NBR 8800:2024: parafusos à tração pelo momento como binário entre as duas
/// linhas, mais a tração dividida por quatro (6.3.3.1), ao corte (6.3.3.2) e combinados (6.3.3.4), espaçamentos, pressão
/// de contato na placa e na mesa (6.3.3.3), flexão da placa entre o parafuso e a face do montante (momento plástico com
/// γ_a1) e o filete em volta do montante como linha (6.2.5), com o momento pelo módulo da linha de solda.
/// </summary>
public static class RailingDesign
{
    private const string Prefix = "ligacao.montante";

    /// <summary>Verifica a placa do montante para tração, cortante e momento na base (kN, kN·m, positivos).</summary>
    /// <param name="flange">Espessura da mesa da viga.</param>
    /// <param name="web">Placa lateral parafusada na alma do banzo (<paramref name="flange"/> é então a espessura da alma): o
    /// momento também gira o grupo de parafusos no plano da placa, e essa cortante soma à da força cortante.</param>
    public static CalcStep Check(BraceSection s, RailPostLayout l, double flange, ConnectionSteel beamSteel, double tension, double shear, double moment, int id = 0, bool web = false)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (!s.Tube || !(flange > 0) || !(tension >= 0) || !(shear >= 0) || !(moment >= 0))
        {
            throw new ArgumentException("O montante é tubo, a mesa tem espessura e os esforços entram positivos.");
        }

        if (l.Welded)
        {
            var direct = new CalcStep { Id = Prefix, Title = $"Ligação {id}: montante de guarda-corpo soldado na viga" };
            direct.Add(WeldCheck(s, l.WeldLeg, tension, shear, moment, "Solda do montante na mesa, por metro"));
            return Parts.Close(direct);
        }

        var arm = Arm(s, l);
        if (!(arm > 0))
        {
            throw new ArgumentException("Os parafusos precisam ficar fora do montante.");
        }

        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var mesa = ConnectionMaterials.Steel(beamSteel);
        var bolt = ConnectionMaterials.Bolt(BracingDesign.Grade);
        var root = new CalcStep { Id = Prefix, Title = web ? $"Ligação {id}: montante de guarda-corpo na alma do banzo" : $"Ligação {id}: montante de guarda-corpo na viga" };

        // shortcut: momento resultante √(M_y² + M_z²) com o braço entre linhas; com momento na diagonal da placa o braço é maior (a favor da segurança).
        var t = moment / l.Lever / 2 + tension / 4;
        // Na alma, o momento no plano da placa vai aos parafusos como torção: M/(4·r), r = Lever/√2 (a favor da segurança, o
        // momento resultante entra nos dois mecanismos).
        var v = shear / 4 + (web ? moment / (2 * Math.Sqrt(2) * l.Lever) : 0);
        var ft = Nbr8800Connections.BoltTension(l.Diameter, bolt, force: t);
        var fv = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1, force: v);
        root.Add(ft.Trail.Titled("Parafuso à tração (binário e tração)"));
        root.Add(fv.Trail.Titled("Parafuso ao corte"));
        root.Add(Nbr8800Connections.BoltInteraction(t, ft.Resistance, v, fv.Resistance));
        Parts.Spacing(root, new BoltGroup(l.Diameter, BracingDesign.Grade, 2, 2, l.Lever, l.Lever, l.Edge, l.Edge), Math.Min(l.Plate, flange), Prefix);
        var hole = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        root.Add(Nbr8800Connections.Bearing(l.Edge - hole / 2, l.Diameter, l.Plate, plate, force: v).Trail.Titled("Pressão de contato na placa"));
        root.Add(Nbr8800Connections.Bearing(l.Lever - hole, l.Diameter, flange, mesa, force: v).Trail.Titled(web ? "Pressão de contato na alma" : "Pressão de contato na mesa"));

        // Placa: os dois parafusos da linha tracionada fletem a placa na face do montante.
        var msd = 2 * t * arm;
        var mrd = l.Side * l.Plate * l.Plate / 4 * plate.Fy / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = Prefix + ".placa",
            Title = "Placa à flexão na face do montante",
            Formula = "M_Sd = 2·F_t,Sd·a ≤ M_Rd = B·t²/4·f_y/γ_a1",
            Symbols = new[]
            {
                new TrailSymbol("a", arm, "m", "do parafuso à face do montante"), new TrailSymbol("B", l.Side, "m", "lado da placa"),
                new TrailSymbol("t", l.Plate, "m", "placa"), new TrailSymbol("M_Sd", msd, "kN·m", "solicitante"),
            },
            Value = mrd,
            Unit = "kN·m",
            Verdict = new TrailVerdict(msd <= mrd, msd / mrd),
        });

        root.Add(WeldCheck(s, l.WeldLeg, tension, shear, moment, "Solda do montante na placa, por metro"));
        return Parts.Close(root);
    }

    // Solda em volta do montante como linha: força por metro f = √[(N/P + M/S)² + (V/P)²].
    // shortcut: perímetro e módulo do tubo cortado reto; no banzo inclinado o contorno é uma elipse maior (a favor da segurança).
    private static CalcStep WeldCheck(BraceSection s, double leg, double tension, double shear, double moment, string title)
    {
        var (perimeter, modulus) = WeldLine(s);
        var normal = tension / perimeter + moment / modulus;
        var f = Math.Sqrt(normal * normal + Math.Pow(shear / perimeter, 2));
        return Nbr8800Connections.FilletWeld(leg, 1, BracingDesign.Fw, force: f).Trail.Titled(title);
    }

    /// <summary>Do parafuso à face do montante, na direção da flexão (lado maior do tubo retangular).</summary>
    public static double Arm(BraceSection s, RailPostLayout l)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        return l.Side / 2 - l.Edge - Math.Max(s.Width, s.Depth) / 2;
    }

    /// <summary>
    /// Perímetro P e módulo S da solda em volta do tubo como linha (m, m²): CHS P = π·D, S = π·D²/4; RHS
    /// P = 2·(h + b), S = b·h + h²/3, com h o lado maior.
    /// </summary>
    public static (double Perimeter, double Modulus) WeldLine(BraceSection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Shape == BraceShape.CircularTube)
        {
            return (Math.PI * s.Width, Math.PI * s.Width * s.Width / 4);
        }

        var (h, b) = (Math.Max(s.Width, s.Depth), Math.Min(s.Width, s.Depth));
        return (2 * (h + b), b * h + h * h / 3);
    }

    /// <summary>Degraus: parafusos de 16 e 20 mm, borda pela Tabela 16 arredondada a 5 mm, folga de 2·d até o montante, placa de 8 a 19 mm, filete de 5 a 8 mm.</summary>
    public static IEnumerable<RailPostLayout> Ladder(BraceSection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var w = Math.Max(s.Width, s.Depth);
        foreach (var d in new[] { 0.016, 0.020 })
        {
            var e = Math.Ceiling(Nbr8800Connections.MinEdgeDistance(d) / 0.005 - 1e-9) * 0.005;
            foreach (var extra in new[] { 0.0, 0.05 })
            {
                var side = Math.Ceiling((w + 2 * (e + 2 * d) + extra) / 0.01 - 1e-9) * 0.01;
                foreach (var t in new[] { 0.008, 0.0095, 0.0125, 0.016, 0.019 })
                {
                    foreach (var leg in new[] { 0.005, 0.006, 0.008 })
                    {
                        yield return new RailPostLayout(side, t, d, e, leg);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Degraus da placa lateral na alma: as duas linhas de parafusos dentro da altura livre <paramref name="clear"/> da alma
    /// (centro do furo a pelo menos um diâmetro da mesa), folga de um diâmetro até o montante, parafusos de 16 e 20 mm.
    /// </summary>
    public static IEnumerable<RailPostLayout> SideLadder(BraceSection s, double clear)
    {
        ArgumentNullException.ThrowIfNull(s);
        var w = Math.Max(s.Width, s.Depth);
        foreach (var d in new[] { 0.016, 0.020 })
        {
            var e = Math.Ceiling(Nbr8800Connections.MinEdgeDistance(d) / 0.005 - 1e-9) * 0.005;
            var side = Math.Ceiling((w + 2 * (e + d)) / 0.01 - 1e-9) * 0.01;
            if (side - 2 * e + 2 * d > clear + 1e-9)
            {
                continue;
            }

            foreach (var t in new[] { 0.008, 0.0095, 0.0125, 0.016, 0.019 })
            {
                foreach (var leg in new[] { 0.005, 0.006, 0.008 })
                {
                    yield return new RailPostLayout(side, t, d, e, leg);
                }
            }
        }
    }

    /// <summary>O primeiro degrau que passa; senão, o de menor aproveitamento.</summary>
    /// <param name="welded">Soldado direto na mesa: só a perna do filete muda (5, 6 e 8 mm).</param>
    /// <param name="clear">Placa lateral na alma: altura livre da alma; <paramref name="flange"/> é a espessura da alma.</param>
    public static RailPostLayout Size(BraceSection s, double flange, ConnectionSteel beamSteel, RailPostForces f, bool welded = false, double? clear = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        RailPostLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in welded ? new[] { 0.005, 0.006, 0.008 }.Select(RailPostLayout.Weld) : clear is { } c ? SideLadder(s, c) : Ladder(s))
        {
            var v = Check(s, l, flange, beamSteel, f.Tension, f.Shear, f.Moment, web: clear is not null).Verdict!;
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

    /// <summary>Maiores tração, cortante e momento na ponta do montante no nó, nas combinações últimas; a combinação do maior momento.</summary>
    public static RailPostForces Governing(IDesignForces forces, Member post, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(post);
        var (name, tension, shear, moment, max) = ("", 0.0, 0.0, 0.0, -1.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(post.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var f = post.Start.Id == node ? s[0] : s[^1];
            var m = Math.Sqrt(f.My * f.My + f.Mz * f.Mz);
            (tension, shear, moment) = (Math.Max(tension, f.N), Math.Max(shear, Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz)), Math.Max(moment, m));
            if (m > max)
            {
                (name, max) = (c.Name, m);
            }
        }

        return new RailPostForces(name, tension, shear, moment);
    }
}
