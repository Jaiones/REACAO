using System.Text.Json.Nodes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Cálice gravado na fundação (formato 70, ADR 0294) contra <see cref="SocketFoundation"/>, já comparada com caso publicado (NBR 9062:2017, 7.7).</summary>
public sealed class FoundationSocketRecordTests
{
    private static readonly Foundation Footing = new(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 1.8, 1.8, 0.4, 0.05, 30_000)
    { SoilPressure = 300, FillHeight = 0, Socket = new(0.8, 0.2, 0.05, SocketInterface.Rough) };

    private static IReadOnlyList<FoundationLoad> Loads(double ma, double ha, double mb = 0, double hb = 0) =>
        [new("ELS", false, 400, ma / 1.4, mb / 1.4, ha / 1.4, hb / 1.4), new("ELU", true, 560, ma, mb, ha, hb)];

    private static MemberCheckResult Check(Foundation f, IReadOnlyList<FoundationLoad> loads) =>
        FoundationDesigner.Check(f, _ => loads, _ => (0, 0), pedestal: f.Pedestal(new StructuralModel()));

    private static double Of(MemberCheckResult r, string id) => r.Checks.Single(c => c.Id == id).Utilization;

    private static double Symbol(MemberCheckResult r, string id, string name) => r.Checks.Single(c => c.Id == id).Trail.Symbols.Single(s => s.Name == name).Value;

    [Fact]
    public void Collar_follows_the_socket_design_and_the_footing_gets_the_loads_at_its_top()
    {
        var r = Check(Footing, Loads(60, 20));
        Assert.Equal(CheckStatus.Ok, r.Status);
        var concrete = new ConcreteDesignParameters(30);
        var direct = SocketFoundation.Design(560, 60, 20, 0.4, 0.4, 0.8, 0.2, 0.05, SocketInterface.Rough, concrete);
        Assert.Equal(direct.MinimumEmbedment / 0.8, Of(r, "CALICE_EMBUTIMENTO"), 9);
        Assert.Equal(direct.WallStress / direct.WallLimit, Of(r, "CALICE_PAREDE"), 9);
        // A força na base do pilar é a maior dos dois planos: a do plano sem momento.
        var still = SocketFoundation.Design(560, 0, 0, 0.4, 0.4, 0.8, 0.2, 0.05, SocketInterface.Rough, concrete);
        Assert.Equal(SocketFoundation.Punching(still, 560, 60, 20, 0.4, 0.4, 0.8, 0.2, 0.05, SocketInterface.Rough, 1.8, 1.8, 0.4, 0.05, SocketFoundation.LeastSlabSteel, concrete).Utilization,
            Of(r, "CALICE_PUNCAO"), 9);
        // O solo é o da sapata sob um pilar de 90 × 90 com os esforços 80 cm abaixo e o peso do colarinho, 25·0,9²·0,8 = 16,2 kN.
        var plain = FoundationDesigner.Check(Footing with { Socket = null, Columns = [new(1, 0.9, 0.9)] },
            _ => [.. Loads(60 + 20 * 0.8, 20).Select(l => l with { PedestalWeight = 16.2 })], _ => (0, 0));
        Assert.Equal(Of(plain, "SOLO"), Of(r, "SOLO"), 9);
        Assert.DoesNotContain(r.Checks, c => c.Id.Contains("PILARETE", StringComparison.Ordinal));
        // O nó fica no topo do colarinho.
        Assert.Equal((0.8, false), Footing.Pedestal(new StructuralModel()));
    }

