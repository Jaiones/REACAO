using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>Uma barra do galpão: pontas e função (pilar, viga, terça ou tirante do contraventamento).</summary>
    public readonly record struct ShedLine(Vec3 Start, Vec3 End, MemberRole Role);

    /// <summary>
    /// Linhas de um galpão de duas águas (roteiro 5.2b). Pórticos transversais ao longo de X, com vão
    /// <paramref name="span"/>, um em cada ponta dos módulos <paramref name="bays"/> ao longo de Y; pilares até
    /// <paramref name="eave"/> e cumeeira no meio do vão em <paramref name="ridge"/>. Cada água se divide em
    /// <paramref name="purlinSpaces"/> trechos iguais, com uma terça em cada divisão (beiral e cumeeira incluídos), e as
    /// vigas do pórtico se dividem nas terças. Contraventamento em X na cobertura e nas duas paredes laterais dos módulos
    /// das pontas. Medidas em m.
    /// </summary>
    public static IReadOnlyList<ShedLine> ShedLines(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces)
    {
        if (bays is null || bays.Count == 0)
            throw new ArgumentException("O galpão precisa de pelo menos um módulo.");
        if (bays.Append(span).Append(eave).Any(v => !double.IsFinite(v) || v <= DrawEdits.MergeTolerance))
            throw new ArgumentException("Vão, módulos e altura dos pilares precisam ser números positivos.");
        if (!double.IsFinite(ridge) || ridge < eave)
            throw new ArgumentException("A cumeeira não pode ficar abaixo do topo dos pilares.");
        if (purlinSpaces < 1)
            throw new ArgumentException("Cada água precisa de pelo menos um trecho entre terças.");

        var n = purlinSpaces;
        var frames = Cumulative(bays).Select(y => origin + new Vec3(0, y, 0)).ToList();
        Vec3 Base(Vec3 f, bool right) => f + new Vec3(right ? span : 0, 0, 0);
        Vec3 Top(Vec3 f, bool right) => f + new Vec3(right ? span : 0, 0, eave);
        // Pontos da cobertura de um pórtico, do beiral esquerdo ao direito, passando pela cumeeira (2n + 1 pontos).
        Vec3[] Roof(Vec3 f)
        {
            Vec3 peak = f + new Vec3(span / 2, 0, ridge);
            return Enumerable.Range(0, 2 * n + 1).Select(i => i <= n
                ? Top(f, false) + (peak - Top(f, false)) * ((double)i / n)
                : peak + (Top(f, true) - peak) * ((double)(i - n) / n)).ToArray();
        }

        var roofs = frames.Select(Roof).ToList();
        var lines = new List<ShedLine>();
        for (var k = 0; k < frames.Count; k++)
        {
            foreach (var right in new[] { false, true })
                lines.Add(new(Base(frames[k], right), Top(frames[k], right), MemberRole.Column));
            for (var i = 0; i < 2 * n; i++)
                lines.Add(new(roofs[k][i], roofs[k][i + 1], MemberRole.Beam));
        }

        for (var k = 0; k < bays.Count; k++)
            for (var i = 0; i <= 2 * n; i++)
                lines.Add(new(roofs[k][i], roofs[k + 1][i], MemberRole.Purlin));

        foreach (var k in new[] { 0, bays.Count - 1 }.Distinct())
        {
            for (var i = 0; i < 2 * n; i++)
            {
                lines.Add(new(roofs[k][i], roofs[k + 1][i + 1], MemberRole.Tie));
                lines.Add(new(roofs[k][i + 1], roofs[k + 1][i], MemberRole.Tie));
            }

            foreach (var right in new[] { false, true })
            {
                lines.Add(new(Base(frames[k], right), Top(frames[k + 1], right), MemberRole.Tie));
                lines.Add(new(Top(frames[k], right), Base(frames[k + 1], right), MemberRole.Tie));
            }
        }

        return lines;
    }

    /// <summary>Pontos da base do galpão (os pés dos pilares), onde vão os apoios.</summary>
    public static IReadOnlyList<Vec3> ShedBase(IReadOnlyList<ShedLine> lines) =>
        lines.Where(l => l.Role == MemberRole.Column).Select(l => l.Start).ToList();

    /// <summary>
    /// Panos de carga do galpão, para o vento e as cargas de cobertura: as duas paredes laterais, as duas de oitão (com a
    /// ponta da cumeeira) e as duas águas, no contorno externo dos pórticos das pontas.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Vec3>> ShedPanels(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge)
    {
        var length = bays.Sum();
        Vec3 P(double x, double y, double z) => origin + new Vec3(x, y, z);
        var half = span / 2;
        return
        [
            [P(0, 0, 0), P(0, length, 0), P(0, length, eave), P(0, 0, eave)],
            [P(span, 0, 0), P(span, 0, eave), P(span, length, eave), P(span, length, 0)],
            [P(0, 0, 0), P(0, 0, eave), P(half, 0, ridge), P(span, 0, eave), P(span, 0, 0)],
            [P(0, length, 0), P(span, length, 0), P(span, length, eave), P(half, length, ridge), P(0, length, eave)],
            [P(0, 0, eave), P(0, length, eave), P(half, length, ridge), P(half, 0, ridge)],
            [P(half, 0, ridge), P(half, length, ridge), P(span, length, eave), P(span, 0, eave)],
        ];
    }

    /// <summary>
    /// Galpão: barras de <see cref="ShedLines"/> com a seção de cada função; os tirantes do contraventamento só trabalham
    /// à tração, como os do <see cref="BracingEdits.AddX"/>. O apoio escolhido vai nos pés dos pilares; com
    /// <paramref name="loadPanels"/>, também os panos de <see cref="ShedPanels"/>.
    /// </summary>
    public static EditCommand Shed(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        Section column, Section rafter, Section purlin, Section brace, Material material, SupportType baseSupport, bool loadPanels = false)
    {
        var lines = ShedLines(origin, span, bays, eave, ridge, purlinSpaces);
        return new EditCommand("edit.generateShed", d =>
        {
            foreach (var l in lines)
            {
                var section = l.Role switch
                {
                    MemberRole.Column => column,
                    MemberRole.Beam => rafter,
                    MemberRole.Purlin => purlin,
                    _ => brace,
                };
                d = DrawEdits.AddMember(l.Start, l.End, section, material, MemberKinds.ForRole(l.Role), l.Role).Apply(d);
            }

            var baseNodes = ShedBase(lines).Select(p => DrawEdits.NodeAt(d, p)!.Id).ToList();
            d = DrawEdits.SetSupports(baseNodes, baseSupport).Apply(d);
            if (loadPanels)
                foreach (var outline in ShedPanels(origin, span, bays, eave, ridge))
                    d = PanelEdits.Add(outline, PanelDistribution.TwoWay, null, null, 0).Apply(d);
            return d;
        }, lines.Count);
    }
}
