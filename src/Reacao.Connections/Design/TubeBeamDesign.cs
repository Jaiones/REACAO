using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Viga (ou pilar) de tubo soldada na face de outro tubo (<see cref="BracingTemplates.TubeJoint"/>): além da normal, que o nó de treliça
/// confere, a cortante e o momento da ponta. A parede pela EN 1993-1-8:2005 (circular, tabela 7.5; retangular, tabela 7.14, com β até
/// 0,85, e a distorção do banzo), a cortante pelos dois lados do contorno (0,6·f_y·t₀) e o filete pelo método elástico da linha.
/// Na ponta rotulada o momento na face é V vezes meia largura do tubo de apoio: o modelo de barras põe a rótula no eixo dele.
/// Medidas em m, forças em kN.
/// </summary>
public static class TubeBeamDesign
{
    private const string Prefix = "ligacao.viga-de-tubo";

    /// <summary>
    /// A barra leva carga de viga: pelo uso, ou, sem uso marcado, porque a cortante passa da normal. Na alma de treliça o momento da ponta
    /// é secundário (EN 1993-1-8, 5.1.5); no montante de pórtico transversal, quem confere o momento do canto é a viga que chega no mesmo nó.
    /// </summary>
    internal static bool Applies(IDesignForces forces, Member brace, int node) =>
        brace.Design?.Role is MemberRole.Beam or MemberRole.Column
        || brace.Design?.Role != MemberRole.Brace
            && Ends(forces, brace, node).Select(e => (V: Math.Sqrt(e.F.Vy * e.F.Vy + e.F.Vz * e.F.Vz), N: Math.Abs(e.F.N))).DefaultIfEmpty().MaxBy(e => e.V) is var w && w.V > 0.5 && w.V > w.N;

    private static IEnumerable<(string Name, SectionForces F)> Ends(IDesignForces forces, Member m, int node) =>
        forces.Combinations.Where(k => k.Ultimate).Select(k => (k.Name, S: forces.Stations(m.Id, k.Name))).Where(k => k.S.Count > 0)
            .Select(k => (k.Name, m.Start.Id == node ? k.S[0] : k.S[^1]));

