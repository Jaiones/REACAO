using System.Globalization;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Detailing;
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

    // Consolo das pontas de uma viga, pela pior combinação: o resultado, o arranjo das barras e o concreto do pilar.
    private sealed record CorbelWork(IReadOnlyList<(Member Column, Vector3 Into, double Face)> Ends, CorbelResult R, CorbelResult Sized, CorbelLayout Layout, double U, string Combination,
        double X, double Fd, ConcreteDesignParameters Concrete, double Cover, double Depth, ConcreteDesignParameters Weakest, double Room, double Eccentricity, double Factor, double Arm, double Drift);

    private static (CorbelWork? Work, string Refusal) CorbelOf(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations, CorbelSeat seat, double b)
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        (CorbelWork?, string) Refuse(string message) => (null, message);
        var ends = new[] { true, false }.Where(s => (s ? m.ConnectionAtStart : m.ConnectionAtEnd).My == 0).Select(s => (Start: s, At: CorbelEnd(model, m, s))).Where(e => e.At is not null).ToList();
        if (ends.Count == 0)
            return Refuse("O critério da viga pede consolo, e nenhuma ponta dela é rotulada num pilar de concreto. Use \"Apoiar em consolo\" na janela Liberações, ou apague a altura do consolo.");
        (CorbelResult R, double U, string Combination, double X, double Fd, ConcreteDesignParameters Concrete, double Cover, double Steel, double E, double K, double A)? worst = null;
        var span = SpanOf(model, m)?.Length ?? m.Length;
        var (tallest, drift) = (WebOf(m)?.H ?? 0, 0.0);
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
                // No nível do apoio, a força lateral do eixo da viga também torce; planos das pernas de fora do tirante.
                var planes = b - 2 * (cover + 0.0063 + 0.010);
                var loads = Corbel.Twisted(fd, Math.Abs(f.N), f.Vy, Math.Abs(f.T) + Math.Abs(f.Vy) * tallest / 2, seat.Distance, b, planes, span);
                drift = Math.Max(drift, loads.Eccentricity);
                try { r = Corbel.Design(loads.Fd, loads.Hd, loads.A, b, seat.Height, d, seat.Bearing, concrete, support: seat.Support); }
                catch (ArgumentException e) { return Refuse($"Consolo de {(seat.Height * 100).ToString("0.#", pt)} cm no pilar {at.Value.Column.Id}: {e.Message}"); }
                // tg θ entre 0,57 e 2 (22.3.1); o muito curto segue pelo atrito-cisalhamento e não tem o limite de cima.
                var angle = Math.Max(0.57 / r.TanTheta, r.VeryShort ? 0 : r.TanTheta / 2);
                var u = Math.Max(Math.Max(r.StrutStress / r.StrutLimit, r.ShearStress / r.ShearLimit), angle);
                var steel = Math.Max(r.TieSteel, worst?.Steel ?? 0);
                worst = worst is not { } w || u > w.U ? (r, u, combination, start ? 0 : m.Length, fd, concrete, cover, steel, loads.Eccentricity, loads.Factor, loads.A) : w with { Steel = steel };
            }
        }

        if (worst is not { } x)
            return Refuse("A viga não desce no consolo em nenhuma combinação última: o levantamento pede uma ligação que a prenda ao pilar.");
        var depth = seat.Height - x.Cover - 0.0063 - 0.010;
        var sized = x.R with { TieSteel = x.Steel, Stitching = Math.Max(x.R.Stitching, 0.5 * x.Steel) };
        // O tirante ancora no pilar a partir da face (7.3.5.5): no pior dos pilares, até o cobrimento da face oposta.
        var weakest = new ConcreteDesignParameters(ends.Min(e => Fck(e.At!.Value.Column.Material)!.Value));
        var room = ends.Min(e => 2 * e.At!.Value.Face - ConcreteCriteria.For(model, e.At.Value.Column).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn));
        var layout = CorbelLayout.Of(sized, seat.Distance, b, seat.Height, depth, seat.Bearing, x.Cover, (weakest, room));
        if (layout is null)
            return Refuse(string.Create(pt, $"As barras do consolo não cabem em {b * 100:0.#} × {seat.Height * 100:0.#} cm: o tirante pede {x.Steel * 1e4:0.0#} cm² e a costura {sized.Stitching * 1e4:0.0#} cm². Aumente a altura do consolo ou a largura da viga."));
        return (new([.. ends.Select(e => e.At!.Value)], x.R, sized, layout, x.U, x.Combination, x.X, x.Fd, x.Concrete, x.Cover, depth, weakest, room, x.E, x.K, x.A, drift), "");
    }

    private static (IReadOnlyList<MemberCheck> Checks, IReadOnlyList<CriteriaIssue> Notes) CorbelCheck(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations, CorbelSeat seat, double b)
    {
        var norm = Precast with { Item = "7.3" };
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var (work, refusal) = CorbelOf(model, m, forces, combinations, seat, b);
        if (work is not { Layout: var layout, Sized: var sized, Depth: var depth } x)
            return ([], [new CriteriaIssue(CriteriaIssueKind.Error, "CONSOLO_NAO_VERIFICADO", refusal, norm)]);
        var hook = layout.TieAnchorage(sized, x.Weakest, hook: true);
        var check = new MemberCheck("CONSOLO", "Consolo do pilar sob a ponta da viga", norm, x.Combination, x.X, x.U,
            Step("CONSOLO", string.Create(pt, $"Consolo de {b * 100:0.#} × {seat.Height * 100:0.#} cm, {layout.Length * 100:0} cm de comprimento: tirante de {layout.Count} φ{layout.Diameter * 1000:0.#} em {layout.Count / 2} alças, {layout.StitchCount} estribos horizontais φ{layout.StitchDiameter * 1000:0.#} na costura"),
                "σ ≤ fcd3 no nó do apoio; τwd ≤ τwu no consolo muito curto; 0,57 ≤ tg θ ≤ 2", x.U,
                Sym("Fd", x.Fd, "kN", "reação da viga, sem γn"), Sym("γn", Corbel.AdditionalFactor, "", "adicional do consolo (NBR 6118, 22.2)"), Sym("Hd", x.R.Horizontal, "kN", "horizontal com γn, no mínimo a do tipo de apoio (7.3.9)"),
                Sym("a", x.Arm, "m", "da face do pilar ao eixo do apoio, com a torção acidental ℓ/300 (MC-CEB/90)"),
                Sym("e", x.Eccentricity, "m", "desvio da reação pela torção do cálculo, T/Fd (7.3.1.8)"), Sym("kT", x.Factor, "", "multiplica Fd: o plano de bielas mais carregado, ou o contato em b − 2e"), Sym("d", depth, "m", "altura útil"), Sym("tgθ", x.R.TanTheta, "", "inclinação da biela"),
                Sym("σ", x.R.StrutStress, "kN/m²", "no nó sob o aparelho de apoio"), Sym("fcd3", x.R.StrutLimit, "kN/m²", "limite do nó (22.3.2)"),
                Sym("τwd", x.R.VeryShort ? x.R.ShearStress : double.NaN, "kN/m²", "no plano da face, consolo muito curto (7.3.4.2)"), Sym("τwu", x.R.VeryShort ? x.R.ShearLimit : double.NaN, "kN/m²", "limite dela"),
                Sym("As,tir", sized.TieSteel * 1e4, "cm²", "tirante, no alto do consolo"), Sym("As,cost", sized.Stitching * 1e4, "cm²", "costura em 2/3·d"), Sym("As,v", layout.VerticalSteel * 1e4, "cm²", "estribos verticais (7.3.7.2)")));
        var anchorage = new MemberCheck("CONSOLO_ANCORAGEM", "Ancoragem do tirante do consolo no pilar", norm with { Item = "7.3.5.5" }, x.Combination, x.X, hook / x.Room,
            Step("CONSOLO_ANCORAGEM", hook > x.Room + 1e-9 ? "O tirante não ancora na largura do pilar: aumente o pilar no sentido da viga ou a altura do consolo" : "Tirante ancorado a partir da face do pilar, com gancho na face oposta",
                "ℓb,nec ≤ bpilar − c", hook / x.Room,
                Sym("φ", layout.Diameter * 1000, "mm", "tirante"), Sym("As,ef", layout.Count * Math.PI * layout.Diameter * layout.Diameter / 4 * 1e4, "cm²", "adotada"),
                Sym("ℓb,nec", hook, "m", "com gancho, má aderência (NBR 6118, 9.4.2.5)"), Sym("disp.", x.Room, "m", "da face do consolo ao cobrimento da face oposta do pilar")));
        // Fora do terço médio o apoio descola de um lado, e a viga pede ligação que a segure.
        CriteriaIssue[] lifted = x.Drift > b / 6 + 1e-9 ? [new(CriteriaIssueKind.Note, "CONSOLO_TORCAO", string.Create(pt,
            $"Em alguma combinação a torção desloca a reação {x.Drift * 100:0.#} cm do eixo do consolo, mais que 1/6 da largura: o apoio descola de um lado. Prenda a viga com chumbadores ou trave-a no apoio; essa ligação não é dimensionada."), norm with { Item = "7.3.1.8" })] : [];
        return ([check, anchorage], [.. lifted, new CriteriaIssue(CriteriaIssueKind.Note, "CONSOLO_BARRAS", string.Create(pt,
            $"As barras do consolo estão na lista de ferros do pilar, sem desenho: {layout.Count} φ{layout.Diameter * 1000:0.#} no tirante, com {hook * 100:0} cm de ancoragem no pilar com gancho, e {layout.StitchCount} estribos φ{layout.StitchDiameter * 1000:0.#} na costura."), norm)]);
    }

    /// <summary>Um consolo do pilar para o quantitativo: volume e fôrma pelo tronco de altura h na face e h1 na ponta, e as barras dele.</summary>
    private sealed record CorbelPiece(double Volume, double Formwork, IReadOnlyList<BarMark> Marks);

    private static IReadOnlyList<BarMark> CorbelMarks(StructuralModel model, int columnId, IDesignForces forces) =>
        [.. CorbelPieces(model, model.GetMember(columnId), forces).SelectMany(k => k.Marks).GroupBy(b => (b.Mark, b.Diameter, b.Length)).Select(g => g.First() with { Quantity = g.Sum(b => b.Quantity) })];

    private static IEnumerable<CorbelPiece> CorbelPieces(StructuralModel model, Member column, IDesignForces forces)
    {
        var beams = model.Members.Where(o => o.Id != column.Id && (o.Start.Id == column.Start.Id || o.End.Id == column.Start.Id || o.Start.Id == column.End.Id || o.End.Id == column.End.Id)
            && IsRole(model, o, MemberRole.Beam) && WebOf(o) is not null);
        IReadOnlyList<string>? combinations = null;
        foreach (var beam in beams)
        {
            CorbelSeat? seat;
            try { seat = ConcreteCriteria.For(model, beam).Corbel; }
            catch (FormatException) { continue; } // o critério inválido já reprova a viga
            if (seat is null)
                continue;
            combinations ??= [.. forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name)];
            var b = WebOf(beam)!.Value.B;
            if (CorbelOf(model, beam, forces, combinations, seat, b).Work is not { Layout: var l } work)
                continue;
            foreach (var (_, _, face) in work.Ends.Where(e => e.Column.Id == column.Id))
            {
                var (h, c, length) = (seat.Height, work.Cover, l.Length);
                static double Leg(double phi) => BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
                static double Hooks(double phi) => 2 * Math.Max(5 * phi, 0.05);
                // Da ponta do consolo à face oposta do pilar, menos os cobrimentos.
                var run = length + 2 * face - 2 * c;
                var width = b - 2 * (c + 0.0063);
                // Alças umas por dentro das outras: a largura cai dois espaçamentos por alça.
                var marks = Enumerable.Range(0, l.Count / 2 / l.Layers).Select(k => new BarMark("C1", l.Diameter, l.Layers,
                    Math.Round(2 * (run + Leg(l.Diameter)) + width - l.Diameter - 2 * k * l.Spacing, 3))).ToList();
                marks.Add(new("C2", l.StitchDiameter, l.StitchCount, Math.Round(2 * (run + b - 2 * c - 2 * l.StitchDiameter) + Hooks(l.StitchDiameter), 3)));
                // Estribos verticais de dois ramos, pela taxa mínima e a cada 15 cm, no máximo.
                var vertical = Math.Max((int)Math.Ceiling(l.VerticalSteel / (2 * Math.PI * 0.0063 * 0.0063 / 4) - 1e-9), (int)Math.Ceiling(length / 0.15 - 1e-9));
                marks.Add(new("C3", 0.0063, vertical, Math.Round(2 * (b + h - 4 * c - 2 * 0.0063) + Hooks(0.0063), 3)));
                var side = length * (h + l.TipHeight) / 2;
                yield return new(b * side, 2 * side + b * (l.TipHeight + Math.Sqrt(length * length + (h - l.TipHeight) * (h - l.TipHeight))), marks);
            }
        }
    }
}
