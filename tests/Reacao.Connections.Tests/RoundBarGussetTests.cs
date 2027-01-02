using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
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

    /// <summary>Cumeeira de tesoura de tubo com as barras redondas dos dois X da cobertura: a 35° entre elas (módulo de 8 m), cada cartela para na bissetriz.</summary>
    [Theory]
    [InlineData("Tubo Ø 139,70 x 6,35", "Tubo Ø 76,10 x 3,75", "")]
    [InlineData("Tubo Ø 139,70 x 6,35", "Tubo Ø 76,10 x 3,75", "Tubo Ø 127,00 x 3,00")]
    [InlineData("Tubo 150 x 150 x 6,35", "Tubo 80 x 80 x 3,00", "Tubo 110 x 110 x 3,35")]
    public void Cartelas_das_duas_aguas_na_cumeeira_nao_se_cruzam(string chord, string post, string vertical)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (tube, rod) = (ProfileCatalogs.FindAll(chord).First().ToCoreSection(), ProfileCatalogs.FindAll("Redondo 14,29").First().ToCoreSection());
        var model = new StructuralModel();
        var ridge = model.AddNode(1, 0, 0, 7.5);
        model.AddMember(new Member(1, model.AddNode(2, -2.5, 0, 7.12), ridge, tube, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, ridge, model.AddNode(3, 2.5, 0, 7.12), tube, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(3, ridge, model.AddNode(4, -2.5, -8, 7.12), rod, steel) { Design = new MemberDesign { Role = MemberRole.Tie } });
        model.AddMember(new Member(4, ridge, model.AddNode(5, 2.5, -8, 7.12), rod, steel) { Design = new MemberDesign { Role = MemberRole.Tie } });
        model.AddMember(new Member(5, ridge, model.AddNode(6, 0, 0, 4.5), ProfileCatalogs.FindAll(post).First().ToCoreSection(), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(6, model.AddNode(7, 0, -2.67, 7.5), ridge, ProfileCatalogs.FindAll("W 150 x 22,5").First().ToCoreSection(), steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        // A diagonal vertical entre tesouras desce do mesmo nó, entre as duas barras redondas: cartela também, por baixo das outras.
        if (vertical.Length > 0)
            model.AddMember(new Member(7, ridge, model.AddNode(8, 0, -8, 4.5), ProfileCatalogs.FindAll(vertical).First().ToCoreSection(), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var made = BracingTemplates.Generate(model, new ConnectionPreference()).Connections.Where(c => c.Node == 1).ToList();
        Assert.Equal(vertical.Length > 0 ? 3 : 2, made.Cast<GenericConnection>().Count(c => c.Template == nameof(BracingTemplates.Gusset)));
        model.Connections = made;
        Assert.Empty(ConnectionInterference.Find(model));
    }

    /// <summary>Escora de tubo com as diagonais do contravento no meio do vão: a 29° ficam fora do domínio do nó soldado (EN 1993-1-8, Tabela 7.1, θ ≥ 30°) e vão em cartela; a 35°, soldadas.</summary>
    [Theory]
    [InlineData(2.25, nameof(BracingTemplates.Gusset))]
    [InlineData(2.80, nameof(BracingTemplates.TubeJoint))]
    public void Diagonais_no_meio_da_escora(double height, string template)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var tube = ProfileCatalogs.FindAll("Tubo Ø 127,00 x 3,00").First().ToCoreSection();
        var model = new StructuralModel();
        var middle = model.AddNode(1, 0, 4, 0);
        var id = 1;
        foreach (var (y, z) in new[] { (0.0, 0.0), (8, 0), (0, height), (8, height) })
        {
            model.AddMember(new Member(id, model.AddNode(id + 1, 0, y, z), middle, tube, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
            id++;
        }

        var made = BracingTemplates.Generate(model, new ConnectionPreference()).Connections.Cast<GenericConnection>().ToList();
        Assert.All(made, c => Assert.Equal(template, c.Template));
        Assert.Equal([3, 4], made.SelectMany(c => new[] { c.SupportedMember }.Concat(c.OtherMembers ?? [])).Distinct().Order());
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
    }
}
