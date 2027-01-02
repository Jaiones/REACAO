using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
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
/// <param name="BendDiameter">Diâmetro do pino de dobramento, m (Tabelas 9.1 e 9.2 e, na barra que dobra tracionada no nó, 18.2.2).</param>
public sealed record RebarPlacement(string Mark, RebarKind Kind, double Diameter, IReadOnlyList<Vector3> Points, double HookAngle,
    double HookLength, double BendDiameter, int Count = 1, double Spacing = 0, Vector3 Direction = default, double Radius = 0)
{
    /// <summary>Aço da barra: CA-60 no fio de 5 mm, CA-50 nas demais (o cálculo usa fyk = 500 MPa).</summary>
    // shortcut: aço pela bitola; quando o critério tiver o aço do estribo, ler de lá.
    public string Steel => Reacao.Catalogs.Materials.ReinforcingSteels.Of(Diameter).Name;

    /// <summary>Camada da barra longitudinal da viga: 1 junto à face, 2 a segunda e assim por diante; 0 nas demais.</summary>
    public int Layer { get; init; }

    /// <summary>Estribo a mais da viga, nos terços extremos de uma emenda (NBR 6118, 9.5.2.4).</summary>
    public bool Lap { get; init; }
}

/// <summary>Armadura de uma barra de concreto para levar a outro programa; cobrimento nominal em m.</summary>
public sealed record MemberRebars(int MemberId, double Cover, IReadOnlyList<RebarPlacement> Bars)
{
    /// <summary>Viga com emenda em que os estribos, ao passo de 3 cm, ainda não somam a força de uma barra (9.5.2.4).</summary>
    public bool ThinLaps { get; init; }

    /// <summary>Barras que entram só na lista de ferros, sem lugar no desenho: as do consolo e as do colarinho do cálice.</summary>
    public IReadOnlyList<BarMark> Listed { get; init; } = [];
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Maior desvio da barra do pilar dobrada para o traspasse com a de cima (1:6), m; acima dele, espera própria.</summary>
    // shortcut: limite de prática (dobra de até ~7,5 cm por face); ler do critério quando a tela de pilares pedir.
    public const double MaxColumnBarOffset = 0.075;

    private sealed record ColumnGeometry(Member Member, ConcreteColumnDetail Detail, Vector3 Bottom, Vector3 Top, Vector3 Ex,
        Func<Vector3, double, double, Vector3> At, IReadOnlyList<(double Y, double Z)> Positions);

