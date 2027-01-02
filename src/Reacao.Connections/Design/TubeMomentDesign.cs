using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Viga I rígida soldada direto na parede do pilar tubular (<see cref="ClassicTemplates.WeldedBeam"/>), sem enrijecedor, em
/// forma fechada: a parede pela EN 1993-1-8:2005 (tubo circular, tabela 7.4; retangular, tabelas 7.11, 7.13 e 7.14, com cada
/// mesa da viga como chapa transversal), o painel do tubo ao cisalhamento e os filetes pela NBR 8800. No topo aberto do pilar,
/// metade da resistência da parede (Packer, Rectangular HSS Connections Close to a Chord End, Steel Tube Institute, 2017, com o
/// comentário da AISC 360-16). Medidas em m, forças em kN.
/// </summary>
public static class TubeMomentDesign
{
    private const string Prefix = "ligacao.viga-no-tubo";

    /// <summary>Resistências da parede à normal da viga (kN) e aos momentos nos eixos forte e fraco dela (kN·m).</summary>
    public readonly record struct WallResistance(double N, double Mip, double Mop);

    /// <summary>A parede do tubo sob a viga, com o pilar sem compressão e longe da ponta.</summary>
    /// <param name="tube">Seção do pilar.</param>
    /// <param name="b0">Face em que a viga chega (o diâmetro, no circular).</param>
    /// <param name="h0">Medida do tubo na direção da viga.</param>
    /// <param name="h">Altura da viga.</param>
    /// <param name="b">Largura da mesa.</param>
    /// <param name="tf">Espessura da mesa.</param>
    /// <param name="opposite">Outra viga rígida na face oposta (nó em X).</param>
    public static WallResistance Wall(BraceSection tube, double b0, double h0, double h, double b, double tf, Material column, bool opposite)
    {
        ArgumentNullException.ThrowIfNull(tube);
        ArgumentNullException.ThrowIfNull(column);
        var t0 = tube.Thickness;
        var unit = ConnectionMaterials.Steel(column).Fy * t0 * t0 / Nbr8800.GammaA1;
        var (beta, eta) = (b / b0, h / b0);
        if (tube.Shape == BraceShape.CircularTube)
        {
            var flange = unit * (4 + 20 * beta * beta);
            flange = opposite ? Math.Min(flange, unit * 5 / (1 - 0.81 * beta)) : flange;
            var n = flange * (1 + 0.25 * Math.Min(eta, 4));
            return new(n, h * flange, 0.5 * b * n);
        }

        // Duas mesas afastadas somam; perto uma da outra governa a charneira do contorno inteiro (tabelas 7.11 e 7.14).
        var plate = PurlinDesign.BoxWall(b0, h0, t0, b, tf, column) * (opposite && beta > 0.85 ? 0.8 : 1);
        var (axial, bending) = (2 * plate, (h - tf) * plate);
        if (beta <= 0.85)
        {
            axial = Math.Min(axial, unit * (2 * eta + 4 * Math.Sqrt(1 - beta)) / (1 - beta));
            bending = Math.Min(bending, unit * h * (1 / (2 * eta) + 2 / Math.Sqrt(1 - beta) + eta / (1 - beta)));
        }

        return new(axial, bending, 0.5 * b * axial);
    }

    /// <summary>A verificação em todas as combinações últimas, cada passo na pior; nula se não for viga soldada em pilar tubular.</summary>
    public static (string? Combination, CalcStep Trail)? Governing(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        if (!Applies(model, g))
        {
            return null;
        }

        var beam = model.Members.First(m => m.Id == g.SupportedMember);
        var column = model.Members.First(m => m.Id == g.SupportingMember);
        var tube = ConnectionChecks.TubeColumn(column)!;
        double D(string n) => ConnectionChecks.Dimension(beam, n) ?? 0;
        var (h, b, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));
        var direction = BracingTemplates.Direction(beam, g.Node);
        var circular = tube.Shape == BraceShape.CircularTube;
        var h0 = 2 * ConnectionChecks.TubeFace(column, tube, direction);
        var b0 = circular ? h0 : tube.Width + tube.Depth - h0;
        var t0 = tube.Thickness;
        var (steel, own) = (ConnectionMaterials.Steel(column.Material), ConnectionMaterials.Steel(beam.Material));
        var others = model.Members.Where(m => m != beam && (m.Start.Id == g.Node || m.End.Id == g.Node) && ConnectionChecks.TubeColumn(m) is null).ToList();
        var opposite = others.Any(m => ConnectionGenerator.Rigid(m, g.Node, false) && Vector3.Dot(BracingTemplates.Direction(m, g.Node), direction) < -0.9);
        var beta = b / b0;

