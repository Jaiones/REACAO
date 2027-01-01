using System.Collections.Immutable;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Galpão com ponte rolante e tirantes, calculado como o programa calcula: todas as combinações em paralelo, com a
/// fatoração, a ordem de eliminação e a 1ª iteração do P-Delta aproveitadas de uma para a outra. O OpenSees resolve cada
/// combinação sozinha, do zero. Outro modelo: REACAO_OPENSEES_GALPAO_PONTE com o caminho de um .reacao.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class CraneShedBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Combinacoes_calculadas_em_lote(bool secondOrder)
    {
        var path = Environment.GetEnvironmentVariable("REACAO_OPENSEES_GALPAO_PONTE");
        var document = ModelBridge.FromModel(path is null ? Shed() : ModelFile.FromJson(File.ReadAllText(path)));
        if (!secondOrder && path is null)
        {
            // Na 1ª ordem a conferência é de 1e-9, e o par 365 × 366, quase sem esforço (0,02 kN na "ponte 4"), tem dois equilíbrios:
            // os dois com meia rigidez ou só um trabalhando. Cada motor para num deles (até 2e-3). Os pares são conferidos na 2ª ordem
            // e nos galpões de exemplo.
            document = document with { BracingPairs = [] };
        }

        var set = AnalysisRunner.Run(document, 1, Token, secondOrder: secondOrder);
        var model = set.Model!;
        var solved = set.States.Where(s => s.Kind == ResultKind.Combination).ToDictionary(s => s.Name, s => (AnalysisResult)s.State!);
        Assert.NotEmpty(solved);

        // Combinações espalhadas pela lista; menos no arquivo de fora em 2ª ordem, que leva minutos por combinação.
        var chosen = model.Combinations.Where(c => solved.ContainsKey(c.Name)).ToArray();
        var count = Math.Min(path is not null && secondOrder ? 3 : 12, chosen.Length);
        var step = Math.Max(1, (double)chosen.Length / count);
        var analyses = Enumerable.Range(0, count).Select(i => (EngineAnalysis)new StaticAnalysis(LoadCase.FromCombination(chosen[(int)(i * step)]), secondOrder)).ToArray();
        Output.WriteLine($"{solved.Count} de {model.Combinations.Count} combinações resolvidas; {model.Members.Count()} barras; comparadas {analyses.Length}");
        var opensees = await OpenSeesBridge.RunAsync(model, analyses, OpenSeesAvailability.Require(), cancellationToken: Token);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        var program = new EngineResults(new EngineInfo("Reação", "lote"), analyses.Cast<StaticAnalysis>().Select(a =>
        {
            var r = solved[a.LoadCase.Name];
            return new EngineStaticResult(a.Name, r.Displacements.ToDictionary(d => d.NodeId), r.Reactions.ToDictionary(x => x.NodeId), r.EndForces.ToDictionary(e => e.MemberId));
        }).ToArray(), [], [], []);
        if (secondOrder)
        {
            // Uma combinação sozinha, sem nada aproveitado das outras: o lote não muda o resultado.
            var last = ((StaticAnalysis)analyses[^1]).LoadCase;
            var alone = PDeltaAnalysis.Run(model, last);
            var scale = alone.Displacements.Max(d => Math.Abs(d.Ux));
            Assert.All(alone.Displacements, d => Assert.Equal(d.Ux, solved[last.Name].Displacement(d.NodeId).Ux, 1e-6 * scale));
        }

        // 2ª ordem: o P-δ do Reação e o do OpenSees são formulações diferentes (medido: até 4·10⁻³, nos deslocamentos).
        var report = EngineComparer.Compare(program, opensees.Results, new ComparisonOptions { RelativeTolerance = secondOrder ? 5e-3 : 1e-9 }, model: model, analyses: analyses);
        foreach (var g in report.Summaries.GroupBy(s => s.Quantity))
        {
            var worst = g.MaxBy(s => s.MaxRelativeDifference)!;
            Output.WriteLine($"{EngineComparer.QuantityName(g.Key)}: maior dif. relativa {worst.MaxRelativeDifference:E2} (escala {worst.Scale:E2}, {worst.Analysis}, {worst.Worst?.Location})");
        }

        foreach (var d in report.Diagnostics.Where(d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed))
        {
            Output.WriteLine(d.Message);
        }

        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);

        // Tirante em 2ª ordem: no OpenSees são treliças articuladas no meio, sem momento ali; o Reação mostra o do peso próprio da barra.
        var ties = model.Members.Where(m => m.Behavior == MemberBehavior.Truss).Select(m => m.Id).ToHashSet();
        var wrong = report.Items.Where(i => !i.WithinTolerance && !(secondOrder && i.Quantity == ComparedQuantity.DiagramMoment && ties.Contains(i.Entity!.Value.Number))).ToList();
        Assert.True(!report.IsEmpty && wrong.Count == 0, string.Join(" | ", wrong.Take(5).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G9} × {i.Other:G9}")));
    }

    /// <summary>
    /// Sismo (espectro de resposta em X e em Y, CQC) e grandes deslocamentos do mesmo galpão, preparado como o programa
    /// prepara, com massa concentrada e as pontas das barras contínuas: a ponte não exporta liberação com massa nem com
    /// carga de barra em grandes deslocamentos. O arquivo de fora usa o caso sísmico, os modos e a massa gravados nele; sem caso sísmico, um espectro de teste.
    /// </summary>
    [Theory]
    [InlineData("sismo")]
    [InlineData("grandes deslocamentos")]
    public async Task Sismo_e_grandes_deslocamentos(string kind)
    {
        var path = Environment.GetEnvironmentVariable("REACAO_OPENSEES_GALPAO_PONTE");
        var document = ModelBridge.FromModel(path is null ? Shed() : ModelFile.FromJson(File.ReadAllText(path)));
        document = document with
        {
            BracingPairs = [],
            Members = document.Members.ToImmutableSortedDictionary(m => m.Key, m => m.Value.With(connectionAtStart: EndConnection.Rigid, connectionAtEnd: EndConnection.Rigid)),
        };
        var model = AnalysisRunner.RunModal(document, 1, Token).Model!;
        var s = model.Analysis.Modal;
        var options = new ModalOptions
        {
            Mass = MassFormulation.Lumped,
            MaterialMass = s.MaterialMass,
            NodalMasses = s.MassFromLoads.Count == 0 ? [] : MassSource.FromLoads(model, s.MassFromLoads.Select(t => (t.Case, t.Factor)), s.Gravity),
        };
        var spectrum = model.SeismicCases.FirstOrDefault()?.Spectrum is { } design
            ? new ResponseSpectrum(Enumerable.Range(0, 401).Select(i => 0.02 * i).ToArray(), Enumerable.Range(0, 401).Select(i => design.Acceleration(0.02 * i)).ToArray())
            : SpectrumBridgeTests.Spectrum;
        var analyses = kind == "sismo"
            ? new EngineAnalysis[] { new SpectrumRequest(s.Modes, spectrum, GroundDirection.X, Options: options), new SpectrumRequest(s.Modes, spectrum, GroundDirection.Y, Options: options) }
            : [new LargeDisplacementRequest(LoadCase.FromCombination(model.Combinations[0]))];
        Output.WriteLine($"{model.Nodes.Count()} nós, {model.Members.Count()} barras, {model.Shells.Count()} cascas, {s.Modes} modos");
        // Grandes deslocamentos: só as rotações passam de 1,3·10⁻⁶ (medido: 4·10⁻⁴; deslocamentos, reações e esforços até 1,2·10⁻⁶).
        await AssertAgreesAsync(model, analyses, tolerance: kind == "sismo" ? 1e-6 : 1e-3);
    }

    /// <summary>Galpão de 20 × 24 m, pé-direito de 8 m, com viga de rolamento a 6 m e ponte de 100 kN em cinco posições (valores de teste).</summary>
    private static StructuralModel Shed()
    {
        Section S(string name) => ProfileCatalogs.FindAll(name).First(p => p.Designation == name).ToCoreSection();
        var annexes = Nbr6120.Edition2019.Rules.Annexes;
        var crane = new GeneratorEdits.ShedCrane(6.0, S("W 360 x 44,6"), new CraneWheels([0.0, 2.5], 55, 20, annexes.CraneVerticalImpact(CraneOperation.PendantOrRemote),
            annexes.CraneTransverseForce(CraneOperation.PendantOrRemote, 100, 15).Force, annexes.CraneLongitudinalForce(2 * 55)), Offset: 0.5, Step: 6.0);
        var girt = S("Ue 150 x 60 x 20 x 2,00");
        var rod = S("Redondo 12,70");
        var model = ModelBridge.ToModel(GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6, 6], 8, 9, 5, S("W 460 x 60,0"), S("W 410 x 46,1"), girt, rod,
            SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Fixed, sagRods: 1, sagRod: rod, girtSpaces: 4, girt: girt, gableEnds: true, gablePost: S("W 200 x 15,0"),
            simplySupportedPurlins: true, steelSheeting: true, crane: crane).Apply(ModelDocument.Empty()));
        var positions = model.LoadCases.Where(c => c.PsiClass == Nbr8681.CraneRunwayPsi).ToList();
        LoadCase Case(string name, bool weight, Func<Member, (LoadDirection, double)?> load)
        {
            var c = new LoadCase(name, weight);
            foreach (var m in model.Members)
            {
                if (load(m) is { } q)
                {
                    c.Add(new MemberUniformLoad(m, q.Item1, q.Item2));
                }
            }

            return model.AddLoadCase(c);
        }

        bool Roof(Member m) => m.Design?.Role == MemberRole.Purlin && m.Start.Z >= 8 - 1e-6 && m.End.Z >= 8 - 1e-6;
        var weight = Case("permanente", true, m => Roof(m) ? (LoadDirection.GlobalZ, -0.2) : null);
        var wind = Case("vento", false, m => Roof(m) ? (LoadDirection.GlobalZ, 0.9) : m.Design?.Role == MemberRole.Column && m.Start.X < 1e-6 && m.End.X < 1e-6 ? (LoadDirection.GlobalX, 3.0) : null);
        foreach (var (p, i) in positions.Select((p, i) => (p, i)))
        {
            model.AddCombination(new LoadCombination($"ponte {i + 1}", [(weight, 1.25), (p, 1.5), (wind, 0.84)]));
        }

        model.AddCombination(new LoadCombination("vento", [(weight, 1.0), (wind, 1.4)]));
        return model;
    }
}
