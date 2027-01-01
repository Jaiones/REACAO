using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Conferência do solver com estruturas inteiras: os dois galpões de exemplo do programa e um prédio com e sem laje, em
/// 1ª ordem, 2ª ordem, modal e flambagem. Só com barras as tolerâncias são apertadas; com cascas valem as diferenças de
/// formulação medidas (catálogo, "casca"), que caem com o refino da malha.
/// </summary>
[Trait("Category", "OpenSees")]
public class ExampleModelsBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    /// <summary>
    /// Modelo de análise do exemplo, como o programa o calcula (placas e panos resolvidos), sem os pares de
    /// contraventamento, que o Reação trata com meia rigidez (catálogo, "pares-contraventamento").
    /// </summary>
    internal static StructuralModel Example(string name, bool plainTies = false, int divisions = 1, bool pairs = false)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Modelos", name + ".reacao"));
        if (!pairs)
        {
            text = text.Replace("\"bracingPairs\"", "\"semPares\"");
        }

        if (plainTies)
        {
            text = text.Replace("\"TensionOnly\"", "\"None\"");
        }

        var document = ModelBridge.FromModel(ModelFile.FromJson(text));
        var (model, messages, _) = AnalysisRunner.Prepare(document with { Analysis = document.Analysis with { MemberDivisions = divisions } });
        Assert.True(model is not null, string.Join(" | ", messages.Select(m => m.Code)));
        return model;
    }

    internal static LoadCase[] Ultimate(StructuralModel model) =>
        model.Combinations.Where(c => c.Name.StartsWith("ELU", StringComparison.Ordinal)).Select(c => LoadCase.FromCombination(c)).ToArray();

    private static readonly EngineAnalysis Modal = new ModalRequest(6, new ModalOptions { Mass = MassFormulation.Lumped });

    [Fact]
    public async Task Galpao_20x18()
    {
        var shed = Example("galpao-20x18");
        // 1ª ordem: com os oito tirantes frouxos (ELU 01), só a rigidez residual deles no OpenSees segura o deslocamento em Y, e o
        // arredondamento vira 0,8 µm (Linux) a 3 µm (Windows) onde o Reação dá zero; com treliça comum a diferença é 10⁻¹¹.
        await AssertAgreesAsync(shed, Ultimate(shed).Select(c => (EngineAnalysis)new StaticAnalysis(c)).Append(Modal).ToArray(), tolerance: 1e-4);

        // Com uma barra por lado, a combinação de gravidade passa da carga crítica dos pilares na 2ª ordem; a ELU 02 não.
        var wind = Ultimate(shed).Single(c => c.Name.StartsWith("ELU 02", StringComparison.Ordinal));
        await AssertAgreesAsync(shed, new EngineAnalysis[] { new StaticAnalysis(wind, SecondOrder: true) }, tolerance: 1e-5);
    }

    /// <summary>
    /// Flambagem com os tirantes do exemplo (só de tração, em pares): o script acha o estado de cada um na 1ª ordem, e o par com os
    /// dois frouxos fica com metade da rigidez em cada um, como no Reação.
    /// </summary>
    [Theory]
    [InlineData("galpao-20x18")]
    [InlineData("galpao-mezanino")]
    public async Task Flambagem_com_tirantes(string name)
    {
        var shed = Example(name, pairs: true);
        var analyses = Ultimate(shed).Take(3).Select(c => (EngineAnalysis)new BucklingRequest(c, 3)).ToArray();
        await AssertAgreesAsync(shed, analyses, tolerance: 1e-3);
    }

    /// <summary>
    /// Flambagem com as barras divididas em 4, como o programa calcula. A sucção do vento (ELU 02), que com uma barra por
    /// lado dava 2,6·10⁶, mostra a flambagem dentro da barra (41,66 com a deformação por cortante dos
    /// perfis de catálogo; 41,69 sem ela). Os trechos com rótula só têm, na ponte, a rigidez geométrica da corda.
    /// </summary>
    [Fact]
    public async Task Flambagem_do_galpao_20x18_com_barras_divididas()
    {
        var shed = Example("galpao-20x18", plainTies: true, divisions: AnalysisRunner.BucklingDivisions);
        var analyses = Ultimate(shed).Select(c => (EngineAnalysis)new BucklingRequest(c, 3)).ToArray();
        var (report, reacao, opensees) = await CompareAsync(shed, analyses);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.Equal(3, reacao.Bucklings.Count);
        foreach (var (own, other) in reacao.Bucklings.Zip(opensees.Results.Bucklings))
        {
            Output.WriteLine($"{own.Analysis}: {string.Join(" ", own.Factors.Select(f => f.ToString("G6")))} × {string.Join(" ", other.Factors.Select(f => f.ToString("G6")))}");
            Assert.All(own.Factors.Zip(other.Factors), f => Assert.Equal(1, f.Second / f.First, 0.01));
        }

        Assert.Equal(41.66, reacao.Bucklings.Single(b => b.Analysis.StartsWith("ELU 02", StringComparison.Ordinal)).Factors[0], 0.01);
    }

    [Fact]
    public async Task Galpao_com_mezanino()
    {
        var shed = Example("galpao-mezanino");
        var cases = Ultimate(shed).Take(12).ToArray();
        // Sem os pares de contraventamento, nas ELU-N 2 e 6 as duas barras de um X saem por compressão e o Reação recusa a 2ª ordem
        // (o nó 13 perde a rigidez em Y) e, na ELU-N 10, mantém ligados os tirantes frouxos (PDELTA_TIRANTES_MANTIDOS); o OpenSees
        // fecha com eles frouxos sem acusar nada. Com os pares o Reação resolve as três.
        var stable = cases.Where(c => c.Name is not ("ELU-N 2" or "ELU-N 6" or "ELU-N 10"));
        var statics = cases.Select(c => (EngineAnalysis)new StaticAnalysis(c)).Concat(stable.Select(c => new StaticAnalysis(c, SecondOrder: true)));
        var (report, _, _) = await CompareAsync(shed, statics.ToArray(), tolerance: 1e-2);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        // Momento de reação no engaste da laje: a divisão entre os nós depende do elemento; cai a 2·10⁻⁵ com malha de 0,125 m.
        Assert.All(report.Summaries, s => Assert.True(s.MaxRelativeDifference < (s.Quantity == ComparedQuantity.ReactionMoment ? 0.05 : 0.01), $"{s.Analysis} {s.Quantity} {s.MaxRelativeDifference:E2}"));

        await AssertAgreesAsync(shed, new[] { Modal }, tolerance: 1e-5);

        // Diagonais como treliça comum: com todas frouxas e sem os pares, o topo gira livre em torno do eixo vertical.
        var plain = Example("galpao-mezanino", plainTies: true);
        await AssertAgreesAsync(plain, Ultimate(plain).Take(2).Select(c => (EngineAnalysis)new BucklingRequest(c, 3)).ToArray(), tolerance: 5e-3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Predio(bool slabs)
    {
        var (model, load) = Building(3, 2, 3, slabs);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, slabs ? 1e-2 : 1e-9);
        await AssertAgreesAsync(model, new[] { Modal }, slabs ? 1e-3 : 1e-8);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, slabs ? 1e-2 : 1e-3);
        // Uma barra por lado: a Kg do OpenSees tem a distorção por cortante e a do Reação não (catálogo, "flambagem").
        await AssertAgreesAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 4) }, 2e-2);
    }

    /// <summary>Pórtico espacial de concreto com pilares 40 × 40 e vigas 20 × 50, vãos de 6 e 5 m, andares de 3,2 m e uma casca por pano de laje.</summary>
    private static (StructuralModel Model, LoadCase Load) Building(int nx, int ny, int nz, bool slabs)
    {
        var model = new StructuralModel();
        var concrete = new Material("concreto", 28e6, 25, 28e6 / 2.4, 0, 2.5);
        var column = new Section("pilar", 0.16, 2.13e-3, 2.13e-3, 3.6e-3, 0.133, 0.133);
        var beam = new Section("viga", 0.10, 2.08e-3, 3.33e-4, 1.0e-3, 0.083, 0.083);
        var load = new LoadCase("vertical e vento", includeSelfWeight: true);
        var node = new Node[nx + 1, ny + 1, nz + 1];
        var member = 0;
        for (var k = 0; k <= nz; k++)
        {
            for (var j = 0; j <= ny; j++)
            {
                for (var i = 0; i <= nx; i++)
                {
                    var n = node[i, j, k] = model.AddNode((k * (ny + 1) + j) * (nx + 1) + i + 1, 6.0 * i, 5.0 * j, 3.2 * k);
                    if (k == 0)
                    {
                        model.AddSupport(Support.Fixed(n));
                        continue;
                    }

                    model.AddMember(new Member(++member, node[i, j, k - 1], n, column, concrete));
                    foreach (var start in new[] { i > 0 ? node[i - 1, j, k] : null, j > 0 ? node[i, j - 1, k] : null })
                    {
                        if (start is not null)
                        {
                            load.Add(new MemberUniformLoad(model.AddMember(new Member(++member, start, n, beam, concrete)), LoadDirection.GlobalZ, -25));
                        }
                    }

                    if (i == 0)
                    {
                        load.Add(new NodalLoad(n, Fx: 8 + k, Fy: 2));
                    }

                    if (slabs && i > 0 && j > 0)
                    {
                        load.Add(new ShellPressure(model.AddShell(new ShellElement(model.Shells.Count + 1, node[i - 1, j - 1, k], node[i, j - 1, k], n, node[i - 1, j, k], 0.12, concrete)), -5));
                    }
                }
            }
        }

        return (model, model.AddLoadCase(load));
    }
}
