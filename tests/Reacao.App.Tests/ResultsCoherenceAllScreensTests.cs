using Avalonia.Headless.XUnit;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Reacao.App.ViewModels.Panes;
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
                bad.Add($"laje {n}: em vermelho no memorial ({string.Join("; ", (chapter?.Tables ?? []).Where(t => t.Rows.Where((r, i) => t.Failing.Contains(i) && Norm(r[0]) == n).Any()).Select(t => t.Title + ": " + string.Join(" | ", t.Rows.First(r => Norm(r[0]) == n))))}) e sem \"não atende\" na aba Status ({string.Join("; ", status.Where(r => Norm(r.Member) == n).Select(r => r.Kind + " " + r.Code))})");
            foreach (var n in screenFail.Except(memFail))
                bad.Add($"laje {n}: \"não atende\" na aba Status e sem vermelho no memorial ({string.Join("; ", status.Where(r => Norm(r.Member) == n && r.Kind == fails).Select(r => r.Code))})");

            // 3D: laje pintada de vermelho ⇔ vermelho no memorial.
            var red = (s.Vm.Display.PlateColorOverride ?? new Dictionary<int, uint>()).Where(p => p.Value == MemberChecksViewModel.Bands[^1])
                .Select(p => model.Plates.FirstOrDefault(x => x.Id == p.Key) is { } plate ? Norm(SlabChecks.NameOf(model, plate)) : $"L{p.Key}").ToHashSet();
            foreach (var n in memFail.Except(red))
                bad.Add($"laje {n}: em vermelho no memorial e não no 3D");
            foreach (var n in red.Where(memSeen.Contains).Except(memFail))
                bad.Add($"laje {n}: vermelha no 3D e sem vermelho no memorial");

            // Punção: linha da tabela do memorial ⇔ linha da aba Punção, pelo pilar e pela laje.
            var punch = chapter?.Tables.FirstOrDefault(t => t.Title.StartsWith("Punção", StringComparison.Ordinal));
            var screenPunch = s.Vm.ConcreteChecks!.PunchingRows.ToList();
            foreach (var row in punch?.Rows ?? [])
            {
                compared.Add("punção");
                var mem = row[^1] switch { "NÃO ATENDE" => "não atende", "atende" or "armar punção" => "atende", _ => "não verificada" };
                var on = screenPunch.Where(p => p.Member.ToString(System.Globalization.CultureInfo.InvariantCulture) == row[0] && p.Slab == row[1]).ToList();
                if (on.Count != 1)
                {
                    bad.Add($"punção no pilar {row[0]}, laje {row[1]}: {on.Count} linha(s) na aba Punção ({string.Join(", ", screenPunch.Where(p => p.Member.ToString(System.Globalization.CultureInfo.InvariantCulture) == row[0]).Select(p => p.Slab))})");
                    continue;
                }

                var screen = on[0].Status == s.L["checks.status.Fails"] ? "não atende" : on[0].Combination.Length == 0 ? "não verificada" : "atende";
                if (screen != mem)
                    bad.Add($"punção no pilar {row[0]}, laje {row[1]}: {mem} no memorial e {on[0].Status} na aba Punção");
            }

            if ((punch?.Rows.Count ?? 0) != screenPunch.Count)
                bad.Add($"punção: {punch?.Rows.Count ?? 0} linha(s) no memorial e {screenPunch.Count} na aba Punção");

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

        // Steel deck: linha da aba Lajes ⇔ elemento "Laje N (produto…)" do memorial. A aba fica na faixa do aço ou do concreto.
        var decks = memorial.Elements.Where(e => e.Group == ProjectMemorial.DeckGroup).ToList();
        if (decks.Count > 0)
        {
            var pane = s.Vm.ConcreteChecks is { HasDeck: true } cc ? cc : s.Vm.MemberChecks;
            if (pane is not { HasDeck: true })
            {
                Assert.True(s.Vm.Registry.Run("design.steel"));
                await s.Vm.LastOperation;
                pane = s.Vm.MemberChecks!;
            }

            foreach (var e in decks)
            {
                compared.Add("steel deck");
                var row = pane.DeckRows.FirstOrDefault(r => e.Name.StartsWith($"Laje {r.Slab} (", StringComparison.Ordinal));
                if (row is null)
                    bad.Add($"{e.Name}: no memorial e fora da aba Lajes");
                else if ((row.Status == s.L["checks.status.OkWarning"] ? "atende" : row.Status) is var st && st != Situation(e)
                    && !(e.Status == CheckStatus.NotChecked && st != "atende" && st != "não atende" && st != "atende com pendência"))
                    bad.Add($"{e.Name}: {Situation(e)} no memorial e {row.Status} na aba Lajes");
            }

            if (pane.DeckRows.Count != decks.Count)
                bad.Add($"steel deck: {decks.Count} no memorial e {pane.DeckRows.Count} na aba Lajes");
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

    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 30_000 };

    // Laje lisa 4 × 4 m sobre um pilar 30 × 30 no meio e apoios nos cantos (como o FlatSlab de SlabChecksTests).
    internal static StructuralModel FlatSlab()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(4, 4, 0), new Vector3(0, 4, 0)], 0.16, C30, 0.5) { Name = "L1" });
        var id = 1;
        foreach (var (x, y) in new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0) })
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var top = m.AddNode(10, 2, 2, 0);
        var bottom = m.AddNode(11, 2, 2, -3);
        m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
        const double c = 0.3;
        var section = new Section("Ret 30x30", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4)) { Bounds = new SectionBounds(-c / 2, c / 2, -c / 2, c / 2) };
        m.AddMember(new Member(1, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var g = m.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        g.Add(new PlatePressure(1, -8));
        m.AddCombination("ELU", (g, 1.4));
        m.AddCombination("ELS", (g, 1.0));
        return m;
    }

    // Steel deck de 3 × 2,4 m entre duas vigas (como o Deck de DeckSlabChecksTests: Queiroz e Pimenta, Lajes Mistas, cap. 3).
    internal static StructuralModel DeckModel()
    {
        var m = new StructuralModel();
        var steel = new Material("A572-50", 2e8, 78.5, 7.7e7);
        var beam = new Section("W 310 x 32,7", 4.2e-3, 6.57e-5, 1.94e-6, 8.5e-8) { Bounds = new SectionBounds(-0.05, 0.05, -0.16, 0.16) };
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 0, 2.4, 0);
        var n3 = m.AddNode(3, 3, 0, 0);
        var n4 = m.AddNode(4, 3, 2.4, 0);
        foreach (var n in new[] { n1, n2, n3, n4 })
            m.AddSupport(new Support(n, [true, true, true, n == n1, false, n == n1]));
        m.AddMember(new Member(1, n1, n2, beam, steel));
        m.AddMember(new Member(2, n3, n4, beam, steel));
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(3, 0, 0), new Vector3(3, 2.4, 0), new Vector3(0, 2.4, 0)], 0.15, C30, 0.4)
        {
            Name = "L1",
            System = new SlabSystem(SlabType.SteelDeck)
            {
                Direction = new Vector3(1, 0, 0), Product = "MF-50", Topping = 0.10, Composite = true, StripWidth = 0.40, InertiaPerMeter = 1.1e-4, SelfWeight = 2.1,
            },
        });
        var q = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new PlatePressure(1, -5));
        m.AddCombination("ELU", (q, 1.5));
        return m;
    }

    [AvaloniaFact]
    public async Task Punching_and_steel_deck_agree_with_the_memorial()
    {
        foreach (var (model, what) in new[] { (FlatSlab(), "punção"), (DeckModel(), "steel deck") })
        {
            _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(model));
            _s.Vm.RunAnalysisNow();
            var compared = new List<string>();

            var bad = await Divergences(_s, compared: compared);

            Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
            Assert.Contains(what, compared);
        }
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
