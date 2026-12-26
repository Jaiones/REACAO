using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Terça girada de 180° para abrir para a cumeeira (água esquerda do galpão IBLab da v1.0, 26/12/2026): a mesa que a
/// corrente (de cima) e a mão-francesa (de baixo) travam é a de verdade, não a do z local. Conferência por simetria: a barra
/// girada com os esforços de sinal trocado é a mesma barra física, e o resultado tem de ser o mesmo.
/// </summary>
public class UpsideDownPurlinTests
{
    private sealed class Braces(bool rods) : INetSections, IFlangeBraces
    {
        public NetSectionData? At(int member, bool atStart) => null;

        public IReadOnlyList<double> TopBraces(int member) => rods ? [member == 1 ? 2.5 : 0] : [];

        public IReadOnlyList<double> BottomBraces(int member) => rods ? [] : [member == 1 ? 2.5 : 0];
    }

    // Meio vão de 5 m com momento uniforme: o sinal diz qual mesa está comprimida.
    private sealed class Uniform(double my) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new(0, 0, 0, 0, 0, my, 0), new(1.25, 0, 0, 0, 0, my, 0), new(2.5, 0, 0, 0, 0, my, 0)];
    }

    private static readonly MemberDesign Purlin = new() { Role = MemberRole.Purlin };

    private static double Worst(string profile, double roll, double my, bool rods) => Worst(profile, roll, my, new Braces(rods), Purlin);

    private static double Worst(string profile, double roll, double my, INetSections? net, MemberDesign design, CriterionLink? criterion = null)
    {
        var model = new StructuralModel();
        var section = ProfileCatalogs.FindAll(profile).First(p => p.Designation == profile).ToCoreSection();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var mid = model.AddNode(2, 0, 2.5, 6);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 6), mid, section, steel) { RollAngle = roll, Design = design, Criterion = criterion });
        model.AddMember(new Member(2, mid, model.AddNode(3, 0, 5, 6), section, steel) { RollAngle = roll, Design = design, Criterion = criterion });
        model.SetPiece(new MemberPiece("Terça", [1, 2]));
        return new SteelMemberDesigner(net).Check(model, new Uniform(my), [1]).Single().Checks.Max(c => c.Utilization);
    }

    [Theory]
    [InlineData("Ue 200 x 75 x 20 x 2,00", true)]
    [InlineData("W 200 x 15,0", true)]
    [InlineData("W 200 x 15,0", false)]
    public void Barra_girada_de_180_graus_da_o_mesmo_que_a_original(string profile, bool rods)
    {
        var (gravity, uplift) = (Worst(profile, 0, 5, rods), Worst(profile, 0, -5, rods));
        // A corrente ajuda na gravidade e a mão-francesa na sucção.
        Assert.True(rods ? gravity < 0.95 * uplift : uplift < 0.95 * gravity, $"{gravity} {uplift}");
        foreach (var roll in new[] { Math.PI, Math.PI - 0.0997 })
        {
            Assert.Equal(gravity, Worst(profile, roll, -5, rods), 6);
            Assert.Equal(uplift, Worst(profile, roll, 5, rods), 6);
        }
    }

    /// <summary>Travamentos digitados na mesa superior e telha na mesa de cima (Anexo F): valem para a mesa que fica em cima.</summary>
    [Theory]
    [InlineData("Ue 200 x 75 x 20 x 2,00", false)]
    [InlineData("Ue 250 x 85 x 25 x 2,65", true)]
    [InlineData("W 200 x 15,0", false)]
    public void Travamento_digitado_e_telha_seguem_a_mesa_de_cima(string profile, bool panel)
    {
        var design = panel ? Purlin : Purlin with { LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [2.5] } } };
        var criterion = panel ? new CriterionLink("terça") { Options = new Dictionary<string, string> { [ColdFormedKeys.PanelOnTensionFlange] = "true" } } : null;
        double U(double roll, double my) => Worst(profile, roll, my, null, design, criterion);

        var (gravity, uplift) = (U(0, 5), U(0, -5));
        // O travamento de cima ajuda na gravidade. O Anexo F só vale na sucção (aqui R = 0,40, que governa).
        Assert.True(gravity < 0.95 * uplift, $"{gravity} {uplift}");
        Assert.Equal(gravity, U(Math.PI, -5), 6);
        Assert.Equal(uplift, U(Math.PI, 5), 6);
    }
}
