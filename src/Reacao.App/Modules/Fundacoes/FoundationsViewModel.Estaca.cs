using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.ViewModels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Fundacoes;

// Estaca do bloco pela sondagem (formato 64, ADR 0288): tipo, comprimento e N de metro em metro.
public sealed partial class FoundationsViewModel
{
    private double _soilCapacity;

    public IReadOnlyList<Choice<PileType>> PileTypes => field ??= [.. Enum.GetValues<PileType>().Select(t => new Choice<PileType>(_l[$"foundations.pile.{t}"], t))];

    [ObservableProperty] private Choice<PileType>? _pileType;
    [ObservableProperty] private string _pileLength = "";

    /// <summary>Uma linha por metro, a primeira a 1 m do terreno: N e o solo ("12 areia siltosa").</summary>
    [ObservableProperty] private string _pileSpt = "";

    /// <summary>Capacidade pelos dois métodos, da última verificação.</summary>
    [ObservableProperty] private string _pileSoilText = "";

    private string SoilName(SoilType soil) => _l[$"foundations.soil.{soil}"];

    private void ShowPile(PileDesign? pile)
    {
        PileType = PileTypes.FirstOrDefault(c => c.Value == pile?.Type);
        PileLength = pile is null ? "" : Num(pile.Length);
        PileSpt = pile is null ? "" : string.Join("\n", pile.Spt.Select(r => $"{r.N} {SoilName(r.Soil)}"));
        // A capacidade é da fundação de antes: o botão espera a próxima verificação.
        (_soilCapacity, PileSoilText) = (0, "");
        UseSoilCapacityCommand.NotifyCanExecuteChanged();
    }

    // Nula quando está certo (sem comprimento nem sondagem, a estaca fica só com a carga digitada); senão, a mensagem de erro.
    private string? ReadPile(out PileDesign? pile)
    {
        pile = null;
        var lines = string.IsNullOrWhiteSpace(PileSpt) ? [] : PileSpt.TrimEnd().Split('\n', StringSplitOptions.TrimEntries); // linha vazia no meio mudaria a profundidade das de baixo: erro
        if (lines.Length == 0 && string.IsNullOrWhiteSpace(PileLength))
            return null;
        if (PileType is not { } type || Parse(PileLength) is not > 0 || lines.Length == 0)
            return _l["foundations.pile.error"];
        var names = Enum.GetValues<SoilType>().ToDictionary(SoilName, s => s, StringComparer.CurrentCultureIgnoreCase);
        var readings = new List<SptReading>();
        foreach (var (line, i) in lines.Select((l, i) => (l, i)))
        {
            var parts = line.Split((char[])[' ', '\t', ';'], 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || !names.TryGetValue(parts[1], out var soil))
                return _l.Format("foundations.pile.errorLine", i + 1, line, string.Join(", ", names.Keys));
            readings.Add(new(n, soil));
        }

        pile = new(type.Value, Parse(PileLength)!.Value, readings);
        return null;
    }

    private void ShowPileCapacity(Foundation f)
    {
        var soil = f.Pile is { } pile && f.PileDiameter is { } d ? PileSoilCapacity.Estimate(pile, d, (f.FillHeight ?? 0) + f.H) : null;
        _soilCapacity = soil?.Min(m => m.Allowable) ?? 0;
        PileSoilText = soil is null ? "" : string.Join("\n", soil.Select(m => _l.Format("foundations.pile.result", m.Method, Num(Math.Round(m.Tip)), Num(Math.Round(m.Shaft)), Num(Math.Floor(m.Allowable)))));
        UseSoilCapacityCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Põe no campo a menor das duas cargas admissíveis da sondagem e verifica de novo.</summary>
    [RelayCommand(CanExecute = nameof(HasSoilCapacity))]
    private void UseSoilCapacity()
    {
        PileCapacity = Num(Math.Floor(_soilCapacity));
        CheckCommand.Execute(null);
    }

    private bool HasSoilCapacity() => _soilCapacity >= 1;
}
