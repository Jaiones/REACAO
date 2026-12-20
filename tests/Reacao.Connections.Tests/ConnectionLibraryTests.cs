using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Biblioteca de modelos prontos: ordem pela compatibilidade e escolha automática.</summary>
public class ConnectionLibraryTests
{
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Fact]
    public void Sem_cortante_o_mais_leve_vem_primeiro()
    {
        var options = ConnectionLibrary.Options(Model(), 1, 1, 1, 2, SupportFace.ColumnFlange);
        Assert.Equal(new[] { ConnectionKind.ShearPlate, ConnectionKind.DoubleAngle, ConnectionKind.EndPlate }, options.Select(o => o.Kind));
        Assert.All(options, o => Assert.True(o.Fits));
        Assert.IsType<ShearPlateConnection>(ConnectionLibrary.Best(Model(), 1, 1, 1, 2, SupportFace.ColumnFlange));
    }

    [Fact]
    public void Chapa_de_extremidade_fica_de_fora_na_viga_principal()
    {
        var options = ConnectionLibrary.Options(Model(), 1, 1, 1, 2, SupportFace.GirderWeb);
        var end = options.Last();
        Assert.Equal(ConnectionKind.EndPlate, end.Kind);
        Assert.False(end.Fits);
        Assert.Null(end.Connection);
    }

    [Fact]
    public void Com_cortante_quem_passa_vem_antes_e_os_que_falham_pelo_aproveitamento()
    {
        var model = Model();
        foreach (var v in new[] { 50.0, 400.0 })
        {
            var options = ConnectionLibrary.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange, v);
            Assert.All(options, o => Assert.NotNull(o.Utilization));
            var passing = options.TakeWhile(o => o.Fits).ToList();
            Assert.All(passing, o => Assert.True(o.Utilization <= 1));
            var failing = options.Skip(passing.Count).Select(o => o.Utilization!.Value).ToList();
            Assert.Equal(failing.Order(), failing);
        }

        Assert.All(ConnectionLibrary.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange, 50), o => Assert.True(o.Fits));
        Assert.DoesNotContain(ConnectionLibrary.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange, 2000), o => o.Fits);
    }
}
