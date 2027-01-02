using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>Prumada da lista: os lances de baixo para cima; leva o número do lance mais baixo.</summary>
public sealed record StackItem(IReadOnlyList<int> Members, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Linha da prumada: um lance ou a fundação, com o trecho dela no desenho (<see cref="ColumnStackView"/>).</summary>
/// <param name="Lift">Lance em <see cref="ColumnStackDetail.Lifts"/>; −1 na fundação.</param>
public sealed record StackRow(ColumnStackDetail Stack, int Lift, string Level, string Title, string Shape)
{
    public int Member => Lift < 0 ? 0 : Stack.Lifts[Lift].MemberId;

    public bool IsLift => Lift >= 0;

    public double Height => IsLift ? 150 : 96;

    public (double B, double H, double Cover, int Count, double Diameter, bool Circle, IReadOnlyList<(double Y, double Z)> Positions)? Section { get; init; }

    public ColumnInteraction? Interaction => IsLift ? Stack.Lifts[Lift].Interaction : null;

    /// <summary>Combinação que mais usa a resistência, a que o gráfico mostra.</summary>
    public string? Worst => Interaction?.Points.FirstOrDefault()?.Combination;

    /// <summary>Esforços da pior combinação, na dica do gráfico.</summary>
    public string? WorstText { get; init; }

    public string Bars { get; init; } = "";

    public string Stirrups { get; init; } = "";

    /// <summary>O que manda na As necessária do lance.</summary>
    public string Governs { get; init; } = "";

    /// <summary>Emenda no topo do lance; vazia no último.</summary>
    public string Joint { get; init; } = "";

    /// <summary>Seção, barras ou bitola mudam na emenda.</summary>
    public bool JointChanges { get; init; }

    public string SteelText { get; init; } = "";

    /// <summary>As necessária sobre a adotada, %.</summary>
    public double Steel { get; init; }

    public string ResistanceText { get; init; } = "";

    /// <summary>Resistência usada, %.</summary>
    public double Resistance { get; init; }

    public bool Overloaded { get; init; }

    public bool ShortOfSteel => Steel > 100 + 1e-6;

    public bool HasChart { get; init; }

    /// <summary>Aproveitamento sem o gráfico de interação (fundação, pilar em L, T ou U), em texto ao lado da descrição.</summary>
    public bool HasPlainResistance => !HasChart && ResistanceText.Length > 0;

    public bool Ok { get; init; } = true;

    /// <summary>Verificações que não passam, uma por linha.</summary>
    public string Failures { get; init; } = "";

    public bool HasFailures => Failures.Length > 0;
}

// Vista Prumada da aba Pilares (pedido do João em 28/12): o pilar inteiro, da fundação ao topo, lance sobre lance.
public sealed partial class ConcreteModuleViewModel
{
    [ObservableProperty] private StackItem? _selectedStack;
    [ObservableProperty] private string _stackText = "";
    [ObservableProperty] private bool _stackOk = true;

    public ObservableCollection<StackItem> Stacks { get; } = [];

    /// <summary>Do topo à fundação, na ordem em que aparecem na tela.</summary>
    public ObservableCollection<StackRow> StackRows { get; } = [];

    partial void OnSelectedStackChanged(StackItem? value) => ShowStack();

    private void RefreshStacks(StructuralModel model)
    {
        var keep = SelectedStack?.Members;
        var items = ConcreteMemberDesigner.ConcreteStacks(model)
            .Select(s => new StackItem(s, _l.Format(s.Count == 1 ? "concreteStack.item.one" : "concreteStack.item", s[0], s.Count, Sections(model, s)))).ToList();
        SelectedStack = null;
        Stacks.Clear();
        foreach (var item in items)
            Stacks.Add(item);
        SelectedStack = Stacks.FirstOrDefault(s => keep is not null && s.Members.Intersect(keep).Any()) ?? Stacks.FirstOrDefault();
    }

    /// <summary>Do pilar da vista por lance para a prumada dele.</summary>
    [RelayCommand]
    private void OpenStack()
    {
        if (SelectedMember is { } item && Stacks.FirstOrDefault(s => s.Members.Contains(item.Id)) is { } stack)
            SelectedStack = stack;
        TabIndex = ColumnsTab;
        ColumnTabIndex = StackView;
    }

    /// <summary>Da linha da prumada para a vista por lance, onde se troca a armadura.</summary>
    [RelayCommand]
    private void EditLift(StackRow row) => Show(row.Member);

    private int _stackTicket;

    // Só com a aba à vista: o detalhamento da prumada inteira não entra na conta de quem está noutra aba.
    // Com a janela, detalha fora da tela e mostra ao terminar: um pilar pode levar 10 s (casa Beach Life); um clique novo vence o anterior.
    private void ShowStack()
    {
        if (TabIndex != ColumnsTab || ColumnTabIndex != StackView)
            return;
        var ticket = ++_stackTicket;
        StackRows.Clear();
        (StackText, StackOk) = ("", true);
        if (SelectedStack is not { } item)
        {
            StackText = _l["concreteTabs.columns.none"];
            return;
        }

        var set = _results();
        if (!set.HasResults)
        {
            (StackText, StackOk) = (_l["concreteModule.error.noResults"], false);
            return;
        }

        var model = Model();
        var forces = Forces(model, set);
        var levels = ConcreteLevelEdits.Levels(_document);
        (List<StackRow> Rows, string Text, bool Ok)? built = null;
        void Work() => built = BuildStack(model, set, forces, levels, item);
        void Then()
        {
            if (ticket != _stackTicket || built is not { } b)
                return;
            foreach (var row in b.Rows)
                StackRows.Add(row);
            (StackText, StackOk) = (b.Text, b.Ok);
        }

        if (RunInBackground is null)
        {
            Work();
            Then();
            return;
        }

        StackText = _l["concreteStack.working"];
        RunInBackground(() =>
        {
            try
            {
                Work();
            }
            catch (Exception e)
            {
                built = ([], e.Message, false);
            }
        }, Then);
    }

    private (List<StackRow> Rows, string Text, bool Ok) BuildStack(StructuralModel model, ResultSet set, ResultDesignForces forces,
        IReadOnlyList<ConcreteLevel> levels, StackItem item)
    {
        var stack = ConcreteMemberDesigner.DetailStack(model, item.Members, forces);
        string Level(double z) => levels.FirstOrDefault(l => Math.Abs(l.Elevation - z) < 0.01)?.Name ?? N(z, "+0.00;-0.00;0.00");
        var rows = new List<StackRow>();
        for (var i = stack.Lifts.Count - 1; i >= 0; i--)
            rows.Add(LiftRow(model, forces, stack, i, Level(stack.Lifts[i].Top)));
        var liftsFailing = rows.Count(r => !r.Ok);
        var foundationFails = false;
        if (stack.Foundation is { } f)
        {
            var row = FoundationRow(model, set, stack, f, Level(stack.Lifts[0].Bottom));
            rows.Add(row);
            foundationFails = !row.Ok;
        }

        // Lances e fundação contados à parte: antes a sapata entrava como mais um "lance".
        var failingText = string.Join(" ", new[]
        {
            liftsFailing == 0 ? "" : liftsFailing == 1 ? _l["concreteStack.failing.one"] : _l.Format("concreteStack.failing", liftsFailing),
            foundationFails ? _l["concreteStack.foundation.fails"] : "",
        }.Where(t => t.Length > 0));
        var ok = liftsFailing == 0 && !foundationFails;
        var known = stack.Lifts.Select((l, i) => (Lift: l, Number: i + 1)).Where(x => double.IsFinite(x.Lift.Utilization)).ToList();
        if (known.Count == 0)
            return (rows, failingText, ok); // sem lance detalhado (λ > 200, seção em L): o cabeçalho ainda diz o que não atende
        var (most, least) = (known.MaxBy(x => x.Lift.Utilization), known.MinBy(x => x.Lift.Utilization));
        var summary = known.Count == 1
            ? _l.Format("concreteStack.summary.one", Percent(most.Lift.Utilization))
            : _l.Format("concreteStack.summary", most.Number, Percent(most.Lift.Utilization), least.Number, Percent(least.Lift.Utilization));
        return (rows, failingText.Length > 0 ? failingText + " " + summary : summary, ok);
    }

    // As seções da prumada de baixo para cima, quando mudam ("Ret 50x60 → Ret 30x70"): antes só a do primeiro lance.
    internal static string Sections(StructuralModel model, IReadOnlyList<int> members) =>
        string.Join(" → ", members.Select(id => model.GetMember(id).Section.Name).Aggregate(new List<string>(), (all, n) =>
        {
            if (all.Count == 0 || all[^1] != n)
                all.Add(n);
            return all;
        }));

    private string Size(ConcreteColumnDetail d) => d.Circle ? $"Ø {N(d.Width * 100, "0.#")}" : $"{N(d.Width * 100, "0.#")} × {N(d.Height * 100, "0.#")}";

    private string Set(AdoptedBars b) => $"{b.Count} φ {N(b.Diameter * 1000, "0.#")}";

    private string Failed(IEnumerable<DetailingCheck> checks) => string.Join("\n", checks.Where(c => !c.Ok).Select(c => $"✗ {c.Title} ({c.Item})"));

    /// <summary>
    /// Lance sem detalhe de barras: o motivo da verificação (λ acima de 200, seção sem catálogo...) ou, no pilar em L, T ou U,
    /// o resultado dela; antes a linha dizia só que não havia flexo-compressão (Superleste, pilares 109 a 111, 01/01/2027).
    /// </summary>
    private StackRow UndetailedRow(StructuralModel model, Reacao.Codes.Design.IDesignForces forces, ColumnStackDetail stack, int index, string level, string title, string length)
    {
        var lift = stack.Lifts[index];
        var m = model.GetMember(lift.MemberId);
        var shape = $"{m.Section.Name} · {length} m";
        var r = new ConcreteMemberDesigner().Check(model, forces, [m.Id]).FirstOrDefault();
        if (r is null || r.Status == Reacao.Codes.Design.CheckStatus.NotChecked)
            return new StackRow(stack, index, level, title, shape) { Ok = false, Failures = "✗ " + WhyNotChecked(r) };

        return new StackRow(stack, index, level, title, shape)
        {
            ResistanceText = _l.Format("concreteStack.resistance", Percent(r.Utilization)),
            Resistance = Math.Min(r.Utilization * 100, 100),
            Overloaded = r.Utilization > 1,
            Ok = r.Status == Reacao.Codes.Design.CheckStatus.Ok,
            Failures = string.Join("\n", r.Checks.Where(c => !c.Ok).Select(c => $"✗ {c.Title} ({c.Reference.Item})")),
        };
    }

    /// <summary>O motivo de a verificação não sair (as notas de erro dela), ou o texto genérico quando ela não diz.</summary>
    private string WhyNotChecked(Reacao.Codes.Design.MemberCheckResult? r, string fallback = "concreteModule.error.column") =>
        r?.Notes.Where(n => n.Kind == Reacao.Codes.CriteriaIssueKind.Error).Select(n => n.Message).ToList() is { Count: > 0 } why
            ? string.Join("\n✗ ", why) : _l[fallback];

    private StackRow LiftRow(StructuralModel model, Reacao.Codes.Design.IDesignForces forces, ColumnStackDetail stack, int index, string level)
    {
        var lift = stack.Lifts[index];
        var title = _l.Format("concreteStack.lift", index + 1, lift.MemberId);
        var length = N(lift.Top - lift.Bottom, "0.00");
        if (lift.Detail is not { } d)
            return UndetailedRow(model, forces, stack, index, level, title, length);

        var above = index + 1 < stack.Lifts.Count ? stack.Lifts[index + 1].Detail : null;
        var area = d.Circle ? Math.PI * d.Width * d.Width / 4 : d.Width * d.Height;
        // As que manda: os esforços, a mínima, ou a do lance de cima quando é maior que a daqui (as barras daqui são as esperas de lá).
        var governs = above is { RequiredArea: var up } && double.IsFinite(up) && up > d.RequiredArea + 1e-7 ? _l.Format("concreteStack.governs.above", N(up * 1e4))
            : lift.MinimumSteel >= d.RequiredArea - 1e-7 ? _l["concreteStack.governs.minimum"] : _l["concreteStack.governs.forces"];
        var changes = new List<string>();
        if (above is not null && Size(above) != Size(d))
            changes.Add(_l.Format("concreteStack.joint.section", Size(d), Size(above)));
        if (above is not null && above.Bars != d.Bars)
            changes.Add(_l.Format("concreteStack.joint.bars", Set(d.Bars), Set(above.Bars)));
        var joint = new List<string>();
        if (lift.Joint is { } j)
        {
            joint.Add(_l.Format("concreteStack.joint.lap", N(j.Lap * 100, "0")));
            joint.AddRange(changes);
            if (j.Ending > 0)
                joint.Add(_l.Format("concreteStack.joint.ending", j.Ending));
            if (j.Starters > 0)
                joint.Add(_l.Format("concreteStack.joint.starters", j.Starters, N(j.StarterDiameter * 1000, "0.#")));
            if (changes.Count == 0)
                joint.Add(_l["concreteStack.joint.same"]);
        }

        var failures = Failed(d.Checks);
        if (!d.Check.Ok)
            failures = $"✗ {d.Check.Title} ({d.Check.Reference.Item})" + (failures.Length > 0 ? "\n" + failures : "");
        // A verificação da barra (a da faixa, do Status e do memorial) olha também a passagem entre lances de seções diferentes;
        // sem ela a prumada dizia "atende" no pilar que o memorial reprovava (Superleste, pilar 1, 1,32; 02/01/2027).
        var bar = new ConcreteMemberDesigner().Check(model, forces, [lift.MemberId]).FirstOrDefault();
        var extra = bar?.Checks.Where(c => !c.Ok).Select(c => $"✗ {c.Title} ({c.Reference.Item})").Where(t => !failures.Contains(t, StringComparison.Ordinal)).ToList() ?? [];
        if (extra.Count > 0)
            failures = string.Join("\n", extra.Prepend(failures).Where(t => t.Length > 0));
        return new StackRow(stack, index, level, title, _l.Format("concreteStack.shape", Size(d), model.GetMember(lift.MemberId).Material.Name, length))
        {
            Section = (d.Width, d.Height, d.Cover, d.Bars.Count, d.Bars.Diameter, d.Circle, d.Positions),
            Bars = _l.Format(lift.Edited ? "concreteStack.bars.edited" : "concreteStack.bars.auto", Set(d.Bars), N(d.Bars.Area * 1e4), N(d.Bars.Area / area * 100)),
            Stirrups = _l.Format("concreteStack.stirrups", N(d.Stirrups.Diameter * 1000, "0.#"), N(d.Stirrups.Spacing * 100, "0.#"))
                + (ConcreteMemberDesigner.LapSpacing(lift.Bars) is { } lap ? " " + _l.Format("concreteStack.stirrups.lap", N(lap * 100, "0.#")) : ""),
            Governs = governs,
            Joint = joint.Count == 0 ? "" : _l["concreteStack.joint"] + " " + string.Join(" · ", joint),
            JointChanges = changes.Count > 0,
            SteelText = _l.Format("concreteStack.steel", double.IsFinite(d.RequiredArea) ? N(d.RequiredArea * 1e4) : "—", N(d.Bars.Area * 1e4)),
            Steel = double.IsFinite(d.RequiredArea) ? d.RequiredArea / d.Bars.Area * 100 : 100,
            ResistanceText = _l.Format("concreteStack.resistance", double.IsNaN(lift.Utilization) ? "—" : Percent(lift.Utilization)),
            Resistance = double.IsNaN(lift.Utilization) ? 0 : Math.Min(lift.Utilization * 100, 100),
            Overloaded = lift.Utilization > 1,
            HasChart = true,
            WorstText = lift.Interaction?.Points is [var p, ..] ? _l.Format(p.Minimum ? "concreteCharts.readout.minimum" : "concreteCharts.readout.column",
                p.Combination, N(p.Nd), N(p.My), N(p.Mz), N(p.Utilization * 100, "0.#")) : null,
            Ok = d.Ok && !(lift.Utilization > 1) && bar?.Status != Reacao.Codes.Design.CheckStatus.Fails,
            Failures = failures,
        };
    }

    // A fundação com a verificação dela (solo, punção, armadura): antes a linha só mostrava as esperas e sempre "atendia".
    private StackRow FoundationRow(StructuralModel model, ResultSet set, ColumnStackDetail stack, Foundation f, string level)
    {
        var r = FoundationChecks.One(model, set, f);
        var notChecked = r.Status == Reacao.Codes.Design.CheckStatus.NotChecked;
        // A altura para ancorar as esperas já aparece no 1º lance quando falta; aqui, sempre os dois números.
        var anchor = stack.Lifts[0].Detail?.Checks.FirstOrDefault(c => c.Id == "ANCORAGEM_FUNDACAO");
        return new StackRow(stack, -1, level, _l.Format("concreteStack.foundation", f.Id), _l.Format("concreteStack.foundation.shape",
            _l["concreteStack.foundation." + f.Kind], N(f.A), N(f.B), N(f.H)))
        {
            Bars = anchor is null ? "" : _l.Format("concreteStack.foundation.anchor", N(anchor.Required * 100, "0"), N(anchor.Provided * 100, "0")),
            ResistanceText = notChecked ? "" : _l.Format("concreteStack.resistance", Percent(r.Utilization)),
            Resistance = notChecked ? 0 : Math.Min(r.Utilization * 100, 100),
            Overloaded = r.Utilization > 1,
            Ok = r.Status == Reacao.Codes.Design.CheckStatus.Ok,
            Failures = notChecked ? "✗ " + WhyNotChecked(r, "concreteStack.foundation.notChecked") : string.Join("\n", r.Checks.Where(c => !c.Ok).Select(c => $"✗ {c.Title} ({c.Reference.Item})")),
        };
    }
}
