using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Abas do documento de tabelas.</summary>
public enum TableTab
{
    Nodes,
    Members,
    Loads,
    Cases,
    Combinations,
}

/// <summary>Base das linhas: aplicam a edição pela tabela (<see cref="Commit"/>) e mostram erro se o texto não serve.</summary>
public abstract class TableRow
{
    protected TableRow(TablesViewModel owner) => Owner = owner;

    protected TablesViewModel Owner { get; }

    protected void Commit(EditCommand edit) => Owner.Run(edit);
}

public sealed class NodeRow(TablesViewModel owner, Node n, string support) : TableRow(owner)
{
    public int Id { get; } = n.Id;

    public double X
    {
        get => n.X;
        set => Commit(PropertyEdits.SetNodes([Id], value, null, null));
    }

    public double Y
    {
        get => n.Y;
        set => Commit(PropertyEdits.SetNodes([Id], null, value, null));
    }

    public double Z
    {
        get => n.Z;
        set => Commit(PropertyEdits.SetNodes([Id], null, null, value));
    }

    public string Support { get; } = support;
}

public sealed class MemberRow(TablesViewModel owner, Member m, double length, string behavior) : TableRow(owner)
{
    public int Id { get; } = m.Id;

    public int Start { get; } = m.Start.Id;

    public int End { get; } = m.End.Id;

    public string Section { get; } = m.Section.Name;

    public string Material { get; } = m.Material.Name;

    public double Length { get; } = Math.Round(length, 4);

    /// <summary>Giro do perfil em graus.</summary>
    public double Roll
    {
        get => Math.Round(m.RollAngle * 180 / Math.PI, 6);
        set => Commit(PropertyEdits.SetMembers([Id], new MemberChanges { RollAngle = value * Math.PI / 180 }));
    }

    public string Behavior { get; } = behavior;
}

/// <summary>Carga do caso ativo. Nodal: Fx, Fy, Fz; uniforme em barra: valor em kN/m. As demais aparecem só para leitura.</summary>
public sealed class LoadRow(TablesViewModel owner, int caseKey, int index, object load, string kind, string element, string direction) : TableRow(owner)
{
    public int Index { get; } = index;

    public string Kind { get; } = kind;

    public string Element { get; } = element;

    public string Direction { get; } = direction;

    public bool IsNodal => load is NodalLoad;

    public bool IsEditable => load is NodalLoad or MemberUniformLoad;

    /// <summary>Fx (nodal) ou o valor (uniforme em barra).</summary>
    public double? Value1
    {
        get => load switch { NodalLoad l => l.Fx, MemberUniformLoad l => l.Value, _ => null };
        set
        {
            if (value is not { } v)
                return;
            if (load is NodalLoad n)
                Commit(PropertyEdits.SetLoad(caseKey, Index, n with { Fx = v }));
            else if (load is MemberUniformLoad u)
                Commit(PropertyEdits.SetLoad(caseKey, Index, u with { Value = v }));
        }
    }

    public double? Fy
    {
        get => (load as NodalLoad)?.Fy;
        set
        {
            if (value is { } v && load is NodalLoad n)
                Commit(PropertyEdits.SetLoad(caseKey, Index, n with { Fy = v }));
        }
    }

    public double? Fz
    {
        get => (load as NodalLoad)?.Fz;
        set
        {
            if (value is { } v && load is NodalLoad n)
                Commit(PropertyEdits.SetLoad(caseKey, Index, n with { Fz = v }));
        }
    }
}

/// <summary>Caso de carga, com a classificação da norma (natureza e classes de γ e ψ da NBR 8681).</summary>
public sealed class CaseRow : TableRow
{
    private readonly LoadCaseEntry _c;

    public CaseRow(TablesViewModel owner, LoadCaseEntry c) : base(owner)
    {
        _c = c;
        Natures = owner.Natures;
        GammaClasses = c.Nature == LoadNature.Permanent ? owner.PermanentClasses : owner.VariableClasses;
        PsiClasses = owner.PsiClasses;
    }

    public int Key => _c.Key;

