using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Todo passo com veredito vai para uma peça que existe na ligação genérica equivalente (mesmos números da vista 3D).</summary>
public class ConnectionPartsTests
{
    // Pilar CS 300 × 62 do nó 3 ao nó 1; viga VS 450 × 51 do nó 1 ao nó 2; viga 3, continuação da 2, do nó 2 ao 4.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, 6, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, n2, Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(3, n2, model.AddNode(4, 12, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    private static void Covers(StructuralModel model, SteelConnection c, CalcStep trail)
    {
        var g = ConnectionTemplates.ToGeneric(model, c);
        var known = g.Operations.Select(o => o.Id).Concat(new[] { -g.SupportingMember, -g.SupportedMember }).Where(p => p != 0).ToHashSet();
        var checks = ConnectionParts.ByPart(c, trail);
        var titles = Flatten(trail).Where(s => s.Verdict is not null && s != trail).Select(s => s.Title).ToHashSet();
        Assert.NotEmpty(titles);
        Assert.Equal(titles, checks.Select(x => x.Title).ToHashSet());
        Assert.All(checks, x => Assert.Contains(x.Part, known));
    }

    private static IEnumerable<CalcStep> Flatten(CalcStep s) => new[] { s }.Concat(s.Steps.SelectMany(Flatten));

    [Fact]
    public void Chapa_de_cisalhamento_separa_chapa_parafusos_solda_e_alma()
    {
        var model = Model();
        var c = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2);
        var trail = ConnectionChecks.Check(model, c, 100).Trail!;
        Covers(model, c, trail);
        var parts = ConnectionParts.ByPart(c, trail).Select(x => x.Part).ToHashSet();
        Assert.Superset(new HashSet<int> { 2, 3, 4, -2 }, parts);
        var checks = ConnectionParts.ByPart(c, trail);
        Assert.Equal(4, Assert.Single(checks, x => x.Title == "Solda da chapa no apoio, por cordão").Part);
        Assert.Equal(-2, Assert.Single(checks, x => x.Title == "Pressão de contato na alma da viga").Part);
        Assert.Equal(2, Assert.Single(checks, x => x.Title == "Pressão de contato na chapa").Part);
    }

    [Fact]
    public void Chapa_de_extremidade_e_cantoneiras()
    {
        var model = Model();
        var end = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        Covers(model, end, ConnectionChecks.Check(model, end, 100).Trail!);
        var angles = ConnectionDefaults.DoubleAngle(model, 2, 1, 1, 2);
        var trail = ConnectionChecks.Check(model, angles, 100).Trail!;
        Covers(model, angles, trail);

        // As duas cantoneiras recebem os mesmos passos, dos dois lados.
        var parts = ConnectionParts.ByPart(angles, trail).Select(x => x.Part).ToHashSet();
        Assert.Superset(new HashSet<int> { 2, 3, 4, 5, 6, 7, 8, -1, -2 }, parts);
    }

    [Fact]
    public void Emenda_separa_talas_parafusos_e_barras()
    {
        var model = Model();
        var c = ConnectionDefaults.Splice(model, 1, 2, 2, 3);
        var trail = SpliceDesign.Check(model, c, 0, 50, 80).Trail!;
        Covers(model, c, trail);
        var parts = ConnectionParts.ByPart(c, trail).Select(x => x.Part).ToHashSet();
        Assert.Superset(new HashSet<int> { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, -2, -3 }, parts);
    }

    [Fact]
    public void Base_vai_para_a_placa_e_o_dente()
    {
        var model = Model();
        var c = ConnectionDefaults.ColumnBase(model, 1, 3, 1) with { ShearLug = new ShearLug(0.1, 0.15, 0.016) };
        var trail = Nbr8800ColumnBase.Check(ColumnBaseDesign.Build(model, c).Base!, 800, 60, 300).Trail;
        Covers(model, c, trail);
        Assert.Contains(ConnectionParts.ByPart(c, trail), x => x.Part == 1);
    }
}