        // Compressão do pilar junto do nó, também quando ele passa sem terminar ali.
        var chord = Math.Max(BracingDesign.ChordCompression(model, forces, column, g.Node, tube, BracingTemplates.Kink),
            ConnectionForces.At(model, forces, g, ForceFilter.All).Where(e => e.Member == column.Id)
                .SelectMany(e => new[] { e.Forces, e.After }).OfType<SectionForces>().Select(f => BracingDesign.ChordCompression(f, tube)).DefaultIfEmpty(0).Max());
        var ratio = chord / tube.Area / steel.Fy;
        var k = circular ? TubeJointDesign.Kp(ratio) : RhsJointDesign.Kn(ratio, beta);
        var top = ConnectionTemplates.ColumnTop(model, g.Node, column);
        var end = top ? 0.5 : 1;
        var wall = Wall(tube, b0, h0, h, b, tf, column.Material, opposite);
        var (nRd, ipRd, opRd) = (wall.N * k * end, wall.Mip * k * end, wall.Mop * k * end);

        // Largura da mesa que trabalha junto à parede flexível (EN 1993-1-8, 7.6.2.1; no circular, a mesma redução com d₀/t₀).
        var be = Math.Min(b, 10 * t0 / b0 * steel.Fy * t0 / (own.Fy * tf) * b);
        var welds = g.Operations.OfType<WeldOperation>().Where(w => w.Part == -beam.Id).ToList();
        var (flangeWeld, webWeld) = (welds[0].Weld, welds[1].Weld);
        var webWeldLength = Nbr8800Connections.FilletEffectiveLength(h - 2 * tf, webWeld.Leg);
        var largest = SpliceDesign.LargestForce(model, forces, g, beam);
        var raise = MinimumForce.Scale(model, forces, beam, largest);
        var lying = beam.Section.AxisOnLocalY == SectionAxis.Y;
        var axis = new Vector3(-direction.Y, direction.X, 0);
        var ends = ConnectionForces.At(model, forces, g, ForceFilter.All).Where(e => e.Member == beam.Id).Select(e =>
        {
            var f = e.Forces;
            var (v, side) = lying ? (f.Vy, f.Vz) : (f.Vz, f.Vy);
            var (m, flat) = lying ? (f.Mz, f.My) : (f.My, f.Mz);
            var (n, mip, mop) = (Math.Abs(f.N) * raise, Math.Abs(m), Math.Abs(flat));
            // Momento de todas as barras do nó no plano da viga e do pilar: é o que corta o painel do tubo.
            var node = Math.Abs(others.Select(o => forces.Stations(o.Id, e.Combination) is { Count: > 0 } s
                    ? Vector3.Dot(ConnectionFem.At(model, g.Node, new(o.Id, e.Combination, o.Start.Id == g.Node ? s[0] : s[^1])).Moment, axis) : 0).Sum()
                + Vector3.Dot(ConnectionFem.At(model, g.Node, e).Moment, axis));
            return (e.Combination, N: n, Mip: mip, Mop: mop, V: Math.Abs(v) * raise, Side: Math.Abs(side) * raise, T: Math.Abs(f.T), Panel: node / (h - tf),
                // Na mesa mais carregada: normal, binário e, com o momento no eixo fraco, a tensão da borda no comprimento todo.
                Flange: n / 2 + mip / (h - tf) + 3 * mop / b, Weld: n / 2 + mip / (h - tf) + 3 * mop / be);
        }).ToList();

