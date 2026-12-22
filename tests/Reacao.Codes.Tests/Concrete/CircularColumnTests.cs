using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilar circular (pedido da lista da v1.0): seção de 40 cm de diâmetro em C30, contas à mão pela ABNT NBR 6118:2023.
/// Compressão centrada com εc2 (8.2.10.1 e 17.2.2), raio de giração D/4 na esbeltez (15.8.2) e As,mín de 17.3.5.3.1.
/// </summary>
public class CircularColumnTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    private static ReinforcingBar[] Bars(double r, double area) =>
        [.. Enumerable.Range(0, 8).Select(i => new ReinforcingBar(r * Math.Cos(i * Math.PI / 4), r * Math.Sin(i * Math.PI / 4), area))];

    [Fact]
    public void Centered_compression_and_symmetry()
    {
        // 0,85·fcd·πD²/4 + As·Es·εc2 = 0,85·21 428,6·0,125 664 + 16e-4·420 000 = 2 288,9 + 672 = 2 960,9 kN.
        var section = RectangularColumnSection.Circular(0.40, Bars(0.15, 2e-4), C30);
        Assert.Equal(0.85 * 30_000 / 1.4 * Math.PI * 0.16 / 4 + 16e-4 * 420_000, section.MaxCompression, 1);

        // 8 barras a 45°: a resistência em θ = 0 e em θ = 45° tem o mesmo módulo.
        var a = section.Resistance(1000, 0)!.Value;
        var b = section.Resistance(1000, Math.PI / 4)!.Value;
        Assert.Equal(Math.Sqrt(a.Mx * a.Mx + a.My * a.My), Math.Sqrt(b.Mx * b.Mx + b.My * b.My), 0);
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Fact]
    public void Designer_checks_circular_column_with_circle_area_and_slenderness()
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new CircleSection(0.40).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        var forces = new Forces([new SectionForces(0, -1000, 0, 0, 0, 0, 0), new SectionForces(3, -1000, 0, 0, 0, 0, 0)]);

        var check = new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single();
        double S(string name) => check.Trail.Symbols.Single(s => s.Name == name).Value;
        // λ = 4·ℓe/D = 4·3/0,4 = 30 (retângulo equivalente daria 26).
        Assert.Equal(30, S("λy"), 9);
        // As,máx = 4 % de πD²/4 = 50,27 cm²; As,mín = máx(0,15·Nd/fyd; 0,4 % Ac) = máx(3,45; 5,03) = 5,03 cm².
        Assert.Equal(0.04 * Math.PI * 0.16 / 4 * 1e4, S("As,máx"), 6);
        Assert.Equal(0.004 * Math.PI * 0.16 / 4 * 1e4, S("As"), 6);
        Assert.True(check.Ok);
    }
}
