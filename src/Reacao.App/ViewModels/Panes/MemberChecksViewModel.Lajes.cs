using System.Collections.ObjectModel;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Laje maciça: momentos de cálculo (kN·m/m) e armaduras adotadas (cm²/m) por face e direção, já formatados.</summary>
public sealed record SlabRow(string Slab, string Thickness, string MdBottom, string MdTop, string AsBottom, string AsTop, string AsMin, string Status);

/// <summary>Nervurada, treliçada ou vigota: a nervura mais solicitada, por nervura (kN·m, kN, cm²), já formatada.</summary>
public sealed record RibbedRow(string Slab, string Type, string Ribs, string MdPositive, string AsPositive, string MdNegative, string AsNegative,
    string Vd, string Shear, string Status);

/// <summary>Punção num pilar sob a laje: τ nos contornos C e C' e a armadura de punção por contorno, já formatados.</summary>
public sealed record PunchingCheckRow(int Member, string Slab, string Position, string Fsd, string TauC, string TauC1, string Asw,
    double Utilization, string Combination, string Status);

/// <summary>Steel deck: a faixa que governa (Anexo N da NBR 8800), já formatada.</summary>
public sealed record DeckRow(string Slab, string Sheet, string Strips, string Span, string Governing, string Combination, string Utilization, string Status);

/// <summary>Laje maciça em serviço: flecha e fissuras já formatadas (mm).</summary>
public sealed record SlabServiceCheckRow(string Slab, string Deflection, string Factors, string Wk, string Status);

/// <summary>Laje protendida: tensões da pior seção de uma situação (MPa), já formatadas.</summary>
public sealed record PrestressCheckRow(string Slab, string Situation, string Combination, string Stresses, string Limits, string Utilization, string Status);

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

    /// <summary>Flecha e fissuração das lajes maciças (SlabChecks.Serviceability).</summary>
    public ObservableCollection<SlabServiceCheckRow> ServiceRows { get; } = [];

    public bool HasService => ServiceRows.Count > 0;

    /// <summary>Tensões das lajes protendidas (SlabChecks.Prestressed).</summary>
    public ObservableCollection<PrestressCheckRow> PrestressRows { get; } = [];

    public bool HasPrestress => PrestressRows.Count > 0;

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
                : new SlabServiceCheckRow(name, $"{Mm(r.Deflection)} / {Mm(r.DeflectionLimit)}",
                    $"{r.StiffnessFactor.ToString("0.00", c)} · {r.CreepFactor.ToString("0.00", c)}", $"{Mm(r.Wk, "0.00")} / {Mm(r.WkLimit)}",
                    _l[r.Ok ? "checks.status.Ok" : "checks.status.Fails"]));
        }

        OnPropertyChanged(nameof(HasService));
    }

    private (IReadOnlyList<SlabFlexureRow> Slabs, IReadOnlyList<RibbedSlabRow> Ribbed, IReadOnlyList<PunchingRow> Punching, IReadOnlyList<DeckSlabRow> Deck, IReadOnlyList<SlabServiceRow> Service, IReadOnlyList<PrestressedSlabRow> Prestress) CheckSlabs(
        ResultSet set, StructuralModel model) =>
        IsConcrete ? (SlabChecks.Flexure(model, set), SlabChecks.Ribbed(model, set), SlabChecks.PunchingChecks(model, set), SlabChecks.SteelDeck(model, set), SlabChecks.Serviceability(model, set),
            SlabChecks.Prestressed(model, set)) : ([], [], [], [], [], []);

    private void FillDeck(IReadOnlyList<DeckSlabRow> deck)
    {
        DeckRows.Clear();
        var c = _l.Culture;
        foreach (var d in deck)
        {
            var g = d.Result?.Governing;
            var status = d.Error ?? _l["checks.status." + d.Result!.Status];
            DeckRows.Add(new DeckRow(d.Name, d.Product, d.Strips.ToString(c), d.Error is null ? d.Span.ToString("0.##", c) : "",
                g?.Title ?? "", g?.Combination ?? "", g is null ? "" : g.Utilization.ToString("0.00", c), status));
        }

        OnPropertyChanged(nameof(HasDeck));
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
        var names = slabs.ToDictionary(s => s.Plate, s => string.IsNullOrEmpty(s.Name) ? $"L{s.Plate}" : s.Name);
        foreach (var s in slabs)
        {
            SlabRows.Add(s.Ok
                ? new SlabRow(names[s.Plate], N(s.Thickness * 100, "0.#"), Pair(s.MdBottomX, s.MdBottomY, v => N(v)), Pair(-s.MdTopX, -s.MdTopY, v => N(v)),
                    Pair(s.AsBottomX, s.AsBottomY, Cm), Pair(s.AsTopX, s.AsTopY, Cm), Pair(s.AsMinBottom, s.AsMinTop, Cm), _l["checks.status.Ok"])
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
            RibbedRows.Add(new RibbedRow(name, type, r.Ribs > 0 ? r.Ribs.ToString(c) : _l["slab.ribbed.shell"], N(r.MdPositive), Cm(r.AsPositive),
                N(-r.MdNegative), r.AsNegative > 0 ? Cm(r.AsNegative) : "", N(r.Vd), shear, status));
        }

        OnPropertyChanged(nameof(HasRibbed));
        foreach (var p in punching.OrderByDescending(p => p.Utilization))
        {
            var r = p.Result;
            var status = !r.CrushingOk ? _l["checks.status.Fails"] : r.NeedsReinforcement ? _l["slab.punching.needsSteel"] : _l["checks.status.Ok"];
            PunchingRows.Add(new PunchingCheckRow(p.Column, names.GetValueOrDefault(p.Plate, $"L{p.Plate}"), _l["slab.punching." + p.Position] + (p.Case == PunchingCase.Plain ? "" : " · " + _l["slab.punching." + p.Case]),
                N(p.Fsd, "0.#"), $"{N(r.TauSdC / 1000, "0.00")} / {N(r.TauRd2 / 1000, "0.00")}", $"{N(r.TauSdC1 / 1000, "0.00")} / {N(r.TauRd1 / 1000, "0.00")}",
                r.NeedsReinforcement ? Cm(r.AswRequired) : "", Math.Round(p.Utilization, 3), p.Combination, status));
        }
    }
}
