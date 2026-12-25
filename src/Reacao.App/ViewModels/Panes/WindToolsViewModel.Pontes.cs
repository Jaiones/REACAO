using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Vento em pontes (Seção 11): V̄ae e P_ae com a classe (11.2.2), forças estáticas por metro de tabuleiro (11.3, Vk com o
/// S3 do Grupo 1), amortecimento (Tabela 36) e velocidades críticas mínimas (11.5). Pede o vento do projeto (V0, S1,
/// categoria, S3). O número é do Codes (BridgeWind); a tela mostra a conta.
/// </summary>
public sealed partial class WindToolsViewModel
{
    private IReadOnlyList<Choice<BridgeStructure>>? _bridgeStructures;

    public IReadOnlyList<Choice<BridgeStructure>> BridgeStructures => _bridgeStructures ??=
        Enum.GetValues<BridgeStructure>().Select(s => new Choice<BridgeStructure>(_l["windtools.bridge.structure." + s], s)).ToList();

    [ObservableProperty]
    private Choice<BridgeStructure>? _bridgeStructure;

    /// <summary>Cota do tabuleiro acima do terreno (m).</summary>
    [ObservableProperty]
    private string _bridgeHeight = "15";

    [ObservableProperty]
    private string _bridgeWidth = "12";

    /// <summary>Altura equivalente Heq do tabuleiro (m).</summary>
    [ObservableProperty]
    private string _bridgeDepth = "2,5";

    [ObservableProperty]
    private string _bridgeSpan = "40";

    /// <summary>Massa por metro de tabuleiro (kg/m).</summary>
    [ObservableProperty]
    private string _bridgeMass = "15000";

    /// <summary>Frequência do 1º modo de flexão vertical (Hz).</summary>
    [ObservableProperty]
    private string _bridgeFrequency = "2";

    [ObservableProperty]
    private bool _bridgeTruss;

    [ObservableProperty]
    private bool _bridgeSimplifiedLift;

    [ObservableProperty]
    private string _bridgeResult = "";

    private BridgeDeckLoads? _bridgeLoads;

    /// <summary>
    /// Lança as forças por metro (11.3) nas barras selecionadas do tabuleiro: quatro casos de vento (dois lados, sustentação
    /// para cima e para baixo) no grupo alternativo do vento nas barras, com desfazer.
    /// </summary>
    [RelayCommand]
    private void ApplyBridge()
    {
        CalculateBridge();
        if (_bridgeLoads is not { } f)
            return;

        var ids = SelectedMembers?.Invoke() ?? [];
        if (ids.Count == 0 || Document is null || Run is null)
        {
            BridgeResult += Environment.NewLine + _l["windtools.members.none"];
            return;
        }

        try
        {
            var c = _l.Culture;
            var members = ModelBridge.ToModel(Document()).Members.Where(m => ids.Contains(m.Id)).ToList();
            var made = BridgeWind.DeckCases(_l["windtools.bridge.case"], members, f);
            var description = _l.Format("windtools.bridge.caseDescription", f.Fx.ToString("0.00", c), f.FzUp.ToString("0.00", c),
                f.FzDown.ToString("0.00", c), f.Torsion.ToString("0.00", c), f.Fy.ToString("0.00", c));
            foreach (var m in made)
                m.Case.Description = description;
            Run(WindEdits.AddMemberCases(made.Select(m => m.Case).ToList()));
            BridgeResult = string.Join(Environment.NewLine,
                new[] { BridgeResult, _l.Format("windtools.bridge.applied", made.Count, string.Join("; ", made.Select(m => m.Case.Name))) }
                    .Concat(made[0].Warnings));
        }
        catch (ArgumentException e)
        {
            BridgeResult += Environment.NewLine + e.Message;
        }
    }

    [RelayCommand]
    private void CalculateBridge()
    {
        _bridgeLoads = null;
        BridgeResult = "";
        if (!TryNumber(BridgeHeight, out var z) || !TryNumber(BridgeWidth, out var b) || !TryNumber(BridgeDepth, out var heq)
            || !TryNumber(BridgeSpan, out var lp) || !TryNumber(BridgeMass, out var m) || !TryNumber(BridgeFrequency, out var fv)
            || z <= 0 || b <= 0 || heq <= 0 || lp <= 0 || m <= 0 || fv <= 0)
        {
            BridgeResult = _l["windtools.error.bridge"];
            return;
        }

        var w = wind();
        if (w is null || !(w.V0 > 0))
        {
            BridgeResult = _l["windtools.error.noWind"];
            return;
        }

        try
        {
            var c = _l.Culture;
            var code = Code(w);
            var bw = new BridgeWind(code);
            var cat = Enum.Parse<TerrainCategory>(w.Category);
            var s3 = code.S3(w.S3Group).Value;
            var vae = bw.MeanHourlySpeed(w.V0, w.S1, s3, cat, z);
            var pae = bw.Susceptibility(b, m, lp, fv, vae);
            var cls = bw.SusceptibilityClass(pae);
            var buildingClass = w.BuildingClass is null ? code.ClassFor(lp) : Enum.Parse<BuildingClass>(w.BuildingClass);
            var s2 = code.S2(cat, buildingClass, z).Value;
            var s3g1 = code.S3(1).Value;
            var vk = code.CharacteristicSpeed(w.V0, w.S1, s2, s3g1);
            var f = bw.DeckLoads(vk, b, heq, BridgeTruss, BridgeSimplifiedLift);
            _bridgeLoads = f;
            var structure = BridgeStructure?.Value ?? Reacao.Codes.Wind.BridgeStructure.ReinforcedConcrete;
            string N(double v, string fmt = "0.00") => v.ToString(fmt, c);
            var lines = new List<string>
            {
                _l.Format("windtools.bridge.vae", N(w.V0, "0.#"), N(w.S1), N(s3), N(z, "0.#"), N(vae, "0.0")),
                _l.Format("windtools.bridge.pae", N(b, "0.##"), N(m, "0"), N(lp, "0.##"), N(fv, "0.###"), N(pae, "0.0000"), cls),
                _l[cls switch { 1 => "windtools.bridge.class1", 2 => "windtools.bridge.class2", _ => "windtools.bridge.class3" }],
                _l.Format("windtools.bridge.vk", N(s2, "0.000"), N(s3g1), N(vk, "0.0")),
                _l.Format("windtools.bridge.coefficients", N(b / heq, "0.##"), N(f.Cx, "0.000"), N(f.CzUp, "0.000"), N(f.CzDown, "0.000")),
                _l.Format("windtools.bridge.forces", N(f.Fx, "0.00"), N(f.FzUp, "0.00"), N(f.FzDown, "0.00"), N(f.Torsion, "0.00"), N(f.Fy, "0.00"),
                    BridgeTruss ? "50" : "25"),
                _l.Format("windtools.bridge.damping", _l["windtools.bridge.structure." + structure], N(bw.Damping(structure) * 100, "0.0#")),
                _l.Format(fv >= 5 ? "windtools.bridge.vortexExempt" : "windtools.bridge.vortex",
                    N(bw.RequiredCriticalSpeed(BridgeInstability.VortexShedding, w.V0, w.S1, s3, cat, z), "0.0"), N(fv, "0.###")),
                _l.Format("windtools.bridge.critical", N(bw.RequiredCriticalSpeed(BridgeInstability.Galloping, w.V0, w.S1, s3, cat, z), "0.0"),
                    N(bw.RequiredCriticalSpeed(BridgeInstability.Flutter, w.V0, w.S1, s3, cat, z), "0.0")),
                code.Designation + ":" + code.Edition + ", " + _l["windtools.bridge.source"],
            };
            BridgeResult = string.Join(Environment.NewLine, lines);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException)
        {
            BridgeResult = e.Message;
        }
    }
}