        var root = new CalcStep { Id = Prefix, Title = $"Ligação {g.Id}: viga soldada na parede do pilar tubular {column.Section.Name}" };
        if (ends.Count == 0)
        {
            return (null, root);
        }

        if (raise > 1)
        {
            root.Add(MinimumForce.Step(beam.Id, largest, MinimumForce.Of(model, forces, beam)));
        }

        double Use((string Combination, double N, double Mip, double Mop, double V, double Side, double T, double Panel, double Flange, double Weld) e) => e.N / nRd + e.Mip / ipRd + e.Mop / opRd;
        var worst = ends.MaxBy(Use);
        var (slender, limit) = (Math.Max(b0, circular ? 0 : h0) / t0, circular ? 50 : 35);
        var u = Math.Max(Use(worst), Math.Max(slender / limit > 1 ? slender / limit : 0, beta > 1 ? beta : 0));
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.parede",
            Title = "Parede do tubo sob as mesas da viga",
            Formula = (circular
                    ? "N_Rd = k·f_y0·t₀²·(4 + 20·β²)·(1 + 0,25·η)/γ_a1 (com viga oposta, até 5/(1 − 0,81·β)); M_ip,Rd = h·N_Rd/(1 + 0,25·η); M_op,Rd = 0,5·b·N_Rd"
                    : "por mesa, F_Rd = k·mín(face: 4·f_y0·t₀²/√(1 − β); largura efetiva; punção; paredes laterais com β > 0,85); N_Rd = 2·F_Rd e M_ip,Rd = (h − t_f)·F_Rd, "
                        + "até a charneira do contorno da viga (tabelas 7.11 e 7.14); M_op,Rd = 0,5·b·N_Rd")
                + "; N/N_Rd + M_ip/M_ip,Rd + M_op/M_op,Rd ≤ 1",
            Symbols = new[]
            {
                new TrailSymbol("β", beta, "", $"mesa da viga / {(circular ? "d₀" : "b₀")}, até 1"), new TrailSymbol("η", h / b0, "", "altura da viga / largura do tubo"),
                new TrailSymbol(circular ? "d₀/t₀" : "b₀/t₀", slender, "", $"até {limit}"),
                new TrailSymbol("k", k, "", $"compressão no pilar: {100 * ratio:0} % de f_y0"), new TrailSymbol("k_ponta", end, "", top ? "topo aberto do pilar: metade" : "pilar contínuo"),
                new TrailSymbol("N", worst.N, "kN", worst.Combination), new TrailSymbol("N_Rd", nRd, "kN", ""),
                new TrailSymbol("M_ip", worst.Mip, "kN·m", "eixo forte da viga"), new TrailSymbol("M_ip,Rd", ipRd, "kN·m", ""),
                new TrailSymbol("M_op", worst.Mop, "kN·m", "eixo fraco da viga"), new TrailSymbol("M_op,Rd", opRd, "kN·m", ""),
            },
            Value = u,
            Norm = new NormReference("EN 1993-1-8", "2005", circular ? "7.4.2" : "7.5.2", circular ? "Tabela 7.4" : "Tabelas 7.11, 7.13 e 7.14"),
            Books = circular ? [] : [new BookReference("packer-sti-2015-transversal", "chapa transversal em tubo retangular")],
            Comment = slender > limit ? "Tubo esbelto demais para receber a viga soldada: fora do domínio da tabela."
                : beta > 1 ? "A mesa da viga é mais larga que o tubo."
                : top ? "Uma chapa de tampa soldada em volta do topo do tubo dispensaria a redução à metade; a conta não conta com ela." : null,
            Verdict = new TrailVerdict(u <= 1, u),
        });

        if (circular)
        {
            // Mesa soldada dos dois lados; com h > 2·d₀ a tabela conta um plano de corte só.
            var planes = h / b0 > 2 ? 1 : 2;
            var p = ends.MaxBy(e => e.Flange);
            var rd = planes * t0 * steel.Fy / Math.Sqrt(3) / Nbr8800.GammaA1 * b;
            root.Add(Simple("puncao", "Punção da parede pela mesa da viga", $"F_f ≤ {planes}·t₀·(f_y0/√3)/γ_a1·b", p.Flange, rd, p.Combination, new NormReference("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.4")));
        }

        var s = ends.MaxBy(e => e.V);
        root.Add(Simple("corte-local", "Cisalhamento local da parede junto à alma da viga", "V/2 ≤ 0,6·f_y0·(h − 2·t_f)·t₀/γ_a1", s.V / 2, 0.6 * steel.Fy * (h - 2 * tf) * t0 / Nbr8800.GammaA1,
            s.Combination, Nbr8800.Ref("6.5.5")));
        var q = ends.MaxBy(e => e.Panel);
        root.Add(Simple("painel", "Painel do tubo ao cisalhamento entre as mesas da viga", "ΣM/(h − t_f) ≤ 0,6·f_y0·A_v/γ_a1, " + (circular ? "A_v = 0,5·A_g" : "A_v = 2·(h₀ − 3·t₀)·t₀"), q.Panel,
            0.6 * steel.Fy * (circular ? 0.5 * tube.Area : 2 * (h0 - 3 * t0) * t0) / Nbr8800.GammaA1, q.Combination, Nbr8800.Ref(circular ? "5.4.3.6" : "5.4.3.2")));

        // Filete das mesas: por fora e por dentro, só na largura efetiva; o da alma, dos dois lados.
        var w = ends.MaxBy(e => e.Weld + e.Side / 2);
        root.Add(Nbr8800Connections.FilletWeld(flangeWeld.Leg, Math.Max(2 * be - tw, be), flangeWeld.ElectrodeStrength, force: Math.Sqrt(w.Weld * w.Weld + w.Side * w.Side / 4))
            .Trail.Titled("Filete das mesas da viga, na largura efetiva"));
        root.Add(Nbr8800Connections.FilletWeld(webWeld.Leg, 2 * webWeldLength, webWeld.ElectrodeStrength, force: s.V).Trail.Titled("Filete da alma da viga"));
        if (ends.MaxBy(e => e.T) is { T: > 0.5 } t && t.T > 0.1 * t.V)
        {
            root.Add(new CalcStep { Id = $"{Prefix}.torcao", Title = "Torção na ponta da viga", Value = t.T, Unit = "kN·m", Verdict = new TrailVerdict(false, 1),
                Comment = $"A barra {beam.Id} leva T = {t.T:F1} kN·m ({t.Combination}), que esta verificação não confere. Libere a torção na ponta ou modele outra ligação." });
        }

        root.Add(new CalcStep { Id = $"{Prefix}.rigidez", Title = "Rigidez da ligação",
            Comment = "Sem enrijecedor, a parede do tubo cede, e a ligação fica entre a rígida e a rotulada; a análise a toma como rígida. Com β baixo ou parede fina, confira as flechas e os momentos com uma mola na ponta da viga." });
        return (worst.Combination, Parts.Close(root));

        static CalcStep Simple(string id, string title, string formula, double force, double rd, string combination, NormReference norm) => new()
        {
            Id = $"{Prefix}.{id}", Title = title, Formula = formula, Value = rd, Unit = "kN", Norm = norm,
            Symbols = [new TrailSymbol("F_Sd", force, "kN", combination)],
            Verdict = new TrailVerdict(force <= rd, force / rd),
        };
    }

    /// <summary>A viga soldada direto num pilar tubular.</summary>
    internal static bool Applies(StructuralModel model, GenericConnection? g) =>
        g?.Template == nameof(ClassicTemplates.WeldedBeam) && model.Members.FirstOrDefault(m => m.Id == g.SupportingMember) is { } column && ConnectionChecks.TubeColumn(column) is not null;
}
