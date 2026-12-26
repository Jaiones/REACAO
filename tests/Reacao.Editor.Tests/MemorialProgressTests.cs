using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Pedido do Motor (25/12), antes de subir o limite de 2.000 combinações: a verificação do galpão com ponte leva minutos, então
// o memorial dá andamento e para no Cancelar; e quando as combinações não cabem na memória (MEMORIA_INSUFICIENTE) o memorial
// diz que nada foi verificado, como no limite de combinações.
public sealed class MemorialProgressTests
{
    private static readonly Material Steel = new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };

    // Três barras em balanço de 3 m com 1 kN/m e uma combinação última.
    private static (StructuralModel Model, ResultSet Set) Cantilevers()
    {
        var m = new StructuralModel();
        var s = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7);
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        for (var i = 0; i < 3; i++)
        {
            var a = m.AddNode(2 * i + 1, 0, 2 * i, 0);
            var b = m.AddNode(2 * i + 2, 3, 2 * i, 0);
            m.AddSupport(Support.Fixed(a));
            g.Add(new MemberUniformLoad(m.AddMember(new Member(i + 1, a, b, s, Steel)), LoadDirection.GlobalZ, -1));
        }

        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU 1", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    private sealed class Collect : IProgress<AnalysisProgress>
    {
        public List<AnalysisProgress> Seen { get; } = [];

        public void Report(AnalysisProgress value) => Seen.Add(value);
    }

    [Fact]
    public void Progress_counts_each_member_and_each_later_step_and_ends_at_the_total()
    {
        var (m, set) = Cantilevers();
        var progress = new Collect();

        var doc = ProjectMemorial.BuildWithProgress(m, set, ApostilaLevel.Technical, null, progress, TestContext.Current.CancellationToken);

        Assert.Equal(3, doc.Elements.Count(e => e.Group == ProjectMemorial.SteelGroup));
        Assert.Equal(3 + 6, progress.Seen[^1].Total); // 3 barras + ligações, fundações, lajes, figuras, estabilidade, quantitativos
        Assert.Equal(progress.Seen[^1].Total, progress.Seen[^1].Done);
        Assert.Equal(ProjectMemorial.SteelGroup, progress.Seen[0].Current);
        Assert.True(progress.Seen.Select(p => p.Done).SequenceEqual(progress.Seen.Select(p => p.Done).Order()));
    }

    [Fact]
    public void Cancel_stops_the_memorial()
    {
        var (m, set) = Cantilevers();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ProjectMemorial.BuildWithProgress(m, set, ApostilaLevel.Technical, null, null, cancel.Token));
    }

    [Fact]
    public void Memory_short_says_nothing_was_checked_and_why()
    {
        var (m, _) = Cantilevers();
        var text = "As 12096 combinações precisam de cerca de 9,9 GB e há 1,0 GB livres. Nada foi calculado.";
        var set = new ResultSet(1, ModelBridge.ToModel(ModelBridge.FromModel(m)), [], [new ResultMessage(MessageSeverity.Error, "MEMORIA_INSUFICIENTE", text, [])]);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        Assert.Equal("Nada foi verificado: " + text, doc.Outside[0]);
        Assert.DoesNotContain(doc.Outside, l => l.StartsWith("Cálculo:", StringComparison.Ordinal) && l.Contains(text, StringComparison.Ordinal));
        Assert.Equal("Conclusão: Nada foi verificado: " + text + " Os itens das pendências do projeto, no capítulo seguinte, precisam ser resolvidos ou justificados antes da assinatura.",
            doc.Opening[0].Paragraphs[^1]);
    }
}
