using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Viga de rolamento biapoiada na ponta do consolo (galpão com ponte rolante, 22/12): antes o gerador apoiava o consolo
/// na viga e deixava as pontas dos cantos sem ligação.
/// </summary>
public class RunwaySeatTests
{
    /// <summary>Cortante <paramref name="v"/> (kN) e normal <paramref name="n"/> nas pontas de todas as barras, sem momento.</summary>
    private sealed class Forces(double v, double n = 0, double vy = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, vy, v, 0, 0, 0), new SectionForces(6, n, vy, -v, 0, 0, 0) };
    }

    /// <summary>
    /// Pilar com consolo W 310 × 38,7 de 0,5 m e duas vigas de rolamento W 360 × 44,6 biapoiadas que se encontram na ponta
    /// (<paramref name="both"/>) ou só uma (canto do galpão).
    /// </summary>
    private static StructuralModel Model(bool both)
    {
        var model = new StructuralModel();
        var a = model.AddNode(2, 0, 6, 6);
        model.AddMember(new Member(1, model.AddNode(1, 0, 6, 0), a, ShedAccessoriesTests.S("W 310 x 38,7"), ShedAccessoriesTests.Steel));
        model.AddMember(new Member(2, a, model.AddNode(3, 0, 6, 8), ShedAccessoriesTests.S("W 310 x 38,7"), ShedAccessoriesTests.Steel));
        var tip = model.AddNode(4, 0.5, 6, 6);
        model.AddMember(new Member(3, a, tip, ShedAccessoriesTests.S("W 310 x 38,7"), ShedAccessoriesTests.Steel) { Design = new MemberDesign { Role = MemberRole.Generic } });
        var runway = ShedAccessoriesTests.S("W 360 x 44,6");
        model.AddMember(new Member(4, model.AddNode(5, 0.5, 0, 6), tip, runway, ShedAccessoriesTests.Steel)
        {
            ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned, Design = new MemberDesign { Role = MemberRole.Beam },
        });
        if (both)
        {
            model.AddMember(new Member(5, tip, model.AddNode(6, 0.5, 12, 6), runway, ShedAccessoriesTests.Steel)
            {
                ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned, Design = new MemberDesign { Role = MemberRole.Beam },
            });
        }

        return model;
    }

    [Fact]
    public void Consolo_apoia_as_vigas_de_rolamento_com_um_par_de_enrijecedores()
    {
        var model = Model(both: true);
        var seats = ConnectionGenerator.Generate(model).Connections.Where(c => c.Node == 4).ToList();
        Assert.Equal(2, seats.Count);
        Assert.All(seats, c => Assert.Equal(nameof(ClassicTemplates.RunwaySeat), Assert.IsType<GenericConnection>(c).Template));
        Assert.All(seats, c => Assert.Equal(3, c.SupportingMember));
        Assert.Equal(new[] { 4, 5 }, seats.Select(c => c.SupportedMember).Order());
        // Um par de enrijecedores no consolo: só na primeira viga do nó.
        Assert.Equal(1, seats.Cast<GenericConnection>().Sum(g => g.Operations.OfType<StiffenerOperation>().Count()));
        model.Connections = [.. seats];
        Assert.Empty(ConnectionInterference.Find(model));
    }

    [Fact]
    public void Proposta_poe_o_assento_e_ele_nao_cruza_a_outra_viga()
    {
        // No galpão com ponte da galeria, 16 pontas saíam sem ligação (a proposta tentava os tipos de alma, até 1,63), e o
        // assento gerado reprovava por cruzar a viga vizinha, desenhada no nível do consolo.
        var model = Model(both: true);
        var forces = new Forces(100);
        var seats = ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken).Connections.Where(c => c.Node == 4).ToList();
        Assert.Equal(new[] { 4, 5 }, seats.Select(c => c.SupportedMember).Order());
        Assert.All(seats, c => Assert.Equal(nameof(ClassicTemplates.RunwaySeat), Assert.IsType<GenericConnection>(c).Template));
        Assert.Equal(1, seats.Cast<GenericConnection>().Sum(g => g.Operations.OfType<StiffenerOperation>().Count()));
        Assert.All(ConnectionChecks.Run(model.WithConnections(seats), forces), r => Assert.True(r is { Problem: null, Trail.Verdict.Ok: true }));
    }

    [Fact]
    public void Viga_no_topo_do_pilar_sem_funcao_nao_e_viga_de_rolamento()
    {
        // O modelo sem função nas barras lia o pilar como consolo, e a escolha do tipo oferecia só o assento.
        var model = new StructuralModel();
        var p = Model(both: false).Members.First(m => m.Id == 4);
        var (foot, top, end) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), model.AddNode(3, 6, 0, 3));
        model.AddMember(new Member(1, foot, top, p.Section, p.Material));
        model.AddMember(new Member(2, top, end, p.Section, p.Material) { ConnectionAtStart = EndConnection.Pinned });
        var ranked = ConnectionChoices.Rank(model, new Forces(60), new Junction(2, 1, 2, SupportFace.ColumnFlange));
        Assert.DoesNotContain(ranked, r => r.Name == nameof(ClassicTemplates.RunwaySeat));
        Assert.True(ranked.Count(r => r.Ok) > 1);
    }

    [Fact]
    public void Canto_do_galpao_tambem_ganha_assento()
    {
        var model = Model(both: false);
        var seat = Assert.Single(ConnectionGenerator.Generate(model).Connections, c => c.Node == 4);
        Assert.Equal((3, 4), (seat.SupportingMember, seat.SupportedMember));
    }

    [Fact]
    public void Reacao_da_viga_vai_na_alma_da_viga_no_enrijecedor_e_nos_parafusos()
    {
        // Forma fechada: V = 140 kN para baixo na ponta; frenagem N = 30 kN e lateral V_y = 40 kN → H = 50 kN nos 2 parafusos.
        var model = Model(both: false);
        var seat = ClassicTemplates.RunwaySeat(model, 1, 4, 3, 4);
        model.Connections = [seat];
        var f = RunwaySeatDesign.Reaction(model, new Forces(140, 30, 40), seat);
        Assert.Equal(140, f.Down, 6);
        Assert.Equal(0, f.Uplift, 6);
        Assert.Equal(50, f.Horizontal, 6);

        var trail = RunwaySeatDesign.Check(model, seat, f);
        var runway = model.Members.First(m => m.Id == 4);
        var bracket = model.Members.First(m => m.Id == 3);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)!.Value;
        var fy = ConnectionMaterials.Steel(runway.Material.Name).Fy;
        // 5.7.3.2-b (na ponta): F_Rd = 1,10·(2,5k + ℓ_n)·f_y·t_w/γ_a1, ℓ_n = b_f,consolo/2 − 10 mm, k = t_f + r.
        var ln = D(bracket, "bf") / 2 - 0.010;
        var k = D(runway, "tf") + (ConnectionChecks.Dimension(runway, "r") ?? 0);
        var yielding = trail.All().First(s => s.Id == "nbr8800.local.escoamento");
        Assert.Equal(1.10 * (2.5 * k + ln) * fy * D(runway, "tw") / Nbr8800.GammaA1, yielding.Value, 6);
        Assert.Equal(140 / yielding.Value, yielding.Verdict!.Utilization, 6);
        // Parafusos: H/2 = 25 kN em cada um, sem tração (sem levantamento, sem interação).
        var bolt = trail.All().First(s => s.Title == "Parafuso ao corte (força horizontal)");
        Assert.Equal(25 / bolt.Value, bolt.Verdict!.Utilization, 6);
        Assert.DoesNotContain(trail.All(), s => s.Title == "Parafuso à tração (levantamento)");
        Assert.Contains(trail.All(), s => s.Id == "nbr8800.local.enrijecedor");
        Assert.True(trail.Verdict!.Ok);
        // A 180 kN o enrugamento da alma da viga na ponta (5.7.4.2-b, 164,7 kN) reprova.
        Assert.False(RunwaySeatDesign.Check(model, seat, f with { Down = 180 }).Verdict!.Ok);
    }

    [Fact]
    public void Levantamento_traciona_os_parafusos()
    {
        var model = Model(both: false);
        var seat = ClassicTemplates.RunwaySeat(model, 1, 4, 3, 4);
        var f = RunwaySeatDesign.Reaction(model, new Forces(-60), seat);
        Assert.Equal((0.0, 60.0), (Math.Round(f.Down, 6), Math.Round(f.Uplift, 6)));
        var trail = RunwaySeatDesign.Check(model, seat, f);
        var tension = trail.All().First(s => s.Title == "Parafuso à tração (levantamento)");
        Assert.Equal(30 / tension.Value, tension.Verdict!.Utilization, 6);
    }
}
