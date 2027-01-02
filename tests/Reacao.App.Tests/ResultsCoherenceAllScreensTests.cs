using Avalonia.Headless.XUnit;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do coordenador (02/01/2027), depois do pilar 1 do Superleste sair "ok" na prumada e reprovado no memorial: a situação
// de cada peça tem de ser a mesma em todas as telas. ResultsCoherenceTests compara faixa, resumo, 3D, pendências e memorial;
// aqui entram as lajes, as fundações, as ligações, a prumada e o assistente.
public sealed class ResultsCoherenceAllScreensTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Situation(ApostilaElement e) => e.Status switch
    {
        CheckStatus.Fails => "não atende",
        CheckStatus.NotChecked => "não verificada",
        _ => e.Pending ? "atende com pendência" : "atende",
    };

    private static string Norm(string name) => name.Trim();

    /// <summary>Divergências entre o memorial e as telas que ResultsCoherenceTests não cobre; o modelo já aberto na tela.</summary>
    internal static async Task<List<string>> Divergences(Shell s, bool stacks = true, List<string>? compared = null)
    {
        var bad = new List<string>();
        compared ??= [];
        if (s.Vm.LastResults?.Model is null)
            s.Vm.RunAnalysisNow();
        var set = s.Vm.LastResults!;
        var model = ModelBridge.ToModel(s.Vm.Session.Document);
        var memorial = ProjectMemorial.Build(model, set, ApostilaLevel.Technical);
        var fails = s.L["concrete.status.kind.Fails"];
        var error = s.L["concrete.status.kind.Error"];

        // Aba Status do concreto: lajes e fundações (a faixa do concreto só abre com barra de concreto).
        var concrete = memorial.Elements.Any(e => e.Group == ProjectMemorial.ConcreteGroup);
        if (concrete)
        {
            Assert.True(s.Vm.Registry.Run("design.concrete"));
            await s.Vm.LastOperation;
            var status = s.Vm.ConcreteChecks!.StatusRows.ToList();

            // Lajes: nome em vermelho numa tabela do capítulo "Lajes e punção" ⇔ linha "não atende" na aba Status.
            var chapter = memorial.Chapters.FirstOrDefault(c => c.Title == "Lajes e punção");
            var memFail = new HashSet<string>();
            var memSeen = new HashSet<string>();
            foreach (var t in chapter?.Tables ?? [])
            {
                if (t.Header.Count == 0 || t.Header[0] != "Laje")
                    continue;
                for (var i = 0; i < t.Rows.Count; i++)
                {
                    memSeen.Add(Norm(t.Rows[i][0]));
                    if (t.Failing.Contains(i))
                        memFail.Add(Norm(t.Rows[i][0]));
                }
            }

            var screenFail = status.Where(r => r.Row is null && r.Kind == fails && !r.Member.StartsWith('F') && memSeen.Contains(Norm(r.Member)))
                .Select(r => Norm(r.Member)).ToHashSet();
            compared.Add($"lajes: {memSeen.Count} nomes, {memFail.Count} em vermelho no memorial, {screenFail.Count} na aba Status");
            foreach (var n in memFail.Except(screenFail))
                bad.Add($"laje {n}: em vermelho no memorial e sem \"não atende\" na aba Status");
            foreach (var n in screenFail.Except(memFail))
                bad.Add($"laje {n}: \"não atende\" na aba Status e sem vermelho no memorial ({string.Join("; ", status.Where(r => Norm(r.Member) == n && r.Kind == fails).Select(r => r.Code))})");

            // Fundações: a situação do elemento do memorial ⇔ linhas F<id> da aba Status.
            foreach (var e in memorial.Elements.Where(e => e.Group == ProjectMemorial.FoundationGroup && e.Name.StartsWith("Fundação ", StringComparison.Ordinal)))
            {
                compared.Add("fundação");
                var id = "F" + e.Name.Split(' ')[1];
                var rows = status.Where(r => r.Member == id).ToList();
                var screen = rows.Any(r => r.Kind == error) ? "não verificada" : rows.Any(r => r.Kind == fails) ? "não atende" : "atende";
                var mem = e.Status switch { CheckStatus.Fails => "não atende", CheckStatus.NotChecked => "não verificada", _ => "atende" };
                if (screen != mem)
                    bad.Add($"fundação {id}: {mem} no memorial e {screen} na aba Status ({string.Join("; ", rows.Select(r => r.Code))})");
            }
        }

        // Janela de Fundações: cada fundação gravada aberta nela (que a verifica com as reações do cálculo) ⇔ o memorial.
        var found = memorial.Elements.Where(e => e.Group == ProjectMemorial.FoundationGroup && e.Name.StartsWith("Fundação ", StringComparison.Ordinal))
            .ToDictionary(e => int.Parse(e.Name.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture));
        if (found.Count > 0)
        {
            s.Vm.OpenFoundations();
            var w = s.Vm.Foundations!;
            foreach (var saved in w.Saved.ToList())
            {
                if (!found.TryGetValue(saved.Value.Id, out var e) || e.Status == CheckStatus.NotChecked)
                    continue;
                w.SelectedSaved = null;
                w.SelectedSaved = saved;
                compared.Add("janela de fundações");
                var failing = w.Checks.Where(c => !c.Ok).Select(c => $"{c.Item} {c.Utilization}").ToList();
                if (failing.Count > 0 != (e.Status == CheckStatus.Fails))
                    bad.Add($"fundação {saved.Value.Id}: {Situation(e)} no memorial ({e.Governing?.Title} {e.Governing?.Utilization:0.00}) e "
                        + (failing.Count > 0 ? $"não atende na janela de Fundações ({string.Join("; ", failing)})" : $"atende na janela de Fundações ({w.Checks.Count} verificações{(w.Error.Length > 0 ? ", erro: " + w.Error : "")})"));
            }
        }

        // Ligações: a linha da aba Ligações (sem agrupar) ⇔ o elemento "Ligação N" do memorial.
        if (model.Connections.Count > 0)
        {
            Assert.True(s.Vm.Registry.Run("design.connections"));
            await s.Vm.LastOperation;
            var pane = s.Vm.ConnectionChecks!;
            for (var i = 0; i < 600 && (pane.IsBusy || pane.Rows.Count == 0) && pane.Message == s.L["checks.running"]; i++)
                await Task.Delay(100);
            pane.Grouped = false;
            var lines = pane.Rows.ToDictionary(r => r.Id);
            foreach (var e in memorial.Elements.Where(e => e.Group == ProjectMemorial.ConnectionGroup && e.Name.StartsWith("Ligação ", StringComparison.Ordinal)))
            {
                var id = int.Parse(e.Name.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
                if (!lines.TryGetValue(id, out var line))
                {
                    bad.Add($"ligação {id}: no memorial e fora da aba Ligações");
                    continue;
                }

                compared.Add("ligação");
                var screen = line.Status == s.L["checks.status.OkWarning"] ? "atende" : line.Status;
                if (screen != Situation(e))
                    bad.Add($"ligação {id}: {Situation(e)} no memorial ({e.Governing?.Utilization:0.000}) e {line.Status} na aba Ligações ({line.Utilization:0.000})");
            }
        }

        // Prumada: lance reprovado ⇔ barra reprovada no memorial.
        var columns = memorial.Elements.Where(e => e.Group == ProjectMemorial.ConcreteGroup && e.Member is { } m
            && model.Members.First(x => x.Id == m).Design?.Role == MemberRole.Column).ToDictionary(e => e.Member!.Value);
        if (stacks && columns.Count > 0)
        {
            s.Vm.OpenConcreteElement(columns.Keys.First());
            var c = s.Vm.ConcreteModule!;
            c.OpenStackCommand.Execute(null);
            foreach (var stack in c.Stacks.ToList())
            {
                c.SelectedStack = stack;
                for (var i = 0; i < 600 && c.StackRows.Count == 0 && c.StackText.Length == 0; i++)
                    await Task.Delay(100);
                foreach (var row in c.StackRows.Where(r => r.IsLift))
                {
                    if (!columns.TryGetValue(row.Member, out var e) || e.Status == CheckStatus.NotChecked)
                        continue;
                    compared.Add("lance");
                    if (row.Ok != (e.Status != CheckStatus.Fails))
                        bad.Add($"pilar {row.Member}: {(row.Ok ? "ok" : "reprovado")} na prumada e {Situation(e)} no memorial ({e.Governing?.Title} {e.Governing?.Utilization:0.00}; prumada: {row.Failures.Replace('\n', ' ')} {row.SteelText} {row.ResistanceText})");
                }
            }
        }

        // Assistente: a mesma situação barra a barra e a mesma contagem.
        var report = AssistantReports.Checks(s.Vm.Session.Document, "tela", limite: int.MaxValue);
        var bars = memorial.Elements.Where(e => e.Member is not null && e.Group is ProjectMemorial.SteelGroup or ProjectMemorial.ConcreteGroup or ProjectMemorial.TimberGroup)
            .ToDictionary(e => e.Member!.Value);
        foreach (var r in report.Barras)
        {
            compared.Add("assistente");
            if (!bars.TryGetValue(r.No, out var e))
                bad.Add($"barra {r.No}: no assistente ({r.Situacao}) e fora do memorial");
            else if (r.Situacao != Situation(e))
                bad.Add($"barra {r.No}: {r.Situacao} no assistente ({r.Aproveitamento:0.000}) e {Situation(e)} no memorial ({e.Governing?.Utilization:0.000})");
        }

        foreach (var m in bars.Keys.Except(report.Barras.Select(r => r.No)))
            bad.Add($"barra {m}: no memorial e fora do assistente");
        return bad;
    }

    /// <summary>
    /// Pilar de concreto com o lance de cima mais largo, que reprova na barra pela passagem do lance (o caso do pilar 1 do
    /// Superleste): prumada, aba Status, assistente e memorial dizem o mesmo.
    /// </summary>
    [AvaloniaFact]
    public async Task Failing_column_is_failing_in_the_stack_the_assistant_and_the_memorial()
    {
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(ConcreteStackBarCheckTests.Model()));
        var compared = new List<string>();

        var bad = await Divergences(_s, compared: compared);

        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
        Assert.Contains("lance", compared);
        Assert.Contains("assistente", compared);
    }

    [AvaloniaTheory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public async Task Slabs_foundations_connections_stack_and_assistant_agree_with_memorial(string example)
    {
        _s.Vm.Session.OpenJson(Reacao.App.Examples.Read(example));

        var bad = await Divergences(_s);

        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Take(30)));
    }
}