    // Pé, topo, eixos e posições das barras do pilar (armadura gravada ou automática), como vão para o Revit.
    private static ColumnGeometry? ColumnFrame(StructuralModel model, int memberId, IDesignForces forces) =>
        ColumnFrames.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, memberId),
            _ => new(() => NewColumnFrame(model, memberId, forces))).Value;

    /// <summary>O mesmo de <see cref="SavedBeamDetail"/> para o pilar.</summary>
    public static ConcreteColumnDetail? SavedColumnDetail(StructuralModel model, int memberId, IDesignForces forces) => ColumnFrame(model, memberId, forces)?.Detail;

    // O detalhamento de uma viga pede o dos pilares dos apoios e o das vigas que cruzam a corrida dela, os mesmos para dezenas
    // de vigas. Ficam guardados com os esforços, que são de um cálculo só, como em Columns.
    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<ColumnGeometry?>>> ColumnFrames = new();
    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<ConcreteBeamDetail?>>> BeamDetails = new();

    /// <summary>
    /// Detalhes por cálculo (<see cref="IDesignForces.Analysis"/>) e, dentro dele, por modelo: as verificações, o quantitativo e o
    /// memorial leem o mesmo cálculo cada um com os seus esforços, e refaziam tudo. As duas chaves são fracas: o detalhe some com
    /// o resultado ou com o modelo (editar as armaduras cria outro modelo).
    /// </summary>
    private sealed class DetailTable<T> where T : class, new()
    {
        private readonly ConditionalWeakTable<object, ConditionalWeakTable<StructuralModel, T>> _byAnalysis = [];

        public T Of(IDesignForces forces, StructuralModel model) => _byAnalysis.GetOrCreateValue(forces.Analysis).GetOrCreateValue(model);
    }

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
        var (b, h) = (detail.Width, detail.Height);
        Vector3 At(Vector3 origin, double y, double z) => origin + ey * (y - b / 2) + ez * (z - h / 2);
        return new(m, detail, bottom, top, (top - bottom).Normalized(), At, detail.Positions);
    }

    /// <summary>Centros das barras do pilar como são montadas, a partir do canto da seção: a distribuição no contorno, com as do
    /// meio das faces fora das barras das vigas (<see cref="ClearOfBeams"/>).</summary>
    private static List<(double Y, double Z)> ColumnBarPositions(StructuralModel model, Member m, bool circle, double b, double h, double cover,
        double stirrup, double phi, int count, bool longFaces)
    {
        if (circle)
            return [.. ColumnDetailing.CircularPositions(b, cover, stirrup, phi, count)];
        List<(double Y, double Z)> list = [.. ColumnDetailing.Positions(b, h, cover, stirrup, phi, count, longFaces)];
        var (offStart, offEnd) = AxisOffsets(m);
        var top = m.StartPoint.Z <= m.EndPoint.Z ? m.EndPoint + offEnd : m.StartPoint + offStart;
        var axes = m.LocalAxes();
        ClearOfBeams(model, m, list, b, h, cover + stirrup + phi / 2, phi, p => top
            + new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]) * (p.Y - b / 2) + new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]) * (p.Z - h / 2));
        return list;
    }

    private static (double Stock, double Step, double Equal, double Ratio) BarLengthsOf(StructuralModel model, Member m)
    {
        try { return ConcreteCriteria.For(model, m) is var c ? (c.StockLength, c.BarLengthStep, c.EqualBars, c.GroupAreaRatio) : default; }
        catch (FormatException) { return (ConcreteCriteria.Default.StockLength, 0, 0, 1); }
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
    /// passar entre as do pilar, e, se a face deixa, mais a folga de 18.3.2.2, para a barra da viga ter a folga ainda que no
    /// canto do estribo dela (numa viga de 12 cm não há outro lugar). Só quando cabe na face com a folga de 18.3.2.2 (máx(20 mm, φ, 1,2·agregado)) e o espaçamento
    /// máximo de 18.4.2.2 (40 cm e 2b); cantos não andam. Fora do meio da face a barra ganha braço num
    /// sentido da flexão e perde no outro: a verificação usa as posições daqui (<see cref="ColumnBarPositions"/>), nos dois sentidos.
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
                if (onSide == onFace || Math.Abs(Across(positions[i])) >= band + gap - 1e-6)
                    continue; // canto (ou fora da borda), ou já fora da faixa com a folga
                // Ao longo da face: z na face lateral (y fixo), y na de cima/baixo (z fixo).
                var slide = onSide ? (Y: 0.0, Z: 1.0) : (Y: 1.0, Z: 0.0);
                var rate = Across((y + slide.Y, z + slide.Z)) - Across((y, z)); // quanto a posição na faixa muda por metro
                if (Math.Abs(rate) < 0.3)
                    continue; // face paralela à viga: andar nela não tira da faixa
                var s0 = Across(positions[i]);
                var options = new[] { band + gap, -band - gap }.Select(t => (t - s0) / rate).OrderBy(Math.Abs)
                    .Concat(Math.Abs(s0) >= band - 1e-6 ? [] : new[] { band, -band }.Select(t => (t - s0) / rate).OrderBy(Math.Abs));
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

    /// <summary>Passo dos estribos do pilar nos terços extremos da emenda do pé (9.5.2.4), m; nulo quando são só os do lance.</summary>
    public static double? LapSpacing(IReadOnlyList<RebarPlacement> column)
    {
        var hoops = column.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        return hoops.Count < 2 ? null : hoops.Skip(1).Min(b =>
        {
            var steps = Vector3.Dot(b.Points[0] - hoops[0].Points[0], b.Direction) / b.Spacing;
            return (steps - Math.Floor(steps)) * b.Spacing;
        });
    }

    // Traspasse no pé do pilar: as barras do lance de baixo ou as esperas da fundação; zero onde a barra não emenda.
    private static double FootLap(StructuralModel model, ColumnGeometry frame, IDesignForces forces)
    {
        var m = frame.Member;
        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        if (model.Members.Where(o => o.Id != m.Id && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
                && (o.Start.Id == foot.Id || o.End.Id == foot.Id)).FirstOrDefault(o => Above(model, o)?.Id == m.Id) is { } below)
            return DifferentWalls(m, below) ? SplicesOf(model, below, m, forces)?.Lap ?? 0 : ColumnFrame(model, below.Id, forces)?.Detail.Lap ?? 0;
        // No cálice o pilar desce inteiro, sem emenda com esperas.
        if (model.Foundations.Any(f => f.Socket is not null && f.Columns.Any(c => c.Node == foot.Id)))
            return 0;
        return model.Foundations.Any(f => f.Columns.Any(c => c.Node == foot.Id)) || model.Supports.Any(s => s.Node.Id == foot.Id) || CarryingBeams(model, m).Count > 0
            ? UpperLap(model, frame, forces, frame.Detail.Bars.Diameter, 1, frame.Detail.Bars.Area) : 0;
    }

    /// <summary>
    /// Estribos a mais na emenda do pé do pilar (NBR 6118:2023, 9.5.2.4): no pilar todas as barras emendam na mesma seção, então em
    /// cada terço extremo os ramos somam metade da força de uma barra emendada, a 15 cm no máximo, e há um estribo até 4φ além da
    /// ponta de cima. Entram entre os do lance, na malha s/(k+1), em conjuntos de passo s: distância ao primeiro deles e quantidade. O estribo
    /// além da ponta de baixo é o último do lance de baixo ou o da fundação. <c>Enough</c> é falso no estribo fino demais para a barra, que
    /// só fecha a conta com passo que não se monta (<see cref="LeastLapPitch"/>), ou nem assim.
    /// </summary>
    private static (IReadOnlyList<(double Offset, int Count)> Sets, bool Enough) LapStirrups(StructuralModel model, ColumnGeometry frame, IDesignForces forces, double first)
    {
        var (d, m) = (frame.Detail, frame.Member);
        if (d.Stirrups.Spacing <= 0 || Fck(m.Material) is not { } fck || FootLap(model, frame, forces) is not (> 0 and var lap))
            return ([], true);
        var (phi, t, s) = (d.Bars.Diameter, d.Stirrups.Diameter, d.Stirrups.Spacing);
        // Na emenda comprimida o estribo a 4φ além da ponta é um dos do terço (9.5.2.4.2); na tracionada todos ficam dentro (9.5.2.4.1).
        int Hoops(double ratio) => (int)Math.Ceiling(Math.Min(1, ratio) * LapHoops(phi, t) - 1e-6);
        var needed = Math.Max(Hoops(double.IsFinite(d.RequiredArea) ? d.RequiredArea / d.Bars.Area : 1) - (lap + 4 * phi <= m.Length - d.Cover - t / 2 ? 1 : 0),
            Hoops(FootTension(frame, forces, new ConcreteDesignParameters(fck))));
        var (low, high) = (d.Cover + t / 2, Math.Min(lap + 4 * phi, m.Length - d.Cover - t / 2));
        // Pé e topo de cada terço; o de cima vai até o estribo além da ponta.
        (double From, double To)[] thirds = [(low, lap / 3), (2 * lap / 3, high)];
        for (var k = 0; ; k++)
        {
            var pitch = s / (k + 1);
            int Within(double from, double to) => Math.Max(0, (int)Math.Floor((to - first) / pitch + 1e-6) - (int)Math.Ceiling((from - first) / pitch - 1e-6) + 1);
            var enough = pitch <= 0.15 + 1e-9 && Within(low, lap / 3) >= needed && Within(2 * lap / 3, Math.Min(lap, high)) >= needed && (lap >= high || Within(lap, high) >= 1);
            if (!enough && s / (k + 2) >= 0.015)
                continue;
            return ([.. from range in thirds
                    from j in Enumerable.Range(1, k)
                    let start = first + j * pitch
                    let i0 = (int)Math.Ceiling((range.From - start) / s - 1e-6)
                    let count = (int)Math.Floor((range.To - start) / s + 1e-6) - i0 + 1
                    where count > 0
                    select (j * pitch + i0 * s, count)], enough && pitch >= LeastLapPitch - 1e-9);
        }
    }

    /// <summary>
    /// Barras transversais de diâmetro <paramref name="t"/> que somam metade da força de uma barra emendada, em cada terço extremo
    /// (Figura 9.5); no pilar são estribos, com os dois ramos. O teto de 435 MPa do fio CA-60 é da força cortante (17.4.2.2) e não entra aqui.
    /// </summary>
    private static double LapHoops(double phi, double t) => phi * phi * Reacao.Catalogs.Materials.ReinforcingSteels.Of(phi).Fyk
        / (2 * t * t * Reacao.Catalogs.Materials.ReinforcingSteels.Of(t).Fyk);

    // Menor passo dos estribos do pilar, m: com φ 5 sobram 2 cm livres.
    private const double LeastLapPitch = 0.025;

    /// <summary>
    /// Primeiro estribo do lance, a partir do pé. Centrados nele; se o de cima fica a menos do cobrimento do topo, o conjunto desce até
    /// guardá-lo (7.4.7). Com emenda no nó de cima o último fica a até 4φ do topo, além da ponta das barras comprimidas do lance de cima (9.5.2.4.2).
    /// </summary>
    private static double FirstStirrup(ConcreteColumnDetail detail, double length, double phiUp)
    {
        var slack = length - (ColumnDetailing.StirrupCount(length, detail.Stirrups.Spacing) - 1) * detail.Stirrups.Spacing;
        return slack - Math.Max(detail.Lap > 0 ? Math.Min(slack / 2, 4 * phiUp) : slack / 2, detail.Cover + detail.Stirrups.Diameter / 2);
    }

    /// <summary>Estribos do pilar finos demais para a emenda do pé (<see cref="LapStirrups(StructuralModel, ColumnGeometry, IDesignForces, double)"/>): os terços extremos não somam a força de uma barra emendada.</summary>
    internal static bool ThinLapStirrups(StructuralModel model, int memberId, IDesignForces forces) =>
        ColumnFrame(model, memberId, forces) is { } frame && !LapStirrups(model, frame, forces,
            FirstStirrup(frame.Detail, frame.Member.Length, Above(model, frame.Member) is { } up ? ColumnFrame(model, up.Id, forces)?.Detail.Bars.Diameter ?? 0 : 0)).Enough;

    // O pilar de concreto que sai do nó de cima e sobe (o lance de cima).
    private static Member? Above(StructuralModel model, Member m)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        return model.Members.Where(o => o.Id != m.Id && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
            && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6))).MinBy(o => o.Id);
    }

    // Barra do último lance sob vigas, de start ao topo (foot) e à perna que dobra para inward.
    private static IReadOnlyList<Vector3> LastStoreyBar(ColumnTop ta, Vector3 start, Vector3 foot, Vector3 inward, Vector3 ex, double cover, double phi)
    {
        // Pernas de faces opostas vêm uma contra a outra na mesma linha: as que apontam para −X ficam um φ abaixo.
        var legLength = ta.Bend / 2 + phi / 2 + ta.Leg;
        // Barra fora da largura das vigas: desvia a 1:6 até entrar nela antes da face de baixo; longe demais
        // (mais que a dobra de mudança de seção), sobe reta no pilar ao lado da viga ou, se ele acaba embaixo dela, para ali.
        var shift = ta.Shift(foot);
        if (shift.Length > MaxColumnBarOffset)
        {
            var low = foot + ex * (ta.FarRise is { } rise ? rise - (inward.X + 1e-3 * inward.Y < 0 ? phi : 0) : ta.Lower - cover - phi / 2 - ta.Bend / 2);
            return [start, low, low + inward * legLength];
        }

        // A perna fica dentro da largura da viga: se para dentro ela sairia, vai ao longo da viga.
        var along = ta.LegAlong(foot + shift, inward, legLength);
        var bendAt = foot + shift + ex * (ta.Rise - (along.X + 1e-3 * along.Y < 0 ? phi : 0));
        return shift.Length < 1e-6
            ? [start, bendAt, bendAt + along * legLength]
            : [start, foot + ex * (ta.Lower - 6 * shift.Length), foot + shift + ex * ta.Lower, bendAt, bendAt + along * legLength];
    }

    // Componente horizontal (a planta).
    private static Vector3 Flat(Vector3 v) => new(v.X, v.Y, 0);

    /// <summary>
    /// Geometria das barras do pilar (retangular ou circular) com a armadura gravada (formato 26) ou, sem ela, a do
    /// detalhamento automático: longitudinais do pé ao topo mais a espera (traspasse de 9.5.2.2 e 9.5.2.3) e os
    /// estribos como conjunto. Null quando o pilar não se detalha (<see cref="DetailColumn"/>).
    /// </summary>
    public static MemberRebars? ColumnRebars(StructuralModel model, int memberId, IDesignForces forces) =>
        ColumnCage(model, memberId, forces) is { } cage ? cage with { Bars = [.. cage.Bars, .. BeamStarterBars(model, memberId, forces, cage.Bars), .. OpeningCornerBars(model, memberId, forces, cage.Bars).Bars.SelectMany(x => x.Bars)], Listed = CorbelMarks(model, memberId, forces) } : null;

    // Pilar que nasce em viga: uma espera por barra, das barras de baixo da viga ao traspasse acima da face de cima dela. As vigas se
    // resolvem sem elas, e cada espera procura o lugar mais livre entre as barras das vigas, dentro da gaiola do pilar.
    private static IEnumerable<RebarPlacement> BeamStarterBars(StructuralModel model, int memberId, IDesignForces forces, IReadOnlyList<RebarPlacement> cage)
    {
        var column = model.GetMember(memberId);
        if (CarryingBeams(model, column).Count == 0 || ColumnFrame(model, memberId, forces) is not { } frame)
            yield break;
        var (m, detail, bottom, _, _, At, positions) = frame;
        var phi = detail.Bars.Diameter;
        if (StartersOnBeam(model, m, detail.Cover, phi) is not { } rest)
            yield break;
        var node = m.StartPoint.Z <= m.EndPoint.Z ? m.Start : m.End;
        var (pin, lap) = (BeamDetailing.MandrelDiameter(phi), FootLap(model, frame, forces));
        var taken = new Occupied([node], AggregateOf(model, m));
        taken.Take(cage);
        foreach (var o in model.Members.Where(o => (o.Start == node || o.End == node) && IsRole(model, o, MemberRole.Beam) && WebOf(o) is not null))
            taken.Take(MainRebars(model, o, forces));
        var (y0, y1, z0, z1) = (positions.Min(p => p.Y), positions.Max(p => p.Y), positions.Min(p => p.Z), positions.Max(p => p.Z));
        var steps = Enumerable.Range(-6, 13).Select(i => 0.004 * i).ToList();
        foreach (var p in positions)
        {
            var bar = At(bottom, p.Y, p.Z);
            if (rest.Far(bar))
                continue; // sem viga embaixo: ANCORAGEM_PILAR_NA_VIGA reprova
            Vector3[] Points(Vector3 at, Vector3 leg)
            {
                // Barras afastadas mais de 4φ livres: o traspasse cresce da distância livre (9.5.2.2.1).
                var clear = (at - Flat(bar)).Length - phi;
                var low = new Vector3(at.X, at.Y, rest.Rest + phi / 2);
                return [low + leg * (pin / 2 + phi / 2 + 8 * phi), low, new Vector3(at.X, at.Y, Math.Max(rest.Upper, bottom.Z) + lap + (clear > 4 * phi ? clear : 0))];
            }

            var best = (from dy in steps
                        from dz in steps
                        where p.Y + dy >= y0 - 1e-9 && p.Y + dy <= y1 + 1e-9 && p.Z + dz >= z0 - 1e-9 && p.Z + dz <= z1 + 1e-9
                        let place = rest.Place(At(bottom, p.Y + dy, p.Z + dz))
                        let points = Points(place.At, place.Leg)
                        select (Points: points, Cost: Math.Round(taken.Overlap(phi, points[1], points[2]) + taken.Overlap(phi, true, points[0], points[1]), 4), Away: (place.At - Flat(bar)).Length))
                .OrderBy(x => x.Cost).ThenBy(x => x.Away).First().Points;
            var starter = new RebarPlacement("N5", RebarKind.Longitudinal, phi, best, 0, 0, pin);
            taken.Take([starter]);
            yield return starter;
        }
    }

    // As barras do próprio lance, sem as esperas que dependem das vigas: é o que a disposição das barras das vigas enxerga.
    private static MemberRebars? ColumnCage(StructuralModel model, int memberId, IDesignForces forces)
    {
        if (model.GetMember(memberId) is var own0 && model.EffectiveDesign(own0).Role == MemberRole.Column && IsConcrete(own0.Material) && CoreOf(own0) is { } core)
            return CoreRebars(model, own0, core, forces);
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
        // Lance de cima maior: a espera fica dentro do contorno dos dois lances, e o traspasse cresce do que passar de 4φ livres (9.5.2.2.1).
        var common = above is null ? null : WiderAbove(model, m)?.Common;
        Vector3 Spot(int j)
        {
            if (common is not { } k)
                return Beside(j);
            var q = above!.Positions[j];
            var (y, z) = InCommon(k, q.Y - above.Detail.Width / 2, q.Z - above.Detail.Height / 2, c, stirrups.Diameter, phi, phiUp);
            var origin = above.At(above.Bottom, above.Detail.Width / 2 + y, above.Detail.Height / 2 + z);
            return Flat(origin - upper![j]).Length < (phi + phiUp) / 2 - 1e-9 ? Beside(j) : origin;
        }

        double LapAt(Vector3 spot, int j) => detail.Lap + (Flat(spot - upper![j]).Length - (phi + phiUp) / 2 is var clear && common is not null && clear > 4 * Math.Max(phi, phiUp) ? clear : 0);

        // Ao lado da barra de cima, encostada nela, para dentro do lance de cima: do lado de fora ela sairia do estribo dele.
        // A intermediária vai reto para dentro, perpendicular à face, ou ao longo da face, o que tirar menos largura das barras
        // das vigas do nó: em pilar de 20 cm as duas emendas para dentro fechavam a passagem das barras de cima da viga.
        Vector3 Beside(int j)
        {
            var bar = upper![j];
            var (q, all) = (above!.Positions[j], above.Positions);
            var (y0, y1, z0, z1) = (all.Min(x => x.Y), all.Max(x => x.Y), all.Min(x => x.Z), all.Max(x => x.Z));
            var (onSide, onFace) = (Math.Abs(q.Y - y0) < 1e-6 || Math.Abs(q.Y - y1) < 1e-6, Math.Abs(q.Z - z0) < 1e-6 || Math.Abs(q.Z - z1) < 1e-6);
            var (cy, cz) = (above.Detail.Width / 2, above.Detail.Height / 2);
            var target = onSide && !onFace ? (Y: cy, Z: q.Z) : onFace && !onSide ? (Y: q.Y, Z: cz) : (Y: cy, Z: cz);
            var v = Flat(above.At(above.Bottom, target.Y, target.Z) - bar);
            var spot = bar + (v.Length > 1e-9 ? v.Normalized() : Inward(bar)) * ((phi + phiUp) / 2);
            if (onSide == onFace)
                return spot;
            var gap = ClearNeed(phi, phiUp, vertical: false, AggregateOf(model, m));
            var along = new[] { 1, -1 }.Select(d => Flat(above.At(above.Bottom, onSide ? q.Y : q.Y + d, onSide ? q.Z + d : q.Z) - bar))
                .Select(a => bar + a * ((phi + phiUp) / 2))
                // Livre das outras barras e das emendas delas (até um φ para dentro).
                .Where(a => upper.Where((_, k) => k != j).All(o => Flat(a - o).Length >= (phi + phiUp) / 2 + phi + gap));
            return along.Prepend(spot).MinBy(a => Math.Round(Narrowed(a, upper), 4));
        }

        // Largura que a emenda na posição p ainda tira, somando as vigas do nó de cima, da faixa das barras delas.
        double Narrowed(Vector3 p, List<Vector3> taken)
        {
            var node = m.StartPoint.Z <= m.EndPoint.Z ? m.End : m.Start;
            return model.Members.Where(o => (o.Start == node || o.End == node) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam && WebOf(o) is not null).Sum(o =>
            {
                var axis = o.Start == node ? o.StartPoint + AxisOffsets(o).Start : o.EndPoint + AxisOffsets(o).End;
                var dir = Flat(o.EndPoint - o.StartPoint).Normalized();
                var (n, half) = (new Vector3(-dir.Y, dir.X, 0), WebOf(o)!.Value.B / 2 - c - detail.Stirrups.Diameter);
                (double From, double To) Band(Vector3 v, double d) => Vector3.Dot(Flat(v - axis), n) is var a ? (Math.Max(-half, a - d / 2), Math.Min(half, a + d / 2)) : default;
                var (from, to) = Band(p, phi);
                var shared = taken.Select(q => Band(q, phiUp)).Select(q => Math.Min(to, q.To) - Math.Max(from, q.From)).DefaultIfEmpty(0).Max();
                return Math.Max(0, to - from) - Math.Max(0, Math.Min(shared, to - from));
            });
        }

        // Barra daqui mais fina, que não cobre a armadura do lance de cima: a espera sai com a bitola de cima.
        var own = above is not null && OwnStarters(phi, above.Detail);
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
            var asCalc = double.IsFinite(detail.RequiredArea) ? Math.Min(detail.RequiredArea, bars.Area) : bars.Area;
            topAnchor = TopAnchor(model, m, b, h, c, stirrups.Diameter, bars, asCalc, new ConcreteDesignParameters(fckTop))?.Top;
        }

        // Lance de cima em L, T ou U: a emenda de JointBars.
        var joint = JointBars(model, m, forces);
        for (var i = 0; i < feet.Count; i++)
        {
            var (p, foot) = (positions[i], feet[i]);
            IReadOnlyList<Vector3> points;
            var pinTop = BeamDetailing.MandrelDiameter(phi);
            if (joint is { } next)
                points = next.Bar(i, At(bottom, p.Y, p.Z), foot, ex);
            else if (detail.Lap <= 0 && topAnchor is { } ta)
            {
                // Pernas de faces opostas vêm uma contra a outra na mesma linha: as que apontam para −X ficam um φ abaixo.
                pinTop = ta.Bend;
                points = LastStoreyBar(ta, At(bottom, p.Y, p.Z), foot, Flat(Inward(foot)).Normalized(), ex, c, phi);
            }
            else if (detail.Lap <= 0)
                points = [At(bottom, p.Y, p.Z), foot];
            else
            {
                // Desvio até encostar por dentro na barra de cima, ou um φ para dentro sem lance em cima.
                var shift = Inward(foot) * phi;
                if (upper is not null && match[i] is { } j)
                    shift = Flat(Spot(j) - foot);
                else if (upper is not null)
                    shift = new Vector3(double.NaN, 0, 0); // sem barra em cima: termina no topo

                points = own || !double.IsFinite(shift.X) || shift.Length > MaxColumnBarOffset
                    ? [At(bottom, p.Y, p.Z), foot]
                    : [At(bottom, p.Y, p.Z), foot - ex * (6 * Math.Max(shift.Length, 1e-9)), foot + shift, foot + shift + ex * (match[i] is { } over ? LapAt(foot + shift, over) : detail.Lap)];
            }

            list.Add(new RebarPlacement("N1", RebarKind.Longitudinal, phi, points, 0, 0, pinTop));
        }

        list.AddRange((joint?.Starters ?? []).Select(x => new RebarPlacement("N4", RebarKind.Longitudinal, x.Phi, x.Points, 0, 0, BeamDetailing.MandrelDiameter(x.Phi))));

        // Esperas próprias das barras de cima que ficaram sem par ou longe demais.
        if (upper is not null && Fck(m.Material) is { } fckLap)
        {
            var lb = Math.Max(Anchorage.Basic(phiUp, new ConcreteDesignParameters(fckLap), goodBond: true), detail.Lap);
            for (var j = 0; j < upper.Count; j++)
            {
                var i = Array.IndexOf(match, j);
                if (i >= 0 && list[i].Points.Count > 2)
                    continue;
                var spot = Spot(j);
                list.Add(new RebarPlacement("N4", RebarKind.Longitudinal, phiUp, [spot - ex * lb, spot + ex * LapAt(spot, j)], 0, 0, BeamDetailing.MandrelDiameter(phiUp)));
            }
        }

        var t = stirrups.Diameter;
        var e = c + t / 2;
        var count = ColumnDetailing.StirrupCount(m.Length, stirrups.Spacing);
        var first = bottom + ex * FirstStirrup(detail, m.Length, phiUp);
        var hook = Math.Max(5 * t, 0.05);
        var pin = BeamDetailing.StirrupMandrel(t);
        list.Add(detail.Circle
            ? new RebarPlacement("N2", RebarKind.Stirrup, t, [At(first, b / 2, b / 2)], 135, hook, pin, count, stirrups.Spacing, ex, b / 2 - e)
            : new RebarPlacement("N2", RebarKind.Stirrup, t, [At(first, e, e), At(first, b - e, e), At(first, b - e, h - e), At(first, e, h - e)],
                135, hook, pin, count, stirrups.Spacing, ex));

        // Emenda com o lance de baixo ou com as esperas: mais estribos nos terços extremos dela, na mesma malha dos outros.
        var regular = list[^1];
        foreach (var (offset, n) in LapStirrups(model, frame, forces, Vector3.Dot(first - bottom, ex)).Sets)
            list.Add(regular with { Points = [.. regular.Points.Select(v => v + ex * offset)], Count = n });

        // Canto de cobertura: mais estribos entre os do nó, na altura do braço da viga.
        if (CornerTies(model, m, b, h, detail.Circle, c + 0.015, forces) is { Area: > 0 } corner
            && CornerPitch(corner.Area, corner.Height, stirrups).Extra is > 0 and var extra)
        {
            var (s, x0) = (stirrups.Spacing, Vector3.Dot(first - bottom, ex));
            var from = Math.Max(0, (int)Math.Floor((m.Length - corner.Height - x0) / s));
            // Até o topo: o último vão, acima do estribo de cima, não cabe outro.
            for (var j = 1; j <= extra && count - 1 - from > 0; j++)
                list.Add(regular with { Points = [.. regular.Points.Select(v => v + ex * ((from + (double)j / (extra + 1)) * s))], Count = count - 1 - from });
        }

        // Grampos de 18.2.4: reto de um lado do estribo ao outro, pela barra desprotegida, ganchos envolvendo as duas.
        if (!detail.Circle)
        {
            foreach (var (ia, ib) in ColumnDetailing.SupplementaryTies(b, h, c, t, phi, bars.Count, detail.LongFaces, positions))
            {
                var (pa, pb) = (positions[ia], positions[ib]);
                var alongZ = Math.Abs(pa.Z - pb.Z) > 1e-9;
                var (from, to) = alongZ ? (At(first, pa.Y, e), At(first, pa.Y, h - e)) : (At(first, e, pa.Z), At(first, b - e, pa.Z));
                list.Add(new RebarPlacement("N3", RebarKind.Tie, t, [from, to], 135, hook, pin, count, stirrups.Spacing, ex));
            }
        }

        // No cálice, as barras e os estribos descem até o fundo, abaixo do nó, que fica no topo do colarinho.
        if (model.Foundations.FirstOrDefault(f => f.Columns.Any(x => x.Node == (m.StartPoint.Z <= m.EndPoint.Z ? m.Start : m.End).Id))?.Socket is { } socket)
        {
            var below = (int)Math.Floor((socket.Embedment - c + Vector3.Dot(first - bottom, ex)) / stirrups.Spacing + 1e-9);
            var transverse = below < 1 ? [] : list.Where(r => r.Mark == "N3" || ReferenceEquals(r, regular))
                .Select(r => r with { Points = [.. r.Points.Select(v => v - ex * (below * stirrups.Spacing))], Count = below }).ToList();
            list = [.. list.Select(r => r.Mark == "N1" ? r with { Points = [r.Points[0] - ex * (socket.Embedment - c), .. r.Points.Skip(1)] } : r), .. transverse];
        }

        return new MemberRebars(memberId, c, list);
    }

    /// <summary>
    /// Geometria das barras da viga com a armadura gravada ou a automática (<see cref="DetailBeam"/>): cada posição do
    /// detalhamento com os cortes, as de baixo em camadas como cabem (espaçamento livre de 18.3.2.2) e as de cima numa
    /// linha; o gancho de 90° (9.4.2.3) entra na polilinha como perna de D/2 + φ/2 + 8φ a partir do vértice, para cima nas
    /// de baixo e para baixo nas de cima. Estribos fechados como conjunto centrado no vão.
    /// </summary>
    public static MemberRebars? BeamRebars(StructuralModel model, int memberId, IDesignForces forces) =>
        BeamBars.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, memberId), _ => new(() => NewBeamRebars(model, memberId, forces))).Value;

    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<MemberRebars?>>> BeamBars = new();

    // Barras de cima e de baixo da viga, no lugar que a corrida lhes deu; grampos e laterais entram depois (BeamRebars).
    private static List<RebarPlacement> MainRebars(StructuralModel model, Member m, IDesignForces forces)
    {
        if (SavedBeamDetail(model, m.Id, forces) is not { } detail)
            return [];
        var axes = m.LocalAxes();
        var ex = new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]);
        var ey = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var ez = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
        var (b, h) = (detail.Width, detail.Height);
        var (offStart, offEnd) = AxisOffsets(m);
        Vector3 At(double x, double y, double z) =>
            m.StartPoint + ex * x + offStart + (offEnd - offStart) * (x / m.Length) + ey * (y - b / 2) + ez * (z - h / 2);

        return [.. RunLayout(model, m, forces).Select(bar =>
        {
            var z = bar.Bottom ? bar.Depth : h - bar.Depth;
            var up = bar.Bottom ? 1 : -1;
            return new RebarPlacement(bar.Mark, RebarKind.Longitudinal, bar.Phi,
            [
                .. bar.HookFrom ? [At(bar.From, bar.Y, z + up * bar.LegFrom)] : Array.Empty<Vector3>(),
                At(bar.From, bar.Y, z), At(bar.To, bar.Y, z),
                .. bar.HookTo ? [At(bar.To, bar.Y, z + up * bar.LegTo)] : Array.Empty<Vector3>(),
            ], 0, 0, bar.Bend) { Layer = bar.Layer + 1 };
        })];
    }

    // Barras de cima, de baixo e grampos da viga, e a faixa livre entre as camadas de baixo e as de cima, para as laterais.
    private sealed record BeamCage(ConcreteBeamDetail Detail, List<RebarPlacement> Bars, double Free0, double Free1);

    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<BeamCage?>>> BeamCages = new();
    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<List<RebarPlacement>>>> SideRuns = new();

    private static BeamCage? CageOf(StructuralModel model, int memberId, IDesignForces forces) =>
        BeamCages.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, memberId), _ => new(() => NewBeamCage(model, memberId, forces))).Value;

    // Barras que já ocupam os nós de uma viga ou corrida, para os grampos e as laterais procurarem lugar entre elas.
    private sealed class Occupied(IReadOnlyList<Node> nodes, double aggregate)
    {
        private readonly List<(Vector3 A, Vector3 B, double Phi, Vector3 Lo, Vector3 Hi)> taken = [];

        public void Take(IEnumerable<RebarPlacement> bars) => taken.AddRange(bars.Where(x => x.Kind == RebarKind.Longitudinal)
            .SelectMany(x => x.Points.Zip(x.Points.Skip(1), (p, q) => (p, q, x.Diameter)))
            .Where(x => nodes.Any(n => PointToSegment(new(n.X, n.Y, n.Z), x.p, x.q) < 1.0))
            .Select(x => (x.p, x.q, x.Diameter, Min(x.p, x.q), Max(x.p, x.q))));

        // Quanto a polilinha entra nas outras barras, somado (m); 0 = livre de todas. Abaixo da folga de 18.3.2.2 de uma paralela,
        // 2 cm mais o que falta: barras que se cruzam afastam-se na amarração, paralelas apertadas não deixam passar o concreto.
        public double Overlap(double phi, params Vector3[] points) => Overlap(phi, false, points);

        // clash: só o que entra nas outras, sem a folga das paralelas.
        public double Overlap(double phi, bool clash, params Vector3[] points)
        {
            var sum = 0.0;
            for (var i = 1; i < points.Length; i++)
            {
                var (p, q) = (points[i - 1], points[i]);
                var (lo, hi) = (Min(p, q), Max(p, q));
                foreach (var o in taken)
                {
                    const double far = 0.08; // mais que a folga pedida e os raios
                    if (o.Lo.X > hi.X + far || lo.X > o.Hi.X + far || o.Lo.Y > hi.Y + far || lo.Y > o.Hi.Y + far || o.Lo.Z > hi.Z + far || lo.Z > o.Hi.Z + far)
                        continue;
                    var clear = SegmentDistance(p, q, o.A, o.B) - (phi + o.Phi) / 2;
                    sum += Math.Max(0, -5e-4 - clear);
                    var (u, v) = (q - p, o.B - o.A);
                    if (clash || clear is >= -5e-4 and <= Contact || Math.Abs(Vector3.Dot(u, v)) < 0.999 * u.Length * v.Length)
                        continue;
                    var across = o.A - p - u * (Vector3.Dot(o.A - p, u) / Vector3.Dot(u, u));
                    var need = ClearNeed(phi, o.Phi, vertical: Math.Abs(u.Z) < 0.5 * u.Length && Math.Abs(across.Z) > 0.7 * across.Length, aggregate);
                    var (t0, t1) = (Vector3.Dot(o.A - p, u) / u.Length, Vector3.Dot(o.B - p, u) / u.Length);
                    if (clear < need - 1e-4 && Math.Min(u.Length, Math.Max(t0, t1)) - Math.Max(0, Math.Min(t0, t1)) >= 0.1)
                        sum += 0.02 + need - clear;
                }
            }

            return sum;
        }

        public IEnumerable<(Vector3 A, double Phi)> Along(Vector3 direction) => taken.Where(o => Math.Abs(Vector3.Dot((o.B - o.A).Normalized(), direction)) > 0.999).Select(o => (o.A, o.Phi));
    }

    private static BeamCage? NewBeamCage(StructuralModel model, int memberId, IDesignForces forces)
    {
        var m = model.GetMember(memberId);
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

        var list = MainRebars(model, m, forces);
        // Faixa livre entre as camadas de baixo e as de cima, para as barras laterais de torção.
        var (free0, free1) = (c + t + 0.02, h - c - t - 0.02);
        foreach (var bar in RunLayout(model, m, forces))
        {
            var z = bar.Bottom ? bar.Depth : h - bar.Depth;
            (free0, free1) = bar.Bottom ? (Math.Max(free0, z + bar.Phi / 2), free1) : (free0, Math.Min(free1, z - bar.Phi / 2));
        }

        // Barras que já ocupam os nós: as dos pilares, as de cima e de baixo das vigas e os grampos das que se resolvem antes
        // desta (as de fora em CrossOffsets, depois as de número menor).
        var taken = new Occupied([m.Start, m.End], detail.Aggregate);
        if (detail.Result.Hairpins.Count > 0)
        {
            taken.Take(list);
            foreach (var o in model.Members.Where(o => o != m && (o.Start == m.Start || o.End == m.Start || o.Start == m.End || o.End == m.End) && IsConcrete(o.Material)))
                if (model.EffectiveDesign(o).Role == MemberRole.Column)
                    taken.Take(ColumnRebars(model, o.Id, forces)?.Bars ?? []);
                else if (WebOf(o) is not null)
                    taken.Take((Inner(o), o.Id).CompareTo((Inner(m), m.Id)) < 0 ? CageOf(model, o.Id, forces)?.Bars ?? [] : MainRebars(model, o, forces));
        }

        // Grampos do pilar de extremidade: em cima das camadas de baixo, com os ramos na prumada das barras de canto (que já
        // desviam das do pilar) e a volta encostada por dentro nos ganchos.
        // Conta a corrida toda, no x desta viga: a barra que passa ou chega ao apoio pode ser da vizinha.
        var near = detail.Result.Hairpins.Count == 0 ? [] : NearBars(model, m, detail, forces);
        foreach (var pin in detail.Result.Hairpins)
        {
            var hooked = near.Where(x => pin.AtStart ? x.HookFrom && Math.Abs(x.From) < 0.6 : x.HookTo && Math.Abs(x.To - m.Length) < 0.6).ToList();
            var low = hooked.Where(x => x.Bottom).ToList();
            if (low.Count == 0)
                continue;
            var phi = pin.Diameter;
            var (y0, y1) = (low.Min(x => x.Y - x.Phi / 2) + phi / 2, low.Max(x => x.Y + x.Phi / 2) - phi / 2);
            if (y1 - y0 < BeamDetailing.MandrelDiameter(phi) + phi)
                (y0, y1) = (c + t + phi / 2, b - c - t - phi / 2);
            var z = near.Where(x => x.Bottom && (pin.AtStart ? x.From < pin.Reach && x.To > 0 : x.To > m.Length - pin.Reach && x.From < m.Length)).Max(x => x.Depth + x.Phi / 2) - phi / 2;
            var (loop, leg) = pin.AtStart ? (hooked.Max(x => x.From + x.Phi / 2) + phi / 2, pin.Reach) : (hooked.Min(x => x.To - x.Phi / 2) - phi / 2, m.Length - pin.Reach);
            // Vigas do mesmo nó com grampos (a do outro lado do pilar e as que cruzam): um de cada por vez, primeiro as que passam
            // por fora (CrossOffsets).
            var node = pin.AtStart ? m.Start : m.End;
            double Step(ConcreteBeamDetail at, double diameter) => Math.Max(Math.Max(0.02, 0.5 * at.Aggregate), Math.Max(diameter, at.Bottom.Diameter)) + diameter;
            var sharing = model.Members.Where(o => (o.Start == node || o.End == node) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam)
                .Select(o => (o.Id, Inner: Inner(o), Detail: SavedBeamDetail(model, o.Id, forces), AtStart: o.Start == node))
                .Select(o => (o.Id, o.Inner, Step: o.Detail?.Result.Hairpins.FirstOrDefault(p => p.AtStart == o.AtStart) is { } p ? Step(o.Detail, p.Diameter) : 0))
                .Where(o => o.Step > 0).ToList();
            // Esta viga entra mesmo quando a função gravada não é "viga" (horizontal genérica detalhada como viga): sem ela a
            // lista ficava vazia e o detalhamento caía com "Sequence contains no elements" (Superleste, 01/01/2027).
            if (sharing.All(o => o.Id != m.Id))
                sharing.Add((m.Id, Inner(m), Step(detail, pin.Diameter)));
            sharing = [.. sharing.OrderBy(o => o.Inner).ThenBy(o => o.Id)];
            var (rank, step) = (sharing.FindIndex(o => o.Id == m.Id), sharing.Max(o => o.Step));
            for (var i = 0; i < pin.Count; i++)
            {
                z += (i == 0 ? rank + 1 : sharing.Count) * step;
                // Sobe até 2 cm e recua a volta até 1 cm (da folga de 2 cm de BeamDetailing.Pins) para não bater nas outras barras; até 5 cm
                // só onde sobra aperto (18.3.2.2), porque as duas camadas da viga que cruza podem ocupar a faixa toda.
                Vector3[] Shape(double up, double back) => pin.AtStart
                    ? [At(leg, y0, z + up), At(loop + back, y0, z + up), At(loop + back, y1, z + up), At(leg, y1, z + up)]
                    : [At(leg, y0, z + up), At(loop - back, y0, z + up), At(loop - back, y1, z + up), At(leg, y1, z + up)];
                var (up, back) = (from u in Enumerable.Range(0, (int)Math.Round(pin.Climb / 0.0025) + 1) from k in Enumerable.Range(0, 3) select (Up: u * 0.0025, Back: k * 0.005))
                    .MinBy(x => Math.Round(taken.Overlap(phi, Shape(x.Up, x.Back)), 4) + 1e-4 * (x.Up + x.Back) + (x.Up > 0.02 + 1e-9 ? 0.01 : 0));
                z += up;
                list.Add(new RebarPlacement($"N{detail.Result.Bars.Count + 3}", RebarKind.Longitudinal, phi, Shape(0, back), 0, 0, BeamDetailing.MandrelDiameter(phi)));
            }

            free0 = Math.Max(free0, z + phi / 2);
        }

        list.AddRange(Hangers(model, m, detail, forces));
        return new BeamCage(detail, list, free0, free1);
    }

    // Porta-estribos nos cantos sem barra perto: na viga que passa por dentro das barras da que cruza (CrossOffsets), a camada toda sai do
    // canto no vão inteiro, e cada vértice do estribo pede uma barra (18.3.4). Retos, de face a face dos apoios, onde cabem à folga de
    // 18.3.2.2 das outras; não contam na resistência.
    private static IEnumerable<RebarPlacement> Hangers(StructuralModel model, Member m, ConcreteBeamDetail detail, IDesignForces forces)
    {
        static (Func<double, double, double, Vector3> At, Vector3 X, Vector3 Y, Vector3 Z) Frame(Member o, ConcreteBeamDetail d)
        {
            var axes = o.LocalAxes();
            var (x, y, z) = (new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]), new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
            var (start, end) = AxisOffsets(o);
            return ((s, v, w) => o.StartPoint + x * s + start + (end - start) * (s / o.Length) + y * (v - d.Width / 2) + z * (w - d.Height / 2), x, y, z);
        }

        var (at, ex, ey, ez) = Frame(m, detail);
        var origin = at(0, 0, 0);
        // Barras da corrida que passam por esta viga, nos eixos dela.
        var bars = RunMembers(model, m, anyWidth: true).Select(model.GetMember).SelectMany(o => SavedBeamDetail(model, o.Id, forces) is not { } d ? [] : Frame(o, d) is var f
            ? RunLayout(model, o, forces).Select(r => (r.Bottom ? r.Depth : d.Height - r.Depth) is var z ? (r.Phi, P: f.At(r.From, r.Y, z) - origin, Q: f.At(r.To, r.Y, z) - origin) : default) : [])
            .Select(r => (r.Phi, Y: Vector3.Dot(r.P, ey), Z: Vector3.Dot(r.P, ez), From: Math.Min(Vector3.Dot(r.P, ex), Vector3.Dot(r.Q, ex)), To: Math.Max(Vector3.Dot(r.P, ex), Vector3.Dot(r.Q, ex)))).ToList();

        // Face do apoio: a do pilar ou, sem ele, a da viga que cruza no nó.
        double Face(Node node) => model.Members.Where(o => o != m && (o.Start == node || o.End == node) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam
                && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), ex)) < 0.5).Select(o => (WebOf(o)?.B ?? 0) / 2).Append(ColumnFace(model, m, node)).Max();
        var (from, to) = (Math.Max(Face(m.Start), detail.Cover), m.Length - Math.Max(Face(m.End), detail.Cover));
        var phi = Math.Max(ConcreteCriteria.For(model, m).HangerDiameter ?? 0.008, detail.Stirrups.Diameter);
        var edge = detail.Cover + detail.Stirrups.Diameter + phi / 2;
        foreach (var z in new[] { edge, detail.Height - edge })
            foreach (var y in new[] { edge, detail.Width - edge })
            {
                // O maior trecho em que nenhuma barra está no canto nem perto demais do porta-estribo.
                double Away(double dy, double dz) => Math.Sqrt(dy * dy + dz * dz);
                var stops = bars.Where(r => Away(r.Y - y, r.Z - z) is var d && (d < HangerReach || d - (r.Phi + phi) / 2 < ClearNeed(phi, r.Phi, vertical: Math.Abs(r.Z - z) > 0.7 * d, detail.Aggregate)))
                    .Select(r => (r.From, r.To)).Append((From: to, To: to)).OrderBy(r => r.From).ToList();
                var (best, open) = ((From: 0.0, To: 0.0), from);
                foreach (var stop in stops)
                {
                    if (Math.Min(stop.From, to) - open > best.To - best.From)
                        best = (open, Math.Min(stop.From, to));
                    open = Math.Max(open, stop.To);
                }

                if (best.To - best.From < HangerShortest)
                    continue;
                var (s0, s1, y1, z1) = Lapped(best, y, z) ?? (best.From, best.To, y, z);
                yield return new RebarPlacement($"N{detail.Result.Bars.Count + 4}", RebarKind.Longitudinal, phi, [at(s0, y1, z1), at(s1, y1, z1)], 0, 0, BeamDetailing.MandrelDiameter(phi));
            }

        // Onde o trecho começa ou acaba na ponta de um negativo do canto, o porta-estribo entra nele pelo traspasse mínimo de 9.5.2.2.1 (15φ e 20 cm),
        // encostado do lado de dentro; nulo se não há ponta, se as duas não se alinham ou se ele bateria noutra barra.
        (double From, double To, double Y, double Z)? Lapped((double From, double To) free, double y, double z)
        {
            var tips = bars.Where(r => Math.Sqrt((r.Y - y) * (r.Y - y) + (r.Z - z) * (r.Z - z)) < HangerReach && (Math.Abs(r.To - free.From) < 1e-6 || Math.Abs(r.From - free.To) < 1e-6)).ToList();
            if (tips.Count == 0 || tips.Any(r => Math.Abs(r.Y - tips[0].Y) > 2e-3 || Math.Abs(r.Z - tips[0].Z) > 2e-3))
                return null;
            var lap = Math.Max(0.20, 15 * phi);
            var (s0, s1) = (tips.Any(r => Math.Abs(r.To - free.From) < 1e-6) ? free.From - lap : free.From, tips.Any(r => Math.Abs(r.From - free.To) < 1e-6) ? free.To + lap : free.To);
            var (y1, z1) = (tips[0].Y + (y < detail.Width / 2 ? 1 : -1) * (tips.Max(r => r.Phi) + phi) / 2, tips[0].Z);
            // Longe do vértice, ele deixaria o canto do estribo vazio.
            if (Math.Sqrt((y1 - y) * (y1 - y) + (z1 - z) * (z1 - z)) > 0.025)
                return null;
            return bars.Except(tips).Any(r => r.To > s0 && r.From < s1 && Math.Sqrt((r.Y - y1) * (r.Y - y1) + (r.Z - z1) * (r.Z - z1)) is var d
                && d - (r.Phi + phi) / 2 < ClearNeed(phi, r.Phi, vertical: Math.Abs(r.Z - z1) > 0.7 * d, detail.Aggregate)) ? null : (s0, s1, y1, z1);
        }
    }

    // Do lugar do porta-estribo ao eixo da barra mais próxima: até aqui ela ainda serve ao canto.
    private const double HangerReach = 0.05;

    // Trecho menor que isto não segura dois estribos.
    private const double HangerShortest = 0.30;

    // Laterais que são tirante, e por isso passam pelos apoios e ancoram: as da torção e as do apoio da viga-parede contínua.
    private static bool Anchored(ConcreteBeamDetail detail) => detail.Torsion.Side > 0 || detail.DeepMiddle > 0;

    // Corrida das barras laterais: vigas alinhadas com laterais que ancoram, a mesma seção e cobrimento, numa reta só. A que não
    // tem torção (só pele) ou muda de seção fica sozinha.
    private static List<Member> SideRun(StructuralModel model, Member m, IDesignForces forces)
    {
        var run = new List<Member> { m };
        if (SavedBeamDetail(model, m.Id, forces) is not { } detail || !Anchored(detail))
            return run;
        Vector3 Axis(Member o, Node n) => (n == o.Start ? o.StartPoint + AxisOffsets(o).Start : o.EndPoint + AxisOffsets(o).End);
        foreach (var forward in new[] { true, false })
        {
            var (current, node) = (m, forward ? m.End : m.Start);
            while (ContinuesAt(model, current, node) is { } id && model.GetMember(id) is var next && !run.Contains(next) && ContinuesAt(model, next, node) == current.Id
                && SavedBeamDetail(model, id, forces) is { } d && Anchored(d) && Math.Abs(d.Height - detail.Height) + Math.Abs(d.Cover - detail.Cover) < 1e-6
                && (next.Start == node ? next.End : next.Start) is var far && (Axis(next, node) - Axis(current, node)).Length < 1e-6
                && Vector3.Cross((Axis(next, far) - Axis(next, node)).Normalized(), (Axis(m, m.End) - Axis(m, m.Start)).Normalized()).Length < 1e-6)
            {
                run.Insert(forward ? run.Count : 0, next);
                (current, node) = (next, far);
            }
        }

        return run;
    }

    /// <summary>
    /// Barras das duas laterais da viga ou da corrida (<see cref="SideRun"/>), guardadas na de número menor. Armadura de pele
    /// (17.3.5.2.3 e 18.3.5) acima de 60 cm, ou da altura menor do critério: 0,10 % da alma por face, até 5 cm²/m, barras a até d/3 e 20 cm entre as camadas de cima e de
    /// baixo, retas de ponta a ponta. Com torção (18.3.4), as mesmas barras levam a parte de Asl de cada lateral, a até 35 cm
    /// umas das outras também em viga mais baixa, e ancoram: retas pelos apoios da corrida e com gancho de 90° no de extremidade
    /// (9.4.2.3), na bitola que ancora na largura dele; onde a corrida muda de seção ou acaba a torção, entram ℓb na vizinha.
    /// Acima da barra comercial, emendam com 2·ℓb no meio de um vão. Na viga-parede contínua levam a parte do meio da armadura do apoio,
    /// concentrada de 0,2 a 0,8 da altura (22.4.4.1), e correm como as da torção.
    /// </summary>
    // shortcut: a corrida toda leva a maior área pedida; cortar no vão que pede menos se o aço pesar. Só onde nenhuma bitola ancora com
    // gancho o par fecha em U na ponta; barra de um lado só se aparecer o caso.
    private static List<RebarPlacement> SideRebars(StructuralModel model, int owner, IDesignForces forces) =>
        SideRuns.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, owner), _ => new(() => NewSideRebars(model, owner, forces))).Value;

    private static List<RebarPlacement> NewSideRebars(StructuralModel model, int owner, IDesignForces forces)
    {
        var m = model.GetMember(owner);
        var list = new List<RebarPlacement>();
        var run = SideRun(model, m, forces);
        if (run.Min(o => o.Id) != owner || CageOf(model, owner, forces) is not { } cage)
            return list;
        var detail = cage.Detail;
        var cages = run.Select(o => CageOf(model, o.Id, forces)!).ToList();
        var (b, h, c, t) = (detail.Width, detail.Height, detail.Cover, cages.Max(x => x.Detail.Stirrups.Diameter));
        var criteria = ConcreteCriteria.For(model, m);
        var (tall, torsion) = (h > criteria.SkinHeight + 1e-9 || detail.DeepTie > 0, Anchored(detail));
        if (!tall && !torsion)
            return list;

        var axes = m.LocalAxes();
        var ey = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var ez = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
        // Nós da corrida, no sentido da viga dona, e o x de cada um.
        var first = run.Count == 1 || run[0].End == run[1].Start || run[0].End == run[1].End ? run[0].Start : run[0].End;
        var (nodes, stops) = (new List<Node> { first }, new List<double> { 0 });
        foreach (var o in run)
        {
            nodes.Add(o.Start == nodes[^1] ? o.End : o.Start);
            stops.Add(stops[^1] + o.Length);
        }

        Vector3 Axis(Member o, Node n) => n == o.Start ? o.StartPoint + AxisOffsets(o).Start : o.EndPoint + AxisOffsets(o).End;
        var (origin, last) = (Axis(run[0], first), Axis(run[^1], nodes[^1]));
        var length = stops[^1];
        Vector3 At(double x, double y, double z) => origin + (last - origin) * (x / length) + ey * (y - b / 2) + ez * (z - h / 2);

        var taken = new Occupied(nodes, detail.Aggregate);
        var ids = run.Select(o => o.Id).ToHashSet();
        // A barra de uma viga alinhada mais adiante também pode passar por aqui.
        var line = RunMembers(model, m, anyWidth: true);
        foreach (var o in model.Members.Where(o => (nodes.Contains(o.Start) || nodes.Contains(o.End) || line.Contains(o.Id)) && IsConcrete(o.Material)))
            if (model.EffectiveDesign(o).Role == MemberRole.Column)
                taken.Take(ColumnRebars(model, o.Id, forces)?.Bars ?? []);
            else if (WebOf(o) is not null)
            {
                taken.Take(CageOf(model, o.Id, forces)?.Bars ?? []);
                // As laterais das corridas que se resolvem antes desta.
                if (!ids.Contains(o.Id) && SideRun(model, o, forces).MinBy(x => x.Id)! is var other && (Inner(other), other.Id).CompareTo((Inner(m), m.Id)) < 0)
                    taken.Take(SideRebars(model, other.Id, forces));
            }

        var (z0, z1) = (cages.Max(x => x.Free0), cages.Min(x => x.Free1));
        if (!torsion || z1 <= z0)
            (z0, z1) = (c + t + 0.02, h - c - t - 0.02);
        var pitch = tall ? Math.Min((h - c - t) / 3, 0.20) : 0.35;
        var area = Math.Max(detail.DeepTie > 0 ? Beams.DeepBeam.MeshMinimumPerFace(b) * h : tall ? Math.Min(0.001 * b * h, 5e-4 * h) : 0, cages.Max(x => x.Detail.Torsion.Side));
        // Faixas da altura da viga-parede contínua, com a armadura de cada uma por face: a malha e, no meio, a do apoio.
        var middle = cages.Max(x => x.Detail.DeepMiddle) / 2;
        var tallest = Math.Min(h, run.Min(o => o.Length));
        (double From, double To, double Area)[] parts = [(0, 0.2 * tallest, 0), (0.2 * tallest, 0.8 * tallest, middle), (0.8 * tallest, h, 0)];
        var twist = cages.Max(x => x.Detail.Torsion.Side) / h;
        List<(double From, double To, double Area)> bands = middle <= 0 ? [] : [.. parts
            .Select(x => (From: Math.Max(x.From, z0), To: Math.Min(x.To, z1), Area: Math.Max(x.Area + twist * (x.To - x.From), (x.To - x.From) * area / h)))
            .Where(x => x.To - x.From > 0.05)];
        double Bend(double phi) => BeamDetailing.MandrelDiameter(phi) + phi;
        double Hook(double phi) => Bend(phi) / 2 + 8 * phi; // do vértice à ponta (9.4.2.3)
        var concrete = new ConcreteDesignParameters(Fck(m.Material) ?? 25);
        // Aderência de 9.3.1 por altura; na emenda e na vizinha vale a pior, para as barras iguais saírem com o mesmo comprimento.
        double LbAt(double phi, double z) => Anchorage.Basic(phi, concrete, goodBond: z <= (h < 0.60 ? 0.30 : h - 0.30));
        double Lb(double phi) => LbAt(phi, z1);

        // Pontas da corrida em apoio de extremidade: a barra dobra em gancho reto, com a parte de Asl do vão dela a ancorar a partir da
        // face de dentro (9.4.2.5). Reach = trecho reto que a largura do apoio deixa.
        (bool Hooked, EndSupport Support, double Steel) EndOf(bool atStart)
        {
            var (o, node) = atStart ? (run[0], nodes[0]) : (run[^1], nodes[^1]);
            var held = torsion && (model.Supports.Any(s => s.Node == node) || model.Members.Any(x => x != o && (x.Start == node || x.End == node) && IsConcrete(x.Material)))
                && ContinuesAt(model, o, node) is null;
            return (held, held ? EndSupportOf(model, o, node, forces) : default, cages[atStart ? 0 : ^1].Detail.Torsion.Side);
        }

        var ends = new[] { EndOf(true), EndOf(false) };
        double Reach(EndSupport support, double phi) => support.Width - c - phi / 2;
        // Alturas de n barras de cada lado: por igual ou, com faixas, centradas em cada uma, com as que passam do mínimo na do meio.
        double[] Levels(double phi, int n)
        {
            if (bands.Count == 0)
                return [.. Enumerable.Range(1, n).Select(i => z0 + (z1 - z0) / (n + 1) * i)];
            var counts = bands.Select(x => InBand(x, phi)).ToArray();
            counts[bands.FindIndex(x => x.Area == bands.Max(y => y.Area))] += Math.Max(0, n - counts.Sum());
            return [.. bands.Zip(counts).SelectMany(x => Enumerable.Range(0, x.Second).Select(i => x.First.From + (x.First.To - x.First.From) * (i + 0.5) / x.Second))];
        }

        int InBand((double From, double To, double Area) band, double phi) =>
            Math.Max((int)Math.Ceiling(band.Area / (Math.PI * phi * phi / 4) - 1e-9), (int)Math.Ceiling((band.To - band.From) / pitch - 1e-9));
        double Pitch(double phi, int n) => bands.Count == 0 ? (z1 - z0) / (n + 1) : Levels(phi, n) is { Length: > 1 } at ? at.Zip(at.Skip(1), (p, q) => q - p).Min() : z1 - z0;
        // Cada barra ancora a parte dela que o trecho reto desenvolve, com α = 0,7 do gancho; juntas, a área da ponta.
        bool Holds(double phi, int n, double steel, double straight) => straight >= Math.Max(Math.Max(0.3 * Lb(phi), 10 * phi), Math.Max(Bend(phi) / 2 + 5 * phi, 0.10)) - 1e-9
            && Levels(phi, n).Sum(z => Math.Min(1, straight / (0.7 * LbAt(phi, z)))) * Math.PI * phi * phi / 4 >= steel - 1e-9;
        bool Anchors(double phi, int n) => ends.All(e => e.Support.Width <= 0 || Holds(phi, n, e.Steel, Reach(e.Support, phi)));
        int Least(double phi) => bands.Count > 0 ? bands.Sum(x => InBand(x, phi)) : Math.Max((int)Math.Ceiling(area / (Math.PI * phi * phi / 4) - 1e-9), (int)Math.Ceiling((z1 - z0) / pitch - 1e-9) - 1);
        // A menor quantidade que cobre a área e o passo e, se couber a 4 cm ou mais, também ancora com gancho nas pontas.
        int Count(double phi) => Enumerable.Range(Least(phi), 12).Where(n => n > 0 && Pitch(phi, n) >= 0.04 && Anchors(phi, n)).Append(Least(phi)).First();
        // O φ da pele no critério; com torção, a primeira bitola que ancora sem apertar as barras abaixo de 10 cm; em viga estreita, a mais
        // grossa que ainda deixa entre as duas laterais o vão livre de 18.3.2.2 e, nas pontas, o gancho deitado.
        // Sem 10 cm em nenhuma (os grampos ocupam altura), a que ancora com o menor número de barras.
        // Viga em que nenhum gancho deita (as de 15 cm): vale a dobra do U.
        var apart = BarChoice.Standard.Prepend(0.0063).Where(phi => b - 2 * (c + t + phi) >= Math.Max(Math.Max(0.02, phi), 1.2 * detail.Aggregate) - 1e-9).ToList();
        var fits = apart.Where(phi => !ends.Any(e => e.Hooked) || Hook(phi) + 0.02 <= b - 2 * (c + t) - phi + 1e-9).ToList();
        if (fits.Count == 0)
            fits = [.. apart.Where(phi => b - 2 * (c + t + 1.5 * phi) >= Bend(phi) - 1e-9).DefaultIfEmpty(BarChoice.Standard[0])];
        var anchored = fits.Where(phi => Pitch(phi, Count(phi)) >= 0.04 && Anchors(phi, Count(phi))).DefaultIfEmpty(fits.FirstOrDefault(phi => Pitch(phi, Least(phi)) >= 0.10, fits.MinBy(Least))).ToList();
        var skin = !torsion ? criteria.SkinDiameter : anchored.FirstOrDefault(phi => Pitch(phi, Count(phi)) >= 0.10, anchored.MinBy(Count));
        var count = Count(skin);
        var edge = c + t + skin / 2;
        // Apoio curto demais para o gancho de qualquer bitola: o par fecha em U nele, se a largura deixa dobrar.
        var closes = ends.Select(e => e.Support.Width > 0 && !Holds(skin, count, e.Steel, Reach(e.Support, skin)) && b - 2 * edge >= Bend(skin) - 1e-9).ToArray();

        // Ponta da corrida, medida do nó para dentro do vão.
        double Tip(bool atStart)
        {
            var (o, node) = atStart ? (run[0], nodes[0]) : (run[^1], nodes[^1]);
            if (ends[atStart ? 0 : 1] is { Hooked: true } e)
                return c + skin / 2 - e.Support.Outer;
            return torsion && ContinuesAt(model, o, node) is { } next ? Math.Max(ColumnFace(model, o, node) - Lb(skin), c - model.GetMember(next).Length) : c;
        }

        // Trechos da corrida, cada um uma barra comercial (o U conta as duas pernas), emendados no meio dos vãos.
        var stock = BarLengthsOf(model, m).Stock;
        var pieces = new List<(double From, double To)>();
        {
            var (from, to, lap) = (Tip(true), length - Tip(false), Lb(skin));
            var both = closes[0] && closes[1];
            double Longest(bool opens, bool final) => opens && closes[0] || final && closes[1] ? (stock - b) / 2
                : stock - (opens && ends[0].Hooked ? Hook(skin) : 0) - (final && ends[1].Hooked ? Hook(skin) : 0);
            var cuts = Enumerable.Range(0, torsion ? run.Count : 0).Select(k => (stops[k] + stops[k + 1]) / 2).ToList();
            foreach (var cut in cuts)
            {
                var opens = pieces.Count == 0;
                if (cut <= from + lap || !(both && opens) && to - from <= Longest(opens, true))
                    continue;
                if (cuts.Where(x => x > cut).Cast<double?>().FirstOrDefault() is { } n && n + lap - from <= Longest(opens, false))
                    continue;
                pieces.Add((from, Math.Min(cut + lap, to - edge)));
                from = Math.Max(cut - lap, from + edge);
            }

            pieces.Add((from, to));
        }

        // As duas barras da altura z, retas de ponta a ponta. As que bateriam nas do pilar correm inteiras um pouco para dentro do estribo,
        // como as de cima e de baixo, até 2,5 cm e sem sair da parede equivalente da torção (17.5.1.4.1 e 18.3.4). Over soma quanto elas entram nas
        // outras barras. O recuo dos ganchos é o mesmo da camada anterior sempre que serve, para as barras saírem iguais.
        var skinRoom = skin + ClearNeed(skin, skin, vertical: false, detail.Aggregate);
        var inside = Math.Max(0, b - 2 * edge - (pieces.Count > 1 ? 2 * skin : 0) - skinRoom);
        // Ganchos deitados para o meio da viga; quando se cruzam, uma lateral fica um φ acima da outra. Sem lugar, em pé, para o meio da altura.
        var leg = edge + (pieces.Count > 1 ? skin : 0) + Hook(skin);
        var cross = 2 * leg > b - skin && ends.Any(e => e.Hooked);
        var flat = leg <= b - edge + 1e-9 && !(cross && closes.Any(x => x));
        var wall = Math.Clamp(Math.Min(b * h / (2 * (b + h)) - edge, flat && ends.Any(e => e.Hooked) ? b - edge - leg : inside), 0, Math.Min(inside, 0.025));
        double Z(int side, double z) => cross && flat ? z + (side == 0 ? -1 : 1) * skin / 2 : z;
        var steps = Enumerable.Range(0, (int)(wall / 0.0025 + 1e-9) + 1).Select(i => i * 0.0025).ToList();
        var kept = new[] { 0.0, 0.0 };
        (List<Vector3[]> Bars, double Over, double[] Back) Layer(double z)
        {
            double Y(int side, int piece, double d) => edge + piece % 2 * skin + d is var y && side == 0 ? y : b - y;
            var tries = new[] { 0, 1 }.Select(side => steps.Select(d => (D: d,
                Over: Math.Round(pieces.Select((p, i) => taken.Overlap(skin, At(p.From, Y(side, i, d), Z(side, z)), At(p.To, Y(side, i, d), Z(side, z)))).Sum(), 4))).ToList()).ToList();
            var (left, right) = tries[0].SelectMany(p => tries[1].Where(q => p.D + q.D <= inside + 1e-9).Select(q => (p, q))).MinBy(x => (x.p.Over + x.q.Over, x.p.D + x.q.D));
            var (offsets, over, back) = (new[] { left.D, right.D }, left.Over + right.Over, new double[2]);

            var last = pieces.Count - 1;
            Vector3 Leg(int side, int piece, double x) => flat ? At(x, Y(side, piece, offsets[side]) + (side == 0 ? 1 : -1) * Hook(skin), Z(side, z))
                : At(x, Y(side, piece, offsets[side]), z + (z < h / 2 ? 1 : -1) * Hook(skin));
            double X(int end, double b0) => end == 0 ? pieces[0].From + b0 : pieces[last].To - b0;
            foreach (var end in new[] { 0, 1 }.Where(end => ends[end].Hooked))
            {
                var (e, piece) = (ends[end], end == 0 ? 0 : last);
                var slack = closes[end] ? 0.06 : e.Support.Width <= 0 ? 0.05 : Enumerable.Range(0, 13).Select(i => i * 0.005).TakeWhile(d => Holds(skin, count, e.Steel, Reach(e.Support, skin) - d)).LastOrDefault();
                double Hits(double b0) => closes[end] ? taken.Overlap(skin, At(X(end, b0), Y(0, piece, offsets[0]), z), At(X(end, b0), Y(1, piece, offsets[1]), z))
                    : new[] { 0, 1 }.Sum(side => taken.Overlap(skin, At(X(end, b0), Y(side, piece, offsets[side]), Z(side, z)), Leg(side, piece, X(end, b0))));
                var best = Enumerable.Range(0, (int)(slack / 0.005 + 1e-9) + 1).Select(i => i * 0.005).Prepend(Math.Min(kept[end], slack))
                    .Select(b0 => (Back: b0, Over: Math.Round(Hits(b0), 4))).MinBy(x => x.Over);
                (back[end], over) = (best.Back, over + best.Over);
            }

            var bars = new List<Vector3[]>();
            foreach (var (piece, i) in pieces.Select((p, i) => (p, i)))
            {
                var (first, final) = (i == 0 && ends[0].Hooked, i == last && ends[1].Hooked);
                var (loop0, loop1) = (first && closes[0], final && closes[1]);
                var lines = new[] { 0, 1 }.Select(side =>
                {
                    var (x0, x1) = (first ? X(0, back[0]) : piece.From, final ? X(1, back[1]) : piece.To);
                    var y = Y(side, i, offsets[side]);
                    return new List<Vector3>([.. first && !loop0 ? [Leg(side, i, x0)] : Array.Empty<Vector3>(), At(x0, y, Z(side, z)), At(x1, y, Z(side, z)), .. final && !loop1 ? [Leg(side, i, x1)] : Array.Empty<Vector3>()]);
                }).ToList();
                bars.AddRange(loop0 ? [[.. Enumerable.Reverse(lines[0]), .. lines[1]]] : loop1 ? [[.. lines[0], .. Enumerable.Reverse(lines[1])]] : lines.Select(l => l.ToArray()));
            }

            return (bars, over, back);
        }

        // Barras paralelas a esta viga que já estão nos nós, pela altura na seção dela.
        var beside = taken.Along((last - origin).Normalized()).Select(o => (Z: Vector3.Dot(o.A - At(0, 0, 0), ez), o.Phi)).Where(o => o.Z > z0 && o.Z < z1).Distinct().ToList();
        // Entre eixos de duas camadas: o vão livre de 18.3.2.2, com os ganchos cruzados de uma ocupando 2φ.
        var gap = (cross && flat ? 2 : 1) * skin + ClearNeed(skin, skin, vertical: true, detail.Aggregate);
        var levels = Levels(skin, count);
        // Alturas possíveis (também encostadas nas barras da viga vizinha) e, juntas, as que menos entram nas outras barras; no
        // empate, as mais perto do espaçamento igual (sair mais de meio passo dele custa, 18.3.4 pede a barra distribuída).
        var heights = Enumerable.Range(0, (int)((z1 - z0) / 0.0025 + 1e-9) + 1).Select(k => z0 + k * 0.0025)
            .Concat(beside.SelectMany(o => new[] { o.Z, o.Z - (skin + o.Phi) / 2, o.Z + (skin + o.Phi) / 2 })).Concat(Enumerable.Range(1, count).Select(Ideal))
            .Where(z => z >= z0 - 1e-9 && z <= z1 + 1e-9).Distinct().Order().Select(z => (Z: z, Layer(z).Over)).ToList();
        double Ideal(int i) => levels[i - 1];
        var paths = heights.Select(_ => (Cost: 0.0, Path: Array.Empty<double>())).ToList();
        for (var i = 1; i <= count; i++)
        {
            var (best, next, k) = ((Cost: i == 1 ? 0 : double.PositiveInfinity, Path: Array.Empty<double>()), new List<(double Cost, double[] Path)>(), 0);
            foreach (var (z, over) in heights)
            {
                for (; i > 1 && heights[k].Z <= z - gap + 1e-9; k++)
                    if (paths[k].Cost < best.Cost)
                        best = paths[k];
                next.Add((best.Cost + over + 0.02 * Math.Abs(z - Ideal(i)) + 0.5 * Math.Max(0, Math.Abs(z - Ideal(i)) - Pitch(skin, count) / 2), double.IsInfinity(best.Cost) ? [] : [.. best.Path, z]));
            }

            paths = next;
        }

        var chosen = paths.MinBy(p => p.Cost);
        foreach (var z in double.IsInfinity(chosen.Cost) ? [.. Enumerable.Range(1, count).Select(Ideal)] : chosen.Path)
        {
            var layer = Layer(z);
            kept = layer.Back;
            var bars = layer.Bars.Select(p => new RebarPlacement($"N{detail.Result.Bars.Count + 2}", RebarKind.Longitudinal, skin, p, 0, 0, BeamDetailing.MandrelDiameter(skin))).ToList();
            list.AddRange(bars.SelectMany(x => AroundOpenings(model, run, x, forces)));
        }

        return list;
    }

    // Barras de cima e de baixo da corrida, no x e na seção desta viga.
    private static List<(bool Bottom, double Phi, double From, double To, bool HookFrom, bool HookTo, double Y, double Depth)> NearBars(
        StructuralModel model, Member m, ConcreteBeamDetail detail, IDesignForces forces)
    {
        var axes = m.LocalAxes();
        var (ex, ey) = (new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]), new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]));
        return RunMembers(model, m, anyWidth: true).Select(model.GetMember).SelectMany(o =>
        {
            var (start, side) = (Vector3.Dot(o.StartPoint - m.StartPoint, ex), o.LocalAxes()[1, 0] * ey.X + o.LocalAxes()[1, 1] * ey.Y + o.LocalAxes()[1, 2] * ey.Z);
            var saved = SavedBeamDetail(model, o.Id, forces);
            var (along, wide, high) = (Vector3.Dot(o.EndPoint - o.StartPoint, ex) >= 0 ? 1 : -1, saved?.Width ?? detail.Width, saved?.Height ?? detail.Height);
            return RunLayout(model, o, forces).Select(x => (x.Bottom, x.Phi, From: along > 0 ? start + x.From : start - x.To, To: along > 0 ? start + x.To : start - x.From,
                HookFrom: along > 0 ? x.HookFrom : x.HookTo, HookTo: along > 0 ? x.HookTo : x.HookFrom, Y: detail.Width / 2 + Math.Sign(side) * (x.Y - wide / 2), Depth: x.Depth + (detail.Height - high) / 2));
        }).ToList();
    }

    /// <summary>
    /// Estribos a mais nas emendas da viga (NBR 6118:2023, 9.5.2.4): em cada terço extremo do traspasse, os ramos deitados junto às
    /// barras somam metade da força de uma barra emendada, na razão As,calc/As,ef do trecho, com passo de 15 cm no máximo. Entram
    /// por igual entre os estribos que já estão lá, só entre as faces dos pilares: onde o terço entra no nó, vale a densidade.
    /// </summary>
    private static (List<(double X0, int Count, double Spacing)> Sets, bool Enough) LapStirrups(StructuralModel model, Member m, ConcreteBeamDetail detail, IDesignForces forces,
        IEnumerable<(double X0, int Count, double Spacing)> sets, ConcreteDesignParameters concrete)
    {
        var (b, h, t) = (detail.Width, detail.Height, detail.Stirrups.Diameter);
        var at = sets.SelectMany(s => Enumerable.Range(0, s.Count).Select(i => s.X0 + i * s.Spacing)).Order().ToList();
        var extra = new List<(double, int, double)>();
        var enough = true;
        var stations = forces.Combinations.Where(c => c.Ultimate).SelectMany(c => forces.Stations(m.Id, c.Name)).ToList();
        var thirds = new List<(double From, double To, int Needed)>();
        var tips = new List<(double From, double To)>();
        foreach (var face in NearBars(model, m, detail, forces).GroupBy(x => x.Bottom))
        {
            var bars = face.ToList();
            double Area(double x) => bars.Where(k => k.From < x && k.To > x).Sum(k => Math.PI * k.Phi * k.Phi / 4);
            foreach (var p in bars)
                foreach (var q in bars)
                {
                    var (phi, x0, x1) = (Math.Min(p.Phi, q.Phi), q.From, p.To);
                    // A ponta reta de uma passa pela ponta reta da outra, a no máximo 4φ de face a face (9.5.2.1).
                    if (p.HookTo || q.HookFrom || p.From >= q.From || p.To >= q.To || x1 - x0 < 15 * phi || x1 - x0 > LongestLap * phi || x1 <= 0 || x0 >= m.Length
                        || Math.Sqrt(Math.Pow(p.Y - q.Y, 2) + Math.Pow(p.Depth - q.Depth, 2)) - (p.Phi + q.Phi) / 2 > 4 * phi + 1e-6)
                        continue;
                    var ratio = 1.0;
                    try
                    {
                        var near = stations.Where(f => f.X >= x0 - detail.Result.Shift && f.X <= x1 + detail.Result.Shift).ToList();
                        // Emenda comprimida (9.5.2.4.2): também um estribo até 4φ além de cada ponta.
                        if (near.Any(f => f.My >= 0 != p.Bottom && BeamBend(f, b, h, null, p.Depth, p.Depth, concrete).AsCompression > 0))
                            tips.AddRange([(x0 - 4 * phi, x0), (x1, x1 + 4 * phi)]);
                        if (near.Count > 0)
                            ratio = (near.Max(f => BeamBend(f, b, h, null, p.Depth, p.Depth, concrete) is var r && f.My >= 0 == p.Bottom ? r.AsRequired : r.AsCompression)
                                + detail.Torsion.Face) / Math.Max(Math.Min(Area(x0 - 1e-6), Area(x1 + 1e-6)), 1e-9);
                    }
                    catch (ArgumentException) { } // seção que não fecha: a barra emenda inteira
                    var needed = Math.Min(ratio, 1) * LapHoops(phi, t);
                    var third = (x1 - x0) / 3;
                    foreach (var from in new[] { x0, x1 - third })
                    {
                        var (low, high) = (Math.Max(from, detail.Faces.Start), Math.Min(from + third, m.Length - detail.Faces.End));
                        if (high - low > 1e-6)
                            thirds.Add((low, high, (int)Math.Ceiling(needed * (high - low) / third - 1e-6)));
                    }
                }
        }

        foreach (var (from, to, needed) in thirds.Distinct().OrderByDescending(x => x.Needed / (x.To - x.From)))
        {
            var gaps = at.Zip(at.Skip(1)).Where(g => g.Second > from && g.First < to).ToList();
            if (gaps.Count == 0)
                continue;
            bool Inside(double x) => x >= from - 1e-6 && x <= to + 1e-6;
            List<double> Between(int j, int k) => [.. gaps.Select(g => g.First + (g.Second - g.First) * j / (k + 1)).Where(Inside)];
            var widest = gaps.Max(g => g.Second - g.First);
            // Passo abaixo de 3 cm não se monta: estribo fino com barra grossa fica com esse passo, e a viga leva a nota.
            for (var k = 0; widest / (k + 1) >= 0.03; k++)
            {
                if (widest / (k + 1) > 0.15 + 1e-9 || at.Count(Inside) + Enumerable.Range(1, k).Sum(j => Between(j, k).Count) < needed && widest / (k + 2) >= 0.03)
                    continue;
                foreach (var row in Enumerable.Range(1, k).Select(j => Between(j, k)).ToList())
                {
                    for (var i = 0; i < row.Count;)
                    {
                        var (n, step) = (1, i + 1 < row.Count ? row[i + 1] - row[i] : widest);
                        while (i + n < row.Count && Math.Abs(row[i + n] - row[i + n - 1] - step) < 1e-6)
                            n++;
                        extra.Add((row[i], n, step));
                        i += n;
                    }

                    at.AddRange(row);
                }

                at.Sort();
                break;
            }

            enough &= at.Count(Inside) >= needed;
        }

        foreach (var tip in tips.Distinct())
        {
            var (low, high) = (Math.Max(tip.From, detail.Faces.Start), Math.Min(tip.To, m.Length - detail.Faces.End));
            if (high - low <= 1e-6 || at.Any(x => x >= low - 1e-6 && x <= high + 1e-6))
                continue;
            // shortcut: sem 3 cm livres até os vizinhos fica sem ele; o vizinho está a menos de 3 cm da faixa.
            double Clear(double x) => at.Select(v => Math.Abs(v - x)).DefaultIfEmpty(1).Min();
            var spot = new[] { (low + high) / 2, low, high }.MaxBy(Clear);
            if (Clear(spot) < 0.03)
                continue;
            extra.Add((spot, 1, 0.15));
            at.Add(spot);
        }

        return (extra, enough);
    }

    private static MemberRebars? NewBeamRebars(StructuralModel model, int memberId, IDesignForces forces)
    {
        if (CageOf(model, memberId, forces) is not { Detail: var detail } cage)
            return null;
        var m = model.GetMember(memberId);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == memberId);
        List<RebarPlacement> list = [.. cage.Bars, .. SideRebars(model, memberId, forces)];
        var axes = m.LocalAxes();
        var ex = new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]);
        var ey = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var ez = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
        var (b, h, c, t) = (detail.Width, detail.Height, detail.Cover, detail.Stirrups.Diameter);
        var (offStart, offEnd) = AxisOffsets(m);
        Vector3 At(double x, double y, double z) =>
            m.StartPoint + ex * x + offStart + (offEnd - offStart) * (x / m.Length) + ey * (y - b / 2) + ez * (z - h / 2);

        var e = c + t / 2;
        var mark = $"N{detail.Result.Bars.Count + 1}";
        // Estribo gravado: um conjunto só, como na lista de ferros; automático: faixas pelo cortante.
        IReadOnlyList<(double From, double To, double Spacing)> bands = saved?.Stirrups is null && Fck(m.Material) is { } fck
            ? StirrupBands(detail, m.Length, new ConcreteDesignParameters(fck))
            : [(detail.Faces.Start, m.Length - detail.Faces.End, detail.Stirrups.Spacing)];
        // Uma faixa só: centrada, com a contagem do detalhamento. Com faixas de ponta, cada uma parte a s/2 da face do pilar (ou do nó, sem pilar) e a do meio
        // preenche o que sobra entre o último estribo de uma e o primeiro da outra: nenhum vão passa do passo da faixa.
        var sets = new List<(double X0, int Count, double Spacing)>();
        if (bands.Count == 1)
        {
            var (n, s) = (detail.Result.StirrupCount, bands[0].Spacing);
            var rest = Math.Max(0, bands[0].To - bands[0].From - (n - 1) * s);
            // Pilar numa ponta só (balanço): ali o primeiro estribo fica a até s/2 da face, e a sobra vai para a outra.
            var first = (detail.Faces.Start > 0, detail.Faces.End > 0) switch
            {
                (true, false) => Math.Min(rest / 2, s / 2),
                (false, true) => rest - Math.Min(rest / 2, s / 2),
                _ => rest / 2,
            };
            sets.Add((bands[0].From + first, n, s));
        }
        else
        {
            static int Fill((double From, double To, double Spacing) band) => Math.Max(1, (int)Math.Ceiling((band.To - band.From) / band.Spacing - 1e-9));
            // As faixas das pontas têm o mesmo passo, o do detalhamento; a do meio é a outra.
            var middle = bands.MaxBy(x => x.Spacing);
            var (left, right) = (detail.Faces.Start - middle.Spacing / 2, m.Length - detail.Faces.End + middle.Spacing / 2);
            if (bands[0] != middle)
            {
                var (n, s) = (Fill(bands[0]), bands[0].Spacing);
                sets.Add((detail.Faces.Start + s / 2, n, s));
                left = detail.Faces.Start + s / 2 + (n - 1) * s;
            }

            if (bands[^1] != middle)
            {
                var (n, s) = (Fill(bands[^1]), bands[^1].Spacing);
                right = m.Length - detail.Faces.End - s / 2 - (n - 1) * s;
                sets.Add((right, n, s));
            }

            var count = (int)Math.Ceiling((right - left) / middle.Spacing - 1e-9) - 1;
            if (count > 0)
                sets.Add(((left + right - (count - 1) * middle.Spacing) / 2, count, middle.Spacing));
        }

        // Na abertura, e em h/3 de cada lado dela, os estribos são os próprios (OpeningRebars).
        var gaps = detail.Openings.Select(o => (From: o.Opening.Position - o.Opening.Width / 2, To: o.Opening.Position + o.Opening.Width / 2)).Select(o => (From: o.From - h / 3, To: o.To + h / 3)).ToList();
        sets = [.. sets.SelectMany(x => Outside(x, gaps))];
        foreach (var (x0, n, s) in sets.OrderBy(x => x.X0))
        {
            list.Add(new RebarPlacement(mark, RebarKind.Stirrup, t,
                [At(x0, e, e), At(x0, b - e, e), At(x0, b - e, h - e), At(x0, e, h - e)], 135, Math.Max(5 * t, 0.05),
                BeamDetailing.StirrupMandrel(t), n, s, ex));
            // Estribos de dentro (4 ramos ou mais), encostados no de fora.
            foreach (var (y0, y1) in BeamDetailing.InnerLegs(b, c, detail.Stirrups))
                list.Add(new RebarPlacement($"N{detail.Result.Bars.Count + 3}", RebarKind.Stirrup, t,
                    [At(x0 + t, y0, e), At(x0 + t, y1, e), At(x0 + t, y1, h - e), At(x0 + t, y0, h - e)], 135, Math.Max(5 * t, 0.05),
                    BeamDetailing.StirrupMandrel(t), n, s, ex));
        }

        var thinLaps = false;
        if (Fck(m.Material) is { } strength)
        {
            var (laps, enough) = LapStirrups(model, m, detail, forces, sets, new ConcreteDesignParameters(strength));
            thinLaps = !enough;
            foreach (var (x0, n, s) in laps.SelectMany(x => Outside(x, gaps)))
                list.Add(new RebarPlacement(mark, RebarKind.Stirrup, t,
                    [At(x0, e, e), At(x0, b - e, e), At(x0, b - e, h - e), At(x0, e, h - e)], 135, Math.Max(5 * t, 0.05),
                    BeamDetailing.StirrupMandrel(t), n, s, ex) { Lap = true });
        }

        // Uma marca, um tipo, uma bitola e um comprimento: a barra que segue pelo vão vizinho sai maior que as outras da posição; a barra que virou uma só com a do vão vizinho pode ter ficado mais grossa que as outras da posição, e os
        // grampos e os estribos de dentro saem com o mesmo número. Quem sobra ganha o número seguinte ao dos porta-estribos.
        // Até 2 cm de diferença ainda é a mesma peça. As laterais emendadas ficam com a marca delas.
        var main = detail.Result.Bars.Select(x => x.Mark).ToHashSet();
        bool Same(RebarPlacement x, RebarPlacement o) => x.Kind == o.Kind && x.Diameter == o.Diameter
            && (!main.Contains(x.Mark) || Math.Abs(BarLength(x) - BarLength(o)) <= 0.02 && Math.Abs(Straight(x) - Straight(o)) <= 0.02);
        static double Straight(RebarPlacement x) => x.Points.Zip(x.Points.Skip(1), (p, q) => (q - p).Length).DefaultIfEmpty(0).Max();
        var apart = new Dictionary<RebarPlacement, string>(ReferenceEqualityComparer.Instance);
        var extra = 0;
        foreach (var position in list.GroupBy(x => x.Mark))
        {
            var pieces = new List<(RebarPlacement Bar, string Mark)>();
            foreach (var x in position.OrderBy(x => x.Diameter))
            {
                if (pieces.FirstOrDefault(o => Same(o.Bar, x)).Mark is not { } own)
                    pieces.Add((x, own = pieces.Count == 0 ? x.Mark : $"N{detail.Result.Bars.Count + 5 + extra++}"));
                apart[x] = own;
            }
        }

        List<RebarPlacement> marked = [.. list.Select(x => x with { Mark = apart[x] })];
        if (detail.Openings.Count > 0 && Fck(m.Material) is { } fckHere)
            marked.AddRange(OpeningRebars(m, detail, new ConcreteDesignParameters(fckHere), At, ex, marked.Max(x => int.Parse(x.Mark[1..], System.Globalization.CultureInfo.InvariantCulture)) + 1).ToList());
        return new MemberRebars(memberId, c, marked) { ThinLaps = thinLaps };
    }

    // Do nó à face do pilar dele ao longo da viga (0 sem pilar), também no apoio que a viga vizinha continua; outside = a face do outro lado do nó.
    private static double ColumnFace(StructuralModel model, Member m, Node node, bool outside = false)
    {
        if (model.Members.FirstOrDefault(o => (o.Start == node || o.End == node) && IsConcrete(o.Material)
                && model.EffectiveDesign(o).Role == MemberRole.Column && o.Section.Bounds is not null) is not { } column)
            return 0;
        var into = (node == m.Start != outside ? m.EndPoint - m.StartPoint : m.StartPoint - m.EndPoint).Normalized();
        if (CoreFaces(column, m, node) is var (near, far))
            return outside ? -far : Math.Max(near, 0);
        var (axes, r, (offStart, offEnd)) = (column.LocalAxes(), column.Section.Bounds!, AxisOffsets(column));
        return (Math.Abs(Vector3.Dot(into, new(axes[1, 0], axes[1, 1], axes[1, 2]))) * (r.YMax - r.YMin)
            + Math.Abs(Vector3.Dot(into, new(axes[2, 0], axes[2, 1], axes[2, 2]))) * (r.ZMax - r.ZMin)) / 2
            + Vector3.Dot(column.Start == node ? offStart : offEnd, into);
    }

    private static double PointToSegment(Vector3 p, Vector3 a, Vector3 b) =>
        (a + (b - a) * Math.Clamp(Vector3.Dot(p - a, b - a) / Math.Max(Vector3.Dot(b - a, b - a), 1e-12), 0, 1) - p).Length;

    // Menor distância entre os eixos de dois trechos retos: a do cruzamento quando ele cai dentro dos dois, ou a de uma ponta.
    internal static double SegmentDistance(Vector3 a, Vector3 b, Vector3 p, Vector3 q)
    {
        var ends = Math.Min(Math.Min(PointToSegment(a, p, q), PointToSegment(b, p, q)), Math.Min(PointToSegment(p, a, b), PointToSegment(q, a, b)));
        var (u, v, w) = (b - a, q - p, p - a);
        var (uu, vv, uv) = (Vector3.Dot(u, u), Vector3.Dot(v, v), Vector3.Dot(u, v));
        var det = uu * vv - uv * uv;
        if (det <= 1e-9 * uu * vv)
            return ends;
        var (s, k) = ((Vector3.Dot(w, u) * vv - Vector3.Dot(w, v) * uv) / det, (Vector3.Dot(w, u) * uv - Vector3.Dot(w, v) * uu) / det);
        return s is < 0 or > 1 || k is < 0 or > 1 ? ends : Math.Min(ends, (a + u * s - p - v * k).Length);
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
            .Select(g => new BarMark(g.Key.Mark, g.Key.Diameter, g.Sum(x => x.Count), g.Key.Length)).Concat(rebars.Listed).ToList();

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
    private sealed record TopBar(double Phi, double Reach, bool FarHook, bool Pairable, double FarLeg, double Bend);

    /// <summary>Detalhe da viga com a armadura gravada ou, sem ela, a automática, como vai para o Revit; nulo sem detalhamento.</summary>
    public static ConcreteBeamDetail? SavedBeamDetail(StructuralModel model, int id, IDesignForces forces) =>
        BeamDetails.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, id), _ => new(() => NewBeamDetail(model, id, forces))).Value;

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
                atStart ? bar.LegEnd : bar.LegStart, bar.Bend), bar.Quantity);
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

    private static int? ContinuesAt(StructuralModel model, Member m, Node node, bool anyWidth = false)
    {
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        return model.Members.Where(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material)
            && model.EffectiveDesign(o).Role != MemberRole.Column
            && Math.Abs(Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) - 1) < 1e-6
            // Mudança de largura: as barras da mais larga não cabem na grade da mais estreita (o canto fica fora da gaiola
            // dela); cada uma para no pilar com gancho, verificada como apoio extremo (ANCORAGEM_APOIO).
            && (anyWidth || WebOf(o) is not var (bo, _) || WebOf(m) is not var (bm, _) || Math.Abs(bo - bm) < 1e-6)).Select(o => (int?)o.Id).Min();
    }

    /// <summary>
    /// Faixas de estribo da viga para o detalhamento: nas pontas o espaçamento do detalhamento (cortante máximo) e no
    /// meio o que basta para o maior cortante do trecho central (L/4 a 3L/4), pelo modelo do critério (17.4.2.2 ou 17.4.2.3) com o smáx do
    /// 18.3.3.2, em cm inteiros. A faixa da ponta vai até a última seção que pede menos que o espaçamento do meio, mais d
    /// (fissura inclinada). As faixas vão de face a face dos pilares. Uma faixa só quando o meio não ganha nada ou o critério pede.
    /// shortcut: a lista de ferros conta os estribos com o espaçamento único (a favor da segurança); levar as faixas para
    /// a lista quando a tela de vigas mostrar faixas.
    /// </summary>
    public static IReadOnlyList<(double From, double To, double Spacing)> StirrupBands(ConcreteBeamDetail detail, double length,
        ConcreteDesignParameters concrete)
    {
        var (b, t) = (detail.Width, detail.Stirrups.Diameter);
        var d = detail.Height - detail.Cover - t - 0.01;
        var legs = Math.Max(2, detail.Stirrups.Legs);
        double SpacingFor(BeamEnvelopePoint p)
        {
            var shear = BeamShear.Design(b, d, p.V, concrete, detail.StrutAngle, p.VPulled);
            var sMax = BeamDetailing.MaxSpacing(d, p.V, shear.VRd2);
            var s = Math.Min(sMax, legs * Math.PI * t * t / 4 / shear.Hoops(legs, detail.Torsion.A90PerS));
            return detail.StirrupSpacing.Round(s);
        }

        var end = detail.Stirrups.Spacing;
        var (start, stop) = (detail.Faces.Start, length - detail.Faces.End);
        var whole = new List<(double, double, double)> { (start, stop, end) };
        var middle = detail.Envelope.Where(p => p.X >= length / 4 - 1e-9 && p.X <= 3 * length / 4 + 1e-9).ToList();
        if (detail.SingleBand || middle.Count == 0)
            return whole;
        var mid = middle.Min(p => SpacingFor(p));
        if (mid <= end + 1e-9)
            return whole;
        var denser = detail.Envelope.Where(p => SpacingFor(p) < mid - 1e-9).ToList();
        var left = Math.Min(denser.Where(p => p.X < length / 2).Select(p => p.X + d).DefaultIfEmpty(0).Max(), length / 2);
        var right = Math.Max(denser.Where(p => p.X > length / 2).Select(p => p.X - d).DefaultIfEmpty(length).Min(), length / 2);
        // A faixa da suspensão tem o passo da ponta, também onde a cortante não o pede.
        (left, right) = (Math.Max(left, detail.HungZone.Start), Math.Min(right, length - detail.HungZone.End));
        // Nenhum ponto pede o passo da ponta (o d daqui não desconta as vigas cruzadas): fica o do detalhamento, com a
        // contagem dele; o passo do meio com a contagem da ponta punha o último estribo além do nó.
        if (left <= start + 1e-9 && right >= stop - 1e-9)
            return whole;
        // Faixa curta demais para montar: a do apoio cresce até o mínimo do critério, e a do meio que fica menor que ele some.
        if (left > start + 1e-9) left = Math.Max(left, start + detail.MinBand);
        if (stop - right > 1e-9) right = Math.Min(right, stop - detail.MinBand);
        if (Math.Min(right, stop) - Math.Max(left, start) < Math.Max(mid, detail.MinBand))
            return whole;
        var bands = new List<(double, double, double)>();
        if (left > start + 1e-9) bands.Add((start, left, end));
        bands.Add((Math.Max(left, start), Math.Min(right, stop), mid));
        if (stop - right > 1e-9) bands.Add((right, stop, end));
        return bands;
    }

    /// <summary>
    /// Barras gravadas da fundação (formato 24) para o Revit, no mesmo formato das barras (<c>MemberId</c> = número da
    /// fundação). Em planta o centro é o primeiro pilar mais o deslocamento, com o giro do eixo a; o topo fica no nó do
    /// pilar. "a" corre na direção a, "b" na direção b por cima da "a", "tirante" como "a". Todas de face a face menos
    /// os cobrimentos, com gancho de 90° para cima nas duas pontas (22.6.4.1.1 e 22.7.4.1.1; perna de D/2 + φ/2 + 8φ,
    /// 9.4.2.3, limitada à altura útil). No bloco com estacas, as barras ficam nas faixas sobre as estacas, de largura
    /// 1,2 vez o diâmetro (22.7.2.1-a): "a" nas filas de estacas em a, "b" nas filas em b, divididas por igual. Com "lado"
    /// (três estacas ou mais em volta), os tirantes seguem os lados, um lado por cima do vizinho, e "a" e "b" viram a malha
    /// de distribuição por cima deles, na largura toda.
    /// O que não cabe na faixa com a folga livre do 18.3.2.2 (agregado do critério de concreto) vai para uma segunda camada
    /// (<see cref="RebarPlacement.Layer"/> 1 e 2, mesma marca), e as camadas de cima sobem junto.
    /// Com <paramref name="forces"/>, entram as esperas do pilar de concreto que nasce em cada nó (22.6.4.1.2 e
    /// 22.7.4.1.4): as mesmas barras do pilar, do fundo (sobre as malhas) até o nó mais o traspasse comprimido
    /// (9.5.2.3), com gancho de 90° no pé virado para fora, paralelo a a ou a b, e os estribos do pilar dentro da fundação
    /// ("F{id}.T"; "F{id}.T1", "F{id}.T2" na associada).
    /// Bloco com estacas numa linha só (22.7.4.1.5): estribos verticais fechados φ6,3 c/15 no plano transversal por fora
    /// ("F{id}.V"; as demais barras ficam um φ para dentro deles), estribos horizontais fechados no contorno ("F{id}.L") e barras
    /// superiores ao longo da linha com ganchos para baixo ("F{id}.S").
    /// Bloco com estaca tracionada ou estacas afastadas: "superior a" e "superior b" espelham as de baixo no topo, com ganchos
    /// para baixo, e "suspensão" são estribos verticais fechados entre as estacas vizinhas (na linha única, tomam o lugar dos "V").
    /// No bloco de uma estaca, "estribo horizontal" são os fechados do fendilhamento, com os verticais construtivos "F{id}.V" e "F{id}.U".
    /// Sapata associada: "superior" são as barras de cima ao longo dos pilares, com ganchos para baixo, e "estribo", os estribos fechados
    /// na largura toda (a quantidade é a de ramos), que abraçam as malhas.
    /// Com pilarete (<see cref="Foundation.Pedestal"/>), a fundação fica hp abaixo do nó e entram as barras verticais
    /// ("F{id}.P") e os estribos ("F{id}.PE") do pilarete, com a armadura da verificação PILARETE quando há esforços, e a mínima sem eles.
    /// shortcut: quantidades de prática (lateral φ8 c/20; superior φ10 com 1/5 do tirante), não gravadas no registro;
    /// entram quando a tela de Fundações as gravar.
    /// Malha de distribuição do bloco (22.7.4.1.2): 20 % dos tirantes em cada direção, "F{id}.Ma" e "F{id}.Mb", por igual entre as
    /// faixas, nas camadas dos tirantes. Onde a faixa já toma a largura toda, os 20 % entram nela. No bloco em linha, a direção
    /// transversal é a dos estribos verticais, com o passo que dá os 20 %.
    /// </summary>
    /// <param name="starters">Falso deixa de fora as esperas do pilar, que o quantitativo conta com ele.</param>
    public static MemberRebars? FoundationRebars(StructuralModel model, int foundationId, IDesignForces? forces = null, bool starters = true)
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
        // Os de suspensão gravados (22.7.4.1.3) tomam o lugar deles; nos outros blocos abraçam a faixa entre estacas vizinhas.
        var hangers = piles.Count >= 2 ? bars.FirstOrDefault(x => Is(x, CapBars.Suspension)) : null;
        var phiV = hangers?.Diameter ?? 0.0063;
        var mandrelV = BeamDetailing.StirrupMandrel(phiV);
        // Os da associada abraçam a sapata, com as malhas por dentro.
        var ties = f.Kind == FoundationKind.CombinedFooting ? bars.FirstOrDefault(x => Is(x, CombinedPositions.Stirrups) && x.Spacing is > 0) : null;
        // Bloco de uma estaca: os horizontais do fendilhamento por fora e os verticais construtivos nas duas direções por dentro deles.
        var rings = piles.Count == 1 ? bars.FirstOrDefault(x => Is(x, CapBars.Hoops) && x.Count > 0) : null;
        var wrap = ties?.Diameter ?? (rings is not null ? rings.Diameter + 2 * phiV : inLine != ' ' || hangers is not null ? phiV : 0);
        // Estaca a estaca em volta do bloco, sem a do centro: cada par é um lado.
        var around = piles.Count < 3 || inLine != ' ' ? [] : piles.Select(p => (p.X, p.Y, T: Math.Atan2(p.Y - piles.Average(q => q.Y), p.X - piles.Average(q => q.X)),
            R: Math.Abs(p.X - piles.Average(q => q.X)) + Math.Abs(p.Y - piles.Average(q => q.Y)))).Where(p => p.R > 1e-3).OrderBy(p => p.T).ToList();
        var sideTies = around.Count >= 3 ? bars.FirstOrDefault(x => Is(x, CapBars.Sides)) : null;
        // Faixas (centro em "across", largura): uma fila por posição das estacas na direção transversal.
        List<(double Center, double Width)> Rows(bool alongA) => piles.Count > 0 && sideTies is null
            ? piles.Select(p => alongA ? p.Y : p.X).Select(v => Math.Round(v, 3)).Distinct().Order()
                .Select(v => (Center: v, Width: 1.2 * (f.PileDiameter ?? 0.3))).ToList()
            : [(Center: 0.0, Width: (alongA ? f.B : f.A) - 2 * (c + (ties?.Diameter ?? 0)))];
        var criteria = ConcreteCriteria.ForSlabs(model);
        var (aggregate, sideLoop) = (criteria.Aggregate, criteria.PileCap.SideDiameter);
        double Gap(double phi) => CapBars.Gap(phi, aggregate);
        int Fit(double width, double phi) => CapBars.Fit(width, phi, aggregate);
        var phiSide = sideTies?.Diameter ?? 0;
        var sideRise = sideTies is null ? 0 : CapBars.SideLevels(around.Count) * CapBars.SideStack(sideTies, around.Count, f.PileDiameter ?? 0.3, aggregate);
        double TieArea(bool alongA) => bars.Where(x => alongA ? Is(x, "a") || Is(x, "tirante") : Is(x, "b")).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
        // Trechos da largura sem tirante, onde entra a malha de distribuição (22.7.4.1.2).
        List<(double From, double To)> Between(bool alongA)
        {
            if (sideTies is not null)
            {
                // Tirantes nos lados: a malha vai na largura toda, a não ser na direção em que ela está gravada.
                var end = (alongA ? f.B : f.A) / 2 - c - wrap - 1.5 * phiSide;
                return TieArea(alongA) > 0 || end <= 0 ? [] : [(-end, end)];
            }

            if (piles.Count < 2 || TieArea(alongA) <= 0)
                return [];
            var phi = alongA ? phiA : phiB;
            var edge = (alongA ? f.B : f.A) / 2 - c - wrap - (inLine != ' ' ? sideLoop : alongA ? phiB : phiA) - phi / 2;
            var (from, free) = (-edge, new List<(double, double)>());
            foreach (var (row, width) in Rows(alongA))
            {
                var side = width / 2 + phi / 2 + Gap(phi) + (hangers is null ? 0 : phiV);
                if (row - side >= from) free.Add((from, row - side));
                from = Math.Max(from, row + side);
            }

            if (edge >= from) free.Add((from, edge));
            return free;
        }

        var (betweenA, betweenB) = (Between(true), Between(false));
        // Faixa na largura toda: os 20 % entram nela.
        if (piles.Count >= 2 && sideTies is null)
            bars = [.. bars.Select(x => ((Is(x, "a") || Is(x, "tirante")) && betweenA.Count == 0) || (Is(x, "b") && betweenB.Count == 0)
                ? x with { Count = x.Count + (int)Math.Ceiling(0.2 * x.Count - 1e-9) } : x)];
        // Elevação das camadas de cima quando o tirante em a (ou em b) tem segunda camada.
        double Lift(bool alongA) => piles.Count > 0 && sideTies is null && bars.Where(x => alongA ? Is(x, "a") || Is(x, "tirante") : Is(x, "b"))
            .Any(x => Math.Ceiling((double)x.Count / Rows(alongA).Count) > Fit(Rows(alongA)[0].Width, x.Diameter))
            ? (alongA ? phiA : phiB) + Gap(alongA ? phiA : phiB) : 0;
        var (liftA, liftB) = (Lift(true), Lift(false));
        var phiTop = bars.Where(x => Is(x, CombinedPositions.Top)).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var phiTopA = bars.Where(x => Is(x, CapBars.TopA)).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var list = new List<RebarPlacement>();
        foreach (var (bar, i) in bars.Select((x, i) => (x, i)))
        {
            // "superior a" e "superior b" (estaca tracionada) são as de baixo espelhadas no topo do bloco.
            // Na sapata, as do pilar tracionado ou da base que descola.
            var top = (piles.Count > 0 || f.Kind != FoundationKind.PileCap) && (Is(bar, CapBars.TopA) || Is(bar, CapBars.TopB));
            var alongA = Is(bar, "a") || Is(bar, "tirante") || (top && Is(bar, CapBars.TopA));
            if (!alongA && !top && !Is(bar, "b"))
                continue;
            var (dir, across, length) = alongA ? (ua, ub, f.A) : (ub, ua, f.B);
            var phi = bar.Diameter;
            var inset = rings is not null ? wrap : top && inLine != ' ' ? wrap + sideLoop : 0;
            var z = top ? f.H - c - wrap - (inLine != ' ' ? sideLoop : 0) - (alongA ? 0 : phiTopA) - (f.Kind == FoundationKind.CombinedFooting ? phiTop : 0) - phi / 2
                : c + wrap + sideRise + (alongA ? 0 : phiA + liftA) + phi / 2;
            // Na piramidal o gancho fica na borda, onde a altura é h0: sem lugar para os 8φ do ângulo reto, sai semicircular.
            var room = top ? z - c - wrap : (f.IsSloped ? f.EdgeHeight!.Value : f.H) - c - wrap - (ties is null ? 0 : phiTop) - z;
            var half = length / 2 - c - inset - phi / 2;
            if (top && f.IsSloped)
            {
                list.AddRange(SlopedTop($"F{f.Id}.{i + 1}", f, center, dir, across, up, alongA, bar, alongA ? 0 : phiTopA));
                continue;
            }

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
                    var start = center + across * (row.Center - (n > 1 ? free / 2 : 0)) + up * (z + (top ? -1 : 1) * (layer - 1) * (phi + Gap(phi)));
                    list.Add(new RebarPlacement($"F{f.Id}.{i + 1}", RebarKind.Longitudinal, phi,
                        [.. HookPoints(start - dir * half, dir, across, up * (top ? -1 : 1), phi, room).Reverse(), start - dir * half, start + dir * half,
                            .. HookPoints(start + dir * half, dir * -1, across, up * (top ? -1 : 1), phi, room)],
                        0, 0, BeamDetailing.MandrelDiameter(phi), n, spacing, across) { Layer = piles.Count > 0 ? layer : 0 });
                }
            }
        }

        if (sideTies is not null)
        {
            // Os lados se cruzam sobre as estacas em níveis diferentes, mas o gancho de um sobe pelos níveis dos vizinhos: cada ponta recua
            // até 8 cm, sem deixar de passar da estaca, para a perna subir entre as barras. O que sobra sai em GANCHOS_NO_VIZINHO.
            var mark = $"F{f.Id}.{bars.ToList().IndexOf(sideTies) + 1}";
            var stack = sideRise / CapBars.SideLevels(around.Count);
            var pile = f.PileDiameter ?? 0.3;
            var width = 1.2 * pile;
            var sides = new List<(Func<double, double, double, RebarPlacement> Place, double[] Free)>();
            foreach (var (p, k) in around.Select((p, k) => (p, k)))
            {
                var total = sideTies.Count / around.Count + (k < sideTies.Count % around.Count ? 1 : 0);
                var q = around[(k + 1) % around.Count];
                var side = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
                var (dx, dy) = ((q.X - p.X) / side, (q.Y - p.Y) / side);
                var (dir, across) = (ua * dx + ub * dy, ub * dx - ua * dy);
                // Da estaca até a face do bloco menos o cobrimento, no sentido s, para a barra a t do eixo do lado.
                double Reach(double x, double y, double t, int s)
                {
                    var (px, py, vx, vy) = (x - dy * t, y + dx * t, s * dx, s * dy);
                    double Axis(double at, double v, double limit) => Math.Abs(v) < 1e-9 ? double.PositiveInfinity : (limit - Math.Sign(v) * at) / Math.Abs(v);
                    return Math.Max(0, Math.Min(Axis(px, vx, f.A / 2 - c - phiSide / 2), Axis(py, vy, f.B / 2 - c - phiSide / 2)));
                }

                var lower = Math.Min(total, Fit(width, phiSide));
                foreach (var (n, layer) in new[] { (lower, 1), (total - lower, 2) }.Where(x => x.Item1 > 0))
                {
                    var free = n > 1 ? width - phiSide : 0;
                    double Shortest(double x, double y, int s, double shift) => Math.Min(Reach(x, y, shift - free / 2, s), Reach(x, y, shift + free / 2, s));
                    var z = c + wrap + CapBars.SideLevel(k, around.Count) * stack + phiSide / 2 + (layer - 1) * (phiSide + Gap(phiSide));
                    var start = center + ua * p.X + ub * p.Y + across * (-free / 2) + up * z;
                    var room = f.H - c - wrap - z;
                    sides.Add((((back, ahead, shift) =>
                    {
                        var at = start + across * shift;
                        var (tail, head) = (at - dir * (Shortest(p.X, p.Y, -1, shift) - back), at + dir * (side + Shortest(q.X, q.Y, 1, shift) - ahead));
                        return new RebarPlacement(mark, RebarKind.Longitudinal, phiSide,
                            [.. HookPoints(tail, dir, across, up, phiSide, room).Reverse(), tail, head, .. HookPoints(head, dir * -1, across, up, phiSide, room)],
                            0, 0, BeamDetailing.MandrelDiameter(phiSide), n, n > 1 ? free / (n - 1) : 0, across) { Layer = layer };
                    }), [.. new[] { Shortest(p.X, p.Y, -1, 0), Shortest(q.X, q.Y, 1, 0) }.Select(x => Math.Clamp(x - pile / 2 - phiSide / 2, 0, 0.08))]));
                }
            }

            list.AddRange(ClearHooks(sides));
        }

        var meshA = 0.0;
        foreach (var (alongA, between) in new[] { (true, betweenA), (false, betweenB) }.Where(x => x.Item2.Count > 0))
        {
            var (dir, across, length, tie) = alongA ? (ua, ub, f.A, phiA) : (ub, ua, f.B, phiB);
            var tieArea = TieArea(alongA);
            // Lados do polígono: n·As/2 é o que eles somam em cada direção (Σcos² = n/2), como as duas filas de quatro estacas.
            if (sideTies is not null)
                (tie, tieArea) = (phiSide, sideTies.Count * Math.PI * phiSide * phiSide / 8);
            int Count((double From, double To) x, double s) => (int)Math.Ceiling((x.To - x.From) / s - 1e-9) + 1;
            // A mais fina, até a do tirante, com o maior passo de 20 a 10 cm que dá os 20 %.
            // shortcut: se nem a do tirante c/10 basta, fica ela no menor passo com folga livre; trocar se um bloco pedir mais.
            var choice = (from p in criteria.SlabBarDiameters.Where(p => p < tie).Append(tie)
                          from s in new[] { 0.20, 0.175, 0.15, 0.125, 0.10 }
                          where between.Sum(y => Count(y, s)) * Math.PI * p * p / 4 >= 0.2 * tieArea - 1e-9
                          select (Phi: p, Step: s)).DefaultIfEmpty((Phi: tie, Step: tie + Gap(tie))).First();
            var (phi, z) = (choice.Phi, c + wrap + sideRise + (alongA ? 0 : (sideTies is not null && phiA <= 0 ? meshA : phiA) + liftA) + choice.Phi / 2);
            if (alongA) meshA = phi;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi, f.H - c - wrap - z);
            var half = length / 2 - c - (inLine != ' ' ? wrap + sideLoop : 0) - phi / 2;
            foreach (var part in between)
            {
                var n = Count(part, choice.Step);
                var start = center + across * (n > 1 ? part.From : (part.From + part.To) / 2) + up * z;
                list.Add(new RebarPlacement($"F{f.Id}.M{(alongA ? 'a' : 'b')}", RebarKind.Longitudinal, phi,
                    [start - dir * half + up * leg, start - dir * half, start + dir * half, start + dir * half + up * leg],
                    0, 0, BeamDetailing.MandrelDiameter(phi), n, n > 1 ? (part.To - part.From) / (n - 1) : 0, across) { Layer = 1 });
            }
        }

        if (rings is not null)
        {
            var phiH = rings.Diameter;
            Vector3 At(double a, double b, double z) => center + ua * a + ub * b + up * z;
            var (ha, hb) = (f.A / 2 - c - phiH / 2, f.B / 2 - c - phiH / 2);
            var (low, high) = (c + 2 * phiV + phiH / 2, f.H - c - 2 * phiV - phiH / 2);
            if (rings.Count == 1)
                low = f.H / 2;
            list.Add(new RebarPlacement($"F{f.Id}.{bars.ToList().IndexOf(rings) + 1}", RebarKind.Stirrup, phiH,
                [At(-ha, -hb, low), At(ha, -hb, low), At(ha, hb, low), At(-ha, hb, low)],
                135, Math.Max(5 * phiH, 0.05), BeamDetailing.StirrupMandrel(phiH), rings.Count, rings.Count > 1 ? (high - low) / (rings.Count - 1) : 0, up));
            // Os do plano b-z abraçam os do plano a-z, com o primeiro a uma folga livre do canto.
            var (va, vb) = (ha - phiH / 2 - phiV / 2, hb - phiH / 2 - phiV / 2);
            foreach (var (mark, dir, across, reach, half, e) in new[] { ("V", ua, ub, va, vb, c + phiV / 2), ("U", ub, ua, vb, va, c + 1.5 * phiV) })
            {
                var end = reach - phiV - Gap(phiV);
                var n = Math.Max(2, (int)Math.Ceiling(2 * end / 0.15 - 1e-9) + 1);
                Vector3 V(double t, double z) => center + dir * -end + across * t + up * z;
                list.Add(new RebarPlacement($"F{f.Id}.{mark}", RebarKind.Stirrup, phiV, [V(-half, e), V(half, e), V(half, f.H - e), V(-half, f.H - e)],
                    135, Math.Max(5 * phiV, 0.05), mandrelV, n, 2 * end / (n - 1), dir));
            }
        }

        if (inLine != ' ')
        {
            var cap = ConcreteCriteria.ForSlabs(model).PileCap;
            var (phiL, phiS, pitch) = (cap.SideDiameter, cap.TopDiameter, cap.SideSpacing);
            var e = c + wrap + phiL / 2;
            var (zLow, zTop) = (c + wrap + phiA + liftA + phiB + liftB + phiL / 2, f.H - c - wrap - phiL / 2);
            Vector3 At(double a, double b, double z) => center + ua * a + ub * b + up * z;
            var loops = Math.Max(1, (int)Math.Floor((zTop - zLow) / pitch) + 1);
            list.Add(new RebarPlacement($"F{f.Id}.L", RebarKind.Stirrup, phiL,
                [At(-f.A / 2 + e, -f.B / 2 + e, zLow), At(f.A / 2 - e, -f.B / 2 + e, zLow), At(f.A / 2 - e, f.B / 2 - e, zLow), At(-f.A / 2 + e, f.B / 2 - e, zLow)],
                135, Math.Max(5 * phiL, 0.05), BeamDetailing.StirrupMandrel(phiL), loops, pitch, up));

            var tie = bars.Where(x => inLine == 'a' ? Is(x, "a") || Is(x, "tirante") : Is(x, "b")).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
            var n = Math.Max(2, (int)Math.Ceiling(cap.TopRatio * tie / (Math.PI * phiS * phiS / 4)));
            var (dir, across, length, width) = inLine == 'a' ? (ua, ub, f.A, f.B) : (ub, ua, f.B, f.A);
            var half = length / 2 - c - phiL - phiS / 2;
            var free = width - 2 * (c + wrap + phiL) - phiS;
            var z = f.H - c - wrap - phiL - phiS / 2;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phiS) / 2 + phiS / 2 + 8 * phiS, f.H - 2 * c);
            var start = center + across * (-free / 2) + up * z;
            if (!bars.Any(x => Is(x, inLine == 'a' ? CapBars.TopA : CapBars.TopB)))
                list.Add(new RebarPlacement($"F{f.Id}.S", RebarKind.Longitudinal, phiS,
                [start - dir * half - up * leg, start - dir * half, start + dir * half, start + dir * half - up * leg],
                0, 0, BeamDetailing.MandrelDiameter(phiS), n, free / (n - 1), across));

            // Estribos verticais fechados no plano transversal, distribuídos ao longo do tirante a cada 15 cm.
            // Os de suspensão contam só entre as faces das estacas: o passo sai desse trecho e segue até as pontas.
            var gaps = piles.Select(p => inLine == 'a' ? p.X : p.Y).Order().ToList();
            var free2 = gaps[^1] - gaps[0] - (gaps.Count - 1) * (f.PileDiameter ?? 0.3);
            var stride = hangers is null || free2 <= 0 ? 0.15 : Math.Min(0.15, free2 / hangers.Count);
            var ev = c + phiV / 2;
            var run = length - 2 * ev;
            // A perna de baixo é a distribuição transversal de 22.7.4.1.2: 20 % do tirante.
            var vertical = Math.Max((int)Math.Floor(run / stride + 1e-9) + 1, (int)Math.Ceiling(0.2 * TieArea(inLine == 'a') / (Math.PI * phiV * phiV / 4) - 1e-9));
            Vector3 V(double t, double z2) => center + dir * (-length / 2 + ev) + across * t + up * z2;
            list.Add(new RebarPlacement($"F{f.Id}.V", RebarKind.Stirrup, phiV,
                [V(-width / 2 + ev, ev), V(width / 2 - ev, ev), V(width / 2 - ev, f.H - ev), V(-width / 2 + ev, f.H - ev)],
                135, Math.Max(5 * phiV, 0.05), mandrelV, vertical, run / (vertical - 1), dir));
        }
        else if (hangers is not null && around.Count >= 3)
        {
            var pile = f.PileDiameter ?? 0.3;
            var perSide = (int)Math.Ceiling((double)hangers.Count / around.Count);
            var mark = $"F{f.Id}.{bars.ToList().IndexOf(hangers) + 1}";
            var w = 0.6 * pile + Math.Max(phiSide, Math.Max(phiA, phiB)) / 2 + phiV / 2;
            foreach (var (p, k) in around.Select((p, k) => (p, k)))
            {
                var q = around[(k + 1) % around.Count];
                var side = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
                var dir = (ua * (q.X - p.X) + ub * (q.Y - p.Y)) * (1 / side);
                if (side <= pile)
                    continue; // estacas encostadas: não há vão para os estribos
                var across = new Vector3(-dir.Y, dir.X, 0);
                // Espaçados por igual entre as faces das duas estacas, com meio passo em cada ponta.
                var pitch = (side - pile) / perSide;
                Vector3 V(double t, double z) => center + ua * p.X + ub * p.Y + dir * (pile / 2 + pitch / 2) + across * t + up * z;
                list.Add(new RebarPlacement(mark, RebarKind.Stirrup, phiV,
                    [V(-w, c + phiV / 2), V(w, c + phiV / 2), V(w, f.H - c - phiV / 2), V(-w, f.H - c - phiV / 2)],
                    135, Math.Max(5 * phiV, 0.05), mandrelV, perSide, pitch, dir));
            }
        }

        list.AddRange(CombinedRebars(model, f, center, wrap, c + phiA + phiB, aggregate));
        list.AddRange(LeverRebars(model, f, center.Z, c + phiA + phiB, aggregate));

        // shortcut: as barras do colarinho do cálice vão só para a lista (Listed); desenhá-las quando a prancha dele for pedida.
        if (hp > 0 && f.Socket is null)
        {
            // Pilarete: barras verticais do topo da malha até o topo menos o cobrimento, pé com gancho de 90° para fora
            // (como as esperas), e estribos do topo da fundação até o topo do pilarete.
            // Sem os esforços, a armadura mínima.
            var p = Foundations.FoundationDesigner.PedestalBars(f, hp, forces?.FoundationLoads(model, f) ?? []);
            var mesh = c + phiA + phiB;
            var (ea, eb) = (first.Ap / 2 - c - p.StirrupDiameter - p.Diameter / 2, first.Bp / 2 - c - p.StirrupDiameter - p.Diameter / 2);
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
            var (sa2, sb2) = (first.Ap / 2 - es, first.Bp / 2 - es);
            var from = node.Z - hp + 0.05;
            var count = Math.Max(2, (int)Math.Floor((head - from) / p.StirrupSpacing + 1e-9) + 1);
            var pitch = Math.Min(p.StirrupSpacing, (head - from) / (count - 1));
            Vector3 S(double a, double b) => axis + ua * a + ub * b + up * from;
            list.Add(new RebarPlacement($"F{f.Id}.PE", RebarKind.Stirrup, p.StirrupDiameter,
                [S(-sa2, -sb2), S(sa2, -sb2), S(sa2, sb2), S(-sa2, sb2)],
                135, Math.Max(5 * p.StirrupDiameter, 0.05), BeamDetailing.StirrupMandrel(p.StirrupDiameter), count, pitch, up));
        }

        if (forces is not null && starters && f.Socket is null)
        {
            var mesh = c + wrap + sideRise + (sideTies is not null ? 2 * Math.Max(meshA, Math.Max(phiA, phiB)) : phiA + phiB) + liftA + liftB;
            foreach (var column in f.Columns)
            {
                var top = model.GetNode(column.Node);
                var member = model.Members.FirstOrDefault(o => IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
                    && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6)));
                if (member is null || ColumnRebars(model, member.Id, forces) is not { } rebars)
                    continue;
                var core = CoreOf(member);
                var frame = core is null ? ColumnFrame(model, member.Id, forces) : null;
                if (core is null && frame is null)
                    continue;
                var lap = core is not null ? CoreLap(model, member, core, forces, 0) : UpperLap(model, frame!, forces, frame!.Detail.Bars.Diameter, 1, frame.Detail.Bars.Area);
                // Só as barras que nascem no pé: a espera própria do lance de cima (N4) começa no alto do pilar.
                foreach (var bar in rebars.Bars.Where(x => x.Kind == RebarKind.Longitudinal && x.Mark == "N1"))
                {
                    var phi = bar.Diameter;
                    var foot = bar.Points[0];
                    // Gancho do pé para fora do centro do pilar; pilar sem excentricidade da barra aponta em a. A espera fica
                    // um φ para dentro, ao lado da barra do pilar que nasce na posição de projeto (traspasse por contato).
                    // O pé fica paralelo a a ou a b (o maior componente; canto vai em a), porque o corte não desdobra dobra
                    // diagonal.
                    var radial = new Vector3(foot.X - top.X, foot.Y - top.Y, 0);
                    var (alongA, alongB) = (Vector3.Dot(radial, ua), Vector3.Dot(radial, ub));
                    var outward = Math.Abs(alongA) + 1e-9 >= Math.Abs(alongB) ? (alongA < 0 ? ua * -1 : ua) : (alongB < 0 ? ub * -1 : ub);
                    var leg = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
                    // Pilar na divisa ou junto à borda: a perna que sairia do cobrimento vai para o outro eixo e, no canto, para dentro.
                    var other = Math.Abs(Vector3.Dot(outward, ua)) > 0.5 ? (alongB < 0 ? ub * -1 : ub) : (alongA < 0 ? ua * -1 : ua);
                    outward = new[] { outward, other, outward * -1, other * -1 }.FirstOrDefault(Fits, outward);
                    bool Fits(Vector3 way)
                    {
                        var tip = new Vector3(foot.X - center.X, foot.Y - center.Y, 0) + way * (leg - phi);
                        return Math.Abs(Vector3.Dot(tip, ua)) <= f.A / 2 - c + 1e-9 && Math.Abs(Vector3.Dot(tip, ub)) <= f.B / 2 - c + 1e-9;
                    }

                    var (x, y) = (foot.X - outward.X * phi, foot.Y - outward.Y * phi);
                    var bottom = new Vector3(x, y, center.Z + mesh + phi / 2);
                    list.Add(new RebarPlacement($"F{f.Id}.E", RebarKind.Longitudinal, phi,
                        [bottom + outward * leg, bottom, new Vector3(x, y, top.Z + lap)], 0, 0, BeamDetailing.MandrelDiameter(phi)));
                }

                // Estribos do arranque dentro da fundação: os do pilar, do topo da malha + 5 cm até 4φ do nó, além da ponta das barras
                // comprimidas do pilar (9.5.2.4.2), no máximo no espaçamento do pilar (no mínimo dois).
                // No pilar em L, T ou U, o de cada lâmina.
                foreach (var stirrup in rebars.Bars.Where(x => x is { Kind: RebarKind.Stirrup, Spacing: > 0 }).DistinctBy(x => core is null ? "" : string.Join('|', x.Points.Select(p => $"{p.X:0.0000};{p.Y:0.0000}"))))
                {
                    var from = center.Z + mesh + 0.05;
                    var run = top.Z - 4 * rebars.Bars.Where(x => x.Mark == "N1").Min(x => x.Diameter) - from;
                    var count = Math.Max(2, (int)Math.Ceiling(run / stirrup.Spacing - 1e-9) + 1);
                    var pitch = Math.Max(run / (count - 1), LeastLapPitch);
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

        return new MemberRebars(f.Id, c, list) { Listed = forces?.FoundationLoads(model, f) is { } loads ? Foundations.FoundationDesigner.SocketMarks(f, loads) : [] };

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

    /// <summary>
    /// Alturas úteis da laje (m) em cada direção e face para os diâmetros dados: x por fora e y por dentro. Na pré-laje, ao longo das placas a barra
    /// de baixo está dentro delas e a laje toda trabalha; atravessando as juntas trabalha só a capa, com a barra de baixo apoiada nas placas
    /// (Elliott, Precast Concrete Structures, 2002, 4.5).
    /// </summary>
    public static (double BottomX, double BottomY, double TopX, double TopY) SlabDepths(Plate plate, double cover, double bottomX, double bottomY, double topX, double topY)
    {
        var h = plate.Thickness;
        var topping = h - Math.Max(cover, plate.PlankThickness);
        var along = plate.PlanksAlongX;
        return (along == false ? topping - bottomX / 2 : h - cover - bottomX / 2,
            along switch { true => topping - bottomY / 2, false => h - cover - bottomY / 2, _ => h - cover - bottomX - bottomY / 2 },
            (along == false ? topping : h) - cover - topX / 2, (along == true ? topping : h) - cover - topX - topY / 2);
    }

    // Quando nenhuma bitola escolhida cobre a área, vale a série inteira: laje sem barra seria pior que bitola fora da lista.
    // Por último as da região maciça: φ20 e, sobre o pilar, até 8 cm.
    private static SlabLayer? ChooseLayer(ConcreteCriteria criteria, double required, double h, bool main) =>
        SlabDetailing.Choose(required, h, main, criteria.SlabBarDiameters, criteria.SlabSpacing)
        ?? SlabDetailing.Choose(required, h, main, null, criteria.SlabSpacing)
        ?? SlabDetailing.Choose(required, h, main) ?? SlabDetailing.Choose(required, h, main, [.. SlabDetailing.Standard, 0.020]) ?? SolidBars(required, h);

    // Do nó ao centroide em cada ponta: ponto de inserção e deslocamentos da disposição (ADR 0050), mesmo quando a
    // disposição é só desenho, porque a armadura vai onde o concreto está.
    private static (Vector3 Start, Vector3 End) AxisOffsets(Member m) =>
        m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
}
