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
        l.OnLanguageChange(this, () => Title = _l["resultTables.title"]);
    }

    [ObservableProperty]
    private IReadOnlyList<ResultGridRow> _displacements = [];

    [ObservableProperty]
    private IReadOnlyList<ResultGridRow> _reactions = [];

    [ObservableProperty]
    private IReadOnlyList<ResultGridRow> _forces = [];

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
        Displacements = Rows(scene, state, ResultTable.Displacements);
        Reactions = Rows(scene, state, ResultTable.Reactions);
        Forces = Rows(scene, state, ResultTable.Forces);
    }

    // A lista troca inteira: linha a linha, a grade procura cada linha nova desde o começo e trava em modelo grande.
    private IReadOnlyList<ResultGridRow> Rows(SceneModel scene, ResultState? state, ResultTable table) =>
        state is null ? [] : ResultTables.Rows(scene, state, table)
            .Select(r => new ResultGridRow(r.Id, r.X is { } x ? Units.Convert(x, Quantity.Length) : null, r.IsMin switch
            {
                true => _l["resultTables.min"],
                false => _l["resultTables.max"],
                null => "",
            }, ResultTables.Convert(table, r.Values, Units)))
            .ToList();
}
