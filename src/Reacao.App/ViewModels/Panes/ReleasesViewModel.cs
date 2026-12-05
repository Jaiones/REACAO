using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Como uma extremidade transmite um esforço: rígido, livre (liberado) ou por mola.</summary>
public enum ReleaseMode
{
    Rigid,
    Free,
    Spring,
}

/// <summary>Um grau de liberdade de uma extremidade: modo e, se mola, a rigidez. Começa no valor comum das barras.</summary>
public sealed partial class ReleaseCell : ObservableObject
{
    private readonly ReleaseMode? _initialMode;
    private readonly string _initialText;

    public ReleaseCell(IReadOnlyList<Choice<ReleaseMode>> modes, string unit, IEnumerable<double> values, IFormatProvider culture)
    {
        Modes = modes;
        Unit = unit;
        var distinct = values.Distinct().ToList();
        if (distinct.Count == 1)
        {
            var k = distinct[0];
            _initialMode = double.IsPositiveInfinity(k) ? ReleaseMode.Rigid : k == 0 ? ReleaseMode.Free : ReleaseMode.Spring;
            _initialText = _initialMode == ReleaseMode.Spring ? k.ToString("0.###", culture) : "";
        }
        else
        {
            _initialText = "";
        }

        _mode = Modes.FirstOrDefault(m => m.Value == _initialMode);
        _text = _initialText;
    }

    public IReadOnlyList<Choice<ReleaseMode>> Modes { get; }

    public string Unit { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSpring))]
    private Choice<ReleaseMode>? _mode;

    [ObservableProperty]
    private string _text;

    public bool IsSpring => Mode?.Value == ReleaseMode.Spring;

    public bool Dirty => Mode is not null && (Mode.Value != _initialMode || (IsSpring && Text.Trim() != _initialText));

    /// <summary>Rigidez escolhida: nula se não mudou; NaN se a mola não tem um número positivo.</summary>
    public double? Stiffness =>
        !Dirty ? null
        : Mode!.Value == ReleaseMode.Rigid ? EndConnection.RigidStiffness
        : Mode.Value == ReleaseMode.Free ? 0
        : DesignText.Parse(Text) is > 0 and var k ? k : double.NaN;
}

/// <summary>Linha da tabela: o grau de liberdade e as duas extremidades.</summary>
public sealed record ReleaseRow(string Label, ReleaseCell Start, ReleaseCell End);

/// <summary>
/// Janela "Liberações" (avaliação de 05/12, item 13): rigidez de cada grau de liberdade local nas duas extremidades das
/// barras selecionadas, em lote. Só as células mudadas são aplicadas, numa edição (<see cref="ReleaseEdits"/>).
/// </summary>
public sealed partial class ReleasesViewModel : Document
{
    private static readonly string[] Dofs = ["Fx", "Fy", "Fz", "Mx", "My", "Mz"];
    private readonly Func<EditCommand, bool> _execute;
    private IReadOnlyList<int> _ids = [];

    public ReleasesViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "Releases";
        CanClose = true;
        CanFloat = true;
        Title = l["releases.title"];
    }

    public Localizer L { get; }

    public ObservableCollection<ReleaseRow> Rows { get; } = [];

    [ObservableProperty]
    private string _header = "";

    [ObservableProperty]
    private string _error = "";

    public bool HasMembers => _ids.Count > 0;

    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        var members = selection.Members.Where(d.Members.ContainsKey).Select(id => d.Members[id]).ToList();
        _ids = members.Select(m => m.Id).ToList();
        Error = "";
        Header = members.Count switch
        {
            0 => L["design.none"],
            1 => L.Format("design.one", members[0].Id, members[0].Section.Name),
            _ => L.Format("design.many", members.Count),
        };
        OnPropertyChanged(nameof(HasMembers));

        var modes = Enum.GetValues<ReleaseMode>().Select(m => new Choice<ReleaseMode>(L["releases.mode." + m], m)).ToList();
        Rows.Clear();
        for (var i = 0; i < Dofs.Length; i++)
        {
            var dof = i;
            var unit = dof < 3 ? "kN/m" : "kN·m/rad";
            Rows.Add(new ReleaseRow(L["releases.dof." + Dofs[dof]],
                new ReleaseCell(modes, unit, members.Select(m => m.ConnectionAtStart.Stiffnesses[dof]), L.Culture),
                new ReleaseCell(modes, unit, members.Select(m => m.ConnectionAtEnd.Stiffnesses[dof]), L.Culture)));
        }
    }

    /// <summary>Rótula de flexão nas duas extremidades (My e Mz livres), sem aplicar ainda.</summary>
    [RelayCommand]
    private void Pin() => SetBending(ReleaseMode.Free);

    /// <summary>Tudo rígido nas duas extremidades, sem aplicar ainda.</summary>
    [RelayCommand]
    private void Fix()
    {
        foreach (var r in Rows)
            foreach (var c in new[] { r.Start, r.End })
                c.Mode = c.Modes.Single(m => m.Value == ReleaseMode.Rigid);
    }

    private void SetBending(ReleaseMode mode)
    {
        foreach (var r in Rows.Skip(4))
            foreach (var c in new[] { r.Start, r.End })
                c.Mode = c.Modes.Single(m => m.Value == mode);
    }

    [RelayCommand]
    private void Apply() => ApplyChanges();

    /// <summary>Grava as células mudadas (uma edição). Falso com a mensagem se uma mola não tem rigidez positiva.</summary>
    public bool ApplyChanges()
    {
        if (Rows.SelectMany(r => new[] { r.Start, r.End }).Any(c => c.Stiffness is double.NaN))
        {
            Error = L["releases.error.spring"];
            return false;
        }

        Error = "";
        var start = Rows.Select(r => r.Start.Stiffness).ToList();
        var end = Rows.Select(r => r.End.Stiffness).ToList();
        if (start.Concat(end).All(v => v is null))
            return true;
        return _execute(ReleaseEdits.Set(_ids, start, end));
    }
}