    /// <summary>As verificações da ponta, com o filete de perna <paramref name="leg"/>; vazia quando a barra só tem normal.</summary>
    /// <param name="ratio">Compressão do banzo sobre f_y.</param>
    internal static IReadOnlyList<CalcStep> Check(StructuralModel model, IDesignForces forces, Member chord, BraceSection cs, Member brace, int node, double leg, double ratio)
    {
        if (!Applies(forces, brace, node) || BracingDesign.Section(brace) is not { Tube: true } s)
        {
            return [];
        }

        var direction = BracingTemplates.Direction(brace, node);
        var along = BracingTemplates.Direction(chord, node);
        var side = (direction - along * Vector3.Dot(direction, along)).Normalized();
        var across = Vector3.Cross(along, side).Normalized();
        var (h0, b0) = BracingTemplates.FaceSize(chord, cs, side);
        // h e b: lados da viga ao longo do banzo e através da face dele.
        var (b, h) = BracingTemplates.FaceSize(brace, s, across);
        var circular = cs.Shape == BraceShape.CircularTube;
        var (fy, t0) = (ConnectionMaterials.Steel(chord.Material).Fy, cs.Thickness);
        var unit = fy * t0 * t0 / Nbr8800.GammaA1;
        var beta = Math.Min(b / b0, circular ? 1 : 0.85);
        var k = circular ? TubeJointDesign.Kp(ratio) : RhsJointDesign.Kn(ratio, beta);
        double nRd, ipRd, opRd;
        if (circular)
        {
            var gamma = b0 / (2 * t0);
            var punch = fy * t0 * h * h / Math.Sqrt(3) / Nbr8800.GammaA1;
            nRd = k * unit * Math.Pow(gamma, 0.2) * (2.8 + 14.2 * beta * beta);
            ipRd = Math.Min(4.85 * unit * h * Math.Sqrt(gamma) * beta * k, punch);
            opRd = Math.Min(unit * h * 2.7 / (1 - 0.81 * beta) * k, punch);
        }
        else
        {
            var eta = h / b0;
            var bw = beta * b0;
            nRd = k * unit / (1 - beta) * (2 * eta + 4 * Math.Sqrt(1 - beta));
            ipRd = k * unit * h * (1 / (2 * eta) + 2 / Math.Sqrt(1 - beta) + eta / (1 - beta));
            opRd = Math.Min(k * unit * (h * (1 + beta) / (2 * (1 - beta)) + Math.Sqrt(2 * b0 * bw * (1 + beta) / (1 - beta))),
                2 * fy * t0 * (h * t0 + Math.Sqrt(b0 * h0 * t0 * (b0 + h0))) / Nbr8800.GammaA1);
        }

        var ends = Ends(forces, brace, node).ToList();
        var largest = ends.Select(e => Math.Sqrt(e.F.N * e.F.N + e.F.Vy * e.F.Vy + e.F.Vz * e.F.Vz)).DefaultIfEmpty(0).Max();
        var raise = MinimumForce.Scale(model, forces, brace, largest);
        // Filete em volta da ponta, por metro de garganta: L, e I da linha nos dois eixos.
        var round = s.Shape == BraceShape.CircularTube;
        var length = round ? Math.PI * b : 2 * (b + h);
        var (wip, wop) = round ? (Math.PI * h * h / 4, Math.PI * b * b / 4) : (h * h / 3 + b * h, b * b / 3 + b * h);
        var weld = Nbr8800Connections.FilletWeld(leg, 1, BracingDesign.Fw).Resistance;
        var rows = ends.Select(e =>
        {
            var (shear, moment) = BracingDesign.Vectors(brace, e.F);
            var (n, vip, vop) = (Math.Abs(e.F.N) * raise, Math.Abs(Vector3.Dot(shear, along)) * raise, Math.Abs(Vector3.Dot(shear, across)) * raise);
            // Momento no plano do banzo com a viga: em torno do eixo atravessado na face.
            var mip = Math.Max(Math.Abs(Vector3.Dot(moment, across)), vip * h0 / 2);
            var mop = Math.Max(Math.Abs(Vector3.Dot(moment, along)), vop * h0 / 2);
            var wall = circular ? n / nRd + Math.Pow(mip / ipRd, 2) + mop / opRd : n / nRd + mip / ipRd + mop / opRd;
            var cut = Math.Sqrt(Math.Pow(vip / h, 2) + Math.Pow(vop / b, 2)) / 2;
            var line = Math.Sqrt(Math.Pow(n / length + mip / wip + mop / wop, 2) + cut * cut);
            return (e.Name, N: n, Vip: vip, Vop: vop, Mip: mip, Mop: mop, Wall: wall, Cut: cut, Line: line);
        }).ToList();
        if (rows.Count == 0 || rows.Max(r => Math.Max(r.Vip + r.Vop, r.Mip + r.Mop)) < MinimumForce.Noise)
        {
            return [];
        }

        var (worst, sheared, welded) = (rows.MaxBy(r => r.Wall), rows.MaxBy(r => r.Cut), rows.MaxBy(r => r.Line));
        var local = 0.6 * fy * t0 / Nbr8800.GammaA1;
        var steps = new List<CalcStep>
        {
            new()
            {
                Id = Prefix + ".parede",
                Title = $"Parede do tubo de apoio sob a viga (barra {brace.Id})",
                Formula = circular ? "N/N_Rd + (M_ip/M_ip,Rd)² + M_op/M_op,Rd ≤ 1" : "N/N_Rd + M_ip/M_ip,Rd + M_op/M_op,Rd ≤ 1",
                Symbols =
                [
                    new("N", worst.N, "kN", worst.Name), new("N_Rd", nRd, "kN", "da parede"), new("M_ip", worst.Mip, "kN·m", "ao longo do tubo de apoio"), new("M_ip,Rd", ipRd, "kN·m", "da parede"),
                    new("M_op", worst.Mop, "kN·m", "em torno do eixo do tubo de apoio"), new("M_op,Rd", opRd, "kN·m", "da parede"), new("β", b / b0, "", "largura da viga sobre a da face"),
                ],
                Value = worst.Wall,
                Norm = circular ? new NormReference("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.5") : new NormReference("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.14"),
                Comment = "O momento na face é o maior entre o da ponta e a cortante vezes meia largura do tubo de apoio.",
                Verdict = new TrailVerdict(worst.Wall <= 1, worst.Wall),
            },
            new()
            {
                Id = Prefix + ".cortante",
                Title = $"Cortante da viga na parede do tubo de apoio (barra {brace.Id})",
                Formula = "V/(2·ℓ) ≤ 0,6·f_y·t₀/γ_a1",
                Symbols = [new("V", Math.Sqrt(sheared.Vip * sheared.Vip + sheared.Vop * sheared.Vop), "kN", sheared.Name), new("V/(2·ℓ)", sheared.Cut, "kN/m", "nos dois lados da viga paralelos à cortante"), new("t₀", t0, "m", "parede do tubo de apoio")],
                Value = local,
                Unit = "kN/m",
                Norm = Nbr8800.Ref("6.5.5"),
                Verdict = new TrailVerdict(sheared.Cut <= local, sheared.Cut / local),
            },
            new()
            {
                Id = Prefix + ".solda",
                Title = $"Solda da viga com cortante e momento (barra {brace.Id})",
                Formula = "√[(N/L + M_ip/W_ip + M_op/W_op)² + (V/(2·ℓ))²] ≤ 0,6·a·f_w/γ_w2",
                Symbols = [new("L", length, "m", "contorno da viga"), new("W_ip", wip, "m²", "da linha de solda"), new("W_op", wop, "m²", "da linha de solda"), new("q", welded.Line, "kN/m", welded.Name), new("a", 0.7071 * leg, "m", "garganta do filete")],
                Value = weld,
                Unit = "kN/m",
                Norm = Nbr8800.Ref("6.2.5"),
                Verdict = new TrailVerdict(welded.Line <= weld, welded.Line / weld),
            },
        };
        if (raise > 1)
        {
            steps.Add(MinimumForce.Step(brace.Id, largest, MinimumForce.Of(model, forces, brace)));
        }

        return steps;
    }

    /// <summary>A menor perna, a partir de <paramref name="least"/>, com que a solda da viga passa; se nenhuma, a primeira da lista que chega a 1,5·t, que já vale a parede da viga.</summary>
    internal static double WeldLeg(StructuralModel model, IDesignForces forces, Member chord, Member brace, int node, double least)
    {
        var (cs, s) = (BracingDesign.Section(chord)!, BracingDesign.Section(brace)!);
        double[] all = [0.004, 0.005, 0.006, 0.008, 0.010];
        var most = Math.Max(least, all.Append(1.5 * s.Thickness).First(a => a >= 1.5 * s.Thickness - 1e-9));
        var legs = all.Where(a => a >= least - 1e-9 && a <= most + 1e-9).Append(most).ToList();
        return legs.FirstOrDefault(a => Check(model, forces, chord, cs, brace, node, a, 0).All(x => x.Id != Prefix + ".solda" || x.Verdict!.Ok), most);
    }
}
