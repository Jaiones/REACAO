using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Emenda e base engastadas do gerador (ADR 0164, item 6): os valores iniciais não aguentam o momento e o degrau
/// escolhido passa na verificação que já existe (emenda: Pfeil, 8. ed., 9.4.2; base: NBR 8800, 6.7).
/// </summary>
public class SpliceBaseSizingTests
{
    private sealed class Forces(double n, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 30, 0, m, 0), new SectionForces(3, n, 0, 30, 0, m, 0) };
    }

    private static Member Add(StructuralModel model, int id, Node a, Node b, string profile) =>
        model.AddMember(new Member(id, a, b, new Section(profile, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, profile) },
            SteelGrades.MR250.ToCoreMaterial()));

    [Fact]
    public void Emenda_da_VS_450_sobe_ate_aguentar_200_kNm()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 3, 0, 3);
        Add(model, 1, model.AddNode(2, 0, 0, 3), n1, "VS 450 x 51");
        Add(model, 2, n1, model.AddNode(3, 6, 0, 3), "VS 450 x 51");
        var forces = new Forces(0, 200);
        var start = ConnectionDefaults.Splice(model, 1, 1, 1, 2);
        Assert.False(SpliceDesign.Governing(model, forces, start).Trail!.Verdict!.Ok);

        var sized = SpliceBaseSizing.Size(model, forces, start);
        Assert.True(SpliceDesign.Governing(model, forces, sized).Trail!.Verdict!.Ok);
        Assert.True(sized.FlangeBolts.Count * sized.FlangeBolts.Diameter * sized.FlangeBolts.Diameter > start.FlangeBolts.Count * start.FlangeBolts.Diameter * start.FlangeBolts.Diameter);

        // O gerador faz o mesmo quando recebe os esforços.
        var generated = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), forces, splices: true);
        Assert.Equal(sized, Assert.IsType<SpliceConnection>(Assert.Single(generated.Connections)));
    }

    [Fact]
    public void Base_do_CS_250_sobe_ate_aguentar_o_momento()
    {
        var model = new StructuralModel();
        Add(model, 1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), "CS 250 x 52");
        var forces = new Forces(-300, 150);
        var start = ConnectionDefaults.ColumnBase(model, 1, 1, 1);
        Assert.False(Ok(model, forces, start));

        var sized = SpliceBaseSizing.Size(model, forces, start);
        Assert.True(Ok(model, forces, sized));
        Assert.Equal((0.5 * start.Anchors - 1) * start.A2 + 2 * start.A1, (0.5 * sized.Anchors - 1) * sized.A2 + 2 * sized.A1, 1e-12); // mesma largura
    }

    private static bool Ok(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        try
        {
            return ColumnBaseDesign.Governing(model, forces, c).Check!.Result.Ok;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