    [Fact]
    public void Both_planes_count_and_their_steel_adds_up()
    {
        var (a, b, both) = (Check(Footing, Loads(150, 0)), Check(Footing, Loads(0, 0, 150, 0)), Check(Footing, Loads(150, 0, 150, 0)));
        foreach (var id in new[] { "CALICE_EMBUTIMENTO", "CALICE_PAREDE", "CALICE_BIELA", "CALICE_BARRAS", "CALICE_PUNCAO" })
            Assert.Equal(Of(a, id), Of(b, id), 9);
        var one = SocketFoundation.Design(560, 150, 0, 0.4, 0.4, 0.8, 0.2, 0.05, SocketInterface.Rough, new(30), minimum: false);
        Assert.Equal(2 * one.VerticalSteel * 1e4, Symbol(both, "CALICE_BARRAS", "As,v"), 6);
        // Com chaves governa o contorno do colarinho, com os dois momentos.
        var keyed = Footing with { Socket = Footing.Socket! with { Interface = SocketInterface.Keyed } };
        Assert.True(Of(Check(keyed, Loads(150, 0, 150, 0)), "CALICE_PUNCAO") > Of(Check(keyed, Loads(150, 0)), "CALICE_PUNCAO"));
        // Cortante contra o momento: não alivia.
        Assert.Equal(Of(a, "CALICE_PAREDE"), Of(Check(Footing, Loads(150, -30)), "CALICE_PAREDE"), 9);
    }

    [Fact]
    public void What_the_standard_does_not_cover_stays_not_checked_and_short_sockets_fail()
    {
        var pulled = Check(Footing, [.. Loads(60, 20), new("ELU-V", true, -20, 5)]);
        Assert.Contains(pulled.Notes, n => n.Id == "CALICE_TRACAO");
        Assert.Equal(CheckStatus.NotChecked, pulled.Status);
        Assert.Contains(Check(Footing with { Columns = [Footing.Columns[0] with { Round = true }] }, Loads(60, 20)).Notes, n => n.Id == "CALICE_CIRCULAR");
        // 1,5·h a 2·h = 60 a 80 cm (Tabela 15): com 50 reprova.
        Assert.Equal(CheckStatus.Fails, Check(Footing with { Socket = Footing.Socket! with { Embedment = 0.5 } }, Loads(60, 20)).Status);
        Assert.NotEmpty((Footing with { H = 0.15 }).Validate()); // 20 cm sob o pilar (7.7.5.1)
        Assert.NotEmpty((Footing with { A = 0.85 }).Validate()); // colarinho de 90 cm
        Assert.NotEmpty((Footing with { Socket = Footing.Socket! with { Wall = 0.10 } }).Validate());
        Assert.NotEmpty((Footing with { EdgeHeight = 0.25 }).Validate());
        Assert.Empty(Footing.Validate());
    }

    [Fact]
    public void Resize_keeps_the_socket_and_finds_a_footing_that_passes()
    {
        var r = FoundationDesigner.Resize(Footing with { A = 1, B = 1, H = 0.2 }, _ => Loads(150, 20), _ => (0, 0), pedestal: (0.8, false));
        Assert.True(r.Ok);
        Assert.Equal(Footing.Socket, r.After.Socket);
        Assert.Empty(r.After.Validate());
    }

    // Lisa ou rugosa: metade do embutimento; com chaves, o embutimento todo contra a emenda de 100 % das barras (NBR 6118, Tabela 9.4, α0t = 2).
    [Fact]
    public void Column_bars_anchor_in_the_embedment()
    {
        var concrete = new ConcreteDesignParameters(40);
        var (need, room) = FoundationDesigner.SocketAnchorage(Footing.Socket!, 0.016, concrete, 8e-4, 8e-4);
        Assert.Equal(0.4, room, 9);
        var (lap, all) = FoundationDesigner.SocketAnchorage(Footing.Socket! with { Interface = SocketInterface.Keyed }, 0.016, concrete, 8e-4, 8e-4);
        Assert.Equal((2 * need, 0.8), (lap, all));
    }

    [Fact]
    public void Socket_round_trips_and_is_left_out_without_it()
    {
        var m = new StructuralModel();
        m.AddSupport(Support.Fixed(m.AddNode(1, 0, 0, 0)));
        m.Foundations = [Footing with { Socket = null }];
        var without = ModelFile.ToJson(m);
        Assert.DoesNotContain("socket", without, StringComparison.OrdinalIgnoreCase);
        var old = JsonNode.Parse(without)!.AsObject();
        old["format"] = 68;
        Assert.Null(Assert.Single(ModelFile.FromJson(old.ToJsonString()).Foundations).Socket);
        m.Foundations = [Footing];
        Assert.Equal(Footing.Socket, Assert.Single(ModelFile.FromJson(ModelFile.ToJson(m)).Foundations).Socket);
    }
}
