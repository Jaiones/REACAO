using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha mostrada na grade: a linha do Editor com o rótulo de máximo ou mínimo da envoltória.</summary>
public sealed record ResultGridRow(int Id, double? X, string Limit, double[] Values);

/// <summary>
/// Tabelas de resultados do estado mostrado na barra de resultados (5.4f): deslocamentos, reações e esforços, nas
/// unidades de exibição (rotações em rad). Acompanha a troca de estado; o Exportar grava as mesmas tabelas de todos os estados.
/// </summary>
public sealed partial class ResultTablesViewModel : Document
{
    private readonly Localizer _l;

    public ResultTablesViewModel(Localizer l)
    {
        _l = l;
        Id = "ResultTables";
        CanClose = true;
        CanFloat = true;
        Title = l["resultTables.title"];
        l.LanguageChanged += (_, _) => Title = _l["resultTables.title"];
    }

    public ObservableCollection<ResultGridRow> Displacements { get; } = [];

    public ObservableCollection<ResultGridRow> Reactions { get; } = [];

    public ObservableCollection<ResultGridRow> Forces { get; } = [];

    /// <summary>Estado mostrado ("Caso: G", "Envoltória das combinações"…).</summary>
    [ObservableProperty]
    private string _caption = "";

    [ObservableProperty]
    private int _selectedTab;

    /// <summary>Unidades das tabelas (as de exibição); a tela troca os títulos das colunas quando mudam.</summary>
    [ObservableProperty]
    private DisplayUnits _units = DisplayUnits.Default;

    private static readonly string[][] Names = [["ux", "uy", "uz", "rx", "ry", "rz"], ["Fx", "Fy", "Fz", "Mx", "My", "Mz"], ["N", "Vy", "Vz", "T", "My", "Mz"]];

    /// <summary>Títulos das seis colunas de valores da tabela, com a unidade ("uz (mm)").</summary>
    public IReadOnlyList<string> Headers(ResultTable table) =>
        Names[(int)table].Select((n, i) => $"{n} ({ResultTables.Unit(table, i, Units)})").ToList();

    /// <summary>Título da coluna da posição na barra.</summary>
    public string PositionHeader => $"x ({Units.LengthSymbol})";

    public void Show(SceneModel scene, ResultState? state, string caption, DisplayUnits? units = null)
    {
        Caption = caption;
        Units = units ?? DisplayUnits.Default;
        Fill(Displacements, scene, state, ResultTable.Displacements);
        Fill(Reactions, scene, state, ResultTable.Reactions);
        Fill(Forces, scene, state, ResultTable.Forces);
    }

    private void Fill(ObservableCollection<ResultGridRow> target, SceneModel scene, ResultState? state, ResultTable table)
    {
        target.Clear();
        if (state is null)
            return;
        foreach (var r in ResultTables.Rows(scene, state, table))
            target.Add(new ResultGridRow(r.Id, r.X is { } x ? Units.Convert(x, Quantity.Length) : null, r.IsMin switch
            {
                true => _l["resultTables.min"],
                false => _l["resultTables.max"],
                null => "",
            }, ResultTables.Convert(table, r.Values, Units)));
    }
}
