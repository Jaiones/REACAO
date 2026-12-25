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
/// (5.5), desprendimento de vórtices de seção circular (Seção 10), fios e cabos (Tabela 29) e repartição da força nas
/// faces de torre reticulada (Tabela 30). O q vem do vento do projeto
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
        CableKinds = new[] { "smooth", "galvanized", "stranded" }.Select((k, i) => new Choice<int>(l["windtools.cable." + k], i)).ToList();
        TowerWinds = Enum.GetValues<TowerWind>().Select(t => new Choice<TowerWind>(l["windtools.tower." + t], t)).ToList();
        VortexShapes = new[] { "circle", "plateAlong", "plateAcross", "rectangle" }.Concat(Enum.GetNames<StrouhalSection>())
            .Select(k => new Choice<string>(l["windtools.vortex.shape." + k], k)).ToList();
        _vortexShape = VortexShapes[0];
        _cableKind = CableKinds[0];
        _towerWind = TowerWinds[0];
    }

    public IReadOnlyList<Choice<int>> CableKinds { get; }

    /// <summary>Seções do Strouhal (Tabela 33): círculo, placa, retângulo e as seções compostas.</summary>
    public IReadOnlyList<Choice<string>> VortexShapes { get; }

    public IReadOnlyList<Choice<TowerWind>> TowerWinds { get; }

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
    private Choice<string> _vortexShape;

    /// <summary>Razão da seção na Tabela 33: ℓ2/ℓ1 do retângulo ou b/a das seções compostas.</summary>
    [ObservableProperty]
    private string _vortexRatio = "1";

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
            var shape = VortexShape?.Value ?? "circle";
            if (shape is "rectangle" || Enum.IsDefined(typeof(StrouhalSection), shape) && shape != nameof(StrouhalSection.EqualAngle))
            {
                if (!TryNumber(VortexRatio, out var ratio0) || ratio0 <= 0)
                {
                    VortexResult = _l["windtools.error.vortex"];
                    return;
                }
            }

            TryNumber(VortexRatio, out var ratio);
            var st = shape switch
            {
                "circle" => v.StrouhalCircle,
                "plateAlong" => v.StrouhalPlate(true),
                "plateAcross" => v.StrouhalPlate(false),
                "rectangle" => v.StrouhalRectangle(ratio),
                _ => v.StrouhalSection(Enum.Parse<StrouhalSection>(shape), ratio),
            };
            var vcr = VortexShedding.CriticalSpeed(f, d, st);
            var lines = new List<string>
            {
                _l.Format(v.NeedsCheck(h, d) ? "windtools.vortex.slender" : "windtools.vortex.stocky", (h / d).ToString("0.#", c)),
                _l.Format("windtools.vortex.vcr", st.ToString("0.00", c), vcr.ToString("0.0", c), f.ToString("0.###", c), d.ToString("0.###", c)),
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

            if (shape == "circle")
            {
                var r = v.CircularResponse(f, d, h, m, zeta);
                lines.Add(_l.Format("windtools.vortex.response", r.Reynolds.ToString("0.00E+0", c), r.K.ToString("0.000", c),
                    (r.PeakDisplacement * 1000).ToString("0.0", c), r.EquivalentLoad.ToString("0.000", c)));
                lines.Add(r.Source.ToString());
            }
            else
            {
                lines.Add(_l["windtools.vortex.noResponse"]);
            }
            VortexResult = string.Join(Environment.NewLine, lines);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            VortexResult = e.Message;
        }
    }

    // Fios e cabos (8.2, Tabela 29)

    [ObservableProperty]
    private Choice<int>? _cableKind;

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
    private Choice<TowerWind>? _towerWind;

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
