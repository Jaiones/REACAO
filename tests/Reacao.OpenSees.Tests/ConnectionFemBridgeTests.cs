using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Conferência dos elementos finitos da ligação (8.6, ADR 0162) no OpenSees: a malha da ligação (cascas, parafusos,
/// soldas, contato no estado final e corpos rígidos) resolvida nos dois motores.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ConnectionFemBridgeTests : BridgeTestBase
{
    public ConnectionFemBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    // Pilar CS 300 × 62 do nó 3 (z = 0) ao nó 1 (z = 3), contínuo até o nó 4 (z = 6); viga VS 450 × 51 do nó 1 ao nó 2.
    private static StructuralModel Frame()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(4, n1, model.AddNode(4, 0, 0, 6), Profile("CS 300 x 62"), steel));
        return model;
    }

    public static TheoryData<string> Connections => new() { "chapa de extremidade", "chapa de cisalhamento", "base" };

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task Malha_da_ligacao_confere_com_o_OpenSees(string kind)
    {
        var model = Frame();
        var (c, load) = kind switch
        {
            "chapa de extremidade" => ((SteelConnection)ConnectionDefaults.EndPlate(model, 1, 1, 1, 2), new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, 30, 0))),
            "chapa de cisalhamento" => (ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2), new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero)),
            _ => (ConnectionDefaults.ColumnBase(model, 1, 3, 1), new MemberLoad(1, new Vector3(5, 0, -300), new Vector3(0, 10, 0))),
        };
        var fem = ConnectionFem.Analyze(model, ConnectionTemplates.ToGeneric(model, c), new[] { load }, meshSize: 0.04);

        // Quadrilátero do Reação × ASDShellQ4: deslocamentos, reações e forças nos parafusos, soldas e contato a 2% da maior
        // de cada grandeza. Rotações e momentos pequenos (giro no plano da casca, que cada formulação trata de um jeito)
        // a 10%.
        var options = new ComparisonOptions
        {
            RelativeTolerance = 0.02,
            Tolerances = new Dictionary<ComparedQuantity, double>
            {
                [ComparedQuantity.Rotation] = 0.1,
                [ComparedQuantity.ReactionMoment] = 0.1,
                [ComparedQuantity.EndMoment] = 0.1,
            },
        };
        var (report, _, opensees) = await CompareAsync(fem.Mesh, new EngineAnalysis[] { new StaticAnalysis(fem.Mesh.LoadCases[0]) }, options: options);
        Assert.True(opensees.Export.Supported, "Exportação bloqueada: " + string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.False(report.IsEmpty);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.True(report.Agrees, "Fora da tolerância: " + string.Join(" | ", report.LargestDeviations.Take(5).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G6} × {i.Other:G6}")));
    }
}
