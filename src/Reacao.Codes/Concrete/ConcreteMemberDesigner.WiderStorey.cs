using System.Globalization;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    // Lance de cima (Up) que sai Beyond do contorno do de baixo. Common: o que os dois contornos têm em comum nos eixos locais do de
    // cima, a partir do centroide dele; nulo no círculo e com os eixos girados um em relação ao outro.
    private sealed record WiderStorey(Member Up, double Beyond, (double Y0, double Y1, double Z0, double Z1)? Common);

    /// <summary>
    /// Lance de cima com alguma parte fora do contorno do de baixo (mais de 5 mm): as barras e o concreto dessa parte não têm
    /// pilar embaixo. Só retângulo e círculo, na posição em que são desenhados.
    /// </summary>
    private static WiderStorey? WiderAbove(StructuralModel model, Member m)
    {
        if (Above(model, m) is not { Section.Bounds: { } upper } up || m.Section.Bounds is not { } lower || CoreOf(up) is not null)
            return null;
        var node = up.Start.Id == m.Start.Id || up.Start.Id == m.End.Id ? up.Start : up.End;
        // Centroide do lance no nó.
        Vector3 At(Member o, SectionBounds box)
        {
            var (start, end) = o.Placement?.AxisOffsets(o, box) ?? (Vector3.Zero, Vector3.Zero);
            return o.Start.Id == node.Id ? start + o.OffsetAtStart : end + o.OffsetAtEnd;
        }

        static (Vector3 Y, Vector3 Z) Axes(Member o) => o.LocalAxes() is var a ? (new(a[1, 0], a[1, 1], a[1, 2]), new(a[2, 0], a[2, 1], a[2, 2])) : default;
        var ((uy, uz), (ly, lz)) = (Axes(up), Axes(m));
        var shift = At(up, upper) - At(m, lower);
        var outline = CircleOf(up) is { } upperD
            ? Enumerable.Range(0, 36).Select(i => i * Math.PI / 18).Select(t => (Y: upperD / 2 * Math.Cos(t), Z: upperD / 2 * Math.Sin(t)))
            : from y in new[] { upper.YMin, upper.YMax } from z in new[] { upper.ZMin, upper.ZMax } select (Y: y, Z: z);
        var lowerD = CircleOf(m);
        var beyond = outline.Select(p => shift + uy * p.Y + uz * p.Z).Select(p => (Y: Vector3.Dot(p, ly), Z: Vector3.Dot(p, lz))).Max(p => lowerD is { } d
            ? Math.Sqrt(p.Y * p.Y + p.Z * p.Z) - d / 2
            : Math.Max(Math.Max(p.Y - lower.YMax, lower.YMin - p.Y), Math.Max(p.Z - lower.ZMax, lower.ZMin - p.Z)));
        if (beyond <= 0.005)
            return null;
        if (CircleOf(up) is not null || lowerD is not null || Math.Max(Math.Abs(Vector3.Dot(uy, ly)), Math.Abs(Vector3.Dot(uy, lz))) < 0.9999)
            return new(up, beyond, null);
        var corners = (from y in new[] { lower.YMin, lower.YMax } from z in new[] { lower.ZMin, lower.ZMax } select ly * y + lz * z - shift)
            .Select(p => (Y: Vector3.Dot(p, uy), Z: Vector3.Dot(p, uz))).ToList();
        var (y0, y1) = (Math.Max(upper.YMin, corners.Min(p => p.Y)), Math.Min(upper.YMax, corners.Max(p => p.Y)));
        var (z0, z1) = (Math.Max(upper.ZMin, corners.Min(p => p.Z)), Math.Min(upper.ZMax, corners.Max(p => p.Z)));
        return new(up, beyond, y1 > y0 && z1 > z0 ? (y0, y1, z0, z1) : null);
    }

    private static CriteriaIssue WiderNote(WiderStorey w) => new(CriteriaIssueKind.Note, "PILAR_LANCE_MAIOR",
        $"O lance de cima (barra {w.Up.Id}) passa até {(w.Beyond * 100).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))} cm para fora deste: essa parte fica sem pilar embaixo, e a passagem da carga e a ancoragem das barras no nó não são verificadas. Aumente o lance de baixo ou confira o nó à mão.");

    // Centro da espera de uma barra do lance de cima, nos eixos dele: dentro do contorno comum, com o cobrimento, o estribo e uma barra deste
    // lance por fora dela.
    private static (double Y, double Z) InCommon((double Y0, double Y1, double Z0, double Z1) k, double y, double z, double cover, double stirrup, double phi, double phiUp)
    {
        var edge = cover + stirrup + phi + phiUp / 2;
        static double Into(double v, double from, double to) => from > to ? (from + to) / 2 : Math.Clamp(v, from, to);
        return (Into(y, k.Y0 + edge, k.Y1 - edge), Into(z, k.Z0 + edge, k.Z1 - edge));
    }

    /// <summary>
    /// Pé do lance de cima que sai até <see cref="MaxColumnBarOffset"/> do contorno do de baixo: os esforços dele passam pela seção comum
    /// aos dois, com as esperas dentro dela (17.2.5), e o alargamento da compressão acima do nó é costurado pelos estribos dele, com a
    /// tração transversal 0,25·Nd·(1 − a0/a) (Mörsch: cada metade de Nd desvia de a0/4 para a/4 na altura a/2; NBR 6118, 21.2). Nulo quando não se aplica.
    /// </summary>
    private static MemberCheck? WiderStoreyCheck(StructuralModel model, Member m, WiderStorey w, IDesignForces forces, IEnumerable<string> combinations)
    {
        if (w.Common is not { } k || w.Beyond > MaxColumnBarOffset + 1e-9 || Math.Min(k.Y1 - k.Y0, k.Z1 - k.Z0) is var least && least < 0.14
            || Fck(m.Material) is not { } below || Fck(w.Up.Material) is not { } above || ColumnFrame(model, w.Up.Id, forces) is not { } up)
            return null;
        var (d, concrete) = (up.Detail, new ConcreteDesignParameters(Math.Min(below, above)));
        var (b, h, cy, cz) = (k.Y1 - k.Y0, k.Z1 - k.Z0, (k.Y0 + k.Y1) / 2, (k.Z0 + k.Z1) / 2);
        // A espera cobre pelo menos a As que o lance de cima pede no pé (OwnStarters).
        var area = (double.IsFinite(d.RequiredArea) ? Math.Min(d.RequiredArea, d.Bars.Area) : d.Bars.Area) / d.Bars.Count;
        var phi = d.Bars.Diameter;
        ReinforcingBar[] bars = [.. up.Positions.Select(p => InCommon(k, p.Y - d.Width / 2, p.Z - d.Height / 2, d.Cover, d.Stirrups.Diameter, phi, phi))
            .Select(p => new ReinforcingBar(p.Y - cy, p.Z - cz, area))];
        var section = new RectangularColumnSection(b, h, bars, concrete);
        var gammaN = ColumnSecondOrder.GammaN(Math.Min(Math.Min(d.Width, d.Height), least));
        var worst = (U: -1.0, Name: "", F: default(SectionForces), Nd: 0.0, My: 0.0, Mz: 0.0);
        foreach (var name in combinations)
        {
            if (forces.Stations(w.Up.Id, name) is not { Count: > 0 } s)
                continue;
            var f = w.Up.Start.Z <= w.Up.End.Z ? s[0] : s[^1];
            // N no centroide do lance de cima, visto do centro da seção comum.
            var nd = -gammaN * f.N;
            var (my, mz) = (gammaN * f.My - nd * cz, gammaN * f.Mz - nd * cy);
            // Momento mínimo de 1ª ordem (11.3.3.4.3), uma direção de cada vez.
            static double AtLeast(double v, double min) => Math.Abs(v) >= min ? v : v < 0 ? -min : min;
            foreach (var (y, z) in new[] { (AtLeast(my, nd * (0.015 + 0.03 * h)), mz), (my, AtLeast(mz, nd * (0.015 + 0.03 * b))) })
                if (section.Worst(nd, y, z).Utilization is var u && u > worst.U)
                    worst = (u, name, f, nd, y, z);
        }

        if (worst.F is null)
            return null;
        // Dois ramos do estribo em cada direção, na altura do lado que se alarga.
        var legs = 2 * Math.PI * d.Stirrups.Diameter * d.Stirrups.Diameter / 4 / d.Stirrups.Spacing;
        var ndMax = combinations.Select(c => forces.Stations(w.Up.Id, c)).Where(s => s.Count > 0).Max(s => -gammaN * (w.Up.Start.Z <= w.Up.End.Z ? s[0] : s[^1]).N);
        var (tie, need, has) = new[] { (Small: b, Wide: d.Width), (Small: h, Wide: d.Height) }
            .Select(x => (Z: 0.25 * Math.Max(ndMax, 0) * (1 - x.Small / x.Wide), x.Wide))
            .Select(x => (x.Z, Need: x.Z / StirrupYield, Has: legs * x.Wide)).MaxBy(x => x.Need / x.Has);
        var all = Math.Max(worst.U, need / has);
        return new MemberCheck("LANCE_DE_CIMA_MAIOR", "Passagem do lance de cima, que é maior, para este", Norm with { Item = "17.2.5 e 21.2" }, worst.Name, m.Start.Z <= m.End.Z ? m.Length : 0, all,
            Step("LANCE_DE_CIMA_MAIOR", $"Seção comum à barra {w.Up.Id} no nó, com as esperas dentro dela, e costura acima do nó", "Sd ≤ Rd e 0,25·Nd·(1 − a0/a) ≤ Ast·fywd", all,
                Sym("fora", w.Beyond, "m", "quanto o lance de cima sai deste"), Sym("b", b, "m", "seção comum, no eixo y do lance de cima"), Sym("h", h, "m", "seção comum, no eixo z"),
                Sym("Nd", worst.Nd, "kN", "compressão no pé do lance de cima"), Sym("Md,y", worst.My, "kN·m", "no centro da seção comum, com o mínimo"), Sym("Md,z", worst.Mz, "kN·m", "no centro da seção comum, com o mínimo"),
                Sym("As", area * d.Bars.Count * 1e4, "cm²", "esperas"), Sym("η", worst.U, "", "esforço sobre a resistência da seção comum"),
                Sym("Zd", tie, "kN", "tração transversal do alargamento"), Sym("Ast,nec", need * 1e4, "cm²", "estribos pedidos por ela"), Sym("Ast", has * 1e4, "cm²", "estribos do lance de cima na altura do lado que se alarga"))) { Forces = worst.F };
    }

    // fywd dos estribos (kN/m²): 435 MPa no máximo (17.4.2.2).
    private const double StirrupYield = 435e3;
}
