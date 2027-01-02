using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>
    /// Uma barra do galpão: pontas e função (pilar, viga, terça ou tirante do contraventamento). Com linhas de corrente,
    /// a terça de um módulo se divide nas correntes: <see cref="Piece"/> numera a terça inteira (as partes viram uma peça)
    /// e <see cref="SagRod"/> marca as correntes. <see cref="Girt"/> marca as longarinas de fechamento lateral (função de
    /// terça, deitadas na parede); com longarinas, o pilar se divide nelas e também vira uma peça. <see cref="Post"/> marca
    /// os pilaretes de oitão (função de pilar, girados para o vento no oitão).
    /// </summary>
    public readonly record struct ShedLine(Vec3 Start, Vec3 End, MemberRole Role, int Piece = -1, bool SagRod = false, bool Girt = false,
        bool Post = false, bool Mezzanine = false, bool SlottedEnd = false, bool Crane = false, bool Strut = false, double Roll = 0);

/// <summary>
/// Ponte rolante do galpão: em cada nave, um caminho de rolamento junto a cada fila de pilares, na altura
/// <paramref name="Height"/> (eixo da viga, a partir da base), afastado <paramref name="Offset"/> do eixo do pilar para
/// dentro da nave, num consolo engastado no pilar. A viga de rolamento é biapoiada em cada módulo. As cargas da ponte
/// vão em casos por posição, num grupo alternativo (NBR 6120:2019, Anexo C): a cada <paramref name="Step"/> ou, sem ele, só nas posições críticas de cada vão (roda junto do apoio e momento máximo).
/// </summary>
/// <param name="Beam">Seção da viga de rolamento.</param>
/// <param name="Wheels">Rodas e forças da ponte (<see cref="Reacao.Codes.Nbr.CraneWheels"/>).</param>
/// <param name="Bracket">Seção do consolo; nulo usa a do pilar.</param>
/// <param name="DeflectionRatio">Flecha vertical limite L/n da viga de rolamento (ABNT NBR 8800:2024, Tabela B.1: 750 nos regimes
/// leve e moderado, 1000 no pesado e 1250 no severo).</param>
/// <param name="HorizontalRatio">Flecha horizontal limite L/n (Tabela B.1: 500, 750 no regime severo).</param>
public sealed record ShedCrane(double Height, Section Beam, Reacao.Codes.Nbr.CraneWheels Wheels, double Offset = 0.5, double? Step = null,
    Section? Bracket = null, double DeflectionRatio = 750, double HorizontalRatio = 500)
{
    /// <summary>Limites L/n vertical e horizontal da viga de rolamento pelo regime da ponte (ABNT NBR 8800:2024, Tabela B.1).</summary>
    public static (double Vertical, double Horizontal) Limits(CraneDuty duty) => duty switch
    {
        CraneDuty.Heavy => (1000, 500),
        CraneDuty.Severe => (1250, 750),
        _ => (750, 500),
    };
}

