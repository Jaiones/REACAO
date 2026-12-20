using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Ficha de verificação no estilo do CYPE 3D: só arruma o que a fachada já calculou. Viga biapoiada de 4 m em tubo,
/// com M = qL²/8 = 4 kN·m no meio e V = qL/2 = 4 kN nas pontas (q = 2 kN/m; Martha, Análise de Estruturas, 2. ed.,
/// 2017, cap. 3).
/// </summary>
public class CheckSheetTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Fact]
    public void Sheet_carries_header_criteria_and_where_block()
    {
        ProfileCatalogs.ArcelorMittalTubesAndColdFormed.TryFind("Tubo 100 x 50 x 2,00", out var profile);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 2 }, Bottom = new() { UnbracedLength = 4 } } };
        model.AddMember(new Member(1, a, b, profile!.ToCoreSection() with { AxisOnLocalY = SectionAxis.X }, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        SectionForces[] span = [new(0, 0, 0, 4, 0, 0, 0), new(2, 0, 0, 0, 0, 4, 0), new(4, 0, 0, -4, 0, 0, 0)];
        var result = Assert.Single(new SteelMemberDesigner().Check(model, new Forces(span)));

        var sheet = CheckSheet.Build(model, result);

        Assert.Equal(4, sheet.Header.Length);
        Assert.Equal("ABNT NBR 8800:2024", sheet.Header.Code);
        Assert.Equal((1, 2), (sheet.Header.StartNode, sheet.Header.EndNode));
        Assert.Equal(2, sheet.Header.Buckling.Single(r => r.Symbol == "L_b,sup").Value);
        Assert.Null(sheet.Header.Buckling.Single(r => r.Symbol == "C_b").Value);
        var flexure = sheet.Items.Single(i => i.Id == "nbr8800.flexao.x");
        Assert.Equal(2, flexure.X);
        Assert.Equal("ELU", flexure.Combination);
        Assert.Equal(4, flexure.Where.Single(w => w.Symbol == "M_y,loc").Value);
        Assert.Equal(result.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, flexure.Utilization);
        Assert.Equal(sheet.Items.Count, result.Checks.Count);
        // Com força axial entra a interação: o M_x,Sd da norma (eixo de maior inércia, y local no perfil em pé) vem da
        // trilha e não se confunde com o esforço local.
        SectionForces[] withAxial = [.. span.Select(s => s with { N = -10 })];
        var combined = CheckSheet.Build(model, Assert.Single(new SteelMemberDesigner().Check(model, new Forces(withAxial))))
            .Items.Single(i => i.Id == "nbr8800.interacao");
        Assert.Equal(4, combined.Where.Single(w => w.Symbol == "M_y,loc").Value);
        Assert.Equal(4, Math.Abs(combined.Where.Single(w => w.Symbol == "M_x,Sd").Value), 9);
        Assert.DoesNotContain(combined.Where, w => w.Symbol == "M_y,Sd" && Math.Abs(w.Value) > 1e-9);
        Assert.All(sheet.Items, i => Assert.Equal(i.Where.Select(w => w.Symbol).Distinct().Count(), i.Where.Count));
    }

    [Theory]
    [InlineData("N_c,Rd = χ·A_ef·f_y/γ_a1", @"N_{\mathrm{c,Rd}} = \chi\cdot A_{\mathrm{ef}}\cdot f_{y}/\gamma_{\mathrm{a1}}")]
    [InlineData("λ ≤ √(E/f_y)", @"\lambda \le \sqrt{E/f_{y}}")]
    [InlineData("N_t,Rd = min(A_g · f_y; A_e · f_u)", @"N_{\mathrm{t,Rd}} = \min(A_{g} \cdot f_{y}; A_{e} \cdot f_{u})")]
    [InlineData("I_x²", "I_{x}^{2}")]
    public void Formula_goes_to_latex(string text, string tex) => Assert.Equal(tex, FormulaTex.From(text));
}
