using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Deslocamento do topo do pilar (NBR 8800:2024, Tabela B.1) e flecha do balanço pela solução fechada da viga em balanço:
/// P·L³/(3·E·I) e q·L⁴/(8·E·I) (Gere e Goodno, Mecânica dos Materiais, 7ª ed., tabela G.1), mais o cortante de Timoshenko,
/// P·L/(G·Av) e q·L²/(2·G·Av).
/// </summary>
public class DriftAndOverhangTests
{
    private static readonly Section W = ProfileCatalogs.FindAll("W 310 x 38,7").First().ToCoreSection();
    private static readonly Material Steel = SteelGrades.A572Grade50.ToCoreMaterial();

    private static IReadOnlyList<MemberCheck> Checks(StructuralModel model, int member)
    {
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken));
        return new SteelMemberDesigner().Check(model, forces, [member], TestContext.Current.CancellationToken).Single().Checks;
    }

    private static double Symbol(MemberCheck check, string name) => check.Trail!.Symbols!.Single(s => s.Name == name).Value;

    [Theory]
    [InlineData(null, 300)]
    [InlineData("150", 150)]
    public void Topo_do_pilar_engastado(string? criterion, double n)
    {
        const double h = 5, p = 10;
        var m = new StructuralModel();
        var (a, mid, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 2), m.AddNode(3, 0, 0, h));
        var design = new MemberDesign { Role = MemberRole.Column };
        CriterionLink? link = null;
        if (criterion is not null)
        {
            m.SetDesignCriterion(new DesignCriterion("Pilar", MaterialKind.Steel, design) { Options = new Dictionary<string, string> { [DeflectionKeys.ColumnTopRatio] = criterion } });
            link = new CriterionLink("Pilar");
        }

        m.AddMember(new Member(1, a, mid, W, Steel) { Design = design, Criterion = link });
        m.AddMember(new Member(2, mid, b, W, Steel) { Design = design, Criterion = link });
        m.AddSupport(Support.Fixed(a));
        var load = new LoadCase("vento").Add(new NodalLoad(b, Fx: p));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));

        var checks = Checks(m, 1); // o trecho de baixo recebe o topo da prumada inteira
        var top = checks.Single(c => c.Id == "nbr8800.pilar.topo");
        var axis = m.Members.First().LocalAxes();
        var (i, av) = Math.Abs(axis[2, 0]) > 0.5 ? (W.InertiaY, W.ShearAreaZ) : (W.InertiaZ, W.ShearAreaY);
        var exact = p * h * h * h / (3 * Steel.ElasticModulus * i) + p * h / (Steel.ShearModulus * av);
        Assert.Equal(exact, Symbol(top, "δ"), exact * 2e-3);
        Assert.Equal(h, Symbol(top, "H"), 1e-9);
        Assert.Equal(exact * n / h, top.Utilization, 2e-3 * exact * n / h);
        Assert.DoesNotContain(checks, c => c.Id == "nbr8800.pilar.pavimento");
    }

    /// <summary>
    /// Nível da viga de rolamento, a 22 m num pilar engastado de 25 m com P no topo (NBR 8800:2024, Tabela B.1): H_p/500, e no
    /// regime severo (L/750 na horizontal) também 40 mm. Balanço: δ(z) = P·z²·(3·h − z)/(6·E·I) + P·z/(G·Av).
    /// </summary>
    [Theory]
    [InlineData("500")]
    [InlineData("750")]
    public void Pilar_no_nivel_da_viga_de_rolamento(string horizontal)
    {
        const double h = 25, z = 22, p = 10; // alto o bastante para H_p/500 = 44 mm passar dos 40 mm
        var m = new StructuralModel();
        var (a, mid, b, tip, far) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, z), m.AddNode(3, 0, 0, h), m.AddNode(4, 0.5, 0, z), m.AddNode(5, 0.5, 6, z));
        var column = new MemberDesign { Role = MemberRole.Column };
        var beam = new MemberDesign { Role = MemberRole.Beam };
        m.SetDesignCriterion(new DesignCriterion("Rolamento", MaterialKind.Steel, beam) { Options = new Dictionary<string, string> { [DeflectionKeys.HorizontalRatio] = horizontal } });
        m.AddMember(new Member(1, a, mid, W, Steel) { Design = column });
        m.AddMember(new Member(2, mid, b, W, Steel) { Design = column });
        m.AddMember(new Member(3, mid, tip, W, Steel));
        m.AddMember(new Member(4, tip, far, W, Steel) { Design = beam, Criterion = new CriterionLink("Rolamento"), ConnectionAtStart = new EndConnection(My: 0, Mz: 0), ConnectionAtEnd = EndConnection.Pinned });
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Pinned(far));
        var load = new LoadCase("vento").Add(new NodalLoad(b, Fx: p));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));

        var checks = Checks(m, 1);
        var level = checks.Single(c => c.Id == "nbr8800.pilar.ponte");
        var axis = m.Members.First().LocalAxes();
        var (i, av) = Math.Abs(axis[2, 0]) > 0.5 ? (W.InertiaY, W.ShearAreaZ) : (W.InertiaZ, W.ShearAreaY);
        var exact = p * z * z * (3 * h - z) / (6 * Steel.ElasticModulus * i) + p * z / (Steel.ShearModulus * av);
        Assert.Equal(exact, Symbol(level, "δ"), exact * 5e-3);
        var limit = horizontal == "750" ? 0.040 : z / 500;
        Assert.Equal(exact / limit, level.Utilization, 5e-3 * exact / limit);
    }

    /// <summary>
    /// NBR 8800:2024, B.2.3 e B.2.4: com fechamento não sujeito à fissuração vale a combinação frequente (vento com ψ1 = 0,3);
    /// a rara só quando o critério pede. Deslocamento linear: o da frequente é 0,3 vez o da rara.
    /// </summary>
    [Fact]
    public void Topo_do_pilar_pela_frequente_e_a_rara_so_a_pedido()
    {
        MemberCheck Run(bool rare)
        {
            var m = new StructuralModel();
            var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 5));
            var design = new MemberDesign { Role = MemberRole.Column };
            m.SetDesignCriterion(new DesignCriterion("Pilar", MaterialKind.Steel, design) { Options = new Dictionary<string, string> { [DeflectionKeys.ColumnTopRare] = rare ? "true" : "false" } });
            m.AddMember(new Member(1, a, b, W, Steel) { Design = design, Criterion = new CriterionLink("Pilar") });
            m.AddSupport(Support.Fixed(a));
            var load = new LoadCase("vento").Add(new NodalLoad(b, Fx: 10));
            m.AddLoadCase(load);
            m.AddCombination(new LoadCombination("ELS-R", [(load, 1.0)]) { Kind = CombinationKind.ServiceRare });
            m.AddCombination(new LoadCombination("ELS-F", [(load, 0.3)]) { Kind = CombinationKind.ServiceFrequent });
            m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]) { Kind = CombinationKind.UltimateNormal });
            return Checks(m, 1).Single(c => c.Id == "nbr8800.pilar.topo");
        }

        var (frequent, rare) = (Run(false), Run(true));
        Assert.Equal("ELS-F", frequent.Combination);
        Assert.Equal("ELS-R", rare.Combination);
        Assert.Equal(0.3 * rare.Utilization, frequent.Utilization, 1e-6);
    }

    /// <summary>Pavimento é laje ou pano de carga: só a viga no meio da altura (longarina, travessa) não faz andar.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dois_pavimentos_usam_H_400_e_h_500(bool floors)
    {
        var m = new StructuralModel();
        var nodes = new[] { 0.0, 3, 6 }.SelectMany((z, k) => new[] { m.AddNode(2 * k + 1, 0, 0, z), m.AddNode(2 * k + 2, 6, 0, z) }).ToArray();
        for (var k = 0; k < 4; k++)
            m.AddMember(new Member(k + 1, nodes[k], nodes[k + 2], W, Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(5, nodes[2], nodes[3], W, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(6, nodes[4], nodes[5], W, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        foreach (var z in floors ? new[] { 3.0, 6 } : [])
            m.SetLoadPanel(new LoadPanel((int)z, [new(0, 0, z), new(6, 0, z), new(6, 4, z), new(0, 4, z)]));
        m.AddSupport(Support.Fixed(nodes[0]));
        m.AddSupport(Support.Fixed(nodes[1]));
        var load = new LoadCase("vento").Add(new NodalLoad(nodes[4], Fx: 20));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));

        var checks = Checks(m, 1);
        Assert.Equal(floors ? 400 : 300, Symbol(checks.Single(c => c.Id == "nbr8800.pilar.topo"), "n"));
        Assert.Equal(6, Symbol(checks.Single(c => c.Id == "nbr8800.pilar.topo"), "H"), 1e-9);
        if (!floors)
        {
            Assert.DoesNotContain(checks, c => c.Id == "nbr8800.pilar.pavimento");
            return;
        }

        var storey = checks.Single(c => c.Id == "nbr8800.pilar.pavimento");
        Assert.Equal(500, Symbol(storey, "n"));
        Assert.Equal(3, Symbol(storey, "h"), 1e-9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Balanco_mede_a_ponta_livre_contra_o_dobro_do_comprimento(bool freeFirst)
    {
        const double l = 2, q = 10;
        var m = new StructuralModel();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, l, 0, 0));
        m.AddSupport(Support.Fixed(freeFirst ? b : a));
        var beam = m.AddMember(new Member(1, a, b, W, Steel) { Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) } } });
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));

        var check = Checks(m, 1).Single(c => c.Id.Contains("flecha"));
        var exact = q * Math.Pow(l, 4) / (8 * Steel.ElasticModulus * W.InertiaY) + q * l * l / (2 * Steel.ShearModulus * W.ShearAreaZ);
        Assert.Equal(exact, Symbol(check, "δ"), exact * 2e-3);
        Assert.Equal(2 * l, Symbol(check, "L"), 1e-9);
        Assert.Equal(exact / (2 * l / 250), check.Utilization, 2e-3 * exact / (2 * l / 250));
    }

    /// <summary>Com apoio nas duas pontas nada muda.</summary>
    [Fact]
    public void Viga_com_dois_apoios_nao_vira_balanco()
    {
        var m = new StructuralModel();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var beam = m.AddMember(new Member(1, a, b, W, Steel) { Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) } } });
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
        Assert.Equal(6, Symbol(Checks(m, 1).Single(c => c.Id.Contains("flecha")), "L"), 1e-9);
    }
}
