using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Esforços ao longo da barra. O resultado do OpenSees vira resultado do Reação pelo AnalysisResult.FromEngine (motor):
/// os diagramas saem das mesmas rotinas, com os esforços nas pontas do OpenSees e as cargas da barra do próprio caso.
/// Na 1ª ordem os diagramas dos dois motores coincidem em toda a barra, não só nas pontas.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class DiagramsBridgeTests : BridgeTestBase
{
    public DiagramsBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    [Theory]
    [InlineData("cargas variáveis")]
    [InlineData("timoshenko")]
    [InlineData("ligações de ponta")]
    public async Task Diagramas_do_OpenSees_coincidem_com_os_do_Reacao(string caso)
    {
        var (model, load) = caso switch
        {
            "cargas variáveis" => MemberLoadsBridgeTests.Frame(),
            "timoshenko" => MemberLoadsBridgeTests.DeepBeam(space: true),
            _ => EndConnectionsBridgeTests.SpaceFrame(),
        };
        var python = OpenSeesAvailability.Require();
        var run = await OpenSeesBridge.RunAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, python, cancellationToken: Token);
        Assert.True(run.Export.Supported, string.Join(" | ", run.Export.Blocking.Select(d => d.Message)));
        var s = Assert.Single(run.Results.Statics);
        var opensees = AnalysisResult.FromEngine(model, load, s.Displacements, s.Reactions, s.EndForces);
        var reacao = LinearStaticAnalysis.Run(model, load);

        foreach (var m in model.Members)
        {
            var a = reacao.Diagram(m.Id, 40);
            var b = opensees.Diagram(m.Id, 40);
            var scale = a.Max(f => new[] { f.N, f.Vy, f.Vz, f.T, f.My, f.Mz }.Max(Math.Abs));
            for (var i = 0; i < a.Count; i++)
            {
                var (x, y) = (a[i], b[i]);
                foreach (var (p, q) in new[] { (x.N, y.N), (x.Vy, y.Vy), (x.Vz, y.Vz), (x.T, y.T), (x.My, y.My), (x.Mz, y.Mz) })
                {
                    Assert.True(Math.Abs(p - q) <= 5e-8 * scale, $"barra {m.Id}, x = {x.X:G6}: {p:G10} × {q:G10}");
                }
            }
        }
    }

    /// <summary>O modo Comparação já põe os diagramas no relatório (roteiro 6.7): forças e momentos ao longo das barras.</summary>
    [Fact]
    public async Task Comparacao_inclui_os_diagramas()
    {
        var (model, load) = MemberLoadsBridgeTests.Frame();
        var (report, _, run) = await OpenSeesBridge.CompareAsync(
            model, new EngineAnalysis[] { new StaticAnalysis(load) }, OpenSeesAvailability.Require(),
            new ComparisonOptions { RelativeTolerance = 5e-8 }, cancellationToken: Token);
        Assert.True(run.Export.Supported, string.Join(" | ", run.Export.Blocking.Select(d => d.Message)));
        foreach (var q in new[] { ComparedQuantity.DiagramForce, ComparedQuantity.DiagramMoment })
        {
            var s = report.Summaries.Single(x => x.Quantity == q);
            Assert.Equal(model.Members.Count * 11 * 3, s.Count);
            Assert.True(s.Agrees, $"{EngineComparer.QuantityName(q)}: {s.MaxRelativeDifference:G3} em {s.Worst?.Location}");
        }
    }
}
