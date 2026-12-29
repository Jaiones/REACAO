using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Concreto;

/// <summary>Escada do modelo na lista da aba, com o botão de apagar.</summary>
public sealed record StairItem(int Id, string Title, string Text, StairCheck Check, StairDetail? Detail, IRelayCommand Remove)
{
    public bool Ok => Check.Ok && Detail is not { Anchored: false };
}

/// <summary>Linha da tabela de barras da escada.</summary>
public sealed record StairBarRow(string Mark, string Count, string Bar, string Length, string Mass, string Use);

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

    /// <summary>Escada mostrada no corte, com a tabela de barras.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StairBars), nameof(StairCheckText), nameof(StairStepWarning), nameof(HasStairs))]
    private StairItem? _selectedStair;

    public bool HasStairs => Stairs.Count > 0;

    public IReadOnlyList<StairBarRow> StairBars => SelectedStair?.Detail is not { } d ? [] : d.Bars.Select((b, i) => new StairBarRow(b.Mark, b.Count.ToString(CultureInfo.InvariantCulture),
        $"φ{N(b.Diameter * 1000, "0.0")} c/{N(b.Spacing * 100, "0.#")}", $"{b.Length * 100:0}", N(b.Mass, "0.0"),
        _l[b.Starter ? "stairDetail.use.starter" : b.Top ? "stairDetail.use.top" : i == d.Bars.Count - 1 ? "stairDetail.use.distribution" : "stairDetail.use.main"])).ToList();

    /// <summary>Resultado do lance: aço pedido e adotado, cortante, flecha, fissura e o consumo.</summary>
    public string StairCheckText => SelectedStair switch
    {
        null => "",
        { Check: { Flight: { } f, Service: { } v }, Detail: { } d } x => string.Join("\n", [_l.Format(x.Check.Ok ? "stairDetail.ok" : "stairDetail.fails", N(f.Md), N(f.Main.As * 1e4), N(d.Bars[0].PerMeter * 1e4), N(f.Vd), N(f.VRd1),
            N(v.Deflection * 1000, "0.0"), N(v.DeflectionLimit * 1000, "0.0"), N(v.CrackWidth * 1000), N(v.CrackLimit * 1000, "0.0")),
            _l.Format("stairDetail.quantity", N(d.Volume), N(d.SteelMass, "0.0"), N(d.SteelMass / d.Volume, "0")),
            .. d.Anchorages.Where(a => a.Ok).Select(a => _l.Format(a.Hook ? "stairDetail.anchorHook" : "stairDetail.anchor", _l[a.End ? "stairDetail.above" : "stairDetail.below"], N(a.Need * 100, "0.0"), N(a.Room * 100, "0.0"))), .. d.Notes]),
        var x => x.Check.Error ?? "",
    };

    /// <summary>Degrau fora de Blondel na escada mostrada; vazio quando atende.</summary>
    public string StairStepWarning => SelectedStair is { } x ? ViewModels.StairStepText.Warning(_l, x.Check.Stair) ?? "" : "";

    private void RefreshStairs(ModelDocument document)
    {
        var shown = SelectedStair?.Id;
        Stairs.Clear();
        foreach (var s in document.Stairs)
        {
            var check = StairChecks.Check(s);
            Stairs.Add(new StairItem(s.Id, _l.Format("stairDetail.item", s.Name.Length > 0 ? $"{s.Id} ({s.Name})" : s.Id, s.Risers, N(s.Riser * 100, "0.0"), N(s.Tread * 100, "0.0"), N(s.Thickness * 100, "0.#")),
                Describe(document, s), check, StairDetail.Of(check, document.Members.Values, document.Plates.Values), new RelayCommand(() => _run?.Invoke(StairEdits.Remove(s.Id)))));
        }

        SelectedStair = Stairs.FirstOrDefault(s => s.Id == shown) ?? Stairs.FirstOrDefault();
        OnPropertyChanged(nameof(HasStairs));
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
