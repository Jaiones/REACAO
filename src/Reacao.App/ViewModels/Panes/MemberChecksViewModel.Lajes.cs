using System.Collections.ObjectModel;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Laje maciça: momentos de cálculo (kN·m/m) e armaduras adotadas (cm²/m) por face e direção, já formatados.</summary>
public sealed record SlabRow(string Slab, string Thickness, string MdBottom, string MdTop, string AsBottom, string AsTop, string AsMin, string Status);

/// <summary>Punção num pilar sob a laje: τ nos contornos C e C' e a armadura de punção por contorno, já formatados.</summary>
public sealed record PunchingCheckRow(int Member, string Slab, string Position, string Fsd, string TauC, string TauC1, string Asw,
    double Utilization, string Combination, string Status);

// Abas Lajes e Punção da tela do concreto (pendência da Interface B): as contas vêm de SlabChecks (Reacao.Editor).
public sealed partial class MemberChecksViewModel
{
    public ObservableCollection<SlabRow> SlabRows { get; } = [];

    public ObservableCollection<PunchingCheckRow> PunchingRows { get; } = [];

    private (IReadOnlyList<SlabFlexureRow> Slabs, IReadOnlyList<PunchingRow> Punching) CheckSlabs(ResultSet set, StructuralModel model) =>
        IsConcrete ? (SlabChecks.Flexure(model, set), SlabChecks.PunchingChecks(model, set)) : ([], []);

    private void FillSlabs(IReadOnlyList<SlabFlexureRow> slabs, IReadOnlyList<PunchingRow> punching)
    {
        SlabRows.Clear();
        PunchingRows.Clear();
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

        foreach (var p in punching.OrderByDescending(p => p.Utilization))
        {
            var r = p.Result;
            var status = !r.CrushingOk ? _l["checks.status.Fails"] : r.NeedsReinforcement ? _l["slab.punching.needsSteel"] : _l["checks.status.Ok"];
            PunchingRows.Add(new PunchingCheckRow(p.Column, names.GetValueOrDefault(p.Plate, $"L{p.Plate}"), _l["slab.punching." + p.Position],
                N(p.Fsd, "0.#"), $"{N(r.TauSdC / 1000, "0.00")} / {N(r.TauRd2 / 1000, "0.00")}", $"{N(r.TauSdC1 / 1000, "0.00")} / {N(r.TauRd1 / 1000, "0.00")}",
                r.NeedsReinforcement ? Cm(r.AswRequired) : "", Math.Round(p.Utilization, 3), p.Combination, status));
        }
    }
}
