using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Cálculos avulsos de vento da NBR 6123, fora do gerador de casos: muros e placas (Tabela 23). O q vem do vento do projeto
/// (V0, S1, categoria e S3 gravados) na cota do topo, ou do valor digitado. O número é do Codes; a tela só lê e mostra.
/// </summary>
public sealed partial class WindToolsViewModel(Localizer l, Func<WindSettings?> wind) : ObservableObject
{
    private readonly Localizer _l = l;

    public IReadOnlyList<Choice<int>> CableKinds { get; } =
        new[] { "smooth", "galvanized", "stranded" }.Select((k, i) => new Choice<int>(l["windtools.cable." + k], i)).ToList();

    public IReadOnlyList<Choice<TowerWind>> TowerWinds { get; } =
        Enum.GetValues<TowerWind>().Select(t => new Choice<TowerWind>(l["windtools.tower." + t], t)).ToList();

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

    // Fios e cabos (8.2, Tabela 29)

    [ObservableProperty]
    private Choice<int>? _cableKind = new(l["windtools.cable.smooth"], 0);

    /// <summary>Diâmetro em mm, como o catálogo do fabricante dá.</summary>
    [ObservableProperty]
    private string _cableDiameter = "12";

    [ObservableProperty]
    private string _cableStrand = "0,04";

    [ObservableProperty]
    private string _cableHeight = "10";

    [ObservableProperty]
    private string _cableAngle = "90";

    [ObservableProperty]
    private string _cableQ = "";

    [ObservableProperty]
    private string _cableResult = "";

    [RelayCommand]
    private void CalculateCable()
    {
        CableResult = "";
        if (!TryNumber(CableDiameter, out var dmm) || !TryNumber(CableHeight, out var z) || !TryNumber(CableAngle, out var alpha)
            || !TryNumber(CableStrand, out var strand) || dmm <= 0 || z <= 0 || alpha is < 0 or > 90 || strand <= 0)
        {
            CableResult = _l["windtools.error.cable"];
            return;
        }

        if (Pressure(CableQ, z, z, out var error) is not { } q)
        {
            CableResult = error;
            return;
        }

        try
        {
            var c = _l.Culture;
            var code = Code(wind());
            var mw = new MemberWind(code);
            var d = dmm / 1000;
            var vk = Math.Sqrt(q / code.DynamicPressure(1)); // Re pede Vk; vale também para o q digitado
            var kind = CableKind?.Value ?? 0;
            var ca = kind == 2 ? mw.StrandedCable(strand, vk, d) : mw.Wire(kind == 1, vk, d);
            var fa = MemberWind.CableForce(ca, q, d, alpha);
            CableResult = string.Join(Environment.NewLine,
                _l.Format("windtools.q", q.ToString("0.000", c), z.ToString("0.##", c)),
                _l.Format("windtools.cable.line", ca.ToString("0.00", c), (fa * 1000).ToString("0.0", c)));
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            CableResult = e.Message;
        }
    }

    // Torre reticulada: repartição nas faces (Tabela 30)

    [ObservableProperty]
    private Choice<TowerWind>? _towerWind = new(l["windtools.tower.SquareFace"], Reacao.Codes.Wind.TowerWind.SquareFace);

    [ObservableProperty]
    private string _towerForce = "10";

    [ObservableProperty]
    private string _towerEta = "0";

    [ObservableProperty]
    private string _towerResult = "";

    [RelayCommand]
    private void CalculateTower()
    {
        TowerResult = "";
        if (!TryNumber(TowerForce, out var fa) || !TryNumber(TowerEta, out var eta) || fa <= 0)
        {
            TowerResult = _l["windtools.error.tower"];
            return;
        }

        try
        {
            var c = _l.Culture;
            var (n, t, source) = new MemberWind(Code(wind())).TowerFaces(TowerWind?.Value ?? Reacao.Codes.Wind.TowerWind.SquareFace, eta);
            string[] names = ["I", "II", "III", "IV"];
            var lines = n.Select((v, i) => _l.Format("windtools.tower.line", names[i], (v * fa).ToString("0.00", c), (t[i] * fa).ToString("0.00", c)));
            TowerResult = string.Join(Environment.NewLine, lines.Append(source.ToString()));
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            TowerResult = e.Message;
        }
    }
}
