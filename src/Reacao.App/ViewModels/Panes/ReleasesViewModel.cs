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
    [NotifyPropertyChangedFor(nameof(IsSpring), nameof(IsRigid), nameof(IsFree))]
    private Choice<ReleaseMode>? _mode;

    public bool IsRigid => Mode?.Value == ReleaseMode.Rigid;

    public bool IsFree => Mode?.Value == ReleaseMode.Free;

    /// <summary>Botões com desenho (engaste, rótula, mola) no lugar da lista.</summary>
    [RelayCommand]
    private void Pick(ReleaseMode mode) => Mode = Modes.Single(m => m.Value == mode);

    /// <summary>Modo mostrado no desenho: o escolhido ou, com barras diferentes, rígido.</summary>
    public ReleaseMode Shown => Mode?.Value ?? ReleaseMode.Rigid;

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

/// <summary>Linha da tabela: o grau de liberdade, o desenho do que ele é e as duas extremidades.</summary>
public sealed record ReleaseRow(string Label, string Icon, ReleaseCell Start, ReleaseCell End);

/// <summary>Como desenhar cada ponta: rígida, rotulada na flexão, com mola ou com outra liberação.</summary>
public enum ReleaseEnd
{
    Rigid,
    Hinge,
    Spring,
    Other,
}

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
            var row = new ReleaseRow(L["releases.dof." + Dofs[dof]], "dof." + Dofs[dof],
                new ReleaseCell(modes, unit, members.Select(m => m.ConnectionAtStart.Stiffnesses[dof]), L.Culture),
                new ReleaseCell(modes, unit, members.Select(m => m.ConnectionAtEnd.Stiffnesses[dof]), L.Culture));
            row.Start.PropertyChanged += (_, _) => OnPropertyChanged(nameof(StartEnd));
            row.End.PropertyChanged += (_, _) => OnPropertyChanged(nameof(EndEnd));
            Rows.Add(row);
        }

        OnPropertyChanged(nameof(StartEnd));
        OnPropertyChanged(nameof(EndEnd));
    }

    /// <summary>Desenho da ponta inicial e da final, pelo que está escolhido agora.</summary>
    public ReleaseEnd StartEnd => EndOf(r => r.Start);

    public ReleaseEnd EndEnd => EndOf(r => r.End);

    private ReleaseEnd EndOf(Func<ReleaseRow, ReleaseCell> cell)
    {
        if (Rows.Count < 6)
            return ReleaseEnd.Rigid;
        var modes = Rows.Select(r => cell(r).Shown).ToList();
        if (modes.All(m => m == ReleaseMode.Rigid))
            return ReleaseEnd.Rigid;
        if (modes.Contains(ReleaseMode.Spring))
            return ReleaseEnd.Spring;
        // Rótula de flexão: My e Mz livres, forças rígidas.
        return modes.Take(3).All(m => m == ReleaseMode.Rigid) && modes[4] == ReleaseMode.Free && modes[5] == ReleaseMode.Free
            ? ReleaseEnd.Hinge
            : ReleaseEnd.Other;
    }

    /// <summary>Rótula de flexão só no início (My e Mz livres no início, fim como está).</summary>
    [RelayCommand]
    private void PinStart() => SetBending(ReleaseMode.Free, start: true, end: false);

    [RelayCommand]
    private void PinEnd() => SetBending(ReleaseMode.Free, start: false, end: true);

    /// <summary>Rótula de flexão nas duas extremidades (My e Mz livres), sem aplicar ainda.</summary>
    [RelayCommand]
    private void Pin() => SetBending(ReleaseMode.Free, start: true, end: true);

    /// <summary>Apoia nos consolos as pontas que chegam a pilar de concreto; aplica na hora, porque muda também o trecho rígido.</summary>
    [RelayCommand]
    private void SeatOnCorbel()
    {
        try { Error = _execute(ReleaseEdits.OnCorbels(_ids)) ? "" : L["releases.corbel.none"]; }
        catch (FormatException e) { Error = e.Message; } // valor inválido no critério da viga
    }

    /// <summary>Tudo rígido nas duas extremidades, sem aplicar ainda.</summary>
    [RelayCommand]
    private void Fix()
    {
        foreach (var r in Rows)
            foreach (var c in new[] { r.Start, r.End })
                c.Mode = c.Modes.Single(m => m.Value == ReleaseMode.Rigid);
    }

    private void SetBending(ReleaseMode mode, bool start, bool end)
    {
        foreach (var r in Rows.Skip(4))
        {
            if (start)
                r.Start.Mode = r.Start.Modes.Single(m => m.Value == mode);
            if (end)
                r.End.Mode = r.End.Modes.Single(m => m.Value == mode);
        }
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
