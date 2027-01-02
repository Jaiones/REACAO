using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Contraventamento de barra redonda soldado na cartela, escora de U enrijecido e pés de tubo que se cruzam.</summary>
public class RoundBarGussetTests
{
    private static readonly MemberDesign Brace = new() { Role = MemberRole.Brace };

    private sealed class Pull(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new SectionForces(0, n, 0, 0, 0, 0, 0)] : [new SectionForces(0, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// Conta fechada: Ø 25,4 (R = 12,7 mm), filete de 8 mm e 150 mm dos dois lados. A garganta entre a barra e a chapa é
    /// 5/16·R = 3,97 mm (AISC 360-22, Tabela J2.2), não os 0,707·8 = 5,66 mm do filete: F_Rd = 0,60·485e3·0,003969·0,15/1,35
    /// = 128,3 kN por cordão (NBR 8800:2024, Tabela 9).
    /// </summary>
    [Fact]
    public void Garganta_da_solda_da_barra_redonda()
    {
        var s = new BraceSection(BraceShape.RoundBar, Math.PI * 0.0254 * 0.0254 / 4, 0.0254, 0.0254, 0.0127, 0.0254);
        var l = new BraceLayout(0, 0, 0, 0, 0.0095, 0.008, 0.15, 0.006);
        var g = new BraceGeometry(0.10, 0.10, 0.25, 0.10, 0.20, 0.15, 0.25, 0.05);
        var expected = 0.60 * 485e3 * (5.0 / 16 * 0.0127) * 0.15 / 1.35;
        Assert.Equal(128.3, expected, 1);
        // 0,707 no lugar de 1/√2 na garganta do filete: 0,02 % de diferença.
        Assert.Contains(BracingDesign.Check(s, l, g, "MR 250", 50, 0).All(), x => x.Unit == "kN" && Math.Abs(x.Value - expected) < 1e-3 * expected);
        Assert.Throws<ArgumentException>(() => BracingDesign.Check(s, l with { Bolts = 2, Diameter = 0.016, Pitch = 0.05, EndDistance = 0.03 }, g, "MR 250", 50, 0));
    }

    /// <summary>A barra redonda na mesa do pilar e a escora de U enrijecido ganham cartela, atendem e nenhuma peça se cruza.</summary>
    [Theory]
    [InlineData("Redondo 25,40", 60)]
    [InlineData("Ue 200 x 75 x 20 x 2,00", 20)]
    public void Diagonal_ganha_cartela_que_atende(string profile, double force)
    {
        var model = BracingDesignTests.Frame(ShedAccessoriesTests.S(profile), Brace);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Pull(force)).Connections;
        var c = Assert.Single(made, x => x is GenericConnection { Template: nameof(BracingTemplates.Gusset) } && x.SupportedMember == 3);
        model.Connections = [c];
        Assert.Empty(ConnectionInterference.Find(model));
        var result = Assert.Single(ConnectionChecks.Run(model, new Pull(force)));
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok, string.Join(" | ", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
    }

    /// <summary>
    /// Sem função de contraventamento a barra redonda é corrente (rosca e porca) e a Ue é terça: nenhuma das duas vai para a cartela.
    /// </summary>
    [Theory]
    [InlineData("Redondo 25,40")]
    [InlineData("Ue 200 x 75 x 20 x 2,00")]
    public void So_contraventamento_vira_diagonal(string profile)
    {
        Assert.NotNull(BracingDesign.Section(BracingDesignTests.Frame(ShedAccessoriesTests.S(profile), Brace).GetMember(3)));
        Assert.Null(BracingDesign.Section(BracingDesignTests.Frame(ShedAccessoriesTests.S(profile)).GetMember(3)));
    }

    /// <summary>
    /// Centroide da Ue medido da face da alma (conta à mão com paredes retas): b_w = 200, b_f = 75, D = 20, t = 2 mm:
    /// (200·2·1 + 2·73·2·38,5 + 2·18·2·74) / (400 + 292 + 72) = 16 970/764 = 22,21 mm.
    /// </summary>
    [Fact]
    public void Centroide_do_U_enrijecido()
    {
        var bar = BracingDesignTests.Frame(ShedAccessoriesTests.S("Ue 200 x 75 x 20 x 2,00"), Brace).GetMember(3);
        var s = BracingDesign.Section(bar)!;
        Assert.True(s.Lipped);
        Assert.Equal(0.02221, s.Eccentricity, 5);
    }

    /// <summary>
    /// Pés na parede do banzo Ø 114,3: duas barras Ø 60,3 perpendiculares a ele, a 90° uma da outra, têm meio ângulo
    /// asen(60,3/114,3) = 31,84°; a soma, 63,7°, não chega aos 90°. A 45° elas se cruzam.
    /// </summary>
    [Theory]
    [InlineData(90, false)]
    [InlineData(45, true)]
    public void Pes_de_planos_diferentes(double between, bool cross)
    {
        var (chord, web) = (ShedAccessoriesTests.S("Tubo Ø 114,30 x 6,35"), ShedAccessoriesTests.S("Tubo Ø 60,30 x 3,00"));
        var m = new StructuralModel();
        var o = m.AddNode(1, 0, 0, 0);
        var a = between * Math.PI / 180;
        var bar = m.AddMember(new Member(1, o, m.AddNode(2, 3, 0, 0), chord, ShedAccessoriesTests.Steel));
        var v = m.AddMember(new Member(2, o, m.AddNode(3, 0, 0, 1), web, ShedAccessoriesTests.Steel));
        var w = m.AddMember(new Member(3, o, m.AddNode(4, 0, Math.Sin(a), Math.Cos(a)), web, ShedAccessoriesTests.Steel));
        var feet = BracingDesign.FeetCross(m, 1, bar, v, w);
        Assert.Equal(cross, feet is not null);
        if (feet is { } f)
        {
            Assert.Equal(31.84, f.First, 2);
            Assert.Equal(45, f.Between, 6);
        }
    }
}
