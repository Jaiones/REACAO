using Reacao.App.ViewModels.Panes;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do coordenador (25/12): a faixa de verificação, o resumo, as cores do 3D, o painel de pendências e o memorial têm de
// dizer a mesma coisa do mesmo modelo, inclusive do que não foi verificado. Na leitura dos memoriais dos modelos de teste a
// conclusão dizia "todos atendem" com laje em vermelho num capítulo.
public sealed class ResultsCoherenceTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private enum Kind { Ok, Pending, Fails, NotChecked }

    private static Kind Of(MemberCheckResult r) => r.Status switch
    {
        CheckStatus.Fails => Kind.Fails,
        CheckStatus.NotChecked => Kind.NotChecked,
        _ => r.Pending().Count > 0 ? Kind.Pending : Kind.Ok,
    };

    private static Kind Of(ApostilaElement e) => e.Status switch
    {
        CheckStatus.Fails => Kind.Fails,
        CheckStatus.NotChecked => Kind.NotChecked,
        _ => e.Pending ? Kind.Pending : Kind.Ok,
    };

    private static uint ColorOf(Kind k) => k switch
    {
        Kind.Fails => MemberChecksViewModel.Bands[1],
        Kind.NotChecked => MemberChecksViewModel.Unchecked,
        Kind.Pending => MemberChecksViewModel.Pending,
        _ => MemberChecksViewModel.Bands[0],
    };

    /// <summary>Calcula o modelo aberto pela tela e devolve cada divergência entre os cinco lugares (vazia: todos concordam).</summary>
    internal static async Task<List<string>> Divergences(Shell s)
    {
        var bad = new List<string>();
        s.Vm.RunAnalysisNow();
        var set = s.Vm.LastResults!;
        var model = ModelBridge.ToModel(s.Vm.Session.Document);
        var memorial = ProjectMemorial.Build(model, set, ApostilaLevel.Technical);
        await s.Vm.OpenProjectSummaryAsync();
        var summary = s.Vm.ProjectSummary!;

        foreach (var (command, group) in new[] { ("design.steel", ProjectMemorial.SteelGroup), ("design.concrete", ProjectMemorial.ConcreteGroup) })
        {
            var expected = memorial.Elements.Where(e => e.Group == group && e.Member is not null).ToDictionary(e => e.Member!.Value, Of);
            if (expected.Count == 0)
                continue;
            Assert.True(s.Vm.Registry.Run(command));
            await s.Vm.LastOperation;
            var pane = command == "design.steel" ? s.Vm.MemberChecks! : s.Vm.ConcreteChecks!;
            var screen = pane.Rows.ToDictionary(r => r.Member, r => r);
            var colors = s.Vm.Display.MemberColorOverride ?? new Dictionary<int, uint>();
            foreach (var (member, kind) in expected)
            {
                if (!screen.TryGetValue(member, out var row))
                {
                    bad.Add($"{group}: barra {member} no memorial ({kind}) e fora da faixa de verificação");
                    continue;
                }

                if (Of(row.Result) != kind)
                    bad.Add($"{group}: barra {member} é {Of(row.Result)} na faixa e {kind} no memorial");
                if (row.Status != pane.StatusOf(row.Result))
                    bad.Add($"{group}: barra {member} com texto \"{row.Status}\" na faixa");
                if (!colors.TryGetValue(member, out var color) || color != ColorOf(kind))
                    bad.Add($"{group}: barra {member} com cor {color:X8} no 3D para {kind}");
                var listed = summary.Items.Any(i => i.Group == group && i.Member == member);
                if (listed != (kind != Kind.Ok))
                    bad.Add($"{group}: barra {member} ({kind}) {(listed ? "listada" : "fora")} no resumo");
            }

            foreach (var extra in screen.Keys.Except(expected.Keys))
                bad.Add($"{group}: barra {extra} na faixa e fora do memorial");

            var pending = expected.Values.Count(k => k == Kind.Pending);
            var notChecked = expected.Values.Count(k => k == Kind.NotChecked);
            if (pending > 0 != pane.Pendencies.Contains(s.L.Format("pend.pendingWhich", pending, "", "").Split(" (")[0], StringComparison.Ordinal))
                bad.Add($"{group}: painel de pendências não diz {pending} com pendência: \"{pane.Pendencies}\"");
            if (notChecked > 0 != pane.Pendencies.Contains(s.L.Format("pend.notChecked", notChecked), StringComparison.Ordinal))
                bad.Add($"{group}: painel de pendências não diz {notChecked} não verificada(s): \"{pane.Pendencies}\"");
            if (summary.Groups.SingleOrDefault(g => g.Group == group) is not { } counts
                || (counts.Ok, counts.Pending, counts.Fails, counts.NotChecked) != (expected.Values.Count(k => k == Kind.Ok), pending,
                    expected.Values.Count(k => k == Kind.Fails), notChecked))
                bad.Add($"{group}: contagem do resumo diferente do memorial");
        }

        // O que fica fora da verificação: cada linha do painel de pendências tem de estar no resumo e no memorial, com o mesmo texto.
        var panel = s.Vm.MemberChecks?.Pendencies ?? s.Vm.ConcreteChecks?.Pendencies ?? "";
        foreach (var line in DesignCoverage.Outside(model, slabsChecked: true).Select(ProjectMemorial.WithoutTools))
        {
            if (!panel.Contains(line, StringComparison.Ordinal))
                bad.Add($"pendência fora do painel: {line}");
            if (!summary.Pendencies.Contains(line))
                bad.Add($"pendência fora do resumo: {line}");
            if (!memorial.Outside.Contains(line))
                bad.Add($"pendência fora do memorial: {line}");
        }

        if (panel.Contains("reacao_", StringComparison.Ordinal))
            bad.Add($"painel de pendências com nome de ferramenta da IA: {panel}");

        // A conclusão do memorial e a do resumo da tela são a mesma frase.
        var conclusion = memorial.Opening.SelectMany(c => c.Paragraphs).LastOrDefault(p => p.StartsWith("Conclusão:", StringComparison.Ordinal));
        if (conclusion is null)
            bad.Add("memorial sem conclusão");
        else if (summary.Conclusion != conclusion)
            bad.Add($"conclusão do resumo \"{summary.Conclusion}\" diferente da do memorial \"{conclusion}\"");
        var fails = memorial.Elements.Any(e => e.Status == CheckStatus.Fails)
            || memorial.Chapters.Any(c => c.Tables.Any(t => t.Failing.Count > 0));
        if (conclusion is not null && fails && conclusion.Contains("atendem.", StringComparison.Ordinal))
            bad.Add($"conclusão diz que atende com item em vermelho: {conclusion}");
        return bad;
    }

    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public async Task Check_band_summary_3d_pendencies_and_memorial_agree(string example)
    {
        _s.Vm.Session.OpenJson(Reacao.App.Examples.Read(example));

        var bad = await Divergences(_s);

        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Take(30)));
    }
}
