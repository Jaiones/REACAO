using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Placa de base de pilar tubular pela área efetiva (SCI P358 cap. 7; ADR 0165).</summary>
public class TubeBaseDesignTests
{
    /// <summary>
    /// SCI P358 (2014), item 7, exemplo 3 (RHS 200 × 100 × 10, N_Ed = 900 kN, f_jd = 17 MPa, p. 252-254): a área efetiva
    /// sobrepõe e c = 43 mm; t_p,mín = 19 mm com f_y = 265 MPa e γ_M0 = 1,0. Exemplo 4 (CHS 273 × 10, 1400 kN, p. 255-257):
    /// c = 45 mm e t_p,mín = 20 mm.
    /// </summary>
    [Fact]
    public void Confere_com_os_exemplos_3_e_4_do_P358()
    {
        var rhs = new BraceSection(BraceShape.RectangularTube, 0.0056, 0.200, 0.010, 0, 0.100);
        var c3 = TubeBaseDesign.Outstand(rhs, 900 / 17e3);
        Assert.Equal(0.043, c3, 3);
        Assert.Equal(0.019, TubeBaseDesign.MinThickness(c3, 17e3, 265e3, 1.0), 3);

        var chs = new BraceSection(BraceShape.CircularTube, 0.0083, 0.273, 0.010, 0, 0.273);
        var c4 = TubeBaseDesign.Outstand(chs, 1400 / 17e3);
        Assert.Equal(0.045, c4, 3);
        Assert.Equal(0.020, TubeBaseDesign.MinThickness(c4, 17e3, 265e3, 1.0), 3);
    }

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU1"
            ? new[] { new SectionForces(0, -600, 30, 0, 0, 0, 0), new SectionForces(4, -600, 30, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, 80, 0, 20, 0, 0, 0), new SectionForces(4, 80, 0, 20, 0, 0, 0) };
    }

    [Theory]
    [InlineData(ProfileShape.CircularTube, "d")]
    [InlineData(ProfileShape.RectangularTube, "h")]
    public void Gera_e_verifica_a_base_do_pilar_tubular(ProfileShape shape, string key)
    {
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .Where(x => x.p.Shape == shape && x.p.Dimensions.TryGetValue(key, out var v) && v >= 150 && v <= 250 && x.p.Dimensions.GetValueOrDefault("t", 0) >= 6)
            .OrderBy(x => x.p.Dimensions[key]).First();
        var section = new Section(p.Designation, 0.005, 1e-5, 1e-5, 1e-7) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, foot, model.AddNode(2, 0, 0, 4), section, SteelGrades.MR250.ToCoreMaterial()));
        model.AddSupport(Support.Fixed(foot));

        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces());
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(0, c.SupportingMember);
        Assert.Single(c.Operations.OfType<AnchorOperation>());
        Assert.NotEmpty(ConnectionGeometry.Plates(model, c));

        model.Connections = made.Connections;
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces()));
        Assert.Null(r.Problem);
        Assert.True(r.Trail!.Verdict!.Ok);
        Assert.Contains(r.Trail.All(), s => s.Title == "Espessura da placa");
    }
}
