using System.Collections.ObjectModel;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Laje maciça: momentos de cálculo (kN·m/m) e armaduras adotadas (cm²/m) por face e direção, já formatados.</summary>
public sealed record SlabRow(string Slab, string Thickness, string MdBottom, string MdTop, string AsBottom, string AsTop, string AsMin, string Status);

/// <summary>Parede de concreto: armaduras (cm²/m) na ordem das duas faces, já formatadas.</summary>
public sealed record WallCheckRow(string Wall, string Thickness, string Faces, string Vertical, string Horizontal, string Bars, string Compression, string Crack, string Deflection, string Shear, string Fire, string Status);

/// <summary>Nervurada, treliçada ou vigota: a nervura mais solicitada, por nervura (kN·m, kN, cm²), já formatada.</summary>
public sealed record RibbedRow(string Slab, string Type, string Ribs, string MdPositive, string AsPositive, string MdNegative, string AsNegative,
    string Vd, string Shear, string Status);

/// <summary>Punção num pilar sob a laje: τ nos contornos C e C' e a armadura de punção por contorno, já formatados.</summary>
public sealed record PunchingCheckRow(int Member, string Slab, string Position, string Fsd, string TauC, string TauC1, string Asw,
    double Utilization, string Combination, string Status)
{
    /// <summary>Disposição dos conectores: linhas, conectores por linha, bitola, s0 e sr.</summary>
    public string Studs { get; init; } = "";
}

/// <summary>Steel deck: a faixa que governa (Anexo N da NBR 8800), já formatada.</summary>
public sealed record DeckRow(string Slab, string Sheet, string Strips, string Span, string Governing, string Combination, string Utilization, string Status);

/// <summary>Laje maciça em serviço: flecha e fissuras já formatadas (mm).</summary>
public sealed record SlabServiceCheckRow(string Slab, string Deflection, string Factors, string Wk, string Status);

/// <summary>Laje em situação de incêndio (NBR 15200): medidas e mínimos em mm, já formatados.</summary>
public sealed record SlabFireCheckRow(string Slab, string Table, string Height, string Rib, string C1, string Status);

/// <summary>Vibração de uma laje (NBR 6118, 23.3): frequências em Hz, já formatadas.</summary>
public sealed record SlabFloorCheckRow(string Slab, string Frequency, string Limit, string Status);

/// <summary>Linha do radier: tensão no solo, área comprimida e recalque, já formatados.</summary>
public sealed record RaftSoilCheckRow(string Slab, string Combination, string Pressure, string Contact, string Settlement, string Status);

/// <summary>Laje protendida: tensões da pior seção de uma situação (MPa), já formatadas.</summary>
public sealed record PrestressCheckRow(string Slab, string Situation, string Combination, string Stresses, string Limits, string Utilization, string Status);

/// <summary>ELU ou ELS-W de uma faixa de laje protendida, na estação que governa.</summary>
public sealed record PrestressDesignRow(string Slab, string Check, string Where, string Combination, string Value, string Status);

// Abas Lajes e Punção da tela do concreto (pendência da Interface B): as contas vêm de SlabChecks (Reacao.Editor).
public sealed partial class MemberChecksViewModel
{
    public ObservableCollection<SlabRow> SlabRows { get; } = [];

    public ObservableCollection<PunchingCheckRow> PunchingRows { get; } = [];

    public ObservableCollection<RibbedRow> RibbedRows { get; } = [];

    /// <summary>A tabela das nervuradas só aparece quando o modelo tem alguma.</summary>
    public bool HasRibbed => RibbedRows.Count > 0;

    /// <summary>Lajes de steel deck; a grade só aparece quando o modelo tem alguma.</summary>
    public ObservableCollection<DeckRow> DeckRows { get; } = [];

    public bool HasDeck => DeckRows.Count > 0;

    /// <summary>Steel deck na faixa do aço, abaixo da lista das barras (no concreto ele fica na aba Lajes).</summary>
    public bool ShowSteelDeck => !IsConcrete && HasDeck;

