using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Escolha da ligação por nó: os tipos que atendem vêm do mais leve ao mais pesado, os recusados com o motivo (a rígida
/// na ponta articulada nem é verificada, ADR 0166), e o escolhido vai aos encontros iguais.
/// </summary>
public class ConnectionChoicesTests
{
    private sealed class Forces(double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, v, 0, 0, 0), new SectionForces(6, 0, 0, v, 0, 0, 0) };
    }

    private static StructuralModel TwoFrames()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        for (var i = 0; i < 2; i++)
        {
            var top = model.AddNode(10 * i + 1, 0, 5 * i, 3);
            model.AddMember(new Member(10 * i + 1, model.AddNode(10 * i + 2, 0, 5 * i, 0), top, P("CS 300 x 62"), steel));
            model.AddMember(new Member(10 * i + 2, top, model.AddNode(10 * i + 3, 6, 5 * i, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = EndConnection.Pinned });
        }

        return model;
    }

    [Fact]
    public void Atendem_do_mais_leve_ao_mais_pesado_e_recusados_dizem_por_que()
    {
        var model = TwoFrames();
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);

        var ranked = ConnectionChoices.Rank(model, new Forces(80), j);

        var ok = ranked.TakeWhile(r => r.Ok).ToList();
        Assert.NotEmpty(ok);
        Assert.Equal(ok.Select(r => r.Mass).Order(), ok.Select(r => r.Mass));
        Assert.All(ranked.Skip(ok.Count), r => Assert.False(string.IsNullOrEmpty(r.Reason)));
        Assert.Contains(ranked, r => r.Name == "ExtendedEndPlate" && r.Reason!.Contains("articulada", StringComparison.Ordinal));
        Assert.Empty(model.Connections);

        // O escolhido vai ao outro pórtico, igual a este.
        var alike = Assert.Single(ConnectionChoices.Alike(model, j));
        Assert.Equal(new Junction(11, 11, 12, SupportFace.ColumnFlange), alike);
        var copy = Assert.Single(ConnectionChoices.CopyTo(model, ok[0].Name, [alike]));
        Assert.Equal((11, 12), (copy.Node, copy.SupportedMember));
    }
}