    public string Name
    {
        get => _c.Name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != _c.Name)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { Name = value.Trim() }));
        }
    }

    public IReadOnlyList<Choice<LoadNature>> Natures { get; }

    public Choice<LoadNature>? Nature
    {
        get => Natures.FirstOrDefault(n => n.Value == _c.Nature);
        set
        {
            if (value is not null && value.Value != _c.Nature)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { Nature = value.Value, GammaClass = null, PsiClass = null }));
        }
    }

    public IReadOnlyList<Choice<string?>> GammaClasses { get; }

    public Choice<string?>? Gamma
    {
        get => GammaClasses.FirstOrDefault(g => g.Value == _c.GammaClass);
        set
        {
            if (value is not null && value.Value != _c.GammaClass)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { GammaClass = value.Value }));
        }
    }

    public IReadOnlyList<Choice<string?>> PsiClasses { get; }

    public Choice<string?>? Psi
    {
        get => PsiClasses.FirstOrDefault(g => g.Value == _c.PsiClass);
        set
        {
            if (value is not null && value.Value != _c.PsiClass)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { PsiClass = value.Value }));
        }
    }

    public bool SelfWeight
    {
        get => _c.IncludeSelfWeight;
        set
        {
            if (value != _c.IncludeSelfWeight)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { IncludeSelfWeight = value }));
        }
    }

    /// <summary>Descrição livre do caso (formato 6); gravada ao sair da caixa.</summary>
    public string Description
    {
        get => _c.Description;
        set
        {
            var v = value?.Trim() ?? "";
            if (v != _c.Description)
                Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { Description = v }));
        }
    }

    /// <summary>Cor livre do caso em #RRGGBB (formato 17); vazia volta à automática. Texto que não é cor não muda nada.</summary>
    public string Color
    {
        get => _c.Color ?? "";
        set
        {
            var v = value?.Trim().ToUpperInvariant() ?? "";
            if (v.Length > 0 && !LayerEdits.IsColor(v) || v == (_c.Color ?? ""))
                return;
            Commit(PropertyEdits.UpdateLoadCase(Key, c => c with { Color = v.Length == 0 ? null : v }));
        }
    }

    public int LoadCount => _c.Loads.Count;
}

/// <summary>Combinação: nome e termos em texto ("1,25 G + 1,5 Q"). Editada, passa a ser do usuário.</summary>
public sealed class CombinationRow(TablesViewModel owner, int index, CombinationEntry c, string terms, string kind) : TableRow(owner)
{
    public int Index { get; } = index;

    public string Name
    {
        get => c.Name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != c.Name)
                Commit(PropertyEdits.SetCombination(Index, value.Trim(), c.Terms));
        }
    }

    public string Kind { get; } = kind;

    public string Terms
    {
        get => terms;
        set
        {
            if (value == terms)
                return;
            var (parsed, error) = PropertyEdits.ParseTerms(value, Owner.Document.LoadCases);
            if (error is not null)
                Owner.Message = Owner.L.Format("tables.error.term", error);
            else
                Commit(PropertyEdits.SetCombination(Index, c.Name, parsed));
        }
    }
}

