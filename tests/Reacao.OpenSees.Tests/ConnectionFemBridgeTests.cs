using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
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

    public static TheoryData<string> Connections => new()
    {
        "chapa de extremidade", "chapa de cisalhamento", "base", "chapa estendida", "cantoneira dupla", "viga soldada", "chapas nas mesas", "tê",
        "base com travessas", "joelho com mísula",
    };

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task Malha_da_ligacao_confere_com_o_OpenSees(string kind)
    {
        var model = Frame();
        var (moment, shear) = (new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, 30, 0)), new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero));
        var axial = new MemberLoad(1, new Vector3(5, 0, -300), new Vector3(0, 10, 0));
        var (c, load) = kind switch
        {
            "chapa de extremidade" => ((SteelConnection)ConnectionDefaults.EndPlate(model, 1, 1, 1, 2), moment),
            "chapa de cisalhamento" => (ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2), shear),
            "chapa estendida" => (ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange), moment),
            "cantoneira dupla" => (ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2), shear),
            "viga soldada" => (ClassicTemplates.WeldedBeam(model, 1, 1, 1, 2), moment),
            "chapas nas mesas" => (ClassicTemplates.MomentFlangePlates(model, 1, 1, 1, 2), moment),
            "tê" => (ClassicTemplates.Tee(model, 1, 1, 1, 2, SupportFace.ColumnFlange), shear),
            "joelho com mísula" => (ClassicTemplates.HaunchedKnee(model, 1, 1, 1, 2), moment),
            "base com travessas" => (ClassicTemplates.BaseWithTraverses(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1)), axial),
            _ => (ConnectionDefaults.ColumnBase(model, 1, 3, 1), axial),
        };
        var knee = kind == "joelho com mísula";
        var fem = ConnectionFem.Analyze(model, c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c), new[] { load }, meshSize: 0.04);

        // Quadrilátero do Reação × ASDShellQ4: deslocamentos, reações e forças nos parafusos, soldas e contato a 2% da maior
        // de cada grandeza. Rotações e momentos pequenos (giro no plano da casca, que cada formulação trata de um jeito)
        // a 10%.
        // Nas duas últimas o desvio é maior: chapas unidas de topo passam às soldas o giro em torno da normal, que é fictício
        // (docs/limitacoes.md). Giros e momentos das soldas só são impressos.
        // No joelho, um elo ou outro no canto da mísula difere até 7%; a resultante de cada cordão confere a 3%.
        var loose = knee || kind == "base com travessas";
        var options = new ComparisonOptions
        {
            RelativeTolerance = kind == "base com travessas" ? 0.1 : 0.02,
            Tolerances = new Dictionary<ComparedQuantity, double>
            {
                [ComparedQuantity.EndForce] = knee ? 0.08 : loose ? 0.1 : 0.02,
                [ComparedQuantity.Rotation] = loose ? double.PositiveInfinity : 0.1,
                [ComparedQuantity.ReactionMoment] = 0.1,
                [ComparedQuantity.EndMoment] = loose ? double.PositiveInfinity : 0.1,
            },
        };
        var (report, reacao, opensees) = await CompareAsync(fem.Mesh, new EngineAnalysis[] { new StaticAnalysis(fem.Mesh.LoadCases[0]) }, options: options);
        Assert.True(opensees.Export.Supported, "Exportação bloqueada: " + string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.False(report.IsEmpty);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.True(report.Agrees, "Fora da tolerância: " + string.Join(" | ", report.LargestDeviations.Take(5).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G6} × {i.Other:G6}")));
        if (!knee)
        {
            return;
        }

        var links = fem.Mesh.Members.ToDictionary(m => m.Id);
        var welds = fem.WeldLinks.GroupBy(w => w.Operation).Select(g => (g.Key, A: Resultant(g, reacao), B: Resultant(g, opensees.Results))).ToList();
        var scale = welds.Max(w => w.A.Length);
        Assert.All(welds, w =>
        {
            Output.WriteLine($"cordão {w.Key}: {w.A.Length:F2} kN, diferença {(w.A - w.B).Length:F3} kN");
            Assert.True((w.A - w.B).Length < 0.03 * scale, $"Cordão {w.Key}: {w.A} × {w.B}");
        });

        // Força do cordão nos eixos globais: cada elo tem os seus eixos locais.
        Vector3 Resultant(IEnumerable<FemWeldLink> weld, EngineResults r) => weld.Aggregate(Vector3.Zero, (sum, w) =>
        {
            var (a, f) = (links[w.Member].LocalAxes(), r.Statics[0].EndForces[w.Member]);
            return sum + new Vector3(a[0, 0], a[0, 1], a[0, 2]) * f.FxI + new Vector3(a[1, 0], a[1, 1], a[1, 2]) * f.FyI + new Vector3(a[2, 0], a[2, 1], a[2, 2]) * f.FzI;
        });
    }

    /// <summary>Flambagem linear da ligação: cascas presas a corpos rígidos (parafusos e pontas das barras).</summary>
    [Fact]
    public async Task Flambagem_da_chapa_estendida()
    {
        var model = Frame();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        // Malha grossa: a flambagem pela ponte monta matrizes cheias, com limite de 3000 equações.
        var fem = ConnectionFem.Buckling(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, 30, 0)) }, 2, meshSize: 0.1, depths: 1);
        var mesh = fem.Linear.Mesh;
        var (_, reacao, opensees) = await CompareAsync(mesh, new EngineAnalysis[] { new BucklingRequest(mesh.LoadCases[0], 2) });
        Assert.True(opensees.Export.Supported, "Exportação bloqueada: " + string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        var factors = opensees.Results.Bucklings.Single().Factors;
        Assert.All(new[] { 0, 1 }, i =>
        {
            // Só com o esforço normal nos elos, como no OpenSees; momento e torção deles mudam o fator em 0,6%.
            Assert.Equal(1, factors[i] / reacao.Bucklings[0].Factors[i], 0.005);
            Assert.Equal(1, fem.Buckling.Modes[i].Factor / reacao.Bucklings[0].Factors[i], 0.01);
        });
    }

    /// <summary>
    /// Análise plástica (8.6b) da chapa de extremidade: o script da ponte com as cascas trocadas por LayeredShell de 5 camadas
    /// de J2Plasticity (von Mises com o mesmo encruamento) e a carga em 10 passos. O cortante transversal entra no
    /// critério dos dois com a mesma distorção em todas as camadas.
    /// </summary>
    [Fact]
    public async Task Plastica_da_chapa_de_extremidade()
    {
        const double load = 90;
        var installation = OpenSeesAvailability.Require();
        var model = Frame();
        var c = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        var fem = ConnectionFem.Plastic(model, c, new[] { new MemberLoad(2, new Vector3(0, 0, -load / 2), new Vector3(0, load, 0)) }, meshSize: 0.06, depths: 1);
        Assert.True(fem.Converged, fem.Problem);
        Output.WriteLine("ε̄p máxima: " + fem.Parts.Max(p => p.PlasticStrain));
        Assert.True(fem.Parts.Max(p => p.PlasticStrain) > 5e-4);
        var fy = fem.Parts.Select(p => p.Fy).Distinct().Single();

        var mesh = fem.Linear.Mesh;
        var analyses = new EngineAnalysis[] { new StaticAnalysis(mesh.LoadCases[0]) };
        var script = OpenSeesExporter.Export(mesh, analyses).Script!;
        var number = 0;
        script = Regex.Replace(script, @"ops\.section\('ElasticMembranePlateSection', (\d+), ([^,]+), ([^,]+), ([^,]+), [^)]*\)", m =>
        {
            var (e, nu, t) = (m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            var tag = 9000 + 2 * number++;
            return $"ops.nDMaterial('J2Plasticity', {tag}, {e} / 3 / (1 - 2 * {nu}), {e} / 2 / (1 + {nu}), {fy}, {fy}, 0.0, {e} / 999); "
                + $"ops.nDMaterial('PlateFiber', {tag + 1}, {tag}); "
                + $"ops.section('LayeredShell', {m.Groups[1].Value}, 5, *([{tag + 1}, {t} / 5] * 5))";
        });
        Assert.True(number > 0);
        var start = script.IndexOf("def _estatica", StringComparison.Ordinal);
        var end = script.IndexOf("ops.analyze(1)", start, StringComparison.Ordinal);
        script = script[..start] + script[start..end].Replace("'LoadControl', 1.0", "'LoadControl', 0.1", StringComparison.Ordinal) + "ops.analyze(10)" + script[(end + "ops.analyze(1)".Length)..];

        var run = await OpenSeesRunner.RunAsync(installation, script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        var other = OpenSeesResultReader.Read(run.ResultJson!, analyses, installation).Statics.Single();
        static Vector3 U(NodeDisplacement d) => new(d.Ux, d.Uy, d.Uz);
        var own = fem.Step!.Displacements;
        var elastic = fem.Linear.Result;
        var scale = own.Values.Max(d => U(d).Length);
        var difference = own.Max(d => (U(d.Value) - U(other.Displacements[d.Key])).Length);
        var plastic = own.Max(d => (U(d.Value) - U(elastic.Displacement(d.Key))).Length);
        Output.WriteLine($"escala {scale:E3}, parte plástica {plastic:E3}, diferença {difference:E3}");
        Assert.True(plastic > 0.03 * scale, "A carga precisa plastificar a ligação.");
        Assert.True(difference < 0.03 * scale, $"{difference:E3} de {scale:E3}");
    }

}
