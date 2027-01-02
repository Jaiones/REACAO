using System.Globalization;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Consolo do pilar que recebe a ponta rotulada da viga (NBR 9062:2017, 7.3; NBR 6118:2023, 22.5), com a reação do cálculo.
public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Ponta rotulada da viga num pilar de concreto que a segura: o pilar e a face dele no sentido da viga, m do eixo.</summary>
    public static (Member Column, Vector3 Into, double Face)? CorbelEnd(StructuralModel model, Member beam, bool start)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(beam);
        var node = start ? beam.Start : beam.End;
        var into = Along(beam, node);
        if (Math.Abs(into.Z) > 0.5)
            return null;
        var column = model.Members.Where(o => (o.Start.Id == node.Id || o.End.Id == node.Id) && IsRole(model, o, MemberRole.Column) && Holds(model, o, node) && o.Section.Bounds is not null)
            .OrderBy(o => Math.Min(o.Start.Z, o.End.Z)).FirstOrDefault();
        if (column is null)
            return null;
        var (axes, bounds) = (column.LocalAxes(), column.Section.Bounds!);
        double Half(int i, double side) => Math.Abs(into.X * axes[i, 0] + into.Y * axes[i, 1] + into.Z * axes[i, 2]) is > 1e-6 and var cos ? side / 2 / cos : double.PositiveInfinity;
        return (column, into, Math.Min(Half(1, bounds.YMax - bounds.YMin), Half(2, bounds.ZMax - bounds.ZMin)));
    }

    private static (MemberCheck? Check, IReadOnlyList<CriteriaIssue> Notes) CorbelCheck(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations, CorbelSeat seat, double b)
    {
        var norm = Precast with { Item = "7.3" };
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        (MemberCheck?, IReadOnlyList<CriteriaIssue>) Refuse(string message) => (null, [new CriteriaIssue(CriteriaIssueKind.Error, "CONSOLO_NAO_VERIFICADO", message, norm)]);
        var ends = new[] { true, false }.Where(s => (s ? m.ConnectionAtStart : m.ConnectionAtEnd).My == 0).Select(s => (Start: s, At: CorbelEnd(model, m, s))).Where(e => e.At is not null).ToList();
        if (ends.Count == 0)
            return Refuse("O critério da viga pede consolo, e nenhuma ponta dela é rotulada num pilar de concreto. Use \"Apoiar em consolo\" na janela Liberações, ou apague a altura do consolo.");
        (CorbelResult R, double U, string Combination, double X, double Fd, ConcreteDesignParameters Concrete, double Cover, double Steel)? worst = null;
        foreach (var (start, at) in ends)
        {
            if (Fck(at!.Value.Column.Material) is not (>= 20 and <= 90 and var fck))
                return Refuse($"O concreto do pilar {at.Value.Column.Id}, que tem o consolo, não tem f_ck.");
            var concrete = new ConcreteDesignParameters(fck);
            var cover = ConcreteCriteria.For(model, at.Value.Column).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
            var d = seat.Height - cover - 0.0063 - 0.010; // estribo de 6,3 mm e meia barra de 20 mm
            foreach (var combination in combinations)
            {
                if (forces.ForcesAt(m.Id, combination, start ? 0 : m.Length) is not { } f)
                    continue;
                // Reação para baixo no consolo: a cortante no início da viga e o oposto dela no fim. A força ao longo da viga entra como Hd.
                var fd = start ? f.Vz : -f.Vz;
                if (fd <= 1e-6)
                    continue;
                CorbelResult r;
                try { r = Corbel.Design(fd, Math.Abs(f.N), seat.Distance, b, seat.Height, d, seat.Bearing, concrete, support: seat.Support); }
                catch (ArgumentException e) { return Refuse($"Consolo de {(seat.Height * 100).ToString("0.#", pt)} cm no pilar {at.Value.Column.Id}: {e.Message}"); }
                // tg θ entre 0,57 e 2 (22.3.1); o muito curto segue pelo atrito-cisalhamento e não tem o limite de cima.
                var angle = Math.Max(0.57 / r.TanTheta, r.VeryShort ? 0 : r.TanTheta / 2);
                var u = Math.Max(Math.Max(r.StrutStress / r.StrutLimit, r.ShearStress / r.ShearLimit), angle);
                var steel = Math.Max(r.TieSteel, worst?.Steel ?? 0);
                worst = worst is not { } w || u > w.U ? (r, u, combination, start ? 0 : m.Length, fd, concrete, cover, steel) : w with { Steel = steel };
            }
        }

        if (worst is not { } x)
            return Refuse("A viga não desce no consolo em nenhuma combinação última: o levantamento pede uma ligação que a prenda ao pilar.");
        var depth = seat.Height - x.Cover - 0.0063 - 0.010;
        var sized = x.R with { TieSteel = x.Steel, Stitching = Math.Max(x.R.Stitching, 0.5 * x.Steel) };
        var layout = CorbelLayout.Of(sized, seat.Distance, b, seat.Height, depth, seat.Bearing, x.Cover);
        if (layout is null)
            return Refuse(string.Create(pt, $"As barras do consolo não cabem em {b * 100:0.#} × {seat.Height * 100:0.#} cm: o tirante pede {x.Steel * 1e4:0.0#} cm² e a costura {sized.Stitching * 1e4:0.0#} cm². Aumente a altura do consolo ou a largura da viga."));
        var hook = layout.TieAnchorage(sized, x.Concrete, hook: true);
        var check = new MemberCheck("CONSOLO", "Consolo do pilar sob a ponta da viga", norm, x.Combination, x.X, x.U,
            Step("CONSOLO", string.Create(pt, $"Consolo de {b * 100:0.#} × {seat.Height * 100:0.#} cm, {layout.Length * 100:0} cm de comprimento: tirante de {layout.Count} φ{layout.Diameter * 1000:0.#} em {layout.Count / 2} alças, {layout.StitchCount} estribos horizontais φ{layout.StitchDiameter * 1000:0.#} na costura"),
                "σ ≤ fcd3 no nó do apoio; τwd ≤ τwu no consolo muito curto; 0,57 ≤ tg θ ≤ 2", x.U,
                Sym("Fd", x.Fd, "kN", "reação da viga, sem γn"), Sym("γn", Corbel.AdditionalFactor, "", "adicional do consolo (NBR 6118, 22.2)"), Sym("Hd", x.R.Horizontal, "kN", "horizontal com γn, no mínimo a do tipo de apoio (7.3.9)"),
                Sym("a", seat.Distance, "m", "da face do pilar ao eixo do apoio"), Sym("d", depth, "m", "altura útil"), Sym("tgθ", x.R.TanTheta, "", "inclinação da biela"),
                Sym("σ", x.R.StrutStress, "kN/m²", "no nó sob o aparelho de apoio"), Sym("fcd3", x.R.StrutLimit, "kN/m²", "limite do nó (22.3.2)"),
                Sym("τwd", x.R.VeryShort ? x.R.ShearStress : double.NaN, "kN/m²", "no plano da face, consolo muito curto (7.3.4.2)"), Sym("τwu", x.R.VeryShort ? x.R.ShearLimit : double.NaN, "kN/m²", "limite dela"),
                Sym("As,tir", x.Steel * 1e4, "cm²", "tirante, no alto do consolo"), Sym("As,cost", sized.Stitching * 1e4, "cm²", "costura em 2/3·d"), Sym("As,v", layout.VerticalSteel * 1e4, "cm²", "estribos verticais (7.3.7.2)"),
                Sym("ℓb", hook, "m", "ancoragem do tirante no pilar, com gancho")));
        return (check, [new CriteriaIssue(CriteriaIssueKind.Note, "CONSOLO_BARRAS", string.Create(pt,
            $"As barras do consolo estão no resultado da verificação, sem desenho nem lista de ferros: {layout.Count} φ{layout.Diameter * 1000:0.#} no tirante, com {hook * 100:0} cm de ancoragem no pilar com gancho, e {layout.StitchCount} estribos φ{layout.StitchDiameter * 1000:0.#} na costura."), norm)]);
    }
}