    /// <summary>Flecha e fissuração das lajes maciças (SlabChecks.Serviceability).</summary>
    public ObservableCollection<SlabServiceCheckRow> ServiceRows { get; } = [];

    public bool HasService => ServiceRows.Count > 0;

    /// <summary>Incêndio das lajes (SlabChecks.Fire); a grade só aparece com o TRRF no critério.</summary>
    public ObservableCollection<SlabFireCheckRow> FireRows { get; } = [];

    public bool HasFire => FireRows.Count > 0;

    private void FillFire(IReadOnlyList<SlabFireRow> rows)
    {
        FireRows.Clear();
        string Pair(double have, double need) => $"{(have * 1000).ToString("0.#", _l.Culture)} / {(need * 1000).ToString("0.#", _l.Culture)}";
        foreach (var r in rows)
        {
            var name = string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name;
            FireRows.Add(r.Error is { } e ? new(name, "", "", "", "", e)
                : new(name, r.Kind, Pair(r.Height, r.HeightNeeded), r.RibWidth is { } b ? Pair(b, r.RibWidthNeeded!.Value) : "", Pair(r.C1, r.C1Needed), _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        }

        OnPropertyChanged(nameof(HasFire));
    }

    /// <summary>Vibração das lajes (SlabChecks.Vibration); a grade só aparece com a frequência crítica no critério.</summary>
    public ObservableCollection<SlabFloorCheckRow> FloorRows { get; } = [];

    public bool HasFloor => FloorRows.Count > 0;

    private void FillFloor(IReadOnlyList<SlabFrequencyRow> rows)
    {
        FloorRows.Clear();
        foreach (var r in rows)
            FloorRows.Add(new(string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, r.Error is null ? (r.AtLeast ? "> " : "") + r.Frequency.ToString("0.0", _l.Culture) : "",
                r.Limit.ToString("0.0", _l.Culture), r.Error ?? _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        OnPropertyChanged(nameof(HasFloor));
    }

    /// <summary>Tensão no solo dos radiers (SlabChecks.RaftSoil); a grade só aparece quando há laje com solo.</summary>
    public ObservableCollection<RaftSoilCheckRow> RaftRows { get; } = [];

    public bool HasRafts => RaftRows.Count > 0;

    private void FillRafts(IReadOnlyList<RaftSoilRow> rows)
    {
        RaftRows.Clear();
        var c = _l.Culture;
        foreach (var r in rows)
            RaftRows.Add(new(string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, r.Combination,
                $"{r.Pressure.ToString("0.0", c)} / {(r.Limit > 0 ? r.Limit.ToString("0.0", c) : "—")}", $"{(r.Contact * 100).ToString("0", c)} %",
                (r.Settlement * 1000).ToString("0.0", c), r.Error ?? _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        OnPropertyChanged(nameof(HasRafts));
    }

    private IEnumerable<ElementStatusRow> RaftStatus(IReadOnlyList<RaftSoilRow> rows) => rows.Where(r => !r.Ok).Select(r => new ElementStatusRow(
        string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, _l["concrete.status.kind." + (r.Error is null ? "Fails" : "Error")], "RADIER_SOLO",
        r.Error ?? (r.PressureOk ? _l.Format("raftSoil.contactFails", (r.Contact * 100).ToString("0", _l.Culture), r.ContactCombination)
            : _l.Format("raftSoil.pressureFails", r.Pressure.ToString("0.0", _l.Culture), r.Limit.ToString("0.0", _l.Culture), r.Combination)), null));

    /// <summary>Linhas do Status para as lajes que não atendem ou não foram verificadas à vibração.</summary>
    private IEnumerable<ElementStatusRow> FloorStatus(IReadOnlyList<SlabFrequencyRow> rows) => rows.Where(r => !r.Ok).Select(r => new ElementStatusRow(
        string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, _l["concrete.status.kind." + (r.Error is null ? "Fails" : "Note")], "LAJE_VIBRACAO",
        r.Error ?? _l.Format("slabFloor.fails", r.Frequency.ToString("0.0", _l.Culture), r.Limit.ToString("0.0", _l.Culture)), null));

    /// <summary>Linhas do Status para as lajes que não atendem ou não foram verificadas em incêndio.</summary>
    /// <summary>Paredes de concreto (SlabChecks.Walls); a aba só aparece quando o modelo tem alguma.</summary>
    public ObservableCollection<WallCheckRow> WallRows { get; } = [];

    public bool HasWalls => WallRows.Count > 0;

    private void FillWalls(IReadOnlyList<WallRow> rows)
    {
        WallRows.Clear();
        var c = _l.Culture;
        string Cm2(double m2) => (m2 * 1e4).ToString("0.00", c);
        string Pair(double have, double need) => $"{(have * 1000).ToString("0.#", c)} / {(need * 1000).ToString("0.#", c)}";
        foreach (var r in rows)
            WallRows.Add(r.Error is { } e ? new(WallName(r), (r.Thickness * 100).ToString("0.#", c), "", "", "", "", "", "", "", "", "", e)
                : new(WallName(r), (r.Thickness * 100).ToString("0.#", c), $"{r.Front} / {r.Back}", $"{Cm2(r.VerticalFront)} / {Cm2(r.VerticalBack)}",
                    $"{Cm2(r.HorizontalFront)} / {Cm2(r.HorizontalBack)}", r.BarText, $"{r.Compression.ToString("0", c)} · {r.Lambda.ToString("0", c)}",
                    $"{(r.Wk * 1000).ToString("0.00", c)} / {(r.WkLimit * 1000).ToString("0.0", c)}", $"{(r.Deflection * 1000).ToString("0.0", c)} / {(r.DeflectionLimit * 1000).ToString("0.0", c)}", r.ShearUtilization.ToString("0.00", c),
                    r.Fire is not { } f ? "—" : f.Error ?? $"{Pair(f.Height, f.HeightNeeded)} · {Pair(f.C1, f.C1Needed)}",
                    r.Issue ?? _l["checks.status.Ok"]));
        OnPropertyChanged(nameof(HasWalls));
    }

    private string WallName(WallRow r) => string.IsNullOrEmpty(r.Name) ? _l.Format("slab.wall", r.Plate) : r.Name;

    private IEnumerable<ElementStatusRow> WallStatus(IReadOnlyList<WallRow> rows) => rows.Where(r => !r.Ok).Select(r => new ElementStatusRow(
        WallName(r), _l["concrete.status.kind." + (r.Error is null || r.Error.StartsWith("Não atende", StringComparison.Ordinal) ? "Fails" : "Error")], "PAREDE", r.Issue!, null));

    private IEnumerable<ElementStatusRow> FireStatus(IReadOnlyList<SlabFireRow> rows) => rows.Where(r => !r.Ok).Select(r => new ElementStatusRow(
        string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, _l["concrete.status.kind." + (r.Error is null ? "Fails" : "Note")], "LAJE_INCENDIO",
        r.Error ?? _l.Format("slabFire.fails", r.Minutes, r.Utilization.ToString("0.00", _l.Culture)), null));

    /// <summary>Tensões das lajes protendidas (SlabChecks.Prestressed).</summary>
    public ObservableCollection<PrestressCheckRow> PrestressRows { get; } = [];

    public bool HasPrestress => PrestressRows.Count > 0;

    /// <summary>ELU de flexão e ELS-W das faixas das lajes protendidas (SlabChecks.PrestressedUltimate, PrestressedCracking e PrestressedShear).</summary>
    public ObservableCollection<PrestressDesignRow> PrestressDesignRows { get; } = [];

    public bool HasPrestressDesign => PrestressDesignRows.Count > 0;

    private void FillPrestressDesign(IReadOnlyList<PrestressedUltimateRow> ultimate, IReadOnlyList<PrestressedCrackRow> cracking, IReadOnlyList<PrestressedShearRow> shear)
    {
        PrestressDesignRows.Clear();
        var c = _l.Culture;
        string N(double v, string f = "0.##") => v.ToString(f, c);
        string Where(char direction, double station, string strip, double from, double to, bool top) =>
            _l.Format("slabPrestressDesign.where", direction, N(station), to > from ? $"{strip} ({N(from)}–{N(to)} m)" : strip,
                _l[top ? "slabPrestressDesign.top" : "slabPrestressDesign.bottom"]);
        foreach (var r in PrestressDesignSummary.Ultimate(ultimate))
        {
            PrestressDesignRows.Add(new PrestressDesignRow(r.Name, _l["slabPrestressDesign.ultimate"], Where(r.Direction, r.Station, r.Strip, r.From, r.To, r.Top),
                r.Combination, _l.Format("slabPrestressDesign.ultimateValue", N(r.Md), N(r.AsPerMeter * 1e4), N(r.Result.XOverD)),
                r.Result.Error ?? _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        }

        foreach (var r in shear)
            PrestressDesignRows.Add(new PrestressDesignRow(r.Name, _l["slabPrestressDesign.shear"],
                _l.Format("slabPrestressDesign.section", r.Direction, N(r.Station), r.To > r.From ? $"{r.Strip} ({N(r.From)}–{N(r.To)} m)" : r.Strip),
                r.Combination, ShearText(r), _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));

        foreach (var r in PrestressDesignSummary.Cracking(cracking))
        {
            PrestressDesignRows.Add(new PrestressDesignRow(r.Name, _l["slabPrestressDesign.cracking"], Where(r.Direction, r.Station, r.Strip, r.From, r.To, r.Top),
                r.Combination, _l.Format("slabPrestressDesign.crackingValue", N(r.Wk * 1000), N(r.WkLimit * 1000, "0.0"), N(r.SteelStress / 1000, "0")),
                _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        }

        OnPropertyChanged(nameof(HasPrestressDesign));
    }

    private string ShearText(PrestressedShearRow r) => _l.Format("slabPrestressDesign.shearValue", r.Vsd.ToString("0.0", _l.Culture), r.Vrd1.ToString("0.0", _l.Culture))
        + (r.ThicknessOk ? "" : _l.Format("slabPrestressDesign.thin", (r.Thickness.Minimum * 100).ToString("0", _l.Culture)));

    /// <summary>Linhas do Status para as faixas protendidas que não atendem.</summary>
    private IEnumerable<ElementStatusRow> PrestressDesignStatus(IReadOnlyList<PrestressedUltimateRow> ultimate, IReadOnlyList<PrestressedCrackRow> cracking, IReadOnlyList<PrestressedShearRow> shear)
    {
        foreach (var g in ultimate.Where(r => !r.Ok).GroupBy(r => r.Plate))
        {
            var r = g.First();
            yield return new ElementStatusRow(string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, _l["concrete.status.kind.Fails"], "LAJE_PROTENDIDA_ELU", r.Result.Error!, null);
        }

        foreach (var r in shear.Where(r => !r.Ok).GroupBy(r => r.Plate).Select(g => g.MaxBy(x => x.Utilization)!))
            yield return new ElementStatusRow(r.Name, _l["concrete.status.kind.Fails"], "LAJE_PROTENDIDA_CORTANTE", ShearText(r), null);

        foreach (var g in cracking.Where(r => !r.Ok).GroupBy(r => r.Plate))
        {
            var r = g.MaxBy(x => x.Wk)!;
            yield return new ElementStatusRow(string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name, _l["concrete.status.kind.Fails"], "LAJE_PROTENDIDA_ELS_W",
                _l.Format("slabPrestressDesign.crackingValue", (r.Wk * 1000).ToString("0.##", _l.Culture), (r.WkLimit * 1000).ToString("0.0", _l.Culture),
                    (r.SteelStress / 1000).ToString("0", _l.Culture)), null);
        }
    }

    private void FillPrestress(IReadOnlyList<PrestressedSlabRow> rows)
    {
        PrestressRows.Clear();
        var c = _l.Culture;
        string Mpa(double kn) => (kn / 1000).ToString("0.00", c);
        foreach (var r in rows)
            PrestressRows.Add(new PrestressCheckRow(r.Name, $"{r.Check.Situation} ({r.Check.Item})", r.Combination,
                $"{Mpa(r.Check.Top)} / {Mpa(r.Check.Bottom)}", $"{Mpa(r.Check.CompressionLimit)} / {Mpa(r.Check.TensionLimit)}",
                r.Check.Utilization.ToString("0.00", c), _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        OnPropertyChanged(nameof(HasPrestress));
    }

    private void FillService(IReadOnlyList<SlabServiceRow> rows)
    {
        ServiceRows.Clear();
        var c = _l.Culture;
        string Mm(double m, string f = "0.0") => (m * 1000).ToString(f, c);
        foreach (var r in rows)
        {
            var name = string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name;
            ServiceRows.Add(r.Error is { } e
                ? new SlabServiceCheckRow(name, "", "", "", e)
                : new SlabServiceCheckRow(name, $"{(r.SlabDeflection is { } own ? $"{Mm(own)} / {Mm(r.SlabLimit!.Value)}; {_l["slabService.withBeams"]} " : "")}{Mm(r.Deflection)} / {Mm(r.DeflectionLimit)}{(r.Camber > 0 ? $" ({_l["slabService.camber"]} {Mm(r.Camber, "0.#")})" : "")}{(r.EarlyCracking is { } early ? $" ({_l.Format("slabService.earlyCracking", Mm(early))})" : "")}{(r.WallDeflection is { } wall ? $" ({_l["slabService.afterWall"]} {Mm(wall)} / {Mm(r.WallLimit!.Value)})" : "")}",
                    $"{r.StiffnessFactor.ToString("0.00", c)} · {r.CreepFactor.ToString("0.00", c)}", $"{Mm(r.Wk, "0.00")} / {Mm(r.WkLimit)}",
                    _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        }

        OnPropertyChanged(nameof(HasService));
    }

    private sealed record SlabResults((IReadOnlyList<SlabFlexureRow> Slabs, IReadOnlyList<RibbedSlabRow> Ribbed, IReadOnlyList<PunchingRow> Punching, IReadOnlyList<DeckSlabRow> Deck,
        IReadOnlyList<SlabServiceRow> Service, IReadOnlyList<PrestressedSlabRow> Prestress) Value);

    private (IReadOnlyList<SlabFlexureRow> Slabs, IReadOnlyList<RibbedSlabRow> Ribbed, IReadOnlyList<PunchingRow> Punching, IReadOnlyList<DeckSlabRow> Deck, IReadOnlyList<SlabServiceRow> Service, IReadOnlyList<PrestressedSlabRow> Prestress) CheckSlabs(
        ResultSet set, StructuralModel model) =>
        IsConcrete ? (SlabChecks.Flexure(model, set), SlabChecks.Ribbed(model, set), SlabChecks.PunchingChecks(model, set), SlabChecks.SteelDeck(model, set), SlabChecks.Serviceability(model, set),
            SlabChecks.Prestressed(model, set))
        // Na faixa do aço entra só o steel deck (NBR 8800, Anexo N): no prédio de aço ele não aparecia em tela nenhuma de aço.
        : ([], [], [], SlabChecks.SteelDeck(model, set), [], []);

    // A laje no 3D com a cor do memorial: vermelha com "não atende", laranja com pendência ou sem verificação completa
    // (as tabelas do memorial pintam essas linhas de laranja), verde no resto. Antes só as barras ganhavam cor.
    private IReadOnlyDictionary<int, uint>? PlateColorsOf(IReadOnlyList<(int Plate, string Name)> plates)
    {
        var fails = _l["concrete.status.kind.Fails"];
        var error = _l["concrete.status.kind.Error"];
        var note = _l["concrete.status.kind.Note"];
        var byName = _slabStatus.ToLookup(s => s.Member);
        static int Rank(uint color) => color == Bands[^1] ? 2 : color == Pending ? 1 : 0;
        var colors = new Dictionary<int, uint>();
        foreach (var (plate, name) in plates)
        {
            var rows = byName[string.IsNullOrEmpty(name) ? $"L{plate}" : name].ToList();
            var color = rows.Any(r => r.Kind == fails) ? Bands[^1]
                : rows.Any(r => r.Kind == error || r.Kind == note && (r.Code == "LAJE_SERVICO" || Reacao.Codes.Design.PendingChecks.Codes.Contains(r.Code))) ? Pending
                : Bands[0];
            if (!colors.TryGetValue(plate, out var old) || Rank(color) > Rank(old))
                colors[plate] = color;
        }

        return colors.Count > 0 ? colors : null;
    }

    /// <summary>O que falta ou não atende nas lajes e na punção do último cálculo, para o Status dos elementos.</summary>
    private IReadOnlyList<ElementStatusRow> _slabStatus = [];

    private List<ElementStatusRow> SlabStatus(IReadOnlyList<SlabFlexureRow> slabs, IReadOnlyList<RibbedSlabRow> ribbed, IReadOnlyList<PunchingRow> punching,
        IReadOnlyList<DeckSlabRow> deck, IReadOnlyList<SlabServiceRow> service, IReadOnlyList<PrestressedSlabRow> prestress)
    {
        var rows = new List<ElementStatusRow>();
        var c = _l.Culture;
        void Add(int plate, string name, string kind, string code, string message) =>
            rows.Add(new ElementStatusRow(string.IsNullOrEmpty(name) ? $"L{plate}" : name, _l["concrete.status.kind." + kind], code, message, null));
        string Fails(string title, double utilization, string combination) =>
            _l.Format("concrete.status.fails", title, double.IsFinite(utilization) ? utilization.ToString("0.00", c) : "∞", combination);

        foreach (var s in slabs.Where(s => !s.Ok))
            Add(s.Plate, s.Name, "Error", "LAJE_FLEXAO", s.Error!);
        foreach (var s in slabs.Where(s => s.Ok && !s.ThicknessOk))
            Add(s.Plate, s.Name, "Fails", "LAJE_ESPESSURA", _l.Format("slab.status.thickness", (s.Thickness * 100).ToString("0.#", c), (s.MinimumThickness * 100).ToString("0.#", c)));
        foreach (var s in slabs.Where(s => s.RoofOnly))
            Add(s.Plate, s.Name, "Note", "LAJE_ESPESSURA", _l["slab.status.roofOnly"]);
        foreach (var s in slabs.Where(s => s.NeedsCompressionSteel))
            Add(s.Plate, s.Name, "Fails", "LAJE_FLEXAO", _l["slab.status.compression"]);
        foreach (var s in slabs.Where(s => s.NoBars && !s.NeedsCompressionSteel))
            Add(s.Plate, s.Name, "Fails", "LAJE_SEM_BARRAS", _l["slab.status.noBars"]);
        foreach (var s in slabs.Where(s => s.Ok && s.ShearUtilization > 1 + 1e-9))
            Add(s.Plate, s.Name, "Fails", "LAJE_CORTANTE", Fails(_l["slab.status.solidShear"], s.ShearUtilization, s.ShearCombination));
        foreach (var s in slabs.Where(s => s.Ok && s.InterfaceUtilization > 1 + 1e-9))
            Add(s.Plate, s.Name, "Fails", "PRE_LAJE_CONTATO", Fails(_l["slab.status.plankContact"], s.InterfaceUtilization, s.InterfaceCombination));
        foreach (var s in slabs.Where(s => s.Ok && s.MeshUtilization > 1 + 1e-9))
            Add(s.Plate, s.Name, "Fails", "LAJE_MALHA", _l.Format("slab.status.mesh", s.MeshUtilization.ToString("0.00", c)));
        foreach (var s in slabs)
            foreach (var (code, message) in s.Pending)
                Add(s.Plate, s.Name, "Note", code, message);
        foreach (var r in ribbed.Where(r => !r.Ok))
        {
            Add(r.Plate, r.Name, r.Error is null ? "Fails" : "Error", "LAJE_NERVURA",
                r.Error ?? (!r.GeometryOk ? _l["slab.ribbed.geometry"] : !r.FlexureOk ? _l["slab.status.flexure"] : r.ShearUtilization > 1 ? _l["slab.status.shear"]
                    : r.Flange is { Ok: false } mesa ? _l[!mesa.FlexureOk ? "slab.status.flange" : mesa.Punching > 1 ? "slab.status.flangePunching" : "slab.status.flangeShear"]
                    : r.Service is { } sv ? SlabChecks.ServiceText(sv) : _l["slab.status.shear"]));
        }

        foreach (var r in ribbed.Where(r => r.Ok))
            foreach (var (code, message) in r.Pending)
                Add(r.Plate, r.Name, "Note", code, message);

        foreach (var p in punching.Where(p => p.Error is not null))
            rows.Add(new ElementStatusRow(p.Column.ToString(c), _l["concrete.status.kind.Error"], "PUNCAO", p.Error!, null));
        foreach (var p in punching.Where(p => p.Error is null && (!p.Ok || p.Result.NeedsReinforcement)))
        {
            rows.Add(new ElementStatusRow(p.Column.ToString(c), _l["concrete.status.kind." + (p.Ok ? "Deviation" : "Fails")], "PUNCAO",
                Fails(_l[p.Ok ? "slab.status.punchingSteel" : "slab.status.punching"], p.Utilization, p.Combination), null));
        }

        foreach (var x in deck)
        {
            if (x.Error is { } e)
                Add(x.Plate, x.Name, "Error", "LAJE_MISTA", e);
            else if (x.Result!.Governing is { Ok: false } g)
                Add(x.Plate, x.Name, "Fails", "LAJE_MISTA", Fails(g.Title, g.Utilization, g.Combination));
        }

        foreach (var s in service.Where(s => !s.Ok))
        {
            if (s.Error is { } e)
                Add(s.Plate, s.Name, "Note", "LAJE_SERVICO", e);
            else
                Add(s.Plate, s.Name, "Fails", "LAJE_SERVICO", _l[!s.DeflectionOk ? "slab.status.deflection" : "slab.status.crack"]);
        }

        foreach (var g in prestress.Where(r => !r.Ok).GroupBy(r => r.Plate))
        {
            var worst = g.MaxBy(r => r.Check.Utilization)!;
            Add(worst.Plate, worst.Name, "Fails", "LAJE_PROTENDIDA", Fails(worst.Check.Situation, worst.Check.Utilization, worst.Combination));
        }

        return rows;
    }

    private void FillDeck(IReadOnlyList<DeckSlabRow> deck)
    {
        DeckRows.Clear();
        var c = _l.Culture;
        foreach (var d in deck)
        {
            var g = d.Result?.Governing;
            var status = d.Error ?? StatusOf(d.Result!);
            DeckRows.Add(new DeckRow(d.Name, d.Product, d.Strips.ToString(c), d.Error is null ? d.Span.ToString("0.##", c) : "",
                g?.Title ?? "", g?.Combination ?? "", g is null ? "" : g.Utilization.ToString("0.00", c), status));
        }

        OnPropertyChanged(nameof(HasDeck));
        OnPropertyChanged(nameof(ShowSteelDeck));
    }

    private void FillSlabs(IReadOnlyList<SlabFlexureRow> slabs, IReadOnlyList<RibbedSlabRow> ribbed, IReadOnlyList<PunchingRow> punching)
    {
        SlabRows.Clear();
        PunchingRows.Clear();
        RibbedRows.Clear();
        var c = _l.Culture;
        string N(double v, string f = "0.##") => v.ToString(f, c);
        string Cm(double m2) => N(m2 * 1e4, "0.00");
        string Pair(double x, double y, Func<double, string> f) => $"{f(x)} / {f(y)}";
        // Punção em laje nervurada (região maciça) também leva o nome da laje, como no memorial.
        var names = slabs.Select(s => (s.Plate, s.Name)).Concat(ribbed.Select(r => (r.Plate, r.Name))).DistinctBy(x => x.Plate)
            .ToDictionary(x => x.Plate, x => string.IsNullOrEmpty(x.Name) ? $"L{x.Plate}" : x.Name);
        foreach (var s in slabs)
        {
            SlabRows.Add(s.Ok
                ? new SlabRow(names[s.Plate], N(s.Thickness * 100, "0.#"), Pair(s.MdBottomX, s.MdBottomY, v => N(v)), Pair(-s.MdTopX, -s.MdTopY, v => N(v)),
                    Pair(s.AsBottomX, s.AsBottomY, Cm), Pair(s.AsTopX, s.AsTopY, Cm), Pair(s.AsMinBottom, s.AsMinTop, Cm), _l[s.MeshOk ? "checks.status.Ok" : "checks.status.Fails"] + (s.GammaN > 1 ? $" (γn {N(s.GammaN)})" : ""))
                : new SlabRow(names[s.Plate], N(s.Thickness * 100, "0.#"), "", "", "", "", "", s.Error!));
        }

        foreach (var r in ribbed)
        {
            var name = string.IsNullOrEmpty(r.Name) ? $"L{r.Plate}" : r.Name;
            var type = _l["slab.type." + r.Type];
            if (r.Error is not null)
            {
                RibbedRows.Add(new RibbedRow(name, type, "", "", "", "", "", "", "", r.Error));
                continue;
            }

            var status = !r.GeometryOk ? _l["slab.ribbed.geometry"] : r.Ok ? _l["checks.status.Ok"] : _l["checks.status.Fails"];
            var shear = r.AswPerS is { } asw ? $"{r.ShearUtilization.ToString("P0", c)} · Asw/s {N(asw * 1e4, "0.00")}" : r.ShearUtilization.ToString("P0", c);
            RibbedRows.Add(new RibbedRow(name, type, r.Ribs > 0 ? r.Ribs.ToString(c) : _l["slab.ribbed.shell"], Ways(w => N(w.MdPositive), N(r.MdPositive)),
                Ways(w => Cm(w.AsPositive), Cm(r.AsPositive)), Ways(w => N(-w.MdNegative), N(-r.MdNegative)),
                r.AsNegative > 0 ? Ways(w => Cm(w.AsNegative), Cm(r.AsNegative)) : "", Ways(w => N(w.Vd), N(r.Vd)), shear, status));

            // Nervurada em duas direções: x / y.
            string Ways(Func<RibSteel, string> of, string single) => r.Ways is var (x, y) ? $"{of(x)} / {of(y)}" : single;
        }

        OnPropertyChanged(nameof(HasRibbed));
        foreach (var p in punching.Where(p => !p.Minor).OrderByDescending(p => p.Error is not null).ThenByDescending(p => p.Utilization))
        {
            if (p.Error is { } error)
            {
                PunchingRows.Add(new PunchingCheckRow(p.Column, names.GetValueOrDefault(p.Plate, $"L{p.Plate}"), "", "", "", "", "", 0, "", error));
                continue;
            }

            var r = p.Result;
            var status = !r.CrushingOk ? _l["checks.status.Fails"] : r.NeedsReinforcement ? _l["slab.punching.needsSteel"] : _l["checks.status.Ok"];
            PunchingRows.Add(new PunchingCheckRow(p.Column, names.GetValueOrDefault(p.Plate, $"L{p.Plate}"), _l["slab.punching." + p.Position] + (p.Case == PunchingCase.Plain ? "" : " · " + _l["slab.punching." + p.Case]),
                N(p.Fsd, "0.#"), $"{N(r.TauSdC / 1000, "0.00")} / {N(r.TauRd2 / 1000, "0.00")}", $"{N(r.TauSdC1 / 1000, "0.00")} / {N(r.TauRd1 / 1000, "0.00")}",
                r.NeedsReinforcement ? Cm(r.AswRequired) : "", Math.Round(p.Utilization, 3), p.Combination, status)
            {
                Studs = r.Steel is { } t ? _l.Format("slab.punching.studs", t.Lines, t.Contours, N(t.Diameter * 1000, "0.#"), N(t.S0 * 100, "0.#"), N(t.Sr * 100, "0.#")) : "",
            });
        }
    }
}
