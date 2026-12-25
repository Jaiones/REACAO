using System.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Tempo e memória das combinações e da envoltória num prédio grande (pedido do João, 22/12: eficiência): 16 × 16
/// pilares e 8 pavimentos, 5 888 barras, peso, sobrecarga e vento em 8 direções, 17 combinações, linear e P-Delta.
/// </summary>
public sealed class LargeCombinationTimingTests(ITestOutputHelper output)
{
    internal static StructuralModel Building(int n = 16, int floors = 8)
    {
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        var column = new Section("pilar", 0.012, 3e-4, 1e-4, 1e-6);
        var beam = new Section("viga", 0.008, 2e-4, 2e-5, 5e-7);
        var m = new StructuralModel();
        int Id(int i, int j, int k) => 1 + i + n * (j + n * k);
        for (var k = 0; k <= floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                    m.AddNode(Id(i, j, k), 6.0 * i, 6.0 * j, 3.0 * k);
        var id = 1;
        for (var k = 0; k < floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                {
                    m.AddMember(new Member(id++, m.GetNode(Id(i, j, k)), m.GetNode(Id(i, j, k + 1)), column, steel));
                    if (i + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i + 1, j, k + 1)), beam, steel));
                    if (j + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i, j + 1, k + 1)), beam, steel));
                }

        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
                m.AddSupport(Support.Fixed(m.GetNode(Id(i, j, 0))));

        var upper = m.Nodes.Where(x => x.Z > 0).ToList();
        var g = m.AddLoadCase(new LoadCase("G"));
        var q = m.AddLoadCase(new LoadCase("Q"));
        foreach (var node in upper)
        {
            g.Add(new NodalLoad(node, Fz: -60));
            q.Add(new NodalLoad(node, Fz: -20));
        }

        var winds = new List<LoadCase>();
        for (var d = 0; d < 8; d++)
        {
            var angle = d * Math.PI / 4;
            var w = m.AddLoadCase(new LoadCase($"V{d * 45}"));
            foreach (var node in upper)
                w.Add(new NodalLoad(node, Fx: 0.8 * Math.Cos(angle), Fy: 0.8 * Math.Sin(angle)));
            winds.Add(w);
        }

        m.AddCombination(new LoadCombination("ELU G+Q", [(g, 1.4), (q, 1.4)]));
        foreach (var w in winds)
        {
            m.AddCombination(new LoadCombination($"ELU {w.Name} principal", [(g, 1.4), (q, 0.98), (w, 1.4)]));
            m.AddCombination(new LoadCombination($"ELU Q principal {w.Name}", [(g, 1.4), (q, 1.4), (w, 0.84)]));
        }

        return m;
    }

    /// <remarks>
    /// Medição, rodada à mão (dotnet test --filter LargeCombinationTiming -- xUnit.Explicit=on). Em 22/12, em Debug
    /// com 4 núcleos: linear 3,6 s; P-Delta 77 s antes e 35 s depois de reaproveitar as fatorações (19 s sem a confirmação direta da última iteração).
    /// Em 25/12, em Release com 4 núcleos e o coletor de servidor do aplicativo (com as barras em 2 trechos na 2ª ordem):
    /// linear 2,6 s; P-Delta 10,5 s antes e 9,5 s depois da geométrica global guardada por barra e dos gradientes conjugados.
    /// </remarks>
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public void Combinacoes_de_predio_grande(bool secondOrder)
    {
        var model = Building();
        var document = ModelBridge.FromModel(model);
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(true);
        var clock = Stopwatch.StartNew();
        var results = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken, secondOrder: secondOrder);
        var run = clock.Elapsed;
        Assert.False(results.HasErrors, string.Join(" | ", results.Messages.Select(x => x.Text)));
        clock.Restart();
        var state = results.States.Single(s => s.Kind == ResultKind.Envelope);
        var envelope = state.Envelope!;
        var peak = 0.0;
        foreach (var member in model.Members)
            for (var x = 0; x <= 10; x++)
            {
                // Em 2ª ordem as barras são divididas no cálculo: a tela lê pelos trechos (Locate).
                var (piece, at) = state.Locate(member.Id, member.Length * x / 10);
                (Reacao.Solver.InternalForces max, Reacao.Solver.InternalForces min) = envelope.InternalForcesAt(piece, at);
                peak = Math.Max(peak, Math.Max(Math.Abs(max.Mz), Math.Abs(min.Mz)));
            }

        var drawing = clock.Elapsed;
        output.WriteLine($"P-Delta {secondOrder}: {model.Members.Count} barras, {model.LoadCases.Count} casos, {model.Combinations.Count} combinações; " +
            $"cálculo {run.TotalSeconds:0.00} s; envoltória de todas as barras em 11 pontos {drawing.TotalSeconds:0.00} s; alocado {(GC.GetTotalAllocatedBytes(true) - before) / 1e9:0.00} GB; pico {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:0.00} GB");
    }
}
