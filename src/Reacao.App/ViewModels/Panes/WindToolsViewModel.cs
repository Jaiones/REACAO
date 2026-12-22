using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Cálculos avulsos de vento da NBR 6123, fora do gerador de casos: muros e placas (Tabela 23), mudança de rugosidade
/// (5.5) e desprendimento de vórtices de seção circular (Seção 10). O q vem do vento do projeto
/// (V0, S1, categoria e S3 gravados) na cota do topo, ou do valor digitado. O número é do Codes; a tela só lê e mostra.
/// </summary>
public sealed partial class WindToolsViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly Func<WindSettings?> wind;

    public WindToolsViewModel(Localizer l, Func<WindSettings?> wind)
    {
        _l = l;
        this.wind = wind;
        Categories = Enum.GetNames<TerrainCategory>().Select(c => new Choice<string>(l["wind.category." + c], c)).ToList();
        Classes = Enum.GetNames<BuildingClass>().Select(c => new Choice<string>(l["wind.class." + c], c)).ToList();
        var w = wind();
        _localCategory = Categories.FirstOrDefault(c => c.Value == w?.Category) ?? Categories[1];
        _farCategory = Categories[Math.Min(Array.IndexOf(Enum.GetNames<TerrainCategory>(), _localCategory.Value) + 2, Categories.Count - 1)];
        _roughClass = Classes.FirstOrDefault(c => c.Value == w?.BuildingClass) ?? Classes[0];
    }

    public IReadOnlyList<Choice<string>> Categories { get; }

    public IReadOnlyList<Choice<string>> Classes { get; }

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

    // Mudança de rugosidade (5.5)

    [ObservableProperty]
    private Choice<string> _farCategory;

    [ObservableProperty]
    private Choice<string> _localCategory;

    [ObservableProperty]
    private Choice<string> _roughClass;

    [ObservableProperty]
    private string _roughDistance = "500";

    [ObservableProperty]
    private string _roughHeight = "10";

    [ObservableProperty]
    private string _roughResult = "";

    [RelayCommand]
    private void CalculateRoughness()
    {
        RoughResult = "";
        if (!TryNumber(RoughDistance, out var x) || !TryNumber(RoughHeight, out var z) || x <= 0 || z <= 0)
        {
            RoughResult = _l["windtools.error.rough"];
            return;
        }

        try
        {
            var c = _l.Culture;
            var w = wind();
            var code = Code(w);
            var (far, local) = (Enum.Parse<TerrainCategory>(FarCategory.Value), Enum.Parse<TerrainCategory>(LocalCategory.Value));
            var cls = Enum.Parse<BuildingClass>(RoughClass.Value);
            var s2 = code.S2AfterRoughnessChange(far, local, x, cls, z);
            var lines = new List<string>
            {
                _l.Format("windtools.rough.s2", s2.Value.ToString("0.000", c), code.S2(local, cls, z).Value.ToString("0.000", c),
                    code.S2(far, cls, z).Value.ToString("0.000", c)),
            };
            if (w is { V0: > 0 })
            {
                var vk = code.CharacteristicSpeed(w.V0, w.S1, s2.Value, code.S3(w.S3Group).Value);
                lines.Add(_l.Format("windtools.rough.q", vk.ToString("0.0", c), code.DynamicPressure(vk).ToString("0.000", c)));
            }

            lines.Add(s2.Source.ToString());
            RoughResult = string.Join(Environment.NewLine, lines);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            RoughResult = e.Message;
        }
    }

    // Desprendimento de vórtices, seção circular (Seção 10)

    [ObservableProperty]
    private string _vortexHeight = "30";

    [ObservableProperty]
    private string _vortexDiameter = "1";

    [ObservableProperty]
    private string _vortexFrequency = "1";

    /// <summary>Massa por metro no terço superior (kg/m).</summary>
    [ObservableProperty]
    private string _vortexMass = "300";

    [ObservableProperty]
    private string _vortexDamping = "0,01";

    [ObservableProperty]
    private string _vortexResult = "";

    [RelayCommand]
    private void CalculateVortex()
    {
        VortexResult = "";
        if (!TryNumber(VortexHeight, out var h) || !TryNumber(VortexDiameter, out var d) || !TryNumber(VortexFrequency, out var f)
            || !TryNumber(VortexMass, out var m) || !TryNumber(VortexDamping, out var zeta) || h <= 0 || d <= 0 || f <= 0 || m <= 0 || zeta <= 0)
        {
            VortexResult = _l["windtools.error.vortex"];
            return;
        }

        try
        {
            var c = _l.Culture;
            var w = wind();
            var v = new VortexShedding(Code(w));
            var vcr = VortexShedding.CriticalSpeed(f, d, v.StrouhalCircle);
            var lines = new List<string>
            {
                _l.Format(v.NeedsCheck(h, d) ? "windtools.vortex.slender" : "windtools.vortex.stocky", (h / d).ToString("0.#", c)),
                _l.Format("windtools.vortex.vcr", v.StrouhalCircle.ToString("0.00", c), vcr.ToString("0.0", c)),
            };
            if (w is { V0: > 0 })
            {
                // Cota do topo: a velocidade média é a maior da torre, a favor da segurança na dispensa.
                var category = Enum.Parse<TerrainCategory>(w.Category);
                var (s1, s3) = (w.S1, Code(w).S3(w.S3Group).Value);
                var vm = v.MeanSpeed(w.V0, s1, s3, category, h);
                lines.Add(_l.Format(v.Exempt(vcr, w.V0, s1, s3, category, h) ? "windtools.vortex.exempt" : "windtools.vortex.notExempt",
                    vm.ToString("0.0", c)));
            }

            var r = v.CircularResponse(f, d, h, m, zeta);
            lines.Add(_l.Format("windtools.vortex.response", r.Reynolds.ToString("0.00E+0", c), r.K.ToString("0.000", c),
                (r.PeakDisplacement * 1000).ToString("0.0", c), r.EquivalentLoad.ToString("0.000", c)));
            lines.Add(r.Source.ToString());
            VortexResult = string.Join(Environment.NewLine, lines);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            VortexResult = e.Message;
        }
    }
}
