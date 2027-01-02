using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma linha de vigas na lista: o que muda em cada ponta e a escolha de alinhar.</summary>
public sealed partial class AlignBeamsRow(BeamLine line, string title, string moves) : ObservableObject
{
    public BeamLine Line { get; } = line;

    public string Title { get; } = title;

    public string Moves { get; } = moves;

    [ObservableProperty]
    private bool _chosen = true;
}

/// <summary>
/// Alinhar vigas: as linhas de vigas de concreto com até 3° de desvio em planta, o antes e o depois de cada uma, e a edição que as deixa retas
/// (<see cref="AlignBeams"/>), num passo do desfazer.
/// </summary>
public sealed partial class AlignBeamsViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<ModelDocument> _document;
    private readonly Func<EditCommand, bool> _execute;
    private readonly Action<SelectionSet> _select;

    public AlignBeamsViewModel(Localizer l, Func<ModelDocument> document, Func<EditCommand, bool> execute, Action<SelectionSet> select)
    {
        (_l, _document, _execute, _select) = (l, document, execute, select);
        Id = "AlignBeams";
        CanClose = true;
        CanFloat = true;
        Title = l["alignBeams.title"];
        l.OnLanguageChange(this, () =>
        {
            Title = _l["alignBeams.title"];
            Refresh();
        });
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    private IReadOnlyList<AlignBeamsRow> _lines = [];

    [ObservableProperty]
    private string _message = "";

    public bool HasLines => Lines.Count > 0;

    public void Refresh()
    {
        var left = Lines.Where(r => !r.Chosen).Select(r => string.Join(",", r.Line.Members)).ToHashSet();
        Lines = [.. AlignBeams.Find(_document()).Select(line => new AlignBeamsRow(line, _l.Format("alignBeams.line", string.Join(", ", line.Members)),
            string.Join("\n", line.Ends.Where(e => Math.Abs(e.Off) > 1e-3).Select(e =>
                _l.Format("alignBeams.move", e.Member, e.Node, (Math.Abs(e.Off) * 100).ToString("0.0", _l.Culture)))))
            { Chosen = !left.Contains(string.Join(",", line.Members)) })];
        Message = HasLines ? "" : _l["alignBeams.none"];
    }

    /// <summary>Seleciona as vigas da linha, para achá-las na vista.</summary>
    [RelayCommand]
    private void Show(AlignBeamsRow row) => _select(SelectionSet.Of(members: [.. row.Line.Members]));

    [RelayCommand]
    private void Apply()
    {
        var chosen = Lines.Where(r => r.Chosen).ToList();
        if (chosen.Count == 0)
            Message = _l["alignBeams.choose"];
        else if (_execute(AlignBeams.Align([.. chosen.SelectMany(r => r.Line.Members)])))
            Message = _l.Format("alignBeams.done", chosen.Count);
    }
}