/// <summary>Regime de trabalho da ponte rolante, que escolhe a flecha limite da viga de rolamento (NBR 8800:2024, Tabela B.1).</summary>
public enum CraneDuty { Light, Moderate, Heavy, Severe }

    /// <summary>
    /// Linhas de um galpão de duas águas (roteiro 5.2b). Pórticos transversais ao longo de X, com vão
    /// <paramref name="span"/>, um em cada ponta dos módulos <paramref name="bays"/> ao longo de Y; pilares até
    /// <paramref name="eave"/> e cumeeira no meio do vão em <paramref name="ridge"/>. Cada água se divide em
    /// <paramref name="purlinSpaces"/> trechos iguais, com uma terça em cada divisão (beiral e cumeeira incluídos), e as
    /// vigas do pórtico se dividem nas terças. Contraventamento em X na cobertura e nas duas paredes laterais dos módulos
    /// das pontas. Medidas em m. Com <paramref name="sagRods"/> linhas de corrente por módulo, igualmente espaçadas,
    /// cada terça se divide nas correntes e as correntes ligam as terças vizinhas de beiral a beiral. Com
    /// <paramref name="girtSpaces"/> trechos por parede lateral, há uma longarina em cada divisão da altura do pilar (a de
    /// cima é a terça do beiral), dividida nas correntes como as terças, com correntes verticais da primeira longarina
    /// até o beiral. Com <paramref name="gableEnds"/>, os oitões ganham <paramref name="gablePosts"/> pilaretes igualmente
    /// espaçados, da base à viga do pórtico da ponta (que se divide no topo de cada um), e longarinas nas mesmas alturas das
    /// laterais, de pilar a pilarete, sem correntes. O número de pilaretes é par, para nenhum cair sob a cumeeira (a junta
    /// das vigas fica livre); 0 escolhe o menor par com vão entre pilaretes até o maior módulo. Com <paramref name="naves"/>
    /// maior que 1, as naves iguais ficam lado a lado em X e dividem a fila de pilares do meio, sem parede (sem longarinas,
    /// correntes de parede nem X de parede) e com a terça do beiral uma só. Com <paramref name="mezzanineWidth"/> maior que
    /// zero, a 1ª nave ganha um mezanino junto da parede esquerda, em toda a extensão, na altura
    /// <paramref name="mezzanineHeight"/>: uma viga principal por pórtico (do pilar, que se divide ali, a um pilar novo do
    /// mezanino), vigas secundárias ao longo de Y a cada 2,5 m no máximo e X na fila dos pilares do mezanino nos módulos
    /// das pontas (marcadas com <see cref="ShedLine.Mezzanine"/>).
    /// </summary>
    public static IReadOnlyList<ShedLine> ShedLines(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        int sagRods = 0, int girtSpaces = 0, bool gableEnds = false, int gablePosts = 0, int naves = 1, double mezzanineWidth = 0, double mezzanineHeight = 0,
        double craneHeight = 0, double craneOffset = 0.5, bool monoSlope = false)
    {
        if (naves < 1)
            throw new ArgumentException("O galpão precisa de pelo menos uma nave.");
        if (monoSlope && naves > 1)
            throw new ArgumentException("O galpão de uma água tem uma nave só.");
        var mezzanine = mezzanineWidth > 0;
        if (mezzanine && (!(mezzanineWidth < span - DrawEdits.MergeTolerance) || !(mezzanineHeight > DrawEdits.MergeTolerance) || !(mezzanineHeight < eave - DrawEdits.MergeTolerance)))
            throw new ArgumentException("O mezanino precisa de largura menor que o vão e altura entre a base e o topo dos pilares.");
        var crane = craneHeight > 0;
        if (crane && (!(craneHeight < eave - DrawEdits.MergeTolerance) || !(craneOffset > DrawEdits.MergeTolerance) || !(craneOffset < span / 2)))
            throw new ArgumentException("A viga de rolamento precisa ficar abaixo do topo dos pilares, com o consolo entre o pilar e o meio do vão.");
        var lines = new List<ShedLine>();
        var seen = new HashSet<(long, long, long, long, long, long)>();
        static long R(double v) => (long)Math.Round(v * 1e6);
        var pieces = 0;
        for (var k = 0; k < naves; k++)
        {
            var nave = ShedNave(origin + new Vec3(span * k, 0, 0), span, bays, eave, ridge, purlinSpaces, sagRods, girtSpaces, gableEnds, gablePosts,
                leftWall: k == 0, rightWall: k == naves - 1, mezzanineHeight: k == 0 && mezzanine ? mezzanineHeight : 0, craneHeight: craneHeight,
                craneOffset: craneOffset, monoSlope: monoSlope);
            foreach (var l in nave)
            {
                // Fila de pilares e terça do beiral comuns a duas naves entram uma vez.
                if (seen.Add((R(l.Start.X), R(l.Start.Y), R(l.Start.Z), R(l.End.X), R(l.End.Y), R(l.End.Z))))
                    lines.Add(l.Piece >= 0 ? l with { Piece = l.Piece + pieces } : l);
            }

            pieces += nave.Where(l => l.Piece >= 0).Select(l => l.Piece + 1).DefaultIfEmpty(0).Max();
        }

        // Fila de pilares do meio, sem parede: escora longitudinal a meia altura em todos os módulos e X nos módulos das
        // pontas, abaixo e acima da escora. Sem ela o pilar fica livre na altura toda fora do plano do pórtico.
        var ys = Cumulative(bays).ToList();
        for (var k = 1; k < naves; k++)
        {
            Vec3 At(double y, double z) => origin + new Vec3(span * k, y, z);
            for (var i = 0; i + 1 < ys.Count; i++)
                lines.Add(new(At(ys[i], eave / 2), At(ys[i + 1], eave / 2), MemberRole.Brace, Strut: true));
            foreach (var i in new[] { 0, ys.Count - 2 }.Distinct())
            {
                // Dois X, abaixo e acima da escora: o X da altura toda cruzava a escora no meio do módulo, sem nó. Cada um termina
                // no nó do pilar com a escora, numa chapa de ligação como a do X de parede.
                foreach (var (low, high) in new[] { (BraceFoot, eave / 2), (eave / 2, eave) })
                {
                    lines.Add(new(At(ys[i], low), At(ys[i + 1], high), MemberRole.Tie));
                    lines.Add(new(At(ys[i], high), At(ys[i + 1], low), MemberRole.Tie));
                }
            }
        }

        if (crane)
        {
            // Em cada pórtico, um consolo de cada pilar da nave para dentro; a viga de rolamento liga os consolos ao longo de Y.
            var frames = Cumulative(bays).ToList();
            for (var k = 0; k < naves; k++)
                foreach (var (x, e) in new[] { (span * k, craneOffset), (span * (k + 1), -craneOffset) })
                {
                    Vec3 At(double y, double dx) => origin + new Vec3(x + dx, y, craneHeight);
                    foreach (var y in frames)
                        lines.Add(new(At(y, 0), At(y, e), MemberRole.Beam, Crane: true));
                    for (var i = 0; i + 1 < frames.Count; i++)
                        lines.Add(new(At(frames[i], e), At(frames[i + 1], e), MemberRole.Beam, Crane: true));
                }
        }

        if (mezzanine)
        {
            var (w, h) = (mezzanineWidth, mezzanineHeight);
            var frames = Cumulative(bays).Select(y => origin + new Vec3(0, y, h)).ToList();
            var spaces = (int)Math.Ceiling(w / 2.5 - 1e-9);
            var xs = Enumerable.Range(0, spaces + 1).Select(i => w * i / spaces).ToList();
            for (var k = 0; k < frames.Count; k++)
            {
                var f = frames[k];
                // Pé do X num nó do pilar acima da placa de base (BraceFoot), como na parede.
                var foot = f + new Vec3(w, 0, BraceFoot - h);
                if (k <= 1 || k >= bays.Count - 1)
                {
                    lines.Add(new(f + new Vec3(w, 0, -h), foot, MemberRole.Column, pieces, Mezzanine: true));
                    lines.Add(new(foot, f + new Vec3(w, 0, 0), MemberRole.Column, pieces++, Mezzanine: true));
                }
                else
                    lines.Add(new(f + new Vec3(w, 0, -h), f + new Vec3(w, 0, 0), MemberRole.Column, Mezzanine: true));
                for (var i = 0; i < spaces; i++)
                    lines.Add(new(f + new Vec3(xs[i], 0, 0), f + new Vec3(xs[i + 1], 0, 0), MemberRole.Beam, spaces > 1 ? pieces : -1, Mezzanine: true));
                pieces++;
            }

            for (var k = 0; k + 1 < frames.Count; k++)
                foreach (var x in xs)
                    lines.Add(new(frames[k] + new Vec3(x, 0, 0), frames[k + 1] + new Vec3(x, 0, 0), MemberRole.Beam, Mezzanine: true));
            foreach (var k in new[] { 0, bays.Count - 1 }.Distinct())
            {
                lines.Add(new(frames[k] + new Vec3(w, 0, BraceFoot - h), frames[k + 1] + new Vec3(w, 0, 0), MemberRole.Tie, Mezzanine: true));
                lines.Add(new(frames[k] + new Vec3(w, 0, 0), frames[k + 1] + new Vec3(w, 0, BraceFoot - h), MemberRole.Tie, Mezzanine: true));
            }
        }

        return lines;
    }

    private static List<ShedLine> ShedNave(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        int sagRods, int girtSpaces, bool gableEnds, int gablePosts, bool leftWall, bool rightWall, double mezzanineHeight, double craneHeight,
        double craneOffset = 0, bool monoSlope = false)
    {
        if (gableEnds && (gablePosts < 0 || !monoSlope && gablePosts % 2 == 1))
            throw new ArgumentException("O número de pilaretes do oitão precisa ser par: com número ímpar, um pilarete cai sob a cumeeira e interfere na junta das vigas.");
        if (sagRods < 0)
            throw new ArgumentException("O número de linhas de corrente não pode ser negativo.");
        if (girtSpaces < 0)
            throw new ArgumentException("O número de trechos entre longarinas não pode ser negativo.");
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
        // Uma água: o pilar da direita sobe até a cumeeira (o beiral alto) e a cobertura é um plano só.
        double TopZ(bool right) => monoSlope && right ? ridge : eave;
        Vec3 Top(Vec3 f, bool right) => f + new Vec3(right ? span : 0, 0, TopZ(right));
        // Pontos da cobertura de um pórtico, do beiral esquerdo ao direito, passando pela cumeeira (2n + 1 pontos). Na de uma
        // água, os mesmos 2n trechos vão de beiral a beiral: as terças ficam no mesmo espaçamento do galpão de duas águas.
        Vec3[] Roof(Vec3 f)
        {
            Vec3 peak = monoSlope ? (Top(f, false) + Top(f, true)) * 0.5 : f + new Vec3(span / 2, 0, ridge);
            return Enumerable.Range(0, 2 * n + 1).Select(i => i <= n
                ? Top(f, false) + (peak - Top(f, false)) * ((double)i / n)
                : peak + (Top(f, true) - peak) * ((double)(i - n) / n)).ToArray();
        }

        var roofs = frames.Select(Roof).ToList();
        var lines = new List<ShedLine>();
        var piece = 0;
        // Alturas das longarinas, sem a base e sem o beiral (lá já há a terça).
        var girts = Enumerable.Range(1, Math.Max(0, girtSpaces - 1)).Select(i => eave * i / girtSpaces).ToList();
        // Longarinas do oitão acima do beiral até a altura dada (topo do pilarete), no espaçamento da parede e com pelo menos
        // meio espaço até a viga inclinada, como a parede alta da uma água.
        IEnumerable<double> GableGirts(double top) => girtSpaces > 0
            ? Enumerable.Range(girtSpaces, 1000).Select(i => eave * i / girtSpaces).TakeWhile(z => z <= top - eave / girtSpaces / 2 + 1e-9)
            : [];
        // Parede alta da uma água: acima do beiral baixo, mais longarinas no mesmo espaçamento até meio espaço abaixo do topo, no
        // máximo (a terça do beiral alto leva no máximo meio espaço de parede, como a do beiral baixo).
        var highGirts = girtSpaces > 0 && monoSlope
            ? girts.Concat(GableGirts(ridge)).ToList()
            : girts;
        List<double> WallGirts(bool right) => right ? highGirts : girts;
        for (var k = 0; k < frames.Count; k++)
        {
            foreach (var right in new[] { false, true })
            {
                // Pilar sem parede (fila do meio entre naves) se divide na escora longitudinal a meia altura e, nos pórticos
                // das pontas, também nas longarinas do oitão.
                var outer = right ? rightWall : leftWall;
                var wall = outer || gableEnds && (k == 0 || k == frames.Count - 1);
                // O pilar da esquerda se divide também na viga do mezanino; os dois, no consolo da ponte rolante.
                var braced = k <= 1 || k >= bays.Count - 1; // pé do X da parede ou da fila do meio
                var heights = (wall ? outer ? WallGirts(right) : girts : []).Concat(outer ? [] : [eave / 2]).Concat(!right && mezzanineHeight > 0 ? [mezzanineHeight] : []).Concat(craneHeight > 0 ? [craneHeight] : [])
                    .Concat(braced ? [BraceFoot] : []).Distinct().Order().Prepend(0.0).Append(TopZ(right)).ToList();
                for (var h = 0; h + 1 < heights.Count; h++)
                    lines.Add(new(Base(frames[k], right) + new Vec3(0, 0, heights[h]), Base(frames[k], right) + new Vec3(0, 0, heights[h + 1]),
                        MemberRole.Column, heights.Count > 2 ? piece : -1));
                piece++;
            }
            for (var i = 0; i < 2 * n; i++)
                lines.Add(new(roofs[k][i], roofs[k][i + 1], MemberRole.Beam));
        }

        if (gableEnds)
            foreach (var k in new[] { 0, frames.Count - 1 })
            {
                var posts = gablePosts > 0 ? gablePosts : 2 * (int)Math.Ceiling((span / bays.Max() - 1) / 2);
                var stations = new List<double> { 0 };
                for (var i = 1; i <= posts; i++)
                {
                    var x = span * i / (posts + 1);
                    var foot = frames[k] + new Vec3(x, 0, 0);
                    var top = foot + new Vec3(0, 0, monoSlope ? eave + (ridge - eave) * x / span : eave + (ridge - eave) * (1 - Math.Abs(x - span / 2) / (span / 2)));
                    var heights = girts.Concat(GableGirts(top.Z - foot.Z)).Select(z => foot + new Vec3(0, 0, z)).Prepend(foot).Append(top).ToList();
                    for (var h = 0; h + 1 < heights.Count; h++)
                        lines.Add(new(heights[h], heights[h + 1], MemberRole.Column, heights.Count > 2 ? piece : -1, Post: true));
                    piece++;
                    stations.Add(x);
                }

                stations.Add(span);
                // Triângulo (ou trapézio) acima do beiral: longarinas só entre os pilaretes (e o pilar da parede alta da uma
                // água) que passam da altura com meio espaço de folga; a ponta junto à viga inclinada fica sem longarina.
                foreach (var z in GableGirts(ridge))
                {
                    double TopAt(double x) => x >= span - 1e-9 ? (monoSlope && rightWall ? ridge : eave)
                        : x <= 1e-9 ? eave : monoSlope ? eave + (ridge - eave) * x / span : eave + (ridge - eave) * (1 - Math.Abs(x - span / 2) / (span / 2));
                    var held = stations.Where(x => GableGirts(TopAt(x)).Any(w => Math.Abs(w - z) < 1e-9)).ToList();
                    for (var s = 0; s + 1 < held.Count; s++)
                        if (stations.IndexOf(held[s + 1]) == stations.IndexOf(held[s]) + 1)
                            lines.Add(new(frames[k] + new Vec3(held[s], 0, z), frames[k] + new Vec3(held[s + 1], 0, z), MemberRole.Purlin, Girt: true,
                                SlottedEnd: held[s + 1] >= span - 1e-9));
                }

                foreach (var z in girts)
                {
                    // Longarina na altura do consolo da ponte: começa e termina na ponta do consolo, que já sai do pilar nessa
                    // linha (senão as duas se sobrepõem e o nó fica sobre a barra).
                    var bracketLevel = craneHeight > 0 && Math.Abs(z - craneHeight) < DrawEdits.MergeTolerance;
                    var at = bracketLevel ? stations.Select((x, i) => i == 0 ? craneOffset : i == stations.Count - 1 ? span - craneOffset : x).ToList() : stations;
                    for (var s = 0; s + 1 < at.Count; s++)
                        // A longarina do oitão chega ao pilar da direita em furo oblongo: não amarra a abertura do pórtico da ponta.
                        lines.Add(new(frames[k] + new Vec3(at[s], 0, z), frames[k] + new Vec3(at[s + 1], 0, z), MemberRole.Purlin, Girt: true,
                            SlottedEnd: s + 2 == at.Count));
                }
            }

        for (var k = 0; k < bays.Count; k++)
        {
            Vec3 At(int i, int j) => roofs[k][i] + (roofs[k + 1][i] - roofs[k][i]) * ((double)j / (sagRods + 1));
            // Terça com a alma perpendicular à água, como é montada: a pressão do vento, normal à telha, vai toda ao eixo forte.
            // Em pé (sem giro), 15 % dela caía no eixo fraco, com a terça inteira de vão (flecha 5 vezes o limite no galpão da galeria).
            var tilt = Math.Atan2(ridge - eave, monoSlope ? span : span / 2);
            for (var i = 0; i <= 2 * n; i++, piece++)
                for (var j = 0; j <= sagRods; j++)
                    lines.Add(new(At(i, j), At(i, j + 1), MemberRole.Purlin, sagRods > 0 ? piece : -1, Roll: monoSlope || i < n ? -tilt : i > n ? tilt : 0));
            for (var j = 1; j <= sagRods; j++)
                for (var i = 0; i < 2 * n; i++)
                    lines.Add(new(At(i, j), At(i + 1, j), MemberRole.Tie, SagRod: true));

            foreach (var right in new[] { false, true }.Where(r => r ? rightWall : leftWall))
            {
                Vec3 Wall(double z, int j) => Base(frames[k], right) + (frames[k + 1] - frames[k]) * ((double)j / (sagRods + 1)) + new Vec3(0, 0, z);
                var zs = WallGirts(right);
                foreach (var z in zs)
                {
                    for (var j = 0; j <= sagRods; j++)
                        lines.Add(new(Wall(z, j), Wall(z, j + 1), MemberRole.Purlin, sagRods > 0 ? piece : -1, Girt: true));
                    piece++;
                }

                for (var j = 1; j <= sagRods && zs.Count > 0; j++)
                    for (var g = 0; g < zs.Count; g++)
                        lines.Add(new(Wall(zs[g], j), Wall(g + 1 < zs.Count ? zs[g + 1] : TopZ(right), j), MemberRole.Tie, SagRod: true));
            }
        }

        foreach (var k in new[] { 0, bays.Count - 1 }.Distinct())
        {
            for (var i = 0; i < 2 * n; i++)
            {
                lines.Add(new(roofs[k][i], roofs[k + 1][i + 1], MemberRole.Tie));
                lines.Add(new(roofs[k][i + 1], roofs[k + 1][i], MemberRole.Tie));
            }

            foreach (var right in new[] { false, true }.Where(r => r ? rightWall : leftWall))
            {
                lines.Add(new(Base(frames[k], right) + new Vec3(0, 0, BraceFoot), Top(frames[k + 1], right), MemberRole.Tie));
                lines.Add(new(Top(frames[k], right), Base(frames[k + 1], right) + new Vec3(0, 0, BraceFoot), MemberRole.Tie));
            }
        }

        return lines;
    }

    /// <summary>
    /// Altura do pé do X de parede acima da base do pilar, em m: no nível da placa de base não cabem a arruela e a porca do
    /// tirante; o X chega a um nó no pilar uns 5 cm acima, como no galpão IBLab da v1.0.
    /// </summary>
    public const double BraceFoot = 0.05;

    /// <summary>Pontos da base do galpão (os pés dos pilares), onde vão os apoios.</summary>
    public static IReadOnlyList<Vec3> ShedBase(IReadOnlyList<ShedLine> lines)
    {
        var columns = lines.Where(l => l.Role == MemberRole.Column).ToList();
        var bottom = columns.Count == 0 ? 0 : columns.Min(l => l.Start.Z);
        return columns.Where(l => Math.Abs(l.Start.Z - bottom) <= DrawEdits.MergeTolerance).Select(l => l.Start).ToList();
    }

    /// <summary>
    /// Panos de carga do galpão, para o vento e as cargas de cobertura: as duas paredes laterais, as duas de oitão (com a
    /// ponta da cumeeira) e as duas águas, no contorno externo dos pórticos das pontas.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Vec3>> ShedPanels(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge,
        bool monoSlope = false)
    {
        var length = bays.Sum();
        Vec3 P(double x, double y, double z) => origin + new Vec3(x, y, z);
        var half = span / 2;
        // Uma água: parede direita até o beiral alto, oitões trapezoidais e a cobertura num plano só (na mesma ordem, sem a 6ª).
        if (monoSlope)
            return
            [
                [P(0, 0, 0), P(0, length, 0), P(0, length, eave), P(0, 0, eave)],
                [P(span, 0, 0), P(span, 0, ridge), P(span, length, ridge), P(span, length, 0)],
                [P(0, 0, 0), P(0, 0, eave), P(span, 0, ridge), P(span, 0, 0)],
                [P(0, length, 0), P(span, length, 0), P(span, length, ridge), P(0, length, eave)],
                [P(0, 0, eave), P(0, length, eave), P(span, length, ridge), P(span, 0, ridge)],
            ];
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

    /// <summary>Barras com as duas pontas no plano do pano e dentro da caixa do contorno.</summary>
    private static IEnumerable<Member> InPlane(ModelDocument d, IReadOnlyList<Vec3> outline)
    {
        var n = Vec3.Cross(outline[1] - outline[0], outline[2] - outline[1]);
        n = n * (1 / n.Length);
        const double tol = 1e-3;
        bool On(Node p) => Math.Abs(Vec3.Dot(new Vec3(p.X, p.Y, p.Z) - outline[0], n)) < tol
            && p.X >= outline.Min(v => v.X) - tol && p.X <= outline.Max(v => v.X) + tol
            && p.Y >= outline.Min(v => v.Y) - tol && p.Y <= outline.Max(v => v.Y) + tol
            && p.Z >= outline.Min(v => v.Z) - tol && p.Z <= outline.Max(v => v.Z) + tol;
        return d.Members.Values.Where(m => On(m.Start) && On(m.End));
    }

    /// <summary>
    /// Galpão: barras de <see cref="ShedLines"/> com a seção de cada função; os tirantes do contraventamento só trabalham
    /// à tração, como os do <see cref="BracingEdits.AddX"/>. O apoio escolhido vai nos pés dos pilares; com
    /// <paramref name="loadPanels"/>, também os panos de <see cref="ShedPanels"/>.
    /// </summary>
    /// <remarks>
    /// Com linhas de corrente (<paramref name="sagRods"/>), as partes de cada terça viram uma peça (ADR 00197): K·L no
    /// eixo forte e flecha pela terça inteira, e a mesa superior travada nas correntes, o que dá o K·L do eixo fraco e o
    /// L_b (decisão de 22/12, <c>BucklingLengths.WeakAxis</c>). As correntes só trabalham à tração, com a seção
    /// <paramref name="sagRod"/> (sem ela, a do contraventamento). As longarinas (<paramref name="girtSpaces"/>) usam a
    /// seção <paramref name="girt"/> (sem ela, a da terça) deitada (giro de 90°, eixo forte para o vento na parede) e,
    /// com correntes, viram peças como as terças; os pilares divididos nas longarinas viram uma peça cada. Os pilaretes de
    /// oitão (<paramref name="gableEnds"/>) usam <paramref name="gablePost"/> (sem ela, a do pilar), girados 90° para
    /// o vento no oitão, com o topo em furo oblongo vertical (sem força axial nem momento para a viga). Os pilares e pilaretes divididos nas longarinas ficam travados nelas (K·L do eixo fraco).
    /// Com <paramref name="steelSheeting"/> (telha de aço parafusada), terças e longarinas ganham o critério "Galpão · terças e
    /// longarinas", que leva a mesa livre na sucção ao Anexo F da ABNT NBR 14762:2010.
    /// Com os panos (<paramref name="loadPanels"/>), o caso "G telhas e fechamento" leva o peso da telha a todos eles, e o
    /// mezanino ganha um pano de piso com <paramref name="mezzanineFloor"/> (permanente) e <paramref name="mezzanineLive"/>
    /// (uso) kN/m².
    /// Com <paramref name="simplySupportedPurlins"/>, terças e longarinas ficam biapoiadas em cada módulo (momentos
    /// liberados nas pontas, como na ligação parafusada comum), sem momento negativo sobre os pórticos.
    /// </remarks>
    public static EditCommand Shed(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        Section column, Section rafter, Section purlin, Section brace, Material material, SupportType baseSupport, bool loadPanels = false,
        int sagRods = 0, Section? sagRod = null, int girtSpaces = 0, Section? girt = null, bool gableEnds = false, Section? gablePost = null,
        bool simplySupportedPurlins = false, int gablePosts = 0, int naves = 1, double mezzanineWidth = 0, double mezzanineHeight = 0,
        Section? mezzanineBeam = null, Section? mezzanineColumn = null, bool steelSheeting = false, ShedCrane? crane = null, bool monoSlope = false,
        double mezzanineLive = MezzanineLive, double mezzanineFloor = MezzanineFloorLoad)
    {
        var lines = ShedLines(origin, span, bays, eave, ridge, purlinSpaces, sagRods, girtSpaces, gableEnds, gablePosts, naves, mezzanineWidth, mezzanineHeight,
            crane?.Height ?? 0, crane?.Offset ?? 0.5, monoSlope);
        static bool Round(Section s) => Catalog.ProfileFamilies.Of(s)?.Current.Shape == Reacao.Catalogs.Profiles.ProfileShape.RoundBar;
        var center = lines.Count == 0 ? origin : new Vec3((lines.Min(l => Math.Min(l.Start.X, l.End.X)) + lines.Max(l => Math.Max(l.Start.X, l.End.X))) / 2,
            (lines.Min(l => Math.Min(l.Start.Y, l.End.Y)) + lines.Max(l => Math.Max(l.Start.Y, l.End.Y))) / 2, 0);
        return new EditCommand("edit.generateShed", d =>
        {
            var pieces = new Dictionary<int, List<int>>();
            var (mezzanineColumns, mezzanineBeams) = (new List<int>(), new List<int>());
            var (brackets, runways) = (new List<int>(), new List<int>());
            var diagonals = new List<int>();
            var outerBottom = new HashSet<int>();
            foreach (var l in lines)
            {
                var bracket = l.Crane && Math.Abs(l.Start.Y - l.End.Y) < 1e-9;
                var section = l.Role switch
                {
                    _ when bracket => crane!.Bracket ?? column,
                    _ when l.Crane => crane!.Beam,
                    MemberRole.Column when l.Mezzanine => mezzanineColumn ?? column,
                    MemberRole.Beam when l.Mezzanine => mezzanineBeam ?? rafter,
                    MemberRole.Column when l.Post => gablePost ?? column,
                    MemberRole.Column => column,
                    MemberRole.Beam => rafter,
                    MemberRole.Purlin when l.Girt => girt ?? purlin,
                    MemberRole.Purlin => purlin,
                    _ when l.SagRod => sagRod ?? brace,
                    // A escora da fila do meio é o banzo do X entre os dois painéis (comprime com o vento longitudinal): seção da terça.
                    _ when l.Strut => purlin,
                    _ => brace,
                };
                var id = d.NextMemberId;
                // O topo do pilarete cai no meio da viga do pórtico da ponta: ela se divide ali.
                d = DrawEdits.AddMember(l.Start, l.End, section, material, MemberKinds.ForRole(l.Role), l.Role, nodeAtCrossings: l.Post).Apply(d);
                // Corrente e X de barra redonda são montados apertados: fora do limite de esbeltez 300 (NBR 8800, 5.2.8.1).
                if (l.Role == MemberRole.Tie && Round(section) && d.Members.TryGetValue(id, out var tie))
                    d = d with { Members = d.Members.SetItem(id, tie.With(design: (tie.Design ?? new MemberDesign { Role = MemberRole.Tie }) with { Pretensioned = true })) };
                if ((l.Girt || l.Role == MemberRole.Column && !l.Mezzanine && !l.Crane) && d.Members.TryGetValue(id, out var added))
                {
                    // A longarina e a telha se apoiam na mesa de fora. A longarina gira até o z local positivo (a mesa "de cima"
                    // da telha e dos travamentos) ficar para fora; no pilar e no pilarete (I simétrico, o giro muda os grupos da
                    // troca) os travamentos vão na mesa de baixo quando a de fora é a de z negativo. Sem conferir, a parede da
                    // direita e o oitão do fim ficavam com a mesa de dentro travada.
                    var roll = l.Girt || l.Post ? Math.PI / 2 : 0;
                    var z = added.With(rollAngle: roll).LocalAxes();
                    var out_ = (l.Start + l.End) / 2 - center;
                    var inward = z[2, 0] * out_.X + z[2, 1] * out_.Y < -1e-9;
                    if (inward && l.Girt)
                        roll += Math.PI;
                    else if (inward)
                        outerBottom.Add(id);
                    if (roll != 0)
                        d = d with { Members = d.Members.SetItem(id, added.With(rollAngle: roll)) };
                }
                if (l.Roll != 0 && d.Members.TryGetValue(id, out var tilted))
                    d = d with { Members = d.Members.SetItem(id, tilted.With(rollAngle: l.Roll)) };
                // Topo do pilarete com furo oblongo vertical, o detalhe usual: só leva à viga a reação horizontal do vento,
                // sem escorar a viga da ponta (que senão desce menos que os pórticos internos e comprime as terças).
                if (l.SlottedEnd && d.Members.TryGetValue(id, out var slotted))
                    d = d with { Members = d.Members.SetItem(id, slotted.WithConnections(slotted.ConnectionAtStart, slotted.ConnectionAtEnd with { Fx = 0 })) };
                if (l.Post && !lines.Any(o => o.Post && o.Start == l.End) && d.Members.TryGetValue(id, out var postTop))
                    d = d with { Members = d.Members.SetItem(id, postTop.WithConnections(postTop.ConnectionAtStart, new EndConnection(Fx: 0, My: 0, Mz: 0))) };
                if (l.Piece >= 0 && d.Members.ContainsKey(id))
                    (pieces.TryGetValue(l.Piece, out var list) ? list : pieces[l.Piece] = []).Add(id);
                if (l.Role == MemberRole.Tie && !l.SagRod && d.Members.ContainsKey(id))
                    diagonals.Add(id);
                if (l.Crane && d.Members.ContainsKey(id))
                    (bracket ? brackets : runways).Add(id);
                if (l.Mezzanine && l.Role != MemberRole.Tie && d.Members.TryGetValue(id, out var floor))
                    (floor.Design?.Role == MemberRole.Column ? mezzanineColumns : mezzanineBeams).Add(id);
            }

            if (simplySupportedPurlins)
            {
                // Pontas de cada terça ou longarina no pórtico: a primeira e a última parte da peça, ou a barra inteira.
                var spans = pieces.Values.Concat(d.Members.Values
                    .Where(m => m.Design?.Role == MemberRole.Purlin && !pieces.Values.Any(p => p.Contains(m.Id))).Select(m => new List<int> { m.Id }))
                    .Where(p => d.Members[p[0]].Design?.Role == MemberRole.Purlin);
                var members = d.Members;
                foreach (var span in spans)
                {
                    var (first, last) = (members[span[0]], members[span[^1]]);
                    // Torção solta numa ponta: a terça biapoiada não leva torção ao pórtico (a NBR 14762 não a verifica).
                    members = members.SetItem(first.Id, first.WithConnections(new EndConnection(Mx: 0, My: 0, Mz: 0), first.ConnectionAtEnd));
                    last = members[last.Id];
                    members = members.SetItem(last.Id, last.WithConnections(last.ConnectionAtStart, last.ConnectionAtEnd with { My = 0, Mz = 0 }));
                }

                d = d with { Members = members };
            }

            foreach (var ids in pieces.Values.Where(p => p.Count > 1))
            {
                // Travamentos da mesa de fora nas correntes (ou nas longarinas, no pilar), em metros a partir do início da peça.
                var parts = ids.Select(id => d.Members[id]).ToList();
                var cuts = parts.Take(parts.Count - 1).Select((_, j) => parts.Take(j + 1).Sum(m => m.Length)).ToList();
                var members = d.Members;
                foreach (var m in parts)
                    members = members.SetItem(m.Id, m.With(design: (m.Design ?? new MemberDesign { Role = MemberRole.Purlin }) with
                    {
                        LateralBuckling = outerBottom.Contains(m.Id)
                            ? new LateralBuckling { Bottom = new FlangeBracing { BracePositions = cuts } }
                            : new LateralBuckling { Top = new FlangeBracing { BracePositions = cuts } },
                    }));
                d = d with { Members = members };
                d = PieceEdits.Create(PieceEdits.NextName(d), ids).Apply(d);
            }

            // Flechas limites da ABNT NBR 8800:2024, Tabela B.1: L/250 nas terças, nas travessas de fechamento e nas vigas de
            // cobertura. Sem elas a troca pelo mais leve só olha a resistência.
            var limited = d.Members;
            foreach (var m in d.Members.Values.Where(m => m.Design is { Role: MemberRole.Purlin or MemberRole.Beam, Deflection: null }))
                limited = limited.SetItem(m.Id, m.With(design: m.Design! with
                {
                    Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
                }));
            d = d with { Members = limited };

            if (steelSheeting)
            {
                // Telha de aço parafusada na mesa externa: na sucção, a mesa livre comprimida vai pelo Anexo F da ABNT NBR
                // 14762:2010 em vez da FLT com L_b da terça inteira (critério com a chave coldFormed.panelOnTensionFlange).
                const string name = "Galpão · terças e longarinas";
                if (d.DesignCriteria.All(x => !string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                    d = d with
                    {
                        DesignCriteria = d.DesignCriteria.Add(new DesignCriterion(name, material.Kind, new MemberDesign
                        {
                            Role = MemberRole.Purlin, Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
                        }) { Options = new Dictionary<string, string> { ["coldFormed.panelOnTensionFlange"] = "true" } }),
                    };
                var linked = d.Members;
                foreach (var m in d.Members.Values.Where(m => m.Design?.Role == MemberRole.Purlin && m.Criterion is null))
                    linked = linked.SetItem(m.Id, m.With(criterion: (new CriterionLink(name)
                    {
                        Own = m.Design?.LateralBuckling?.Top?.BracePositions is { Count: > 0 } ? ["lateralBuckling.top"] : null,
                    }, m.Design)));
                d = d with { Members = linked };
            }

            if (mezzanineBeams.Count > 0)
            {
                // Vigas do mezanino biapoiadas (a principal, nas pontas da peça) e critérios próprios: flecha L/350 de viga de
                // piso (Tabela B.1) e a troca pelo mais leve separa o mezanino dos pórticos.
                var members = d.Members;
                var chained = pieces.Values.Where(p => p.All(mezzanineBeams.Contains)).ToList();
                foreach (var span in chained.Concat(mezzanineBeams.Where(id => !chained.Any(p => p.Contains(id))).Select(id => new List<int> { id })))
                {
                    // A principal chega ao pilar do mezanino rotulada só no plano dela: o eixo fraco segura o giro do pilar
                    // em torno da vertical, que senão fica sem rigidez (pilar de base rotulada e todas as vigas rotuladas).
                    var main = chained.Contains(span) || Math.Abs(members[span[0]].Start.Y - members[span[^1]].End.Y) < 1e-9;
                    members = members.SetItem(span[0], members[span[0]].WithConnections(EndConnection.Pinned, members[span[0]].ConnectionAtEnd));
                    members = members.SetItem(span[^1], members[span[^1]].WithConnections(members[span[^1]].ConnectionAtStart,
                        main ? new EndConnection(My: 0) : EndConnection.Pinned));
                }

                var floorBeam = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } };
                var mains = mezzanineBeams.Where(id => Math.Abs(members[id].Start.Y - members[id].End.Y) < 1e-9).ToList();
                var criteria = new[]
                {
                    (Name: "Mezanino · vigas principais", Ids: mains, Design: floorBeam),
                    (Name: "Mezanino · vigas secundárias", Ids: mezzanineBeams.Except(mains).ToList(), Design: floorBeam),
                    (Name: "Mezanino · pilares", Ids: mezzanineColumns, Design: new MemberDesign { Role = MemberRole.Column }),
                };
                foreach (var c in criteria.Where(c => d.DesignCriteria.All(x => !string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))))
                    d = d with { DesignCriteria = d.DesignCriteria.Add(new DesignCriterion(c.Name, material.Kind, c.Design)) };
                foreach (var c in criteria)
                    foreach (var id in c.Ids)
                        // A viga principal travada nas secundárias guarda os travamentos como ajuste próprio.
                        members = members.SetItem(id, members[id].With(criterion: (new CriterionLink(c.Name)
                        {
                            Own = members[id].Design?.LateralBuckling?.Top?.BracePositions is { Count: > 0 } ? ["lateralBuckling.top"] : null,
                        }, members[id].Design)));
                d = d with { Members = members };
            }

            // Cada X (duas linhas seguidas) vira par de contraventamento: quando as duas diagonais afrouxam (o pilar encurta com a
            // gravidade), o X trabalha com metade da rigidez em cada uma, como o real (ADR 00191), em vez de soltar a P-Delta.
            for (var i = 0; i + 1 < diagonals.Count; i += 2)
                if (BracingEdits.IsValidPair(d, diagonals[i], diagonals[i + 1]))
                    d = BracingEdits.Pair(diagonals[i], diagonals[i + 1]).Apply(d);

            if (crane is not null)
                d = CraneRunways(d, crane, material, brackets, runways);

            // P-Delta ligada, como no prédio de aço gerado (decisão da coordenação, 26/12). Com ponte rolante fica linear: o galpão
            // da galeria com ponte e vento tem 12 mil combinações; na 2ª ordem, mesmo com o teto de memória do #1334, cálculo e
            // verificação levaram ~12 min com pico de 8,4 GB (linear: ~3 min), e com a rigidez geométrica única passou de 10 min.
            // shortcut: galpão com ponte segue linear; ligar quando a 2ª ordem dessas combinações sair em poucos minutos (Motor).
            if (crane is null)
                d = d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { Enabled = true } } };
            var baseNodes = ShedBase(lines).Select(p => DrawEdits.NodeAt(d, p)!.Id).ToList();
            d = DrawEdits.SetSupports(baseNodes, baseSupport).Apply(d);
            var panelsBefore = d.LoadPanels.Keys.ToHashSet();
            if (loadPanels)
                for (var k = 0; k < naves; k++)
                    foreach (var (outline, i) in ShedPanels(origin + new Vec3(span * k, 0, 0), span, bays, eave, ridge, monoSlope).Select((o, i) => (o, i)))
                        if (!(i == 0 && k > 0) && !(i == 1 && k < naves - 1)) // sem pano de parede entre naves
                        {
                            // A telha vence o vão entre terças (ou longarinas) e só se apoia nelas: numa direção, ao longo da
                            // água ou na vertical, a carga não vai direto às vigas e pilares, que são paralelos a ela. Parede
                            // sem longarina vence o vão na horizontal, de pilar a pilar (no oitão, também até a viga inclinada): em duas direções ela carregava a terça do
                            // beiral no eixo fraco (flecha 2,3 vezes o limite) e o banzo de baixo da tesoura do oitão fora do plano
                            // (IBLab, 26/12). Tirantes ficam sempre de fora.
                            Vec3? along = i >= 4 ? outline[3] - outline[0] : girtSpaces > 0 ? new Vec3(0, 0, 1) : i < 2 ? new Vec3(0, 1, 0) : new Vec3(1, 0, 0);
                            d = PanelEdits.Add(outline, along is null ? PanelDistribution.TwoWay : PanelDistribution.OneWay, along, null, 0).Apply(d);
                            var id = d.LoadPanels.Keys.Max();
                            var label = monoSlope && i == 4 ? "Cobertura" : new[] { "Parede esquerda", "Parede direita", "Oitão frontal", "Oitão do fundo", "Cobertura, água esquerda", "Cobertura, água direita" }[i];
                            // Parede e oitão com longarinas: só elas, a terça do beiral e (no oitão) as vigas inclinadas do pórtico
                            // da ponta recebem; viga do mezanino e consolo da ponte no plano da parede não seguram o fechamento.
                            var only = i < 4 && girtSpaces > 0 ? InPlane(d, outline).Where(m => m.Design?.Role == MemberRole.Purlin
                                || m.Design?.Role == MemberRole.Beam && Math.Abs(m.Start.Z - m.End.Z) > 1e-6).Select(m => m.Id).ToList()
                                : i < 4 ? InPlane(d, outline).Where(m => m.Design?.Role == MemberRole.Column
                                    || m.Design?.Role == MemberRole.Beam && Math.Abs(m.Start.Z - m.End.Z) > 1e-6).Select(m => m.Id).ToList() : null;
                            d = d with { LoadPanels = d.LoadPanels.SetItem(id, d.LoadPanels[id] with
                            {
                                Name = naves > 1 && i >= 2 ? $"{label} (nave {k + 1})" : label,
                                Members = only,
                            }) };
                        }
            d = SheetingLoad(d, [.. d.LoadPanels.Keys.Where(id => !panelsBefore.Contains(id))]);
            if (loadPanels && mezzanineWidth > 0 && mezzanineHeight > 0)
                d = MezzanineFloor(d, origin, bays.Sum(), mezzanineWidth, mezzanineHeight, mezzanineLive, mezzanineFloor);
            return d;
        }, lines.Count);
    }

    /// <summary>
    /// Peso da telha de aço trapezoidal de 0,5 mm, com sobreposição e fixação, na superfície inclinada (ABNT NBR 6120:2019,
    /// Tabela 5), kN/m².
    /// </summary>
    public const double SheetingWeight = 0.06;

    /// <summary>Nome do caso com o peso das telhas da cobertura e do fechamento.</summary>
    public const string SheetingCase = "G telhas e fechamento";

    /// <summary>Uso padrão do mezanino gerado, kN/m²: depósitos (ABNT NBR 6120:2019, Tabela 10), a favor da segurança.</summary>
    public const double MezzanineLive = 5.0;

    /// <summary>Peso padrão do piso do mezanino gerado, kN/m².</summary>
    public const double MezzanineFloorLoad = 1.0;

    /// <summary>Casos do piso e do uso do mezanino.</summary>
    public const string MezzanineFloorCase = "G piso do mezanino", MezzanineLiveCase = "Q mezanino";

    // Antes o mezanino gerado não tinha carga nenhuma: vigas e pilares dele só levavam o próprio peso. O piso vence o vão
    // entre as vigas ao longo do galpão (uma direção, em X) e leva o peso do piso e o uso ao vigamento do mezanino.
    private static ModelDocument MezzanineFloor(ModelDocument d, Vec3 origin, double length, double width, double height, double live, double floor)
    {
        var z = origin.Z + height;
        Vec3[] outline = [new(origin.X, origin.Y, z), new(origin.X + width, origin.Y, z), new(origin.X + width, origin.Y + length, z), new(origin.X, origin.Y + length, z)];
        d = PanelEdits.Add(outline, PanelDistribution.OneWay, new Vec3(1, 0, 0), null, 0).Apply(d);
        var id = d.LoadPanels.Keys.Max();
        var beams = InPlane(d, outline).Where(m => m.Design?.Role == MemberRole.Beam).Select(m => m.Id).ToList();
        d = d with { LoadPanels = d.LoadPanels.SetItem(id, d.LoadPanels[id] with { Name = "Piso do mezanino", Members = beams }) };
        foreach (var (name, nature, value, text) in new[]
        {
            (MezzanineFloorCase, LoadNature.Permanent, floor, $"Piso do mezanino, {floor:0.##} kN/m² (valor padrão do gerador, editável)."),
            (MezzanineLiveCase, LoadNature.Variable, live, $"Uso do mezanino, {live:0.##} kN/m² (padrão do gerador: depósitos, ABNT NBR 6120:2019, Tabela 10; editável)."),
        })
        {
            if (value <= 0)
                continue;
            if (d.LoadCases.FirstOrDefault(c => c.Name == name) is not { } c)
            {
                c = new LoadCaseEntry(d.NextLoadCaseKey, name, false, 1.0, [])
                {
                    Nature = nature,
                    Description = text,
                };
                d = d with { LoadCases = d.LoadCases.Add(c), NextLoadCaseKey = d.NextLoadCaseKey + 1 };
                if (nature == LoadNature.Permanent)
                    d = JoinPermanent(d, c.Key);
            }

            d = PanelEdits.SetLoad([id], c.Key, -value).Apply(d);
        }

        return d;
    }

    // Antes o galpão gerado não tinha o peso das telhas em caso nenhum: só as barras no peso próprio.
    private static ModelDocument SheetingLoad(ModelDocument d, IReadOnlyCollection<int> panels)
    {
        if (panels.Count == 0)
            return d;
        if (d.LoadCases.FirstOrDefault(c => c.Name == SheetingCase) is not { } c)
        {
            c = new LoadCaseEntry(d.NextLoadCaseKey, SheetingCase, false, 1.0, [])
            {
                Nature = LoadNature.Permanent,
                Description = $"Telha de aço de 0,5 mm na cobertura e no fechamento, {SheetingWeight:0.00} kN/m² (ABNT NBR 6120:2019, Tabela 5).",
            };
            d = JoinPermanent(d with { LoadCases = d.LoadCases.Add(c), NextLoadCaseKey = d.NextLoadCaseKey + 1 }, c.Key);
        }

        return PanelEdits.SetLoad(panels, c.Key, -SheetingWeight).Apply(d);
    }

    // O permanente novo atua junto com o peso próprio (grupo "Juntos"): separado, cada um entrava favorável e desfavorável
    // por conta própria e o galpão da galeria com ponte passava de 12 mil para 19 mil combinações (3,4 GB).
    private static ModelDocument JoinPermanent(ModelDocument d, int key)
    {
        if (d.LoadCases.FirstOrDefault(c => c.IncludeSelfWeight && c.Nature == LoadNature.Permanent) is not { } own)
            return d;
        var i = d.LoadGroups.FindIndex(g => g.CaseKeys.Contains(own.Key));
        if (i < 0)
            return d with { LoadGroups = d.LoadGroups.Add(new LoadGroupEntry("Permanentes", LoadGroupRelation.Together, [own.Key, key])) };
        var group = d.LoadGroups[i];
        return group.Relation != LoadGroupRelation.Together || group.CaseKeys.Contains(key) ? d
            : d with { LoadGroups = d.LoadGroups.SetItem(i, group with { CaseKeys = group.CaseKeys.Add(key) }) };
    }

    // Viga de rolamento biapoiada em cada módulo, consolo engastado no pilar, critérios próprios e as posições da ponte.
    private static ModelDocument CraneRunways(ModelDocument d, ShedCrane crane, Material material, List<int> brackets, List<int> runways)
    {
        var members = d.Members;
        foreach (var id in runways)
            // Torção solta numa ponta, como na terça biapoiada: a viga não leva torção ao consolo.
            members = members.SetItem(id, members[id].WithConnections(new EndConnection(Mx: 0, My: 0, Mz: 0), EndConnection.Pinned));
        var criteria = new[]
        {
            (Name: "Galpão · vigas de rolamento", Ids: runways,
                Design: new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(crane.DeflectionRatio) } }),
            // Consolo em balanço: função genérica, sem flecha de viga e fora do pórtico na troca pelo mais leve.
            (Name: "Galpão · consolos", Ids: brackets, Design: new MemberDesign { Role = MemberRole.Generic }),
        };
        // Flecha horizontal da viga de rolamento (ABNT NBR 8800:2024, Tabela B.1), separada da vertical.
        var options = new Dictionary<string, string> { [Reacao.Codes.Design.DeflectionKeys.HorizontalRatio] = crane.HorizontalRatio.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        foreach (var c in criteria.Where(c => d.DesignCriteria.All(x => !string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))))
            d = d with { DesignCriteria = d.DesignCriteria.Add(new DesignCriterion(c.Name, material.Kind, c.Design) { Options = c.Ids == runways ? options : null }) };
        foreach (var c in criteria)
            foreach (var id in c.Ids)
                members = members.SetItem(id, members[id].With(design: c.Design, criterion: (new CriterionLink(c.Name), c.Design)));
        d = d with { Members = members };

        // Um caminho por fila de pilares, em ordem de X; cada nave tem o par vizinho (esquerdo e direito).
        var paths = runways.GroupBy(id => Math.Round(d.Members[id].Start.X, 6)).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(id => d.Members[id].Start.Y).ToList()).ToList();
        var model = ModelBridge.ToModel(d);
        var before = model.LoadCases.Count;
        var groups = new List<(string Name, int From)>();
        for (var k = 0; k + 1 < paths.Count; k += 2)
        {
            var name = paths.Count > 2 ? $"Ponte {k / 2 + 1}" : "Ponte";
            groups.Add((name, model.LoadCases.Count));
        {
            var (a, b) = (paths[k].Select(model.GetMember).ToList(), paths[k + 1].Select(model.GetMember).ToList());
            if (crane.Step is { } step)
                Reacao.Codes.Nbr.Nbr6120Crane.AddPositions(model, a, b, crane.Wheels, step, name);
            else
                Reacao.Codes.Nbr.Nbr6120Crane.AddCriticalPositions(model, a, b, crane.Wheels, name);
        }
        }

        var keys = new List<int>();
        foreach (var lc in model.LoadCases.Skip(before))
        {
            keys.Add(d.NextLoadCaseKey);
            d = d with
            {
                LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, lc.Name, false, 1.0, ModelBridge.LoadsOf(lc))
                {
                    Nature = lc.Nature,
                    PsiClass = Reacao.Codes.Nbr.Nbr8681.CraneRunwayPsi, // NBR 8681:2025, Tabela 6: ψ₀ = 1,0, acima dos 0,8 adotados sem classe
                }),
                NextLoadCaseKey = d.NextLoadCaseKey + 1,
            };
        }

        for (var g = 0; g < groups.Count; g++)
        {
            var (from, to) = (groups[g].From - before, (g + 1 < groups.Count ? groups[g + 1].From : model.LoadCases.Count) - before);
            d = d with { LoadGroups = d.LoadGroups.Add(new LoadGroupEntry(groups[g].Name, LoadGroupRelation.Alternative, [.. keys[from..to]])) };
        }

        return d;
    }
}
