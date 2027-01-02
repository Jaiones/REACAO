using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Flexão composta do perfil formado a frio (NBR 14762:2010, 9.9) com o C_b de 9.8.2.2: cada combinação usa o M_Rd do seu
/// próprio diagrama. Antes, o M_Rd vinha da combinação que governa a flexão pura; com outra combinação de momento uniforme
/// (C_b = 1) e compressão, a interação saía com o C_b de 1,67 do diagrama linear da outra, contra a segurança. Achado no
/// teste sorteado do gerador de galpão (terças espelhadas de frente e fundo com 2 % de diferença, 02/01/2027). Aqui a interação ia de 0,433 para 0,295.
/// </summary>
public class ColdFormedCombinedCbTests
{
    private const double L = 6.0;

    // A: momento uniforme com compressão (C_b = 1). B: momento linear de zero ao dobro, sem força axial (C_b = 1,67), que
    // governa a flexão pura.
    private sealed class Forces(bool withB) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = withB ? [new("A", true), new("B", true)] : [new("A", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [.. Enumerable.Range(0, 5).Select(i => ForcesAt(memberId, combination, i * L / 4)!)];

        public SectionForces? ForcesAt(int memberId, string combination, double x) => combination == "A"
            ? new SectionForces(x, -2, 0, 0, 0, 1.0, 0)
            : new SectionForces(x, 0, 0, 0, 0, 2.0 * x / L, 0);
    }

    private static MemberCheck Combined(bool withB)
    {
        var model = new StructuralModel();
        var section = ProfileCatalogs.FindAll("Ue 200 x 75 x 20 x 2,00").First(p => p.Designation == "Ue 200 x 75 x 20 x 2,00").ToCoreSection();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, L, 0, 0), section, SteelGrades.MR250.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
        });
        var r = new SteelMemberDesigner().Check(model, new Forces(withB), [1]).Single();
        Assert.Equal(withB ? "B" : "A", r.Checks.Single(c => c.Id == "nbr14762.flexao.x").Combination);
        return r.Checks.Single(c => c.Id == "nbr14762.interacao");
    }

    [Fact]
    public void Interacao_usa_o_Cb_da_propria_combinacao()
    {
        var alone = Combined(withB: false);
        var both = Combined(withB: true);
        Assert.Equal("A", both.Combination);
        Assert.Equal(alone.Utilization, both.Utilization, 6);
    }
}
