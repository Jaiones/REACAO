using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Laje lisa junto aos pilares: momento médio da faixa do pilar na face dele, e a transferência do momento no pilar de borda
/// (J. K. Wight e J. G. MacGregor, <i>Reinforced Concrete</i>, 6ª ed., Pearson, 2012, Figura 13-73 e Eq. 13-32).
/// </summary>
public sealed class FlatSlabColumnsTests
{
    private const double L = 6, H = 0.20, C = 0.40;

    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    // Três vãos de 6 m nas duas direções, pilares de 40 × 40 e 3 m embaixo, 12,6 kN/m² de cálculo; wind em cada nó, em x.
    // Pilar 2: borda x = 0; pilar 6: interno; pilar 14: borda x = 18.
    private static (StructuralModel Model, ResultSet Set) Slab(double mesh, double wind = 0, bool flipped = false)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(3 * L, 0, 0), new(3 * L, 3 * L, 0), new(0, 3 * L, 0)], H, C30, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -12.6));
        var section = new Section("Ret 40x40", C * C, C * C * C * C / 12, C * C * C * C / 12, 0.14 * C * C * C * C) { Bounds = new SectionBounds(-C / 2, C / 2, -C / 2, C / 2) };
        var id = 0;
        for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
            {
                id++;
                var (top, foot) = (m.AddNode(id, i * L, j * L, 0), m.AddNode(100 + id, i * L, j * L, -3));
                m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
                m.AddMember(new Member(id, flipped ? top : foot, flipped ? foot : top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
                q.Add(new NodalLoad(top, wind, 0, 0));
            }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        m = ModelBridge.ToModel(ModelBridge.FromModel(m));
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_top_steel_at_the_column_does_not_grow_with_the_mesh()
    {
        var (coarse, fine) = (Slab(0.5), Slab(0.25));
        var (a, b) = (SlabChecks.Flexure(coarse.Model, coarse.Set).Single(), SlabChecks.Flexure(fine.Model, fine.Set).Single());
        Assert.Null(a.Error);
        // Pelo pico no nó saíam 55 e 102 cm²/m; o momento da faixa na face do pilar pede uns 16 nas duas malhas.
        Assert.InRange(a.AsTopX, 12e-4, 18e-4);
        Assert.Equal(1, b.AsTopX / a.AsTopX, 0.05);
        Assert.Equal(1, b.AsTopY / a.AsTopY, 0.05);

        // Ordem de grandeza pela estática do painel (13.8 do mesmo livro): Mo = q·ℓ2·ℓn²/8 = 12,6·6·5,6²/8 = 296 kN·m. Pela
        // distribuição do ACI, o negativo interno leva até 70 % dele e 75 % disso vai à faixa do pilar, de 3 m: 52 kN·m/m na
        // média, com a concentração na faixa de 1 m junto ao pilar por cima.
        Assert.InRange(-a.MdTopX, 52, 2.5 * 52);
    }

    [Fact]
    public void The_edge_strip_carries_the_flexural_share_of_the_transferred_moment()
    {
        // Pilar 2, borda x = 0, momento M = Msd2 da punção. γf = 1/(1 + 2/3·√(b1/b2)), com b1 = 0,40 + d/2 e b2 = 0,40 + d, na faixa
        // 0,40 + 3·0,20 = 1,0 m: nenhuma casca da faixa pede menos aço que esse momento.
        var (model, set) = Slab(0.5);
        var flexure = SlabChecks.FlexureOf(model, set, model.Plates.Single(), out var perShell);
        var punching = SlabChecks.PunchingChecks(model, set).Single(r => r.Column == 2);
        var d = flexure.D;
        var share = 1 / (1 + 2.0 / 3 * Math.Sqrt((C + d / 2) / (C + d)));
        var md = share * Math.Max(punching.Msd1, punching.Msd2) / 1.0;
        Assert.InRange(share, 0.6, 0.63);
        var strip = set.Plumb!.Shells.Where(s => s.LocalAxes().Center is var c && c.X < C / 2 + 1.5 * H && Math.Abs(c.Y - L) < C / 2 + 1.5 * H).Select(s => s.Id).ToList();
        Assert.NotEmpty(strip);
        // Bloco retangular (17.2.2): y = d·(1 − √(1 − 2·Md/(0,85·fcd·d²))), As = Md/(fyd·(d − y/2)); C30 com ηc = 1.
        var y = d * (1 - Math.Sqrt(1 - 2 * md / (0.85 * 30_000 / 1.4 * d * d)));
        var steel = md / ((d - y / 2) * 500_000 / 1.15) - 1e-8;
        Assert.All(strip, id => Assert.True(perShell[id].Tx >= steel, $"casca {id}: {perShell[id].Tx * 1e4:0.00} < {steel * 1e4:0.00} cm²/m"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Wind_that_reverses_the_edge_moment_governs_the_punching(bool flipped)
    {
        // 75 kN por nó, em x: no pilar 2 (borda x = 0) o vento inverte o momento da gravidade; no 14 (borda x = 18) ele soma.
        // Invertido, a excentricidade do contorno soma em vez de descontar: com menos força e menos momento, o 2 é o pior.
        var storm = Slab(0.5, 75, flipped);
        var (calm, reversed, usual) = (Row(Slab(0.5, flipped: flipped), 2), Row(storm, 2), Row(storm, 14));
        Assert.Equal(PunchingPosition.Edge, reversed.Position);
        Assert.True(calm.Utilization < reversed.Utilization);
        Assert.True(reversed.Fsd < usual.Fsd);
        Assert.True(Math.Max(reversed.Msd1, reversed.Msd2) < Math.Max(usual.Msd1, usual.Msd2));
        Assert.True(reversed.Utilization > usual.Utilization, $"{reversed.Utilization:0.00} {usual.Utilization:0.00}");

        static PunchingRow Row((StructuralModel Model, ResultSet Set) s, int column) => SlabChecks.PunchingChecks(s.Model, s.Set).Single(r => r.Column == column);
    }
}
