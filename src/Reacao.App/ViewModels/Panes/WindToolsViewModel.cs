using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Cálculos avulsos de vento da NBR 6123, fora do gerador de casos: muros e placas (Tabela 23). O q vem do vento do projeto
/// (V0, S1, categoria e S3 gravados) na cota do topo, ou do valor digitado. O número é do Codes; a tela só lê e mostra.
/// </summary>
public sealed partial class WindToolsViewModel(Localizer l, Func<WindSettings?> wind) : ObservableObject
{
    private readonly Localizer _l = l;

    [ObservableProperty]
    private string _wallLength = "10";

    [ObservableProperty]
    private string _wallHeight = "2,5";

    [ObservableProperty]
    private string _wallGap = "0";

    [ObservableProperty]
    private bool _wallEndPlates;

    /// <summary>q digitado (kN/m²); vazio = pelo vento do projeto.</summary>
    [ObservableProperty]
    private string _wallQ = "";

    [ObservableProperty]
    private string _wallResult = "";

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static Nbr6123 Code(WindSettings? w) => w?.Edition == "NBR6123:1988" ? Nbr6123.Edition1988 : Nbr6123.Edition2023;

    /// <summary>q (kN/m²) digitado ou do vento do projeto na cota z; nulo com a mensagem quando não dá.</summary>
    private double? Pressure(string typed, double z, double largest, out string error)
    {
        error = "";
        if (typed.Trim().Length > 0)
        {
            if (TryNumber(typed, out var q) && q > 0)
                return q;
            error = _l["windtools.error.q"];
            return null;
        }

        var w = wind();
        if (w is null || !(w.V0 > 0))
        {
            error = _l["windtools.error.noWind"];
            return null;
        }

        var code = Code(w);
        var cls = w.BuildingClass is null ? code.ClassFor(largest) : Enum.Parse<BuildingClass>(w.BuildingClass);
        var s2 = code.S2(Enum.Parse<TerrainCategory>(w.Category), cls, z).Value;
        return code.DynamicPressure(code.CharacteristicSpeed(w.V0, w.S1, s2, code.S3(w.S3Group).Value));
    }

    [RelayCommand]
    private void CalculateWall()
    {
        WallResult = "";
        if (!TryNumber(WallLength, out var l) || !TryNumber(WallHeight, out var h) || !TryNumber(WallGap, out var gap) || l <= 0 || h <= 0 || gap < 0)
        {
            WallResult = _l["windtools.error.dimensions"];
            return;
        }

        if (Pressure(WallQ, gap + h, Math.Max(l, h), out var error) is not { } q)
        {
            WallResult = error;
            return;
        }

        try
        {
            var c = _l.Culture;
            var forces = Code(wind()).Coefficients.WallOrPlate(l, h, gap, WallEndPlates);
            var lines = forces.Select(f =>
                _l.Format("windtools.wall.line", f.AlphaDegrees.ToString("0", c), f.Cf.ToString("0.00", c),
                    (f.Cf * q * l * h).ToString("0.0", c), (f.EccentricityOverLength * l).ToString("0.00", c)));
            WallResult = string.Join(Environment.NewLine,
                new[] { _l.Format("windtools.q", q.ToString("0.000", c), (gap + h).ToString("0.##", c)) }.Concat(lines).Append(forces[0].Source.ToString()));
        }
        catch (ArgumentOutOfRangeException e)
        {
            WallResult = e.Message;
        }
    }
}