/// <summary>
/// Tabelas editáveis do modelo (roteiro v0.2, item 6): nós, barras, cargas do caso ativo, casos e combinações.
/// É um documento do Dock, ao lado das vistas. Cada célula editada vira um passo do desfazer.
/// </summary>
public sealed partial class TablesViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private int? _activeCase;

    public TablesViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "Tables";
        CanClose = true;
        CanFloat = true;
        Rules = Nbr8681.Edition2025;
        RefreshTexts();
        L.LanguageChanged += (_, _) =>
        {
            RefreshTexts();
            Refresh(Document, _activeCase);
        };
    }

    public Localizer L { get; }

    /// <summary>Regras de ações da norma (classes de γ e ψ e o gerador de combinações).</summary>
    public IActionRules Rules { get; }

    public ModelDocument Document { get; private set; } = ModelDocument.Empty();

    public ObservableCollection<NodeRow> Nodes { get; } = [];

    public ObservableCollection<MemberRow> Members { get; } = [];

    public ObservableCollection<LoadRow> Loads { get; } = [];

    public ObservableCollection<CaseRow> Cases { get; } = [];

    public ObservableCollection<CombinationRow> Combinations { get; } = [];

    public IReadOnlyList<Choice<LoadNature>> Natures { get; private set; } = [];

    public IReadOnlyList<Choice<string?>> PermanentClasses { get; private set; } = [];

    public IReadOnlyList<Choice<string?>> VariableClasses { get; private set; } = [];

    public IReadOnlyList<Choice<string?>> PsiClasses { get; private set; } = [];

    [ObservableProperty]
    private int _selectedTab;

    /// <summary>Resultado da última ação (erro de termo, observações da geração).</summary>
    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private string _loadsCaption = "";

    /// <summary>Linhas escolhidas nas tabelas de cargas, casos e combinações (para Apagar).</summary>
    public IList<object> SelectedRows { get; set; } = [];

    public bool Run(EditCommand edit) => _execute(edit);

    /// <summary>Linhas escolhidas nas tabelas de nós e barras viram a seleção das vistas (a janela principal liga).</summary>
    public Action<IReadOnlyList<int>, IReadOnlyList<int>>? SelectRows { get; set; }

    public void Show(TableTab tab) => SelectedTab = (int)tab;

    /// <summary>Remonta as linhas a partir do documento.</summary>
    public void Refresh(ModelDocument document, int? activeCase)
    {
        Document = document;
        _activeCase = activeCase;
        var c = L.Culture;

        Nodes.Clear();
        foreach (var n in document.Nodes.Values)
            Nodes.Add(new NodeRow(this, n, document.Supports.TryGetValue(n.Id, out var s) ? SupportText(s) : ""));

        Members.Clear();
        foreach (var m in document.Members.Values)
        {
            var a = document.Nodes.GetValueOrDefault(m.Start.Id) ?? m.Start;
            var b = document.Nodes.GetValueOrDefault(m.End.Id) ?? m.End;
            var length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2));
            Members.Add(new MemberRow(this, m, length, L["behavior." + m.Behavior]));
        }

        Loads.Clear();
        var lc = document.LoadCases.FirstOrDefault(x => x.Key == activeCase);
        LoadsCaption = lc is null ? L["tables.loads.noCase"] : L.Format("tables.loads.caption", lc.Name);
        if (lc is not null)
        {
            for (var i = 0; i < lc.Loads.Count; i++)
            {
                var (kind, element, direction) = Describe(lc.Loads[i]);
                Loads.Add(new LoadRow(this, lc.Key, i, lc.Loads[i], kind, element, direction));
            }
        }

        Cases.Clear();
        foreach (var x in document.LoadCases)
            Cases.Add(new CaseRow(this, x));

        Combinations.Clear();
        for (var i = 0; i < document.Combinations.Count; i++)
        {
            var co = document.Combinations[i];
            Combinations.Add(new CombinationRow(this, i, co, PropertyEdits.FormatTerms(co.Terms, document.LoadCases, c), L["combination.kind." + co.Kind]));
        }

        ApplyViewFilter();
    }

    private string SupportText(Support s) => Reacao.Editor.Scene.SceneModel.KindOf(s) switch
    {
        Reacao.Editor.Scene.SupportKind.Fixed => L["support.fixed"],
        Reacao.Editor.Scene.SupportKind.Pinned => L["support.pinned"],
        Reacao.Editor.Scene.SupportKind.Roller => L["support.roller"],
        _ => L["support.spring"],
    };

    private (string Kind, string Element, string Direction) Describe(object load) => load switch
    {
        NodalLoad l => (L["tables.load.nodal"], L.Format("tables.element.node", l.Node.Id), L["tables.load.global"]),
        MemberUniformLoad l => (L["tables.load.uniform"], L.Format("tables.element.member", l.Member.Id), L["direction." + l.Direction]),
        MemberDistributedLoad l => (L["tables.load.distributed"], L.Format("tables.element.member", l.Member.Id), L["direction." + l.Direction]),
        MemberPointLoad l => (L["tables.load.point"], L.Format("tables.element.member", l.Member.Id), L["direction." + l.Direction]),
        _ => (load.GetType().Name, "", ""),
    };

    // Ações das tabelas

    [RelayCommand]
    private void AddCase()
    {
        var n = Document.LoadCases.Count + 1;
        var name = L.Format("tables.case.newName", n);
        while (Document.LoadCases.Any(c => c.Name == name))
            name = L.Format("tables.case.newName", ++n);
        Run(PropertyEdits.AddLoadCase(name, LoadNature.Variable));
        SelectedTab = (int)TableTab.Cases;
    }

    [RelayCommand]
    private void AddCombination()
    {
        if (Document.LoadCases.IsEmpty)
        {
            Message = L["tool.needCase"];
            return;
        }

        var name = L.Format("tables.combination.newName", Document.Combinations.Count + 1);
        Run(PropertyEdits.AddCombination(name, Document.LoadCases.Select(c => new CombinationTerm(c.Key, 1.0)).ToImmutableArray()));
        SelectedTab = (int)TableTab.Combinations;
    }

    /// <summary>Apaga as linhas escolhidas na aba atual (cargas, casos ou combinações).</summary>
    [RelayCommand]
    private void DeleteSelected()
    {
        var rows = SelectedRows.ToList();
        switch ((TableTab)SelectedTab)
        {
            case TableTab.Loads when _activeCase is { } key:
                var loads = rows.OfType<LoadRow>().Select(r => r.Index).ToList();
                if (loads.Count > 0)
                    Run(PropertyEdits.DeleteLoads(key, loads));
                break;
            case TableTab.Cases:
                foreach (var r in rows.OfType<CaseRow>())
                    Run(PropertyEdits.DeleteLoadCase(r.Key));
                break;
            case TableTab.Combinations:
                var idx = rows.OfType<CombinationRow>().Select(r => r.Index).ToList();
                if (idx.Count > 0)
                    Run(PropertyEdits.DeleteCombinations(idx));
                break;
        }
    }

    /// <summary>
    /// Gera as combinações pela NBR 8681 (Reacao.Codes) com os critérios do projeto, ou os padrões da norma se o projeto
    /// ainda não tiver. Troca as geradas antes e mantém as do usuário. Erros e observações da norma vão para a mensagem.
    /// </summary>
    [RelayCommand]
    public void Generate()
    {
        var model = ModelBridge.ToModel(Document);
        var criteria = model.Criteria ?? ((Nbr8681)Rules).NewCriteria();
        var set = Rules.Generate(model, criteria);
        var notes = set.Issues.Select(i => i.Message).Distinct().Take(6).ToList();
        if (set.HasErrors)
        {
            Message = L["tables.generate.failed"] + " " + string.Join(" · ", notes);
            return;
        }

        var keys = Document.LoadCases.Select(c => c.Key).ToList();
        var entries = set.Combinations.Select(g => new CombinationEntry(g.Name,
                g.Terms.Select(t => new CombinationTerm(keys[IndexOf(model, t.Case)], t.Factor)).ToImmutableArray())
            { Kind = g.Kind, Description = g.Description }).ToList();
        Run(PropertyEdits.ReplaceGenerated(entries));
        Message = L.Format("tables.generate.done", entries.Count) + (notes.Count > 0 ? " " + string.Join(" · ", notes) : "");
        SelectedTab = (int)TableTab.Combinations;
    }

    private static int IndexOf(StructuralModel model, LoadCase c)
    {
        for (var i = 0; i < model.LoadCases.Count; i++)
        {
            if (ReferenceEquals(model.LoadCases[i], c))
                return i;
        }

        throw new InvalidOperationException("A combinação gerada aponta para um caso fora do modelo.");
    }

    private void RefreshTexts()
    {
        Title = L["tables.title"];
        Natures = Enum.GetValues<LoadNature>().Select(n => new Choice<LoadNature>(L["nature." + n], n)).ToList();
        Choice<string?> None() => new(L["tables.class.none"], null);
        PermanentClasses = new[] { None() }.Concat(Rules.PermanentClasses.Where(x => x.Selectable).Select(x => new Choice<string?>(x.Description, x.Key))).ToList();
        VariableClasses = new[] { None() }.Concat(Rules.VariableClasses.Where(x => x.Selectable).Select(x => new Choice<string?>(x.Description, x.Key))).ToList();
        PsiClasses = new[] { None() }.Concat(Rules.PsiClasses.Where(x => x.Selectable).Select(x => new Choice<string?>(x.Description, x.Key))).ToList();
    }
}
