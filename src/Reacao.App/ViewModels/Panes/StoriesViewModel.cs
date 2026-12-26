using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Um pavimento de destino, com a marca de "vai receber".</summary>
public sealed partial class StoryRow(Story story, string text, bool alike) : ObservableObject
{
    public Story Story { get; } = story;

    public string Text { get; } = text;

    /// <summary>Planta igual à da origem (mesmas posições de pilares e vigas e mesmo número de lajes).</summary>
    public bool Alike { get; } = alike;

    [ObservableProperty]
    private bool _picked = alike;
}

/// <summary>
/// Reaproveitar pavimento (25/12): copia o pavimento escolhido, com lajes, cargas e critérios, para outros, e propaga
/// uma mudança do pavimento tipo para os de planta igual (substitui o que eles têm). Cada botão é um passo do desfazer.
/// </summary>
public sealed partial class StoriesViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private ModelDocument _document = ModelDocument.Empty();
    private bool _refreshing;

    public StoriesViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "Stories";
        CanClose = true;
        CanFloat = true;
        Title = l["stories.title"];
    }

    public Localizer L { get; }

    public ObservableCollection<Story> Sources { get; } = [];

    public ObservableCollection<StoryRow> Targets { get; } = [];

    [ObservableProperty]
    private Story? _source;

    [ObservableProperty]
    private string _status = "";

    public bool HasStories => Sources.Count > 1;

    public void Refresh(ModelDocument d)
    {
        _document = d;
        _refreshing = true;
        var keep = Source?.Elevation;
        Sources.Clear();
        foreach (var s in DrawEdits.Stories(d))
            Sources.Add(s);
        Source = Sources.FirstOrDefault(s => keep is { } z && Math.Abs(s.Elevation - z) < 1e-6) ?? Sources.FirstOrDefault(s => !DrawEdits.StorySelection(d, s).Members.IsEmpty);
        _refreshing = false;
        FillTargets();
        OnPropertyChanged(nameof(HasStories));
    }

    partial void OnSourceChanged(Story? value)
    {
        if (!_refreshing)
            FillTargets();
    }

    private void FillTargets()
    {
        Targets.Clear();
        if (Source is not { } from)
            return;
        var plan = Plan(from);
        foreach (var s in Sources.Where(s => s != from))
        {
            var count = DrawEdits.StorySelection(_document, s).Members.Count;
            var alike = count > 0 && Plan(s) == plan;
            Targets.Add(new StoryRow(s, L.Format(count == 0 ? "stories.row.empty" : alike ? "stories.row.alike" : "stories.row", s.Name, s.Elevation.ToString("0.###", L.Culture), count), alike));
        }
    }

    /// <summary>Assinatura da planta: posições (mm) das pontas das barras no piso e número de lajes.</summary>
    private string Plan(Story s)
    {
        var sel = DrawEdits.StorySelection(_document, s);
        var points = sel.Nodes.Select(id => _document.Nodes[id]).Where(n => Math.Abs(n.Z - s.Elevation) < 1e-3)
            .Select(n => $"{Math.Round(n.X * 1000)},{Math.Round(n.Y * 1000)}").Distinct().Order(StringComparer.Ordinal);
        return string.Join(";", points) + "|" + sel.Plates.Count;
    }

    /// <summary>Copia para os marcados, sem tirar o que eles já têm (andar novo ou vazio).</summary>
    [RelayCommand]
    private void Copy() => Run(replace: false);

    /// <summary>Marca todos os destinos (ou desmarca, se já estão todos): o tipo para os outros oito num clique.</summary>
    [RelayCommand]
    private void PickAll()
    {
        var all = Targets.All(t => t.Picked);
        foreach (var t in Targets)
            t.Picked = !all;
    }

    /// <summary>Substitui o conteúdo dos marcados pela cópia da origem (propagar a mudança para os iguais).</summary>
    [RelayCommand]
    private void Propagate() => Run(replace: true);

    private void Run(bool replace)
    {
        var to = Targets.Where(t => t.Picked).Select(t => t.Story).ToList();
        if (Source is not { } from || to.Count == 0)
        {
            Status = L["stories.none"];
            return;
        }

        var before = _document;
        if (!_execute(DrawEdits.CopyStory(from, to, replace)))
            return;
        Status = L.Format(replace ? "stories.propagated" : "stories.copied", from.Name, to.Count, string.Join(", ", to.Select(t => t.Name)),
            before.Members.Count, _document.Members.Count);
    }
}
