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
        bool Post = false);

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
    /// das vigas fica livre); 0 escolhe o menor par com vão entre pilaretes até o maior módulo.
    /// </summary>
    public static IReadOnlyList<ShedLine> ShedLines(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        int sagRods = 0, int girtSpaces = 0, bool gableEnds = false, int gablePosts = 0)
    {
        if (gableEnds && (gablePosts < 0 || gablePosts % 2 == 1))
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
        var piece = 0;
        // Alturas das longarinas, sem a base e sem o beiral (lá já há a terça).
        var girts = Enumerable.Range(1, Math.Max(0, girtSpaces - 1)).Select(i => eave * i / girtSpaces).ToList();
        for (var k = 0; k < frames.Count; k++)
        {
            foreach (var right in new[] { false, true })
            {
                var heights = girts.Prepend(0.0).Append(eave).ToList();
                for (var h = 0; h + 1 < heights.Count; h++)
                    lines.Add(new(Base(frames[k], right) + new Vec3(0, 0, heights[h]), Base(frames[k], right) + new Vec3(0, 0, heights[h + 1]),
                        MemberRole.Column, girts.Count > 0 ? piece : -1));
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
                    var top = foot + new Vec3(0, 0, eave + (ridge - eave) * (1 - Math.Abs(x - span / 2) / (span / 2)));
                    var heights = girts.Select(z => foot + new Vec3(0, 0, z)).Prepend(foot).Append(top).ToList();
                    for (var h = 0; h + 1 < heights.Count; h++)
                        lines.Add(new(heights[h], heights[h + 1], MemberRole.Column, girts.Count > 0 ? piece : -1, Post: true));
                    piece++;
                    stations.Add(x);
                }

                stations.Add(span);
                foreach (var z in girts)
                    for (var s = 0; s + 1 < stations.Count; s++)
                        lines.Add(new(frames[k] + new Vec3(stations[s], 0, z), frames[k] + new Vec3(stations[s + 1], 0, z), MemberRole.Purlin, Girt: true));
            }

        for (var k = 0; k < bays.Count; k++)
        {
            Vec3 At(int i, int j) => roofs[k][i] + (roofs[k + 1][i] - roofs[k][i]) * ((double)j / (sagRods + 1));
            for (var i = 0; i <= 2 * n; i++, piece++)
                for (var j = 0; j <= sagRods; j++)
                    lines.Add(new(At(i, j), At(i, j + 1), MemberRole.Purlin, sagRods > 0 ? piece : -1));
            for (var j = 1; j <= sagRods; j++)
                for (var i = 0; i < 2 * n; i++)
                    lines.Add(new(At(i, j), At(i + 1, j), MemberRole.Tie, SagRod: true));

            foreach (var right in new[] { false, true })
            {
                Vec3 Wall(double z, int j) => Base(frames[k], right) + (frames[k + 1] - frames[k]) * ((double)j / (sagRods + 1)) + new Vec3(0, 0, z);
                foreach (var z in girts)
                {
                    for (var j = 0; j <= sagRods; j++)
                        lines.Add(new(Wall(z, j), Wall(z, j + 1), MemberRole.Purlin, sagRods > 0 ? piece : -1, Girt: true));
                    piece++;
                }

                for (var j = 1; j <= sagRods && girts.Count > 0; j++)
                    for (var g = 0; g < girts.Count; g++)
                        lines.Add(new(Wall(girts[g], j), Wall(g + 1 < girts.Count ? girts[g + 1] : eave, j), MemberRole.Tie, SagRod: true));
            }
        }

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
    /// <remarks>
    /// Com linhas de corrente (<paramref name="sagRods"/>), as partes de cada terça viram uma peça (ADR 00197): K·L no
    /// eixo forte e flecha pela terça inteira, e a mesa superior travada nas correntes, o que dá o K·L do eixo fraco e o
    /// L_b (decisão de 22/12, <c>BucklingLengths.WeakAxis</c>). As correntes só trabalham à tração, com a seção
    /// <paramref name="sagRod"/> (sem ela, a do contraventamento). As longarinas (<paramref name="girtSpaces"/>) usam a
    /// seção <paramref name="girt"/> (sem ela, a da terça) deitada (giro de 90°, eixo forte para o vento na parede) e,
    /// com correntes, viram peças como as terças; os pilares divididos nas longarinas viram uma peça cada. Os pilaretes de
    /// oitão (<paramref name="gableEnds"/>) usam <paramref name="gablePost"/> (sem ela, a do pilar), girados 90° para
    /// o vento no oitão, com o topo em furo oblongo vertical (sem força axial nem momento para a viga). Os pilares e pilaretes divididos nas longarinas ficam travados nelas (K·L do eixo fraco).
    /// Com <paramref name="simplySupportedPurlins"/>, terças e longarinas ficam biapoiadas em cada módulo (momentos
    /// liberados nas pontas, como na ligação parafusada comum), sem momento negativo sobre os pórticos.
    /// </remarks>
    public static EditCommand Shed(Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double ridge, int purlinSpaces,
        Section column, Section rafter, Section purlin, Section brace, Material material, SupportType baseSupport, bool loadPanels = false,
        int sagRods = 0, Section? sagRod = null, int girtSpaces = 0, Section? girt = null, bool gableEnds = false, Section? gablePost = null,
        bool simplySupportedPurlins = false, int gablePosts = 0)
    {
        var lines = ShedLines(origin, span, bays, eave, ridge, purlinSpaces, sagRods, girtSpaces, gableEnds, gablePosts);
        static bool Round(Section s) => Catalog.ProfileFamilies.Of(s)?.Current.Shape == Reacao.Catalogs.Profiles.ProfileShape.RoundBar;
        return new EditCommand("edit.generateShed", d =>
        {
            var pieces = new Dictionary<int, List<int>>();
            foreach (var l in lines)
            {
                var section = l.Role switch
                {
                    MemberRole.Column when l.Post => gablePost ?? column,
                    MemberRole.Column => column,
                    MemberRole.Beam => rafter,
                    MemberRole.Purlin when l.Girt => girt ?? purlin,
                    MemberRole.Purlin => purlin,
                    _ when l.SagRod => sagRod ?? brace,
                    _ => brace,
                };
                var id = d.NextMemberId;
                // O topo do pilarete cai no meio da viga do pórtico da ponta: ela se divide ali.
                d = DrawEdits.AddMember(l.Start, l.End, section, material, MemberKinds.ForRole(l.Role), l.Role, nodeAtCrossings: l.Post).Apply(d);
                // Corrente e X de barra redonda são montados apertados: fora do limite de esbeltez 300 (NBR 8800, 5.2.8.1).
                if (l.Role == MemberRole.Tie && Round(section) && d.Members.TryGetValue(id, out var tie))
                    d = d with { Members = d.Members.SetItem(id, tie.With(design: (tie.Design ?? new MemberDesign { Role = MemberRole.Tie }) with { Pretensioned = true })) };
                if ((l.Girt || l.Post) && d.Members.TryGetValue(id, out var added))
                    d = d with { Members = d.Members.SetItem(id, added.With(rollAngle: Math.PI / 2)) };
                // Topo do pilarete com furo oblongo vertical, o detalhe usual: só leva à viga a reação horizontal do vento,
                // sem escorar a viga da ponta (que senão desce menos que os pórticos internos e comprime as terças).
                if (l.Post && !lines.Any(o => o.Post && o.Start == l.End) && d.Members.TryGetValue(id, out var postTop))
                    d = d with { Members = d.Members.SetItem(id, postTop.WithConnections(postTop.ConnectionAtStart, new EndConnection(Fx: 0, My: 0, Mz: 0))) };
                if (l.Piece >= 0 && d.Members.ContainsKey(id))
                    (pieces.TryGetValue(l.Piece, out var list) ? list : pieces[l.Piece] = []).Add(id);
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
                    members = members.SetItem(last.Id, last.WithConnections(last.ConnectionAtStart, EndConnection.Pinned));
                }

                d = d with { Members = members };
            }

            foreach (var ids in pieces.Values.Where(p => p.Count > 1))
            {
                // Travamentos da mesa superior nas correntes (ou nas longarinas, no pilar), em metros a partir do início da peça.
                var parts = ids.Select(id => d.Members[id]).ToList();
                var cuts = parts.Take(parts.Count - 1).Select((_, j) => parts.Take(j + 1).Sum(m => m.Length)).ToList();
                var members = d.Members;
                foreach (var m in parts)
                    members = members.SetItem(m.Id, m.With(design: (m.Design ?? new MemberDesign { Role = MemberRole.Purlin }) with
                    {
                        LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = cuts } },
                    }));
                d = d with { Members = members };
                d = PieceEdits.Create(PieceEdits.NextName(d), ids).Apply(d);
            }

            // Flechas limites da ABNT NBR 8800:2024, Tabela C.1: L/180 nas terças e travessas de fechamento, L/250 nas vigas de
            // cobertura. Sem elas a troca pelo mais leve só olha a resistência.
            var limited = d.Members;
            foreach (var m in d.Members.Values.Where(m => m.Design is { Role: MemberRole.Purlin or MemberRole.Beam, Deflection: null }))
                limited = limited.SetItem(m.Id, m.With(design: m.Design! with
                {
                    Deflection = new DeflectionLimits { Total = new DeflectionLimit(m.Design.Role == MemberRole.Beam ? 250 : 180) },
                }));
            d = d with { Members = limited };

            var baseNodes = ShedBase(lines).Select(p => DrawEdits.NodeAt(d, p)!.Id).ToList();
            d = DrawEdits.SetSupports(baseNodes, baseSupport).Apply(d);
            if (loadPanels)
                foreach (var outline in ShedPanels(origin, span, bays, eave, ridge))
                    d = PanelEdits.Add(outline, PanelDistribution.TwoWay, null, null, 0).Apply(d);
            return d;
        }, lines.Count);
    }
}
