using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Piso (cota do topo de um trecho de pilar) com o uso dado pelo usuário.</summary>
public sealed partial class FloorUseRow(double elevation, string use, bool reducible, Action changed) : ObservableObject
{
    public double Elevation { get; } = elevation;

    [ObservableProperty]
    private string _use = use;

    [ObservableProperty]
    private bool _reducible = reducible;

    partial void OnUseChanged(string value) => changed();

    partial void OnReducibleChanged(bool value) => changed();
}

/// <summary>Trecho de pilar com a força normal da análise e a reduzida.</summary>
public sealed record ReducedAxialRow(int Member, string Position, double Floor, double Axial, double Multiplier, double Reduced);

/// <summary>
/// Redução de cargas variáveis nos pilares (4.1c; NBR 6120:2019, 6.12 e Tabela 19): o usuário dá o uso de cada piso e
/// escolhe o caso variável; a tela mostra, por trecho de pilar, a força normal do caso, o αₙ do piso e a força normal
/// reduzida (<see cref="Nbr6120Reduction"/>). Só consulta: nada muda no modelo nem nas combinações.
/// </summary>
public sealed partial class LoadReductionViewModel : Document
{
    private readonly Localizer _l;
    private ResultSet _set = ResultSet.Empty;
    private IReadOnlyList<ColumnStack> _stacks = [];

    public LoadReductionViewModel(Localizer l)
    {
        _l = l;
        Id = "LoadReduction";
        CanClose = true;
        CanFloat = true;
        Title = l["reduction.title"];
        l.LanguageChanged += (_, _) => Title = _l["reduction.title"];
    }

    /// <summary>Pisos de cima para baixo. O mais alto começa como cobertura, não redutível.</summary>
    public ObservableCollection<FloorUseRow> Floors { get; } = [];

    /// <summary>Casos de carga calculados (o usuário escolhe o variável redutível).</summary>
    public ObservableCollection<string> Cases { get; } = [];

    public ObservableCollection<ReducedAxialRow> Rows { get; } = [];

    [ObservableProperty]
    private string? _selectedCase;

    [ObservableProperty]
    private string _message = "";

    partial void OnSelectedCaseChanged(string? value) => Recalculate();

    public void Show(ResultSet set)
    {
        _set = set;
        _stacks = set.Model is { } model ? Nbr6120Reduction.ColumnStacks(model) : [];
        var keep = Floors.ToDictionary(f => f.Elevation);
        Floors.Clear();
        var elevations = _stacks.SelectMany(s => s.FloorElevationsTopDown).Distinct().OrderByDescending(z => z).ToList();
        for (var i = 0; i < elevations.Count; i++)
        {
            var z = elevations[i];
            Floors.Add(keep.TryGetValue(z, out var old) ? old
                : new FloorUseRow(z, i == 0 ? _l["reduction.use.roof"] : _l["reduction.use.default"], i != 0, Recalculate));
        }

        var previous = SelectedCase;
        Cases.Clear();
        foreach (var s in set.States.Where(s => s.Kind == ResultKind.Case))
            Cases.Add(s.Name);
        if (SelectedCase is not null && Cases.Contains(SelectedCase) && SelectedCase == previous)
            Recalculate();
        else
            SelectedCase = Cases.Contains(previous ?? "") ? previous
                : Cases.FirstOrDefault(c => set.Model?.LoadCases.Any(k => k.Name == c && k.Nature == LoadNature.Variable) == true) ?? Cases.FirstOrDefault();
    }

    private void Recalculate()
    {
        Rows.Clear();
        if (_stacks.Count == 0)
        {
            Message = _l["reduction.noColumns"];
            return;
        }

        if (_set.States.FirstOrDefault(s => s.Kind == ResultKind.Case && s.Name == SelectedCase)?.State is not { } state)
        {
            Message = _l["reduction.noCase"];
            return;
        }

        var uses = Floors.ToDictionary(f => f.Elevation, f => new FloorUse(f.Use, f.Reducible));
        foreach (var stack in _stacks)
        {
            // Força normal no topo do trecho (a carga que chega do piso de cima).
            double Axial(Member m) => state.InternalForcesAt(m.Id, m.Start.Z >= m.End.Z ? 0 : m.Length).N;
            var position = $"({stack.X:0.###}; {stack.Y:0.###})";
            foreach (var r in Nbr6120Reduction.Reduce(Nbr6120.Edition2019.Rules, stack, z => uses[z], Axial))
                Rows.Add(new ReducedAxialRow(r.Member.Id, position, Math.Max(r.Member.Start.Z, r.Member.End.Z), r.Axial, r.Multiplier, r.Reduced));
        }

        Message = _l.Format("reduction.summary", _stacks.Count, SelectedCase ?? "");
    }
}
