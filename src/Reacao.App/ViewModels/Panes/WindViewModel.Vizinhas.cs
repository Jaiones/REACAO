using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma edificação vizinha da lista, com o texto para a tela.</summary>
public sealed record NeighborRow(int Index, string Text);

/// <summary>
/// Edificações vizinhas (formato 41, ADR 0265) na tela de vento: blocos retangulares dados pelo canto, largura em X,
/// profundidade em Y e altura, com a base na cota mais baixa do modelo. O gerador de vento tira deles o lado e o
/// afastamento (NBR 6123 6.4.4) e o túnel virtual os põe como sólidos.
/// shortcut: só retângulo alinhado aos eixos; contorno qualquer quando alguém pedir (o registro já aceita polígono).
/// </summary>
public sealed partial class WindViewModel
{
    public ObservableCollection<NeighborRow> Neighbors { get; } = [];

    [ObservableProperty] private string _neighborX = "";
    [ObservableProperty] private string _neighborY = "";
    [ObservableProperty] private string _neighborWidth = "";
    [ObservableProperty] private string _neighborDepth = "";
    [ObservableProperty] private string _neighborHeight = "";
    [ObservableProperty] private string _neighborError = "";

    private void RefreshNeighbors()
    {
        Neighbors.Clear();
        var c = _l.Culture;
        string N(double v) => v.ToString("0.##", c);
        for (var i = 0; i < _document.NeighborBuildings.Count; i++)
        {
            var b = _document.NeighborBuildings[i];
            var (x0, x1) = (b.Footprint.Min(p => p.X), b.Footprint.Max(p => p.X));
            var (y0, y1) = (b.Footprint.Min(p => p.Y), b.Footprint.Max(p => p.Y));
            Neighbors.Add(new NeighborRow(i, _l.Format("wind.neighbor.row", i + 1, N(x0), N(y0), N(x1 - x0), N(y1 - y0), N(b.Height))));
        }
    }

    private EditCommand SetNeighbors(IEnumerable<NeighborBuilding> list) =>
        new("edit.setNeighbors", d => d with { NeighborBuildings = [.. list] });

    [RelayCommand]
    private void AddNeighbor()
    {
        double? Read(string text) => double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
        if (Read(NeighborX) is not { } x || Read(NeighborY) is not { } y || Read(NeighborWidth) is not { } w || w <= 0
            || Read(NeighborDepth) is not { } dy || dy <= 0 || Read(NeighborHeight) is not { } h)
        {
            NeighborError = _l["wind.neighbor.error"];
            return;
        }

        var z = _document.Nodes.Count > 0 ? _document.Nodes.Values.Min(n => n.Z) : 0;
        var b = new NeighborBuilding([new(x, y, z), new(x + w, y, z), new(x + w, y + dy, z), new(x, y + dy, z)], h);
        if (b.Validate() is [var error, ..])
        {
            NeighborError = error;
            return;
        }

        NeighborError = "";
        _run(SetNeighbors(_document.NeighborBuildings.Add(b)));
    }

    [RelayCommand]
    private void RemoveNeighbor(int index)
    {
        if (index >= 0 && index < _document.NeighborBuildings.Count)
            _run(SetNeighbors(_document.NeighborBuildings.RemoveAt(index)));
    }
}
