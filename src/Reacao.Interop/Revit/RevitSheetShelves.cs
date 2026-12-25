namespace Reacao.Interop.Revit;

/// <summary>Fileiras de peças numa folha, da esquerda para a direita e de cima para baixo, na ordem em que chegam (mm).</summary>
public sealed class RevitSheetShelves(double width, double height, double gap)
{
    private const double Slack = 1e-6;
    private double _x, _top, _row;

    public bool Empty { get; private set; } = true;

    /// <summary>Distância do canto de cima à esquerda do campo ao da peça; nula se ela não cabe no que resta da folha.</summary>
    public (double X, double Down)? Place(double wide, double high)
    {
        var (x, top, row) = (_x, _top, _row);
        if (x > 0 && x + wide > width + Slack)
            (x, top, row) = (0, top + row + gap, 0);
        if (x + wide > width + Slack || top + high > height + Slack)
            return null;
        (_x, _top, _row, Empty) = (x + wide + gap, top, Math.Max(row, high), false);
        return (x, top);
    }
}
