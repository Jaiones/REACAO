using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

// Colar do Excel, preencher em sequência e filtro pelo que está na vista. Arquivo próprio para não esbarrar no resto.
public sealed partial class TablesViewModel
{
    /// <summary>Colunas numéricas que aceitam colar e preencher, na ordem da tabela (nós, barras e cargas).</summary>
    public static IReadOnlyList<string> NodeColumns { get; } = ["X", "Y", "Z"];

    public static IReadOnlyList<string> MemberColumns { get; } = ["Roll"];

    public static IReadOnlyList<string> LoadColumns { get; } = ["Value1", "Fy", "Fz"];

    /// <summary>Nós e barras mostrados na vista ativa; nulo sem vista (a janela principal liga).</summary>
    public Func<(IReadOnlySet<int> Nodes, IReadOnlySet<int> Members)?>? VisibleInView { get; set; }

    /// <summary>Só as linhas dos nós, barras e cargas que a vista ativa mostra.</summary>
    [ObservableProperty]
    private bool _onlyInView;

    partial void OnOnlyInViewChanged(bool value) => Refresh(Document, _activeCase);

    /// <summary>Primeiro valor do preencher em sequência.</summary>
    [ObservableProperty]
    private string _fillStart = "0";

    /// <summary>Passo do preencher em sequência.</summary>
    [ObservableProperty]
    private string _fillStep = "1";

    [ObservableProperty]
    private Choice<string>? _fillColumn;

    /// <summary>Colunas que o preencher oferece na aba atual.</summary>
    public IReadOnlyList<Choice<string>> FillColumns => SelectedTab switch
    {
        (int)TableTab.Nodes => NodeColumns.Select(c => new Choice<string>(c, c)).ToList(),
        (int)TableTab.Members => [new(L["tables.col.roll"], "Roll")],
        (int)TableTab.Loads => [new(L["tables.col.value1"], "Value1"), new("Fy", "Fy"), new("Fz", "Fz")],
        _ => [],
    };

    public bool CanFill => FillColumns.Count > 0;

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(FillColumns));
        OnPropertyChanged(nameof(CanFill));
        FillColumn = FillColumns.FirstOrDefault();
    }

    /// <summary>Filtro da vista sobre as linhas já montadas.</summary>
    private void ApplyViewFilter()
    {
        if (!OnlyInView || VisibleInView?.Invoke() is not { } v)
            return;
        foreach (var r in Nodes.Where(r => !v.Nodes.Contains(r.Id)).ToList())
            Nodes.Remove(r);
        foreach (var r in Members.Where(r => !v.Members.Contains(r.Id)).ToList())
            Members.Remove(r);
        if (Document.LoadCases.FirstOrDefault(x => x.Key == _activeCase) is { } lc)
        {
            foreach (var r in Loads.Where(r => !Shown(lc.Loads[r.Index])).ToList())
                Loads.Remove(r);
        }

        bool Shown(object load) => load switch
        {
            NodalLoad l => v.Nodes.Contains(l.Node.Id),
            _ when load.GetType().GetProperty("Member")?.GetValue(load) is Member m => v.Members.Contains(m.Id),
            _ => true,
        };
    }

    /// <summary>
    /// Cola um bloco copiado do Excel (linhas por quebra, colunas por tabulação) a partir da linha e coluna dadas da aba
    /// atual, num passo do desfazer. Só as colunas numéricas editáveis recebem; célula vazia não muda.
    /// </summary>
    public void Paste(int firstRow, string column, string text)
    {
        var cells = text.Replace("\r", "").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToList();
        var columns = Columns();
        var c0 = columns.ToList().IndexOf(column);
        var rows = Rows();
        if (c0 < 0 || firstRow < 0)
        {
            Message = L["tables.paste.column"];
            return;
        }

        var changes = new List<(object Row, string Column, double Value)>();
        for (var i = 0; i < cells.Count && firstRow + i < rows.Count; i++)
        {
            for (var j = 0; j < cells[i].Length && c0 + j < columns.Count; j++)
            {
                if (cells[i][j].Trim().Length == 0)
                    continue;
                if (!TryNumber(cells[i][j], out var v))
                {
                    Message = L.Format("tables.paste.bad", cells[i][j].Trim());
                    return;
                }

                changes.Add((rows[firstRow + i], columns[c0 + j], v));
            }
        }

        Apply("edit.pasteTable", changes);
    }

    /// <summary>Preenche a coluna escolhida nas linhas selecionadas com início, início + passo, ...</summary>
    [RelayCommand]
    private void Fill()
    {
        if ((FillColumn ?? FillColumns.FirstOrDefault())?.Value is not { } column || !TryNumber(FillStart, out var start) || !TryNumber(FillStep, out var step))
        {
            Message = L["tables.fill.bad"];
            return;
        }

        var rows = Rows();
        var selected = rows.Where(SelectedRows.Contains).ToList();
        if (selected.Count == 0)
        {
            Message = L["tables.fill.none"];
            return;
        }

        Apply("edit.fillTable", selected.Select((r, i) => (r, column, start + i * step)).ToList());
    }

    private IReadOnlyList<string> Columns() => SelectedTab switch
    {
        (int)TableTab.Nodes => NodeColumns,
        (int)TableTab.Members => MemberColumns,
        (int)TableTab.Loads => LoadColumns,
        _ => [],
    };

    private IReadOnlyList<object> Rows() => SelectedTab switch
    {
        (int)TableTab.Nodes => Nodes.Cast<object>().ToList(),
        (int)TableTab.Members => Members.Cast<object>().ToList(),
        (int)TableTab.Loads => Loads.Where(l => l.IsEditable).Cast<object>().ToList(),
        _ => [],
    };

    /// <summary>Todas as mudanças num passo; cada uma lê o documento já mudado pelas anteriores.</summary>
    private void Apply(string nameKey, IReadOnlyList<(object Row, string Column, double Value)> changes)
    {
        if (changes.Count == 0)
            return;
        var caseKey = _activeCase;
        Run(new EditCommand(nameKey, d =>
        {
            foreach (var (row, column, v) in changes)
            {
                d = row switch
                {
                    NodeRow n => PropertyEdits.SetNodes([n.Id], column == "X" ? v : null, column == "Y" ? v : null, column == "Z" ? v : null).Apply(d),
                    MemberRow m => PropertyEdits.SetMembers([m.Id], new MemberChanges { RollAngle = v * Math.PI / 180 }).Apply(d),
                    LoadRow l when caseKey is { } k && d.LoadCases.FirstOrDefault(c => c.Key == k) is { } lc && l.Index < lc.Loads.Count =>
                        PropertyEdits.SetLoad(k, l.Index, With(lc.Loads[l.Index], column, v)).Apply(d),
                    _ => d,
                };
            }

            return d;
        }, changes.Count));
        Message = "";
    }

    private static object With(object load, string column, double v) => (load, column) switch
    {
        (NodalLoad n, "Value1") => n with { Fx = v },
        (NodalLoad n, "Fy") => n with { Fy = v },
        (NodalLoad n, "Fz") => n with { Fz = v },
        (MemberUniformLoad u, "Value1") => u with { Value = v },
        _ => load,
    };

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
