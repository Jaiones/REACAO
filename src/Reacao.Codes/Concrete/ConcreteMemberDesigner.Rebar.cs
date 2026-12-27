using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Tipo da barra para o modelo de armaduras (Revit e afins).</summary>
public enum RebarKind
{
    /// <summary>Barra longitudinal reta.</summary>
    Longitudinal,
    /// <summary>Estribo fechado com ganchos de 135° (9.4.6.1).</summary>
    Stirrup,
    /// <summary>Grampo (estribo suplementar reto, 18.2.4): Points = as duas pontas do trecho reto, ganchos nas duas.</summary>
    Tie,
}

/// <summary>
/// Uma barra, ou um conjunto de barras iguais, pela linha de eixo em coordenadas globais (m). Estribo retangular:
/// <c>Points</c> é o polígono fechado pelo eixo do estribo; estribo circular: <c>Points</c> = [centro] e
/// <see cref="Radius"/> &gt; 0 (círculo no plano normal a <see cref="Direction"/>). O conjunto repete a forma
/// <see cref="Count"/> vezes a cada <see cref="Spacing"/> ao longo de <see cref="Direction"/> (unitário), a partir dela.
/// A seção fica onde a disposição da barra a põe (ponto de inserção e deslocamentos). O polígono do estribo começa no canto dos ganchos e não repete o primeiro ponto. Cada barra do modelo é um lance:
/// num pilar dividido em trechos, as longitudinais de trechos seguidos ficam nas mesmas posições em planta e a de baixo
/// leva a espera (traspasse) quando outro pilar sobe do nó de cima.
/// </summary>
/// <param name="HookAngle">Ângulo dos ganchos nas duas pontas, graus (0 = reta).</param>
/// <param name="HookLength">Ponta reta depois da dobra, m.</param>
/// <param name="BendDiameter">Diâmetro do pino de dobramento, m (Tabelas 9.1 e 9.2).</param>
public sealed record RebarPlacement(string Mark, RebarKind Kind, double Diameter, IReadOnlyList<Vector3> Points, double HookAngle,
    double HookLength, double BendDiameter, int Count = 1, double Spacing = 0, Vector3 Direction = default, double Radius = 0)
{
    /// <summary>Aço da barra: CA-60 no fio de 5 mm, CA-50 nas demais (o cálculo usa fyk = 500 MPa).</summary>
    // shortcut: aço pela bitola; quando o critério tiver o aço do estribo, ler de lá.
    public string Steel => Diameter <= 0.005 + 1e-9 ? "CA-60" : "CA-50";

    /// <summary>Camada da barra longitudinal da viga: 1 junto à face, 2 a segunda e assim por diante; 0 nas demais.</summary>
    public int Layer { get; init; }
}

