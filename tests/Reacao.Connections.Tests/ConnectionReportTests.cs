using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Listagens da ligação (8.8e): resumo por tipo de peça e forças nos chumbadores por combinação.</summary>
public class ConnectionReportTests
{
    // Pilar CS 300 × 62 do nó 3 (z = 0) ao nó 1 (z = 3); viga VS 450 × 51 do nó 1 ao nó 2.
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
    public void Resumo_fica_com_o_maior_de_cada_tipo()
    {
        // Chapa de cisalhamento pronta: 1 corte, 2 chapa, 3 parafusos, 4 solda.
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var checks = new[]
        {
            new PartCheck(-2, "a", 0.3, true), new PartCheck(-1, "b", 0.9, true), new PartCheck(2, "c", 0.5, true),
            new PartCheck(2, "d", 0.4, true), new PartCheck(3, "e", 1.2, false), new PartCheck(4, "f", 0.6, true),
        };
        var rows = ConnectionReport.Summary(g, checks);
        Assert.Equal(new[] { ReportPartKind.Members, ReportPartKind.Plates, ReportPartKind.Bolts, ReportPartKind.Welds }, rows.Select(r => r.Kind));
        Assert.Equal(new[] { "b", "c", "e", "f" }, rows.Select(r => r.Title));
        Assert.False(rows.Single(r => r.Kind == ReportPartKind.Bolts).Ok);
    }

    [Fact]
    public void Forcas_nos_chumbadores_por_combinacao()
    {
        // Base padrão (4 chumbadores) com arrancamento de 100 e 200 kN: a soma das trações é a carga mais o que a
        // alavanca da placa empurra no concreto (equilíbrio vertical).
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        var runs = new[] { ("C1", 100.0), ("C2", 200.0) }
            .Select(x => (x.Item1, x.Item2, Fem: ConnectionFem.Analyze(model, g, new[] { new MemberLoad(1, new Vector3(0, 0, x.Item2), Vector3.Zero) }, meshSize: 0.06)))
            .ToList();
        var forces = ConnectionReport.AnchorForces(g, runs.Select(r => (r.Item1, r.Fem)));
        Assert.Equal(8, forces.Count);
        foreach (var (name, load, fem) in runs)
        {
            var concrete = fem.Result.Reactions.Where(x => fem.Mesh.GetNode(x.NodeId).Z < -0.5).Sum(x => x.Fz);
            var mine = forces.Where(f => f.Combination == name).ToList();
            Assert.Equal(4, mine.Select(f => f.Anchor).Distinct().Count());
            Assert.Equal(load + concrete, mine.Sum(f => f.Tension), 1e-3 * load);
            Assert.All(mine, f => Assert.True(f.Shear < 0.05 * f.Tension)); // só a flexão da placa dá cortante
        }
    }
}
