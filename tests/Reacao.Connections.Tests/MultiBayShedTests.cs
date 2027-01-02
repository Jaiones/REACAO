using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Achados da geração nos galpões de várias naves e com mezanino (22/12).</summary>
public class MultiBayShedTests
{
    private static Member Beam(int id, Node a, Node b, string section) =>
        new(id, a, b, ShedAccessoriesTests.S(section), ShedAccessoriesTests.Steel) { Design = new MemberDesign { Role = MemberRole.Beam } };

    /// <summary>Cortante de 60 kN e normal <paramref name="n"/> nas pontas de todas as barras, momento <paramref name="m"/>.</summary>
    private sealed class Forces(double v, double m = 0, double n = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, v, 0, m, 0), new SectionForces(6, n, 0, -v, 0, m, 0) };
    }

    [Fact]
    public void Cruzamento_de_vigas_apoia_so_a_linha_secundaria()
    {
        // Duas linhas de W 310 × 32,7 partidas no mesmo nó (piso de mezanino): antes cada linha apoiava a outra e as
        // cantoneiras duplas se cruzavam (8 mm). Agora a linha de menor número passa e a outra apoia nela.
        var model = new StructuralModel();
        var o = model.AddNode(1, 0, 0, 3.5);
        model.AddMember(Beam(1, model.AddNode(2, -2.5, 0, 3.5), o, "W 310 x 32,7"));
        model.AddMember(Beam(2, o, model.AddNode(3, 2.5, 0, 3.5), "W 310 x 32,7"));
        // Rotuladas no nó: contínuas, as duas sairiam numa ligação rígida só (BalconyBeamTests).
        model.AddMember(new Member(3, model.AddNode(4, 0, -6, 3.5), o, ShedAccessoriesTests.S("W 310 x 32,7"), ShedAccessoriesTests.Steel) { ConnectionAtEnd = EndConnection.Pinned, Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(4, o, model.AddNode(5, 0, 6, 3.5), ShedAccessoriesTests.S("W 310 x 32,7"), ShedAccessoriesTests.Steel) { ConnectionAtStart = EndConnection.Pinned, Design = new MemberDesign { Role = MemberRole.Beam } });
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, false), new Forces(60)).Connections.Where(c => c.Node == 1).ToList();
        Assert.Equal(2, made.Count);
        Assert.All(made, c => Assert.Contains(c.SupportedMember, new[] { 3, 4 }));
        Assert.All(made, c => Assert.Contains(c.SupportingMember, new[] { 1, 2 }));
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
    }

    [Fact]
    public void Topo_do_pilar_do_meio_tem_so_os_joelhos()
    {
        // Pilar do meio de duas naves com as duas tesouras rígidas chegando no topo: antes saíam também a junta entre as
        // tesouras (MitredJoint) e o topo de pilarete (chapa sob a viga), que cruzavam os joelhos (até 10,8 mm).
        var model = new StructuralModel();
        var top = model.AddNode(1, 15, 0, 6);
        model.AddMember(new Member(1, model.AddNode(2, 15, 0, 0), top, ShedAccessoriesTests.S("W 310 x 38,7"), ShedAccessoriesTests.Steel)
        {
            Design = new MemberDesign { Role = MemberRole.Column },
        });
        model.AddMember(Beam(2, model.AddNode(3, 7.5, 0, 6.75), top, "W 310 x 32,7"));
        model.AddMember(Beam(3, top, model.AddNode(4, 22.5, 0, 6.75), "W 310 x 32,7"));
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, false)).Connections.Where(c => c.Node == 1).ToList();
        Assert.DoesNotContain(made, c => c is GenericConnection { Template: nameof(ClassicTemplates.MitredJoint) });
        Assert.DoesNotContain(made, c => c.SupportedMember == 1);
        Assert.Equal(2, made.Count(c => c.SupportingMember == 1));
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
        // Com os joelhos já gravados (proposta aprovada antes), gerar o resto também não põe a junta entre as tesouras.
        Assert.DoesNotContain(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(true, false)).Connections,
            c => c is GenericConnection { Template: nameof(ClassicTemplates.MitredJoint) });
    }

    [Fact]
    public void Joelho_em_viga_de_mesa_estreita_abre_o_gabarito()
    {
        // W 310 × 32,7 (b_f = 102 mm, t_w = 6,6 mm): o gabarito era b_f − 50 = 52 mm, abaixo de 2,7·d = 54 mm (NBR 8800,
        // 6.3.9), com a arruela (37 mm, ISO 7089) a 14,7 mm do pé da solda da alma. Agora abre até a arruela passar:
        // 6,6 + 2·8 + 37 = 59,6 → 60 mm.
        var model = new StructuralModel();
        var top = model.AddNode(1, 0, 0, 6);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, ShedAccessoriesTests.S("W 310 x 38,7"), ShedAccessoriesTests.Steel)
        {
            Design = new MemberDesign { Role = MemberRole.Column },
        });
        model.AddMember(Beam(2, top, model.AddNode(3, 7.5, 0, 6.75), "W 310 x 32,7"));
        var knee = ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2, 0.025, 0.020);
        Assert.All(knee.Operations.OfType<BoltOperation>(), b => Assert.Equal(0.060, b.Layout.Gauge, 1e-9));
        var r = EndPlateMomentDesign.Resistance(EndPlateMomentDesign.From(model, knee, topTension: true));
        Assert.All(Assert.Single(r.Trail.All(), s => s.Id == "ligacao.momento.montagem").Steps, s => Assert.True(s.Verdict!.Ok, s.Title));
    }

    [Fact]
    public void Cantoneira_dupla_ganha_linha_quando_a_alma_fina_nao_aguenta_o_contato()
    {
        // Secundária W 310 × 32,7 (t_w = 6,6 mm) na alma da principal: com cortante alta, nenhum degrau de diâmetro e
        // espessura passa na pressão de contato da alma da viga; o dimensionamento põe mais linhas enquanto couber.
        var model = new StructuralModel();
        var o = model.AddNode(1, 0, 0, 3.5);
        // Principal W 410, mais alta: a secundária não é recortada.
        model.AddMember(Beam(1, model.AddNode(2, -2.5, 0, 3.5), o, "W 410 x 38,8"));
        model.AddMember(Beam(2, o, model.AddNode(3, 2.5, 0, 3.5), "W 410 x 38,8"));
        model.AddMember(Beam(3, o, model.AddNode(4, 0, 6, 3.5), "W 310 x 32,7"));
        var start = ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 3, SupportFace.GirderWeb);
        // 200 kN: o melhor degrau com 2 linhas fica em 1,43; com 3 linhas passa (0,92).
        const double shear = 200;
        Assert.All(ConnectionSizing.Ladder(start), c => Assert.False(ConnectionChecks.Check(model, c, shear).Trail!.Verdict!.Ok));
        var sized = Assert.IsType<DoubleAngleConnection>(ConnectionSizing.Size(model, [start], shear));
        Assert.Equal(start.BeamBolts.Rows + 1, sized.BeamBolts.Rows);
        Assert.Equal(start.Angles.Length + start.BeamBolts.Pitch, sized.Angles.Length, 1e-9);
        Assert.True(ConnectionChecks.Check(model, sized, shear).Trail!.Verdict!.Ok);
    }

    /// <summary>Momento <paramref name="left"/> na ponta final da barra 2 e <paramref name="right"/> na inicial da barra 3 (kN·m), cortante de 60 kN.</summary>
    private sealed class TwoSides(double left, double right) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId switch
        {
            2 => new[] { new SectionForces(0, 0, 0, 60, 0, 0, 0), new SectionForces(6, 0, 0, -60, 0, left, 0) },
            3 => new[] { new SectionForces(0, 0, 0, 60, 0, right, 0), new SectionForces(6, 0, 0, -60, 0, 0, 0) },
            _ => new[] { new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(6, 0, 0, 0, 0, 0, 0) },
        };
    }

    [Fact]
    public void Painel_do_pilar_interno_soma_os_dois_lados_pelo_beta()
    {
        // EN 1993-1-8, 5.3(9): β = |1 − M_b2/M_b1| ≤ 2. Gravidade simétrica (as duas vigas com momento negativo no pilar):
        // β = 0, o painel some da compressão. Vento (uma negativa, outra positiva, de mesmo valor): β = 2, o painel cai à
        // metade e o M_j,Rd não sobe (achado da ponte OpenSees, 22/12: com β = 1 o colapso ficava abaixo da norma).
        var model = new StructuralModel();
        var o = model.AddNode(1, 6, 0, 4);
        var column = ShedAccessoriesTests.S("W 310 x 38,7");
        model.AddMember(new Member(1, model.AddNode(2, 6, 0, 0), o, column, ShedAccessoriesTests.Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(Beam(2, model.AddNode(3, 0, 0, 4), o, "W 310 x 32,7"));
        model.AddMember(Beam(3, o, model.AddNode(4, 12, 0, 4), "W 310 x 32,7"));
        model.AddMember(new Member(4, o, model.AddNode(5, 6, 0, 8), column, ShedAccessoriesTests.Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        var a = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var b = ClassicTemplates.ExtendedEndPlate(model, 2, 1, 1, 3, SupportFace.ColumnFlange);
        model.Connections = [a, b];
        var gravity = EndPlateMomentDesign.Governing(model, new TwoSides(-60, -60), a)!;
        var sway = EndPlateMomentDesign.Governing(model, new TwoSides(-60, 60), a)!;
        Assert.Contains("β = 0", gravity.Title);
        Assert.Contains("β = 2", sway.Title);
        static double Mj(Codes.Trail.CalcStep s) => s.All().First(x => x.Id == "ligacao.momento.mj").Value;
        Assert.True(Mj(sway) < Mj(gravity));
        // Um lado só: β = 1, como antes, e sem β no título.
        model.Connections = [a];
        var alone = EndPlateMomentDesign.Governing(model, new TwoSides(-60, 60), a)!;
        Assert.DoesNotContain("β", alone.Title);
        Assert.InRange(Mj(alone), Mj(sway), Mj(gravity));
    }
}