/// <summary>Armadura de uma barra de concreto para levar a outro programa; cobrimento nominal em m.</summary>
public sealed record MemberRebars(int MemberId, double Cover, IReadOnlyList<RebarPlacement> Bars);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Maior desvio da barra do pilar dobrada para o traspasse com a de cima (1:6), m; acima dele, espera própria.</summary>
    // shortcut: limite de prática (dobra de até ~7,5 cm por face); ler do critério quando a tela de pilares pedir.
    public const double MaxColumnBarOffset = 0.075;

    private sealed record ColumnGeometry(Member Member, ConcreteColumnDetail Detail, Vector3 Bottom, Vector3 Top, Vector3 Ex,
        Func<Vector3, double, double, Vector3> At, IReadOnlyList<(double Y, double Z)> Positions);

    // Pé, topo, eixos e posições das barras do pilar (armadura gravada ou automática), como vão para o Revit.
    private static ColumnGeometry? ColumnFrame(StructuralModel model, int memberId, IDesignForces forces) =>
        ColumnFrames.GetOrCreateValue(forces).GetOrAdd(new(model, model.Reinforcements, memberId),
            _ => new(() => NewColumnFrame(model, memberId, forces))).Value;

    // O detalhamento de uma viga pede o dos pilares dos apoios e o das vigas que cruzam a corrida dela, os mesmos para dezenas
    // de vigas. Ficam guardados com os esforços, que são de um cálculo só, como em Columns.
    private static readonly ConditionalWeakTable<IDesignForces, ConcurrentDictionary<DetailKey, Lazy<ColumnGeometry?>>> ColumnFrames = [];
    private static readonly ConditionalWeakTable<IDesignForces, ConcurrentDictionary<DetailKey, Lazy<ConcreteBeamDetail?>>> BeamDetails = [];

    // Armadura gravada troca a lista inteira do modelo: a lista na chave faz o detalhe ser refeito.
    private readonly record struct DetailKey(StructuralModel Model, IReadOnlyList<MemberReinforcement> Reinforcements, int Member);

    private static ColumnGeometry? NewColumnFrame(StructuralModel model, int memberId, IDesignForces forces)
    {
        var m = model.GetMember(memberId);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == memberId);
        var detail = DetailColumn(model, memberId, forces,
            saved?.Longitudinal is { } l ? new AdoptedBars(l.Count, l.Diameter) : null,
            saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
        if (detail is null)
            return null;

        // Pé embaixo: x vai do ponto mais baixo ao mais alto.
        var (offStart, offEnd) = AxisOffsets(m);
        var (bottom, top) = m.StartPoint.Z <= m.EndPoint.Z ? (m.StartPoint + offStart, m.EndPoint + offEnd) : (m.EndPoint + offEnd, m.StartPoint + offStart);
        var axes = m.LocalAxes();
        var ey = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var ez = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
        var (b, h, c) = (detail.Width, detail.Height, detail.Cover);
        Vector3 At(Vector3 origin, double y, double z) => origin + ey * (y - b / 2) + ez * (z - h / 2);
        var positions = detail.Circle
            ? ColumnDetailing.CircularPositions(b, c, detail.Stirrups.Diameter, detail.Bars.Diameter, detail.Bars.Count)
            : ColumnDetailing.Positions(b, h, c, detail.Stirrups.Diameter, detail.Bars.Diameter, detail.Bars.Count);
        var list = positions.Select(p => (p.Y, p.Z)).ToList();
        if (!detail.Circle)
            ClearOfBeams(model, m, list, b, h, detail.Cover + detail.Stirrups.Diameter + detail.Bars.Diameter / 2,
                detail.Bars.Diameter, p => At(top, p.Y, p.Z));
        return new(m, detail, bottom, top, (top - bottom).Normalized(), At, list);
    }

    private static (double Stock, double Step) BarLengthsOf(StructuralModel model, Member m)
    {
        try { return ConcreteCriteria.For(model, m) is var c ? (c.StockLength, c.BarLengthStep) : default; }
        catch (FormatException) { return (ConcreteCriteria.Default.StockLength, 0); }
    }

    private static double AggregateOf(StructuralModel model, Member m)
    {
        try { return ConcreteCriteria.For(model, m).Aggregate; }
        catch (FormatException) { return ConcreteCriteria.Default.Aggregate; }
    }

    /// <summary>
    /// Barra intermediária do pilar fora da faixa das barras das vigas que chegam nos nós dele (a do pé pode ter a face de
    /// cima acima do nó, pela inserção): anda ao longo da face até
    /// a borda da faixa (meia largura da viga menos cobrimento e estribo, mais meia barra do pilar), para a barra da viga
    /// passar entre as do pilar. Só quando cabe na face com a folga de 18.3.2.2 (máx(20 mm, φ, 1,2·agregado)) e o espaçamento
    /// máximo de 18.4.2.2 (40 cm e 2b); cantos não andam. Barra que sai do meio da face para perto do canto só ganha braço
    /// na flexão: o cálculo com ela no meio fica a favor da segurança.
    /// shortcut: cobrimento e estribo da viga tomados iguais aos do pilar (5 mm); faixa da viga reta (sem mísula).
    /// </summary>
    private static void ClearOfBeams(StructuralModel model, Member column, List<(double Y, double Z)> positions,
        double b, double h, double e, double phi, Func<(double Y, double Z), Vector3> plan)
    {
        var gap = Math.Max(Math.Max(0.020, phi), 1.2 * AggregateOf(model, column));
        var maxSpacing = Math.Min(0.40, 2 * Math.Min(b, h));
        var beams = new[] { column.End, column.Start }.SelectMany(node => model.Members.Where(o => (o.Start == node || o.End == node)
            && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam && WebOf(o) is not null).Select(o => (Beam: o, Node: node))).ToList();
        foreach (var (beam, node) in beams)
        {
            var (offStart, offEnd) = AxisOffsets(beam);
            var axis = beam.Start == node ? beam.StartPoint + offStart : beam.EndPoint + offEnd;
            var dir = Flat(beam.EndPoint - beam.StartPoint);
            if (dir.Length < 1e-9)
                continue;
            dir = dir.Normalized();
            var n = new Vector3(-dir.Y, dir.X, 0);
            var band = WebOf(beam)!.Value.B / 2 - (e - phi / 2) + phi / 2;
            double Across((double Y, double Z) p) => Vector3.Dot(Flat(plan(p) - axis), n);
            for (var i = 0; i < positions.Count; i++)
            {
                var (y, z) = positions[i];
                var (onSide, onFace) = (Math.Abs(y - e) < 1e-6 || Math.Abs(y - (b - e)) < 1e-6, Math.Abs(z - e) < 1e-6 || Math.Abs(z - (h - e)) < 1e-6);
                if (onSide == onFace || Math.Abs(Across(positions[i])) >= band - 1e-6)
                    continue; // canto (ou fora da borda), ou já fora da faixa
                // Ao longo da face: z na face lateral (y fixo), y na de cima/baixo (z fixo).
                var slide = onSide ? (Y: 0.0, Z: 1.0) : (Y: 1.0, Z: 0.0);
                var rate = Across((y + slide.Y, z + slide.Z)) - Across((y, z)); // quanto a posição na faixa muda por metro
                if (Math.Abs(rate) < 0.3)
                    continue; // face paralela à viga: andar nela não tira da faixa
                var s0 = Across(positions[i]);
                var options = new[] { band, -band }.Select(t => (t - s0) / rate).OrderBy(Math.Abs);
                foreach (var move in options)
                {
                    var moved = (Y: y + slide.Y * move, Z: z + slide.Z * move);
                    var along = onSide ? moved.Z : moved.Y;
                    var face = positions.Where((q, k) => k != i && (onSide ? Math.Abs(q.Y - y) < 1e-6 : Math.Abs(q.Z - z) < 1e-6))
                        .Select(q => onSide ? q.Z : q.Y).Append(along).Order().ToList();
                    var limit = onSide ? h : b;
                    if (along < e - 1e-9 || along > limit - e + 1e-9 || face.Zip(face.Skip(1)).Any(x => x.Second - x.First < phi + gap - 1e-9 || x.Second - x.First > maxSpacing + 1e-9))
                        continue;
                    positions[i] = moved;
                    break;
                }
            }
        }
    }

    // O pilar de concreto que sai do nó de cima e sobe (o lance de cima).
    private static Member? Above(StructuralModel model, Member m)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        return model.Members.Where(o => o.Id != m.Id && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
            && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6))).MinBy(o => o.Id);
    }

    // Componente horizontal (a planta).
    private static Vector3 Flat(Vector3 v) => new(v.X, v.Y, 0);

    /// <summary>
    /// Geometria das barras do pilar (retangular ou circular) com a armadura gravada (formato 26) ou, sem ela, a do
    /// detalhamento automático: longitudinais do pé ao topo mais a espera (traspasse comprimido, 9.5.2.3) e os
    /// estribos como conjunto. Null quando o pilar não se detalha (<see cref="DetailColumn"/>).
    /// </summary>
    public static MemberRebars? ColumnRebars(StructuralModel model, int memberId, IDesignForces forces)
    {
        if (ColumnFrame(model, memberId, forces) is not { } frame)
            return null;
        var (m, detail, bottom, top, ex, At, positions) = frame;
        var (b, h, c) = (detail.Width, detail.Height, detail.Cover);
        var (bars, stirrups) = (detail.Bars, detail.Stirrups);
        var phi = bars.Diameter;
        var list = new List<RebarPlacement>();
        var feet = positions.Select(p => At(top, p.Y, p.Z)).ToList();
        Vector3 Inward(Vector3 p) => (At(top, b / 2, h / 2) - p) is { Length: > 1e-9 } v ? v.Normalized() : Vector3.Cross(ex, new Vector3(1, 0, 0)).Normalized();

        // Lance de cima: as barras dele nascem nas posições de projeto dele. Cada barra daqui procura a mais próxima de
        // lá e se dobra (1:6) até encostar nela para o traspasse; com a mesma seção, o desvio é de um φ para dentro.
        // Desvio maior que MaxColumnBarOffset (mudança grande de seção): a barra daqui termina no topo e a de cima ganha
        // uma espera própria (N4), ancorada ℓb para baixo neste lance e com o traspasse para cima.
        var above = detail.Lap > 0 && !detail.Circle ? Above(model, m) is { } up ? ColumnFrame(model, up.Id, forces) : null : null;
        var upper = above is { } u && !u.Detail.Circle ? u.Positions.Select(p => u.At(u.Bottom, p.Y, p.Z)).ToList() : null;
        var phiUp = above?.Detail.Bars.Diameter ?? phi;
        // Ao lado da barra de cima, encostada nela, para dentro do lance de cima: do lado de fora ela sairia do estribo dele.
        // A intermediária vai reto para dentro, perpendicular à face; na diagonal para o centro ela andava ao longo da face e
        // voltava para a faixa da viga de que ClearOfBeams a tirou (pilar 83 do prédio de Paiva sob a viga de 12 cm).
        Vector3 Beside(int j)
        {
            var bar = upper![j];
            var (q, all) = (above!.Positions[j], above.Positions);
            var (y0, y1, z0, z1) = (all.Min(x => x.Y), all.Max(x => x.Y), all.Min(x => x.Z), all.Max(x => x.Z));
            var (onSide, onFace) = (Math.Abs(q.Y - y0) < 1e-6 || Math.Abs(q.Y - y1) < 1e-6, Math.Abs(q.Z - z0) < 1e-6 || Math.Abs(q.Z - z1) < 1e-6);
            var (cy, cz) = (above.Detail.Width / 2, above.Detail.Height / 2);
            var target = onSide && !onFace ? (Y: cy, Z: q.Z) : onFace && !onSide ? (Y: q.Y, Z: cz) : (Y: cy, Z: cz);
            var v = Flat(above.At(above.Bottom, target.Y, target.Z) - bar);
            return bar + (v.Length > 1e-9 ? v.Normalized() : Inward(bar)) * ((phi + phiUp) / 2);
        }

        var match = new int?[feet.Count];
        var served = new bool[upper?.Count ?? 0];
        if (upper is not null)
            foreach (var (i, j, _) in feet.SelectMany((f, i) => upper.Select((g, j) => (i, j, d: Flat(g - f).Length))).OrderBy(x => x.d))
                if (match[i] is null && !served[j])
                    (match[i], served[j]) = (j, true);

        // Último lance sob vigas: sobe até a face de cima delas e dobra para dentro (a mesma conta de ANCORAGEM_TOPO_PILAR).
        ColumnTop? topAnchor = null;
        if (detail.Lap <= 0 && !detail.Circle && Fck(m.Material) is { } fckTop)
        {
            var concrete = new ConcreteDesignParameters(fckTop);
            var asCalc = double.IsFinite(detail.RequiredArea) ? Math.Min(detail.RequiredArea, bars.Area) : bars.Area;
            topAnchor = TopAnchor(model, m, b, h, c, stirrups.Diameter, phi, Anchorage.Necessary(phi, concrete, asCalc, bars.Area));
        }

        for (var i = 0; i < feet.Count; i++)
        {
            var (p, foot) = (positions[i], feet[i]);
            IReadOnlyList<Vector3> points;
            if (detail.Lap <= 0 && topAnchor is { } ta)
            {
                // Pernas de faces opostas vêm uma contra a outra na mesma linha: as que apontam para −X ficam um φ abaixo.
                var inward = Flat(Inward(foot)).Normalized();
                var legLength = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + ta.Leg;
                var leg = inward * legLength;
                // Barra fora da largura das vigas: desvia a 1:6 até entrar nela antes da face de baixo; longe demais
                // (mais que a dobra de mudança de seção), para no topo do pilar com a perna para dentro.
                var shift = ta.Shift(foot);
                if (shift.Length > MaxColumnBarOffset)
                {
                    var low = foot + ex * (ta.Lower - c - phi / 2 - BeamDetailing.MandrelDiameter(phi) / 2);
                    points = [At(bottom, p.Y, p.Z), low, low + leg];
                }
                else
                {
                    // A perna fica dentro da largura da viga: se para dentro ela sairia, vai ao longo da viga.
                    var along = ta.LegAlong(foot + shift, inward, legLength);
                    leg = along * legLength;
                    var bendAt = foot + shift + ex * (ta.Rise - (along.X + 1e-3 * along.Y < 0 ? phi : 0));
                    points = shift.Length < 1e-6
                        ? [At(bottom, p.Y, p.Z), bendAt, bendAt + leg]
                        : [At(bottom, p.Y, p.Z), foot + ex * (ta.Lower - 6 * shift.Length), foot + shift + ex * ta.Lower, bendAt, bendAt + leg];
                }
            }
            else if (detail.Lap <= 0)
                points = [At(bottom, p.Y, p.Z), foot];
            else
            {
                // Desvio até encostar por dentro na barra de cima, ou um φ para dentro sem lance em cima.
                var shift = Inward(foot) * phi;
                if (upper is not null && match[i] is { } j)
                    shift = Flat(Beside(j) - foot);
                else if (upper is not null)
                    shift = new Vector3(double.NaN, 0, 0); // sem barra em cima: termina no topo

                points = !double.IsFinite(shift.X) || shift.Length > MaxColumnBarOffset
                    ? [At(bottom, p.Y, p.Z), foot]
                    : [At(bottom, p.Y, p.Z), foot - ex * (6 * Math.Max(shift.Length, 1e-9)), foot + shift, foot + shift + ex * detail.Lap];
            }

            list.Add(new RebarPlacement("N1", RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi)));
        }

        // Esperas próprias das barras de cima que ficaram sem par ou longe demais.
        if (upper is not null && Fck(m.Material) is { } fckLap)
        {
            var lb = Anchorage.Basic(phiUp, new ConcreteDesignParameters(fckLap), 500_000, goodBond: true);
            for (var j = 0; j < upper.Count; j++)
            {
                var i = Array.IndexOf(match, j);
                if (i >= 0 && list[i].Points.Count > 2)
                    continue;
                var spot = Beside(j);
                list.Add(new RebarPlacement("N4", RebarKind.Longitudinal, phiUp, [spot - ex * lb, spot + ex * detail.Lap], 0, 0, BeamDetailing.MandrelDiameter(phiUp)));
            }
        }

        var t = stirrups.Diameter;
        var e = c + t / 2;
        var count = ColumnDetailing.StirrupCount(m.Length, stirrups.Spacing);
        var first = bottom + ex * ((m.Length - (count - 1) * stirrups.Spacing) / 2);
        var hook = Math.Max(5 * t, 0.05);
        // Pino dos estribos (Tabela 9.2): 3φt até 10 mm, 4φt até 20 mm.
        var pin = (t <= 0.010 + 1e-9 ? 3 : 4) * t;
        list.Add(detail.Circle
            ? new RebarPlacement("N2", RebarKind.Stirrup, t, [At(first, b / 2, b / 2)], 135, hook, pin, count, stirrups.Spacing, ex, b / 2 - e)
            : new RebarPlacement("N2", RebarKind.Stirrup, t, [At(first, e, e), At(first, b - e, e), At(first, b - e, h - e), At(first, e, h - e)],
                135, hook, pin, count, stirrups.Spacing, ex));

        // Grampos de 18.2.4: reto de um lado do estribo ao outro, pela barra desprotegida, ganchos envolvendo as duas.
        if (!detail.Circle)
        {
            foreach (var (ia, ib) in ColumnDetailing.SupplementaryTies(b, h, c, t, phi, bars.Count))
            {
                var (pa, pb) = (positions[ia], positions[ib]);
                var alongZ = Math.Abs(pa.Z - pb.Z) > 1e-9;
                var (from, to) = alongZ ? (At(first, pa.Y, e), At(first, pa.Y, h - e)) : (At(first, e, pa.Z), At(first, b - e, pa.Z));
                list.Add(new RebarPlacement("N3", RebarKind.Tie, t, [from, to], 135, hook, pin, count, stirrups.Spacing, ex));
            }
        }

        return new MemberRebars(memberId, c, list);
    }

    /// <summary>
    /// Geometria das barras da viga com a armadura gravada ou a automática (<see cref="DetailBeam"/>): cada posição do
    /// detalhamento com os cortes, as de baixo em camadas como cabem (espaçamento livre de 18.3.2.2) e as de cima numa
    /// linha; o gancho de 90° (9.4.2.3) entra na polilinha como perna de D/2 + φ/2 + 8φ a partir do vértice, para cima nas
    /// de baixo e para baixo nas de cima. Estribos fechados como conjunto centrado no vão.
    /// </summary>
    public static MemberRebars? BeamRebars(StructuralModel model, int memberId, IDesignForces forces)
    {
        var m = model.GetMember(memberId);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == memberId);
        if (SavedBeamDetail(model, memberId, forces) is not { } detail)
            return null;

        var axes = m.LocalAxes();
        var ex = new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]);
        var ey = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var ez = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
        var (b, h, c, t) = (detail.Width, detail.Height, detail.Cover, detail.Stirrups.Diameter);
        var (offStart, offEnd) = AxisOffsets(m);
        Vector3 At(double x, double y, double z) =>
            m.StartPoint + ex * x + offStart + (offEnd - offStart) * (x / m.Length) + ey * (y - b / 2) + ez * (z - h / 2);

        var list = new List<RebarPlacement>();
        var aggregate = AggregateOf(model, m);
        var (stock, lengthStep) = BarLengthsOf(model, m);
        var concrete = new ConcreteDesignParameters(Fck(m.Material) ?? 25);
        // Apoio intermediário (outra viga de concreto alinhada no nó): as barras que chegam a ele passam sem gancho e
        // entram ℓb no vizinho; o vizinho faz o mesmo, e a sobreposição de 2ℓb ≥ ℓ0t emenda as duas sobre o apoio
        // (18.3.2.4.1: contínuas ou emendadas sobre o apoio quando pode haver momento positivo, como com vento).
        // A barra do vizinho de número menor fica onde está; a desta, encostada nela, um φ para o meio da seção (traspasse
        // por contato), para as duas não ocuparem o mesmo lugar sobre o apoio.
        // Em cima, a negativa do apoio é uma barra só, como no Eberick: a do vão de número menor segue pelo vizinho até onde
        // a barra dele iria (com o gancho de lá), e o vizinho não a repete. Pares de mesmo φ, na ordem das marcas.
        // Fica o traspasse sobre o apoio quando a barra do vizinho passa por outro apoio do outro lado (corrida de 3 vãos ou
        // mais) ou quando a barra única passaria da barra comercial do critério (12 m se vazio).
        var (neighbourStart, neighbourEnd) = (ContinuesAt(model, m, m.Start), ContinuesAt(model, m, m.End));
        var (continuesStart, continuesEnd) = (neighbourStart is not null, neighbourEnd is not null);
        var shifted = RunPosition(model, m) % 2 == 1;
        var cross = CrossOffsets(model, m, forces);
        var through = new Dictionary<bool, (bool Owner, IReadOnlyList<(int Mine, int Theirs)> Pairs, IReadOnlyList<TopBar> Theirs)>();
        foreach (var (atStart, other) in new[] { (true, neighbourStart), (false, neighbourEnd) })
        {
            if (other is not { } oid || SavedBeamDetail(model, oid, forces) is not { } od)
                continue;
            var o = model.GetMember(oid);
            var node = atStart ? m.Start : m.End;
            var mine = TopThrough(model, m, detail, atStart);
            var theirs = TopThrough(model, o, od, o.Start == node);
            var owner = m.Id < oid;
            var (left, right) = owner ? (mine, theirs) : (theirs, mine);
            var pairs = new List<(int, int)>();
            var used = new bool[right.Count];
            for (var k = 0; k < left.Count; k++)
            {
                // A barra única não passa da barra comercial (com as pernas dos ganchos); se passa, fica o traspasse.
                var (hl, hr) = owner ? (detail.Height - 2 * detail.Cover, od.Height - 2 * od.Cover) : (od.Height - 2 * od.Cover, detail.Height - 2 * detail.Cover);
                var j = Enumerable.Range(0, right.Count).FirstOrDefault(j => !used[j] && right[j].Pairable && Math.Abs(right[j].Phi - left[k].Phi) < 1e-9
                    && left[k].Reach + right[j].Reach + (left[k].FarHook ? hl : 0) + (right[j].FarHook ? hr : 0) <= stock + 1e-9, -1);
                if (j < 0) continue;
                used[j] = true;
                pairs.Add(owner ? (k, j) : (j, k));
            }

            through[atStart] = (owner, pairs, theirs);
        }

        // Barras dos pilares nos nós da corrida (lance de baixo e de cima), pela posição na largura da viga: a barra da viga
        // que passaria sobre uma delas anda de lado até o vão entre elas, sem chegar mais perto das outras barras da camada
        // que a folga de 18.3.2.2 (a posição na largura não entra no cálculo da viga). A corrida toda olha os mesmos
        // pilares e acha as mesmas posições, e o traspasse por contato continua encostado.
        // shortcut: sem olhar a altura (barra de cima acima do topo do pilar da cobertura também desvia); pilar inclinado
        // conta pelos pontos da polilinha.
        var columnBars = RunNodes(model, m).SelectMany(node => model.Members.Where(o => o.Id != m.Id && (o.Start == node || o.End == node)
                && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column))
            .DistinctBy(o => o.Id)
            .SelectMany(o => ColumnRebars(model, o.Id, forces)?.Bars.Where(r => r.Kind == RebarKind.Longitudinal) ?? [])
            .SelectMany(r => r.Points.Select(p => (Y: Vector3.Dot(p - m.StartPoint - offStart, ey) + b / 2, Phi: r.Diameter)))
            .DistinctBy(x => (Math.Round(x.Y, 4), x.Phi)).ToList();
        bool HitsColumn(double y, double phi) => columnBars.Any(cb => Math.Abs(cb.Y - y) < (phi + cb.Phi) / 2 - 1e-4);

        // Posições na seção por face, olhando todas as marcas: cada camada tem n posições igualmente espaçadas (o maior
        // número de barras da face numa mesma seção, até o que cabe com o espaçamento livre de 18.3.2.2, pelo maior φ);
        // cada barra, na ordem das marcas, fica na primeira posição livre no trecho dela, cantos primeiro, camada 1
        // (junto à face) antes da 2. Assim duas marcas que se sobrepõem no comprimento nunca caem no mesmo lugar.
        // A grade de posições é a da corrida toda (vigas alinhadas de mesma largura e cobrimento): maior φ e maior número de
        // barras da face entre elas. Assim a barra que passa do apoio e entra ℓb no vizinho cai numa posição dele, e o
        // traspasse por contato encosta nela em vez de cair entre duas barras de lá.
        var run = RunMembers(model, m).Select(id => SavedBeamDetail(model, id, forces))
            .Where(d => d is not null && Math.Abs(d.Width - b) < 1e-9 && Math.Abs(d.Cover - c) < 1e-9 && Math.Abs(d.Stirrups.Diameter - t) < 1e-9)
            .Select(d => d!).DefaultIfEmpty(detail).ToList();
        static int Most(IReadOnlyCollection<DetailedBar> face) =>
            face.SelectMany(bar => new[] { bar.Start, bar.End }).Select(x => face.Where(o => o.Start <= x + 1e-9 && o.End >= x - 1e-9).Sum(o => o.Quantity)).DefaultIfEmpty(0).Max();
        foreach (var face in detail.Result.Bars.GroupBy(bar => bar.Bottom))
        {
            var bottom = face.Key;
            var runFace = run.SelectMany(d => d.Result.Bars.Where(o => o.Bottom == bottom)).ToList();
            var phiMax = Math.Max(face.Max(bar => bar.Diameter), runFace.Select(o => o.Diameter).DefaultIfEmpty(0).Max());
            var gap = Math.Max(Math.Max(0.020, phiMax), 1.2 * aggregate);
            // Maior φ da mesma face nos vizinhos alinhados: o deslocamento do traspasse por contato encosta na barra mais grossa.
            // Por ponta: a barra que passa no início encosta na do vizinho de lá, não na mais grossa dos dois lados.
            double PhiNeighbour(int? id) => id is { } k
                ? SavedBeamDetail(model, k, forces)?.Result.Bars.Where(o => o.Bottom == bottom).Select(o => o.Diameter).DefaultIfEmpty(0).Max() ?? 0 : 0;
            var (phiNeighbourStart, phiNeighbourEnd) = (PhiNeighbour(neighbourStart), PhiNeighbour(neighbourEnd));
            var free = b - 2 * (c + t) - phiMax; // entre os eixos das barras dos cantos
            // Quantas cabem: n·φ + (n − 1)·folga ≤ largura livre entre estribos, como na BarChoice (verificação CAMADAS).
            var perLayer = Math.Max(2, (int)Math.Floor((free + phiMax + gap) / (phiMax + gap) + 1e-9));
            var most = Math.Max(Most([.. face]), run.Select(d => Most(d.Result.Bars.Where(o => o.Bottom == bottom).ToList())).DefaultIfEmpty(0).Max());
            var taken = new List<(int Layer, int Slot, double From, double To)>();
            var shiftedBars = new List<(int Layer, double Y, double Depth, double Phi, double From, double To)>();
            int SlotsIn(int layer) => Math.Max(1, Math.Min(perLayer, most - layer * perLayer));
            // Cantos primeiro e depois de fora para dentro: 0, n−1, 1, n−2, …
            static IEnumerable<int> Order(int n) => Enumerable.Range(0, n).Select(i => i % 2 == 0 ? i / 2 : n - 1 - i / 2);
            // Posições de cada camada fora das barras dos pilares: os cantos andam para o meio até sair delas (até 3 cm, de mm
            // em mm), as do meio se redistribuem entre os cantos e depois desviam sem chegar mais perto das outras que a
            // folga. A corrida toda vê os mesmos pilares e a mesma grade, e acha as mesmas posições.
            var layerYs = new Dictionary<int, double[]>();
            double[] Ys(int layer)
            {
                if (layerYs.TryGetValue(layer, out var cached))
                    return cached;
                var n = SlotsIn(layer);
                var lo = c + t + phiMax / 2;
                var ys = Enumerable.Range(0, n).Select(k => lo + (n == 1 ? free / 2 : free * k / (n - 1))).ToArray();
                double Avoid(double y, Func<double, bool> crowds)
                {
                    if (!HitsColumn(y, phiMax))
                        return y;
                    var toMiddle = y <= b / 2 ? 1 : -1;
                    return Enumerable.Range(1, 30).SelectMany(k => new[] { y + toMiddle * k * 0.001, y - toMiddle * k * 0.001 })
                        .Where(y2 => y2 >= lo - 1e-9 && y2 <= b - lo + 1e-9 && !crowds(y2) && !HitsColumn(y2, phiMax))
                        .DefaultIfEmpty(y).First();
                }

                if (n > 1)
                {
                    var (y0, yn) = (Avoid(ys[0], _ => false), Avoid(ys[n - 1], _ => false));
                    // Os cantos só saem da barra do pilar se as do meio continuam com a folga de 18.3.2.2; senão ficam no
                    // lugar (cruzam a barra do pilar, o que a folga da viga não vê) em vez de apertar a camada toda.
                    if ((yn - y0) / (n - 1) >= phiMax + gap - 1e-9)
                        (ys[0], ys[n - 1]) = (y0, yn);
                    for (var k = 1; k < n - 1; k++)
                        ys[k] = ys[0] + (ys[n - 1] - ys[0]) * k / (n - 1);
                    for (var k = 1; k < n - 1; k++)
                    {
                        var k0 = k;
                        ys[k] = Avoid(ys[k], y2 => ys.Where((_, j) => j != k0).Any(o => Math.Abs(o - y2) < phiMax + gap - 1e-9 && Math.Abs(o - y2) < Math.Abs(o - ys[k0]) - 1e-9));
                    }
                }
                else
                    ys[0] = Avoid(ys[0], _ => false);

                return layerYs[layer] = ys;
            }

            var (countStart, countEnd) = (0, 0);
            foreach (var bar in face)
            {
                var phi = bar.Diameter;
                // Da linha da barra à ponta da perna: raio da dobra + perna (8φ do gancho ou a que desce pelo pilar de extremidade).
                double Leg(double straight) => BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + (straight > 0 ? straight : 8 * phi);
                var up = bottom ? 1 : -1;
                var lb = Anchorage.Basic(phi, concrete, 500_000, goodBond: bottom);
                var (passStart, passEnd) = (bar.HookStart && continuesStart, bar.HookEnd && continuesEnd);
                var (from, to) = (passStart ? -lb : bar.Start, passEnd ? m.Length + lb : bar.End);
                for (var i = 0; i < bar.Quantity; i++)
                {
                    var (layer, slot) = (0, 0);
                    for (; ; layer++)
                    {
                        var n = SlotsIn(layer);
                        var open = Order(n).Where(k => !taken.Any(o => o.Layer == layer && o.Slot == k && o.From < to - 1e-9 && o.To > from + 1e-9)).ToList();
                        if (open.Count > 0)
                        {
                            slot = open[0];
                            break;
                        }
                    }

                    taken.Add((layer, slot, from, to));
                    // Negativa única sobre o apoio: estende (dono) ou deixa de desenhar (vizinho de número maior).
                    var (barFrom, barTo, hookFrom, hookTo, skip) = (from, to, bar.HookStart && !passStart, bar.HookEnd && !passEnd, false);
                    var (legFrom, legTo) = (Leg(bar.LegStart), Leg(bar.LegEnd));
                    foreach (var (atStart, pass) in new[] { (true, passStart), (false, passEnd) })
                    {
                        if (bottom || !pass || !through.TryGetValue(atStart, out var shared))
                            continue;
                        var k = atStart ? countStart++ : countEnd++;
                        var pair = shared.Pairs.FirstOrDefault(p => p.Mine == k, (Mine: -1, Theirs: -1));
                        if (pair.Mine < 0)
                            continue;
                        if (!shared.Owner)
                        {
                            skip = true;
                            continue;
                        }

                        var far = shared.Theirs[pair.Theirs];
                        if (atStart)
                            (barFrom, hookFrom, legFrom) = (-far.Reach, far.FarHook, Leg(far.FarLeg));
                        else
                            (barTo, hookTo, legTo) = (m.Length + far.Reach, far.FarHook, Leg(far.FarLeg));
                    }

                    if (skip)
                        continue;
                    // Comprimento em múltiplo do critério: a ponta livre (sem gancho) se estende, sem sair da viga em que termina
                    // nem passar da barra comercial. Barra com gancho nas duas pontas fica como está: a medida é a da gaiola.
                    if (lengthStep > 0)
                    {
                        var exact = barTo - barFrom + (hookFrom ? legFrom : 0) + (hookTo ? legTo : 0);
                        var more = Math.Ceiling(exact / lengthStep - 1e-6) * lengthStep - exact;
                        var lowest = barFrom < 0 && neighbourStart is { } ns ? c - model.GetMember(ns).Length : c;
                        var highest = m.Length - c + (barTo > m.Length && neighbourEnd is { } ne ? model.GetMember(ne).Length : 0);
                        if (exact + more <= stock + 1e-9)
                        {
                            if (!hookTo && barTo + more <= highest + 1e-9)
                                barTo += more;
                            else if (!hookFrom && barFrom - more >= lowest - 1e-9)
                                barFrom -= more;
                        }
                    }

                    var ys = Ys(layer);
                    var y = ys[slot];
                    var depth = c + t + phi / 2 + layer * (phiMax + gap) + (bottom ? cross.Bottom : cross.Top);
                    List<Vector3> Points(double y, double depth)
                    {
                        var z = bottom ? depth : h - depth;
                        return
                        [
                            .. hookFrom ? [At(barFrom, y, z + up * legFrom)] : Array.Empty<Vector3>(),
                            At(barFrom, y, z), At(barTo, y, z),
                            .. hookTo ? [At(barTo, y, z + up * legTo)] : Array.Empty<Vector3>(),
                        ];
                    }

                    // Traspasse por contato com a barra do vizinho: uma viga sim, outra não, ao longo da corrida (pela
                    // posição dela), para o meio da seção, o maior φ entre o dela e o dos vizinhos. As duas metades andam em
                    // sentidos opostos e duas posições vizinhas se aproximam o dobro disso: sem espaço, o mesmo deslocamento
                    // para dentro na altura, na folga até a camada seguinte.
                    if (shifted && (barFrom < 0 || barTo > m.Length))
                    {
                        // Encostada na barra do vizinho (a mais grossa da face dele): ao lado anda a soma dos raios; na altura,
                        // o φ dela (a profundidade já conta o raio desta). Ao lado cairia sobre a barra do pilar: também na altura.
                        var partner = Math.Max(Math.Max(barFrom < 0 ? phiNeighbourStart : 0, barTo > m.Length ? phiNeighbourEnd : 0), 1e-3);
                        var step = (phi + partner) / 2;
                        var pitch = ys.Length > 1 ? ys.Zip(ys.Skip(1), (p, q) => q - p).Min() : double.MaxValue;
                        // Nem sobre outra barra desta camada já deslocada (a do meio, tirada do pilar, pode ter passado do meio).
                        var aside = y + (y <= b / 2 + 1e-9 ? step : -step);
                        bool Touches(double y2) => shiftedBars.Any(o => o.Layer == layer && o.From < barTo - 1e-9 && o.To > barFrom + 1e-9
                            && Math.Abs(o.Depth - depth) < 1e-9 && Math.Abs(o.Y - y2) < (o.Phi + phi) / 2 - 1e-9);
                        // Ao lado ela corre o vão inteiro: precisa da folga de 18.3.2.2 até a posição vizinha, não só caber.
                        if (pitch - step < phi + gap - 1e-9 || HitsColumn(aside, phi) || Touches(aside))
                            depth += partner;
                        else
                            y = aside;
                    }

                    var points = Points(y, depth);
                    shiftedBars.Add((layer, y, depth, phi, barFrom, barTo));
                    list.Add(new RebarPlacement(bar.Mark, RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi)) { Layer = layer + 1 });
                }
            }
        }

        // Armadura de pele (17.3.5.2.3 e 18.3.5) acima de 60 cm: 0,10 % da alma por face, até 5 cm²/m, barras a até
        // d/3 e 20 cm entre as camadas de cima e de baixo, retas de ponta a ponta.
        if (h > 0.60 + 1e-9)
        {
            const double skin = 0.008;
            var (z0, z1) = (c + t + 0.02, h - c - t - 0.02);
            var pitch = Math.Min((h - c - t) / 3, 0.20);
            var area = Math.Min(0.001 * b * h, 5e-4 * h);
            var count = Math.Max((int)Math.Ceiling(area / (Math.PI * skin * skin / 4) - 1e-9), (int)Math.Ceiling((z1 - z0) / pitch - 1e-9) - 1);
            var skinMark = $"N{detail.Result.Bars.Count + 2}";
            for (var i = 1; i <= count; i++)
            {
                var z = z0 + (z1 - z0) * i / (count + 1);
                foreach (var y in new[] { c + t + skin / 2, b - c - t - skin / 2 })
                    list.Add(new RebarPlacement(skinMark, RebarKind.Longitudinal, skin, [At(c, y, z), At(m.Length - c, y, z)], 0, 0,
                        BeamDetailing.MandrelDiameter(skin)));
            }
        }

        var e = c + t / 2;
        var mark = $"N{detail.Result.Bars.Count + 1}";
        // Estribo gravado: um conjunto só, como na lista de ferros; automático: faixas pelo cortante.
        IReadOnlyList<(double From, double To, double Spacing)> bands = saved?.Stirrups is null && Fck(m.Material) is { } fck
            ? StirrupBands(detail, m.Length, new ConcreteDesignParameters(fck))
            : [(0, m.Length, detail.Stirrups.Spacing)];
        // Uma faixa só: centrada, com a contagem do detalhamento. Com faixas de ponta, cada uma parte a s/2 do nó e a do meio
        // preenche o que sobra entre o último estribo de uma e o primeiro da outra: nenhum vão passa do passo da faixa.
        var sets = new List<(double X0, int Count, double Spacing)>();
        if (bands.Count == 1)
        {
            var (n, s) = (detail.Result.StirrupCount, bands[0].Spacing);
            sets.Add((Math.Max(0, (m.Length - (n - 1) * s) / 2), n, s));
        }
        else
        {
            static int Fill((double From, double To, double Spacing) band) => Math.Max(1, (int)Math.Ceiling((band.To - band.From) / band.Spacing - 1e-9));
            // As faixas das pontas têm o mesmo passo, o do detalhamento; a do meio é a outra.
            var middle = bands.MaxBy(x => x.Spacing);
            var (left, right) = (-middle.Spacing / 2, m.Length + middle.Spacing / 2);
            if (bands[0] != middle)
            {
                var (n, s) = (Fill(bands[0]), bands[0].Spacing);
                sets.Add((s / 2, n, s));
                left = s / 2 + (n - 1) * s;
            }

            if (bands[^1] != middle)
            {
                var (n, s) = (Fill(bands[^1]), bands[^1].Spacing);
                right = m.Length - s / 2 - (n - 1) * s;
                sets.Add((right, n, s));
            }

            var count = (int)Math.Ceiling((right - left) / middle.Spacing - 1e-9) - 1;
            if (count > 0)
                sets.Add(((left + right - (count - 1) * middle.Spacing) / 2, count, middle.Spacing));
        }

        foreach (var (x0, n, s) in sets.OrderBy(x => x.X0))
        {
            list.Add(new RebarPlacement(mark, RebarKind.Stirrup, t,
                [At(x0, e, e), At(x0, b - e, e), At(x0, b - e, h - e), At(x0, e, h - e)], 135, Math.Max(5 * t, 0.05),
                (t <= 0.010 + 1e-9 ? 3 : 4) * t, n, s, ex));
        }

        return new MemberRebars(memberId, c, list);
    }

    /// <summary>
    /// Lista de ferros tirada das mesmas barras que vão para o Revit, para as duas nunca divergirem: comprimento de uma
    /// barra pela polilinha (ganchos de 90° entram como a perna da polilinha, a partir do vértice, um pouco a mais que o
    /// arco: a favor da quantidade) mais as pontas de 135° de estribos e grampos; estribo fechado pelo perímetro do
    /// polígono ou do círculo. Posições iguais (marca, φ e comprimento ao milímetro) somam as quantidades.
    /// </summary>
    public static IReadOnlyList<BarMark> ScheduleOf(MemberRebars rebars) =>
        rebars.Bars.Select(b => (b.Mark, b.Diameter, Count: Math.Max(1, b.Count), Length: Math.Round(BarLength(b), 3)))
            .GroupBy(x => (x.Mark, x.Diameter, x.Length))
            .Select(g => new BarMark(g.Key.Mark, g.Key.Diameter, g.Sum(x => x.Count), g.Key.Length)).ToList();

    /// <summary>Comprimento desenvolvido de uma barra do conjunto, m (ver <see cref="ScheduleOf"/>).</summary>
    public static double BarLength(RebarPlacement b)
    {
        var hooks = b.HookAngle > 0 ? 2 * b.HookLength : 0;
        if (b.Kind == RebarKind.Stirrup && b.Radius > 0)
            return 2 * Math.PI * b.Radius + hooks;
        var path = Enumerable.Range(0, b.Points.Count - 1).Sum(i => (b.Points[i + 1] - b.Points[i]).Length);
        if (b.Kind == RebarKind.Stirrup)
            path += (b.Points[0] - b.Points[^1]).Length;
        return path + hooks;
    }

    // Outra viga de concreto (não pilar) no mesmo nó e na mesma direção: o nó é apoio intermediário de viga contínua.
    private sealed record TopBar(double Phi, double Reach, bool FarHook, bool Pairable, double FarLeg = 0);

    // Detalhe da viga com a armadura gravada, como vai para o Revit.
    private static ConcreteBeamDetail? SavedBeamDetail(StructuralModel model, int id, IDesignForces forces) =>
        BeamDetails.GetOrCreateValue(forces).GetOrAdd(new(model, model.Reinforcements, id), _ => new(() => NewBeamDetail(model, id, forces))).Value;

    private static ConcreteBeamDetail? NewBeamDetail(StructuralModel model, int id, IDesignForces forces)
    {
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == id);
        AdoptedBars? Bars(BarSet? set) => set is null ? null : new AdoptedBars(set.Count, set.Diameter);
        return DetailBeam(model, id, forces, Bars(saved?.Bottom), Bars(saved?.Top),
            saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
    }

    // Barras de cima da viga que passam pelo nó comum (início ou fim), uma por barra, na ordem das marcas: φ, distância do
    // nó à ponta de longe, gancho lá, e se a ponta de longe não passa por outro apoio (só essas viram barra única).
    private static List<TopBar> TopThrough(StructuralModel model, Member m, ConcreteBeamDetail d, bool atStart)
    {
        var farContinues = ContinuesAt(model, m, atStart ? m.End : m.Start) is not null;
        return [.. d.Result.Bars.Where(bar => !bar.Bottom && (atStart ? bar.HookStart : bar.HookEnd)).SelectMany(bar =>
        {
            var farHook = atStart ? bar.HookEnd : bar.HookStart;
            return Enumerable.Repeat(new TopBar(bar.Diameter, atStart ? bar.End : m.Length - bar.Start, farHook, !(farHook && farContinues),
                atStart ? bar.LegEnd : bar.LegStart), bar.Quantity);
        })];
    }

    // Devolve o número do vizinho (nulo sem vizinho).
    /// <summary>Quantas vigas alinhadas há antes desta na corrida, andando pelo nó de início (alterna o traspasse por contato).</summary>
    private static int RunPosition(StructuralModel model, Member m)
    {
        var (count, current, node) = (0, m, m.Start);
        var seen = new HashSet<int> { m.Id };
        while (ContinuesAt(model, current, node) is { } id && seen.Add(id))
        {
            current = model.GetMember(id);
            node = current.Start == node ? current.End : current.Start;
            count++;
        }

        return count;
    }

    private static int? ContinuesAt(StructuralModel model, Member m, Node node)
    {
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        return model.Members.Where(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material)
            && model.EffectiveDesign(o).Role != MemberRole.Column
            && Math.Abs(Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) - 1) < 1e-6
            // Mudança de largura: as barras da mais larga não cabem na grade da mais estreita (o canto fica fora da gaiola
            // dela); cada uma para no pilar com gancho, verificada como apoio extremo (ANCORAGEM_APOIO).
            && (WebOf(o) is not var (bo, _) || WebOf(m) is not var (bm, _) || Math.Abs(bo - bm) < 1e-6)).Select(o => (int?)o.Id).Min();
    }

    /// <summary>
    /// Faixas de estribo da viga para o detalhamento: nas pontas o espaçamento do detalhamento (cortante máximo) e no
    /// meio o que basta para o maior cortante do trecho central (L/4 a 3L/4), pelo modelo do critério (17.4.2.2 ou 17.4.2.3) com o smáx do
    /// 18.3.3.2, em cm inteiros. A faixa da ponta vai até a última seção que pede menos que o espaçamento do meio, mais d
    /// (fissura inclinada). Uma faixa só quando o meio não ganha nada.
    /// shortcut: a lista de ferros conta os estribos com o espaçamento único (a favor da segurança); levar as faixas para
    /// a lista quando a tela de vigas mostrar faixas.
    /// </summary>
    public static IReadOnlyList<(double From, double To, double Spacing)> StirrupBands(ConcreteBeamDetail detail, double length,
        ConcreteDesignParameters concrete)
    {
        var (b, t) = (detail.Width, detail.Stirrups.Diameter);
        var d = detail.Height - detail.Cover - t - 0.01;
        var legs = Math.Max(2, detail.Stirrups.Legs);
        double SpacingFor(double v)
        {
            var shear = BeamShear.Design(b, d, Math.Abs(v), concrete, detail.StrutAngle);
            var sMax = Math.Abs(v) <= 0.67 * shear.VRd2 ? Math.Min(0.6 * d, 0.300) : Math.Min(0.3 * d, 0.200);
            var s = Math.Min(sMax, legs * Math.PI * t * t / 4 / shear.AswPerS);
            return detail.StirrupSpacing.Round(s);
        }

        var end = detail.Stirrups.Spacing;
        var whole = new List<(double, double, double)> { (0, length, end) };
        var middle = detail.Envelope.Where(p => p.X >= length / 4 - 1e-9 && p.X <= 3 * length / 4 + 1e-9).ToList();
        if (middle.Count == 0)
            return whole;
        var mid = middle.Min(p => SpacingFor(p.V));
        if (mid <= end + 1e-9)
            return whole;
        var denser = detail.Envelope.Where(p => SpacingFor(p.V) < mid - 1e-9).ToList();
        var left = Math.Min(denser.Where(p => p.X < length / 2).Select(p => p.X + d).DefaultIfEmpty(0).Max(), length / 2);
        var right = Math.Max(denser.Where(p => p.X > length / 2).Select(p => p.X - d).DefaultIfEmpty(length).Min(), length / 2);
        // Nenhum ponto pede o passo da ponta (o d daqui não desconta as vigas cruzadas): fica o do detalhamento, com a
        // contagem dele; o passo do meio com a contagem da ponta punha o último estribo além do nó.
        if (left <= 1e-9 && right >= length - 1e-9)
            return whole;
        if (right - left < mid)
            return whole;
        var bands = new List<(double, double, double)>();
        if (left > 1e-9) bands.Add((0, left, end));
        if (right - left > 1e-9) bands.Add((left, right, mid));
        if (length - right > 1e-9) bands.Add((right, length, end));
        return bands;
    }

    /// <summary>
    /// Barras gravadas da fundação (formato 24) para o Revit, no mesmo formato das barras (<c>MemberId</c> = número da
    /// fundação). Em planta o centro é o primeiro pilar mais o deslocamento, com o giro do eixo a; o topo fica no nó do
    /// pilar. "a" corre na direção a, "b" na direção b por cima da "a", "tirante" como "a". Todas de face a face menos
    /// os cobrimentos, com gancho de 90° para cima nas duas pontas (22.6.4.1.1 e 22.7.4.1.1; perna de D/2 + φ/2 + 8φ,
    /// 9.4.2.3, limitada à altura útil). No bloco com estacas, as barras ficam nas faixas sobre as estacas, de largura
    /// 1,2 vez o diâmetro (22.7.2.1-a): "a" nas filas de estacas em a, "b" nas filas em b, divididas por igual.
    /// O que não cabe na faixa com a folga livre do 18.3.2.2 (agregado do critério de concreto) vai para uma segunda camada
    /// (<see cref="RebarPlacement.Layer"/> 1 e 2, mesma marca), e as camadas de cima sobem junto.
    /// Com <paramref name="forces"/>, entram as esperas do pilar de concreto que nasce em cada nó (22.6.4.1.2 e
    /// 22.7.4.1.4): as mesmas barras do pilar, do fundo (sobre as malhas) até o nó mais o traspasse comprimido
    /// (9.5.2.3), com gancho de 90° no pé virado para fora, paralelo a a ou a b, e os estribos do pilar dentro da fundação
    /// ("F{id}.T"; "F{id}.T1", "F{id}.T2" na associada).
    /// Bloco com estacas numa linha só (22.7.4.1.5): estribos verticais fechados φ6,3 c/15 no plano transversal por fora
    /// ("F{id}.V"; as demais barras ficam um φ para dentro deles), estribos horizontais fechados no contorno ("F{id}.L") e barras
    /// superiores ao longo da linha com ganchos para baixo ("F{id}.S").
    /// Com pilarete (<see cref="Foundation.Pedestal"/>), a fundação fica hp abaixo do nó e entram as barras verticais
    /// ("F{id}.P") e os estribos ("F{id}.PE") do pilarete, pela armadura de <see cref="Foundations.FoundationDesigner.PedestalBars"/>.
    /// shortcut: quantidades de prática (lateral φ8 c/20; superior φ10 com 1/5 do tirante), não gravadas no registro;
    /// a malha de distribuição (22.7.4.1.2) também fica de fora. Entram quando a tela de Fundações as gravar.
    /// </summary>
    public static MemberRebars? FoundationRebars(StructuralModel model, int foundationId, IDesignForces? forces = null)
    {
        if (model.Foundations.FirstOrDefault(f => f.Id == foundationId) is not { Columns: [var first, ..] } f)
            return null;
        var node = model.GetNode(first.Node);
        var (ua, ub) = (new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0), new Vector3(-Math.Sin(f.Rotation), Math.Cos(f.Rotation), 0));
        var up = new Vector3(0, 0, 1);
        // Com pilarete (pilar de aço sobre aterro), o nó fica no topo dele e a fundação hp abaixo.
        var hp = f.Pedestal(model).Height;
        var center = new Vector3(node.X + f.OffsetX, node.Y + f.OffsetY, node.Z - hp - f.H);
        var c = f.Cover;
        var bars = f.Bars ?? [];
        var phiA = bars.Where(x => Is(x, "a") || Is(x, "tirante")).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var phiB = bars.Where(x => Is(x, "b")).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var piles = f.Kind == FoundationKind.PileCap ? f.Piles ?? [] : [];
        // Linha única de estacas: todas com o mesmo y local (linha em a) ou o mesmo x (linha em b).
        var inLine = piles.Count >= 2 ? piles.All(p => Math.Abs(p.Y - piles[0].Y) < 1e-6) ? 'a'
            : piles.All(p => Math.Abs(p.X - piles[0].X) < 1e-6) ? 'b' : ' ' : ' ';
        // Bloco em linha: estribos verticais fechados por fora (φ6,3), e tudo o mais um φ para dentro deles.
        const double phiV = 0.0063;
        var wrap = inLine != ' ' ? phiV : 0;
        // Faixas (centro em "across", largura): uma fila por posição das estacas na direção transversal.
        List<(double Center, double Width)> Rows(bool alongA) => piles.Count > 0
            ? piles.Select(p => alongA ? p.Y : p.X).Select(v => Math.Round(v, 3)).Distinct().Order()
                .Select(v => (Center: v, Width: 1.2 * (f.PileDiameter ?? 0.3))).ToList()
            : [(Center: 0.0, Width: (alongA ? f.B : f.A) - 2 * c)];
        var aggregate = ConcreteCriteria.ForSlabs(model).Aggregate;
        double Gap(double phi) => Math.Max(Math.Max(0.02, phi), 1.2 * aggregate);
        int Fit(double width, double phi) => Math.Max(1, (int)Math.Floor((width + Gap(phi)) / (phi + Gap(phi)) + 1e-9));
        // Elevação das camadas de cima quando o tirante em a (ou em b) tem segunda camada.
        double Lift(bool alongA) => piles.Count > 0 && bars.Where(x => alongA ? Is(x, "a") || Is(x, "tirante") : Is(x, "b"))
            .Any(x => Math.Ceiling((double)x.Count / Rows(alongA).Count) > Fit(Rows(alongA)[0].Width, x.Diameter))
            ? (alongA ? phiA : phiB) + Gap(alongA ? phiA : phiB) : 0;
        var (liftA, liftB) = (Lift(true), Lift(false));
        var list = new List<RebarPlacement>();
        foreach (var (bar, i) in bars.Select((x, i) => (x, i)))
        {
            var alongA = Is(bar, "a") || Is(bar, "tirante");
            if (!alongA && !Is(bar, "b"))
                continue;
            var (dir, across, length) = alongA ? (ua, ub, f.A) : (ub, ua, f.B);
            var phi = bar.Diameter;
            var z = c + wrap + (alongA ? 0 : phiA + liftA) + phi / 2;
            // Na piramidal o gancho fica na borda, onde a altura é h0.
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi, (f.IsSloped ? f.EdgeHeight!.Value : f.H) - 2 * c - 2 * wrap);
            var half = length / 2 - c - phi / 2;

            var rows = Rows(alongA);
            var perRow = (int)Math.Ceiling((double)bar.Count / rows.Count);
            foreach (var (row, k) in rows.Select((r, k) => (r, k)))
            {
                var total = Math.Min(perRow, bar.Count - k * perRow);
                if (total <= 0) break;
                // No bloco, o que não cabe na faixa com a folga livre (18.3.2.2) vai para a segunda camada, φ + folga acima.
                var lower = piles.Count > 0 ? Math.Min(total, Fit(row.Width, phi)) : total;
                foreach (var (n, layer) in new[] { (lower, 1), (total - lower, 2) }.Where(x => x.Item1 > 0))
                {
                    var free = Math.Max(row.Width - (piles.Count > 0 ? 0 : phi), 0);
                    var spacing = n > 1 ? free / (n - 1) : 0;
                    var start = center + across * (row.Center - (n > 1 ? free / 2 : 0)) + up * (z + (layer - 1) * (phi + Gap(phi)));
                    list.Add(new RebarPlacement($"F{f.Id}.{i + 1}", RebarKind.Longitudinal, phi,
                        [start - dir * half + up * leg, start - dir * half, start + dir * half, start + dir * half + up * leg],
                        0, 0, BeamDetailing.MandrelDiameter(phi), n, spacing, across) { Layer = piles.Count > 0 ? layer : 0 });
                }
            }
        }

        if (inLine != ' ')
        {
            const double phiL = 0.008, phiS = 0.010, pitch = 0.20;
            var e = c + wrap + phiL / 2;
            var (zLow, zTop) = (c + wrap + phiA + liftA + phiB + liftB + phiL / 2, f.H - c - wrap - phiL / 2);
            Vector3 At(double a, double b, double z) => center + ua * a + ub * b + up * z;
            var loops = Math.Max(1, (int)Math.Floor((zTop - zLow) / pitch) + 1);
            list.Add(new RebarPlacement($"F{f.Id}.L", RebarKind.Stirrup, phiL,
                [At(-f.A / 2 + e, -f.B / 2 + e, zLow), At(f.A / 2 - e, -f.B / 2 + e, zLow), At(f.A / 2 - e, f.B / 2 - e, zLow), At(-f.A / 2 + e, f.B / 2 - e, zLow)],
                135, Math.Max(5 * phiL, 0.05), 3 * phiL, loops, pitch, up));

            var tie = bars.Where(x => inLine == 'a' ? Is(x, "a") || Is(x, "tirante") : Is(x, "b")).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
            var n = Math.Max(2, (int)Math.Ceiling(0.2 * tie / (Math.PI * phiS * phiS / 4)));
            var (dir, across, length, width) = inLine == 'a' ? (ua, ub, f.A, f.B) : (ub, ua, f.B, f.A);
            var half = length / 2 - c - phiL - phiS / 2;
            var free = width - 2 * (c + wrap + phiL) - phiS;
            var z = f.H - c - wrap - phiL - phiS / 2;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phiS) / 2 + phiS / 2 + 8 * phiS, f.H - 2 * c);
            var start = center + across * (-free / 2) + up * z;
            list.Add(new RebarPlacement($"F{f.Id}.S", RebarKind.Longitudinal, phiS,
                [start - dir * half - up * leg, start - dir * half, start + dir * half, start + dir * half - up * leg],
                0, 0, BeamDetailing.MandrelDiameter(phiS), n, free / (n - 1), across));

            // Estribos verticais fechados no plano transversal, distribuídos ao longo do tirante a cada 15 cm.
            const double stride = 0.15;
            var ev = c + phiV / 2;
            var run = length - 2 * ev;
            var vertical = (int)Math.Floor(run / stride + 1e-9) + 1;
            Vector3 V(double t, double z2) => center + dir * (-length / 2 + ev) + across * t + up * z2;
            list.Add(new RebarPlacement($"F{f.Id}.V", RebarKind.Stirrup, phiV,
                [V(-width / 2 + ev, ev), V(width / 2 - ev, ev), V(width / 2 - ev, f.H - ev), V(-width / 2 + ev, f.H - ev)],
                135, 0.05, 3 * phiV, vertical, run / (vertical - 1), dir));
        }

        if (hp > 0)
        {
            // Pilarete: barras verticais do topo da malha até o topo menos o cobrimento, pé com gancho de 90° para fora
            // (como as esperas), e estribos do topo da fundação até o topo do pilarete.
            // shortcut: o desenho leva a armadura mínima (sem os esforços); a verificação PILARETE confere a tração dos
            // chumbadores e diz se pede mais. Ler os esforços aqui quando o arranjo pela tração passar a ser comum.
            var col = first;
            var p = Foundations.FoundationDesigner.PedestalBars(col.Ap, col.Bp, c, []).Bars;
            var mesh = c + phiA + phiB;
            var (ea, eb) = (col.Ap / 2 - c - p.StirrupDiameter - p.Diameter / 2, col.Bp / 2 - c - p.StirrupDiameter - p.Diameter / 2);
            var leg = BeamDetailing.MandrelDiameter(p.Diameter) / 2 + p.Diameter / 2 + 8 * p.Diameter;
            var foot = center.Z + mesh + p.Diameter / 2;
            var head = node.Z - c;
            var axis = new Vector3(node.X, node.Y, 0);
            IEnumerable<(double A, double B)> Face(double a0, double b0, double a1, double b1, int extra) =>
                Enumerable.Range(1, extra).Select(k => (a0 + (a1 - a0) * k / (extra + 1), b0 + (b1 - b0) * k / (extra + 1)));
            (double A, double B)[] spots = [(-ea, -eb), (ea, -eb), (ea, eb), (-ea, eb),
                .. Face(-ea, -eb, ea, -eb, p.AlongA), .. Face(-ea, eb, ea, eb, p.AlongA),
                .. Face(-ea, -eb, -ea, eb, p.AlongB), .. Face(ea, -eb, ea, eb, p.AlongB)];
            foreach (var (sa, sb) in spots)
            {
                var outward = Math.Abs(sa) / ea + 1e-9 >= Math.Abs(sb) / eb ? (sa < 0 ? ua * -1 : ua) : (sb < 0 ? ub * -1 : ub);
                var at = axis + ua * sa + ub * sb;
                list.Add(new RebarPlacement($"F{f.Id}.P", RebarKind.Longitudinal, p.Diameter,
                    [new Vector3(at.X, at.Y, foot) + outward * leg, new Vector3(at.X, at.Y, foot), new Vector3(at.X, at.Y, head)],
                    0, 0, BeamDetailing.MandrelDiameter(p.Diameter)));
            }

            var es = c + p.StirrupDiameter / 2;
            var (sa2, sb2) = (col.Ap / 2 - es, col.Bp / 2 - es);
            var from = node.Z - hp + 0.05;
            var count = Math.Max(2, (int)Math.Floor((head - from) / p.StirrupSpacing + 1e-9) + 1);
            var pitch = Math.Min(p.StirrupSpacing, (head - from) / (count - 1));
            Vector3 S(double a, double b) => axis + ua * a + ub * b + up * from;
            list.Add(new RebarPlacement($"F{f.Id}.PE", RebarKind.Stirrup, p.StirrupDiameter,
                [S(-sa2, -sb2), S(sa2, -sb2), S(sa2, sb2), S(-sa2, sb2)],
                135, Math.Max(5 * p.StirrupDiameter, 0.05), 3 * p.StirrupDiameter, count, pitch, up));
        }

        if (forces is not null)
        {
            var mesh = c + wrap + phiA + liftA + phiB + liftB;
            foreach (var column in f.Columns)
            {
                var top = model.GetNode(column.Node);
                var member = model.Members.FirstOrDefault(o => IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
                    && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6)));
                if (member is null || ColumnRebars(model, member.Id, forces) is not { } rebars || Fck(member.Material) is not { } fck)
                    continue;
                foreach (var bar in rebars.Bars.Where(x => x.Kind == RebarKind.Longitudinal))
                {
                    var phi = bar.Diameter;
                    var foot = bar.Points[0];
                    var lap = Laps.Compression(phi, new ConcreteDesignParameters(fck), Math.PI * phi * phi / 4, Math.PI * phi * phi / 4);
                    // Gancho do pé para fora do centro do pilar; pilar sem excentricidade da barra aponta em a. A espera fica
                    // um φ para dentro, ao lado da barra do pilar que nasce na posição de projeto (traspasse por contato).
                    // O pé fica paralelo a a ou a b (o maior componente; canto vai em a), porque o corte não desdobra dobra
                    // diagonal.
                    var radial = new Vector3(foot.X - top.X, foot.Y - top.Y, 0);
                    var (alongA, alongB) = (Vector3.Dot(radial, ua), Vector3.Dot(radial, ub));
                    var outward = Math.Abs(alongA) + 1e-9 >= Math.Abs(alongB) ? (alongA < 0 ? ua * -1 : ua) : (alongB < 0 ? ub * -1 : ub);
                    var (x, y) = (foot.X - outward.X * phi, foot.Y - outward.Y * phi);
                    var bottom = new Vector3(x, y, center.Z + mesh + phi / 2);
                    var leg = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
                    list.Add(new RebarPlacement($"F{f.Id}.E", RebarKind.Longitudinal, phi,
                        [bottom + outward * leg, bottom, new Vector3(x, y, top.Z + lap)], 0, 0, BeamDetailing.MandrelDiameter(phi)));
                }

                // Estribos do arranque dentro da fundação: os do pilar, do topo da malha + 5 cm até o nó, no espaçamento do
                // pilar (no mínimo dois), para segurar as esperas na concretagem.
                if (rebars.Bars.FirstOrDefault(x => x.Kind == RebarKind.Stirrup) is { Spacing: > 0 } stirrup)
                {
                    var from = center.Z + mesh + 0.05;
                    var count = Math.Max(2, (int)Math.Floor((top.Z - from) / stirrup.Spacing + 1e-9) + 1);
                    var pitch = count > 1 ? Math.Min(stirrup.Spacing, (top.Z - from) / (count - 1)) : stirrup.Spacing;
                    var shift = new Vector3(0, 0, from - stirrup.Points[0].Z);
                    list.Add(stirrup with
                    {
                        Mark = f.Columns.Count > 1 ? $"F{f.Id}.T{f.Columns.ToList().IndexOf(column) + 1}" : $"F{f.Id}.T",
                        Points = [.. stirrup.Points.Select(v => v + shift)],
                        Count = count,
                        Spacing = pitch,
                        Direction = up,
                    });
                }
            }
        }

        return new MemberRebars(f.Id, c, list);

        static bool Is(FoundationBars b, string name) => b.Position.Trim().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Camadas adotadas da laje: as gravadas (formato 34) e, nas nulas, a escolha de <see cref="SlabDetailing.Choose"/>
    /// para a área por metro de <paramref name="required"/> (m²/m, com as mínimas), com as bitolas da biblioteca do
    /// critério de laje. Ordem: inferior x, inferior y, superior x, superior y.
    /// </summary>
    public static (SlabLayer? BottomX, SlabLayer? BottomY, SlabLayer? TopX, SlabLayer? TopY) SlabLayers(StructuralModel model, int plateId,
        (double BottomX, double BottomY, double TopX, double TopY)? required = null)
    {
        var plate = model.Plates.First(p => p.Id == plateId);
        var saved = model.SlabReinforcements.FirstOrDefault(r => r.Plate == plateId);
        var criteria = ConcreteCriteria.ForSlabs(model);
        SlabLayer? Pick(SlabBars? bars, double? area) =>
            bars is not null ? new SlabLayer(bars.Diameter, bars.Spacing)
            : area is { } a && double.IsFinite(a) ? ChooseLayer(criteria, a, plate.Thickness, main: true) : null;
        return (Pick(saved?.BottomX, required?.BottomX), Pick(saved?.BottomY, required?.BottomY),
            Pick(saved?.TopX, required?.TopX), Pick(saved?.TopY, required?.TopY));
    }

    // Quando nenhuma bitola escolhida cobre a área, vale a série inteira: laje sem barra seria pior que bitola fora da lista.
    private static SlabLayer? ChooseLayer(ConcreteCriteria criteria, double required, double h, bool main) =>
        SlabDetailing.Choose(required, h, main, criteria.SlabBarDiameters, criteria.SlabSpacing)
        ?? SlabDetailing.Choose(required, h, main, null, criteria.SlabSpacing) ?? SlabDetailing.Choose(required, h, main);

    // Do nó ao centroide em cada ponta: ponto de inserção e deslocamentos da disposição (ADR 0050), mesmo quando a
    // disposição é só desenho, porque a armadura vai onde o concreto está.
    private static (Vector3 Start, Vector3 End) AxisOffsets(Member m) =>
        m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
}
