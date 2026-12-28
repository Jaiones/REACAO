using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.Modules.Concreto;

/// <summary>Escada do modelo na lista da aba, com o botão de apagar.</summary>
public sealed record StairItem(int Id, string Text, IRelayCommand Remove);

/// <summary>
/// Escada lançada no modelo (formato 61, ADR 0283) com as medidas da calculadora: entre duas vigas, na perpendicular delas. O
/// lance na horizontal sai da distância entre as vigas e o número de espelhos, do desnível; o campo do espelho é o desejado.
/// </summary>
public sealed partial class ConcreteModuleViewModel
{
    [ObservableProperty] private string _stairBeamA = "";
    [ObservableProperty] private string _stairBeamB = "";
    [ObservableProperty] private string _stairOffset = "0";
    [ObservableProperty] private string _stairWidth = "1.2";
    [ObservableProperty] private string? _stairLiveCase;
    [ObservableProperty] private string _stairLaunchResult = "";

    public ObservableCollection<StairItem> Stairs { get; } = [];

    /// <summary>Casos variáveis que podem receber a carga de uso; sem nenhum, o lançamento cria "Uso".</summary>
    public ObservableCollection<string> StairLiveCases { get; } = [];

    /// <summary>Preenche as duas vigas com a seleção da vista, quando são exatamente duas barras horizontais.</summary>
    public void SuggestStairBeams(IEnumerable<int> selected)
    {
        var beams = selected.Where(id => _document.Members.TryGetValue(id, out var m) && LineSupports.IsHorizontal(m)).Order().Take(3).ToList();
        if (beams.Count == 2)
            (StairBeamA, StairBeamB) = (beams[0].ToString(CultureInfo.InvariantCulture), beams[1].ToString(CultureInfo.InvariantCulture));
    }

    private void RefreshStairs(ModelDocument document)
    {
        Stairs.Clear();
        foreach (var s in document.Stairs)
            Stairs.Add(new StairItem(s.Id, Describe(document, s), new RelayCommand(() => _run?.Invoke(StairEdits.Remove(s.Id)))));
        var keep = StairLiveCase;
        StairLiveCases.Clear();
        foreach (var c in StairEdits.LiveCases(document))
            StairLiveCases.Add(c.Name);
        if (StairLiveCases.Count == 0)
            StairLiveCases.Add(StairEdits.LiveCase);
        StairLiveCase = keep is not null && StairLiveCases.Contains(keep) ? keep : StairLiveCases.Count == 1 ? StairLiveCases[0] : null;
    }

    [RelayCommand]
    private void LaunchStair()
    {
        if (_run is null)
            return;
        try
        {
            int Beam(string text) => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id
                : throw new FormatException(_l["concreteModule.stair.launch.beams"]);
            if (StairLiveCase is not { } live)
                throw new FormatException(_l["concreteModule.stair.launch.case"]);
            var (stair, error) = StairEdits.Between(_document, Beam(StairBeamA), Beam(StairBeamB), new StairSpec(Read(StairOffset, true), Read(StairWidth), Read(StairRiser) / 100,
                Read(StairThickness) / 100, Read(StairStartLanding, true), Read(StairEndLanding, true), Read(StairFinish, true), Read(StairLive, true), Read(CalcFck), Read(StairBar) / 1000));
            if (stair is null)
                throw new FormatException(error);
            _run(StairEdits.Set(stair, StairEdits.DeadCase, live));
            StairLaunchResult = _l.Format("concreteModule.stair.launch.done", stair.Id, live);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
        {
            StairLaunchResult = e.Message;
        }
    }

    // Medidas e as duas reações, com quem as recebe.
    private string Describe(ModelDocument d, StairRun s)
    {
        var text = _l.Format("concreteModule.stair.launch.item", s.Name.Length > 0 ? $"{s.Id} ({s.Name})" : s.Id, s.Risers, N(s.Riser * 100, "0.0"), N(s.Tread * 100, "0.0"), N(s.Span), N(s.Width));
        var ends = StairEdits.Ends(d, s);
        foreach (var (end, key) in new[] { (ends[0], "concreteModule.stair.launch.below"), (ends[1], "concreteModule.stair.launch.above") })
        {
            var on = string.Join(", ", end.Beams.Select(b => _l.Format("concreteModule.stair.launch.beam", b)).Concat(end.Slabs.Select(p => _l.Format("concreteModule.stair.launch.slab", p))));
            if (s.OnGround && end == ends[0])
                on = _l["concreteModule.stair.launch.ground"];
            text += " " + _l.Format(key, N(end.Dead), N(end.Live), on.Length > 0 ? on : "—");
            if (end.Missing > 0)
                text += " " + _l.Format("concreteModule.stair.launch.missing", N(end.Missing));
        }

        return text;
    }
}
