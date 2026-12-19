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
/// unidades do núcleo. Acompanha a troca de estado; o Exportar grava as mesmas tabelas de todos os estados.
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

    public void Show(SceneModel scene, ResultState? state, string caption)
    {
        Caption = caption;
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
            target.Add(new ResultGridRow(r.Id, r.X, r.IsMin switch
            {
                true => _l["resultTables.min"],
                false => _l["resultTables.max"],
                null => "",
            }, r.Values));
    }
}
