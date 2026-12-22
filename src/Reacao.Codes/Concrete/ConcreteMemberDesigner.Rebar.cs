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
    /// <summary>
    /// Geometria das barras do pilar (retangular ou circular) com a armadura gravada (formato 26) ou, sem ela, a do
    /// detalhamento automático: longitudinais do pé ao topo mais a espera (traspasse comprimido, 9.5.2.3) e os
    /// estribos como conjunto. Null quando o pilar não se detalha (<see cref="DetailColumn"/>).
    /// </summary>
    public static MemberRebars? ColumnRebars(StructuralModel model, int memberId, IDesignForces forces)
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
        var ex = (top - bottom).Normalized();
        var (b, h, c) = (detail.Width, detail.Height, detail.Cover);
        var (bars, stirrups) = (detail.Bars, detail.Stirrups);
        Vector3 At(Vector3 origin, double y, double z) => origin + ey * (y - b / 2) + ez * (z - h / 2);

        var positions = detail.Circle
            ? ColumnDetailing.CircularPositions(b, c, stirrups.Diameter, bars.Diameter, bars.Count)
            : ColumnDetailing.Positions(b, h, c, stirrups.Diameter, bars.Diameter, bars.Count);
        // Com espera, a barra se dobra para dentro no topo (1:6, desvio de um φ) e o traspasse fica ao lado da barra do
        // lance de cima, que nasce na posição de projeto.
        var phi = bars.Diameter;
        Vector3 Inward(double y, double z) => (new Vector3(0, 0, 0) + ey * (b / 2 - y) + ez * (h / 2 - z)) is { Length: > 1e-9 } v ? v.Normalized() : ey;
        var list = positions.Select(p =>
        {
            IReadOnlyList<Vector3> points = detail.Lap > 0
                ? [At(bottom, p.Y, p.Z), At(top - ex * (6 * phi), p.Y, p.Z), At(top, p.Y, p.Z) + Inward(p.Y, p.Z) * phi,
                    At(top + ex * detail.Lap, p.Y, p.Z) + Inward(p.Y, p.Z) * phi]
                : [At(bottom, p.Y, p.Z), At(top, p.Y, p.Z)];
            return new RebarPlacement("N1", RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi));
        }).ToList();

        var t = stirrups.Diameter;
        var e = c + t / 2;
        var count = ColumnDetailing.StirrupCount(m.Length, stirrups.Spacing);
        var first = bottom + ex * (stirrups.Spacing / 2);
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
        AdoptedBars? Bars(BarSet? set) => set is null ? null : new AdoptedBars(set.Count, set.Diameter);
        var detail = DetailBeam(model, memberId, forces, Bars(saved?.Bottom), Bars(saved?.Top),
            saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
        if (detail is null)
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
        var aggregate = 0.019;
        try { aggregate = ConcreteCriteria.For(model, m).Aggregate; } catch (FormatException) { }
        var concrete = new ConcreteDesignParameters(Fck(m.Material) ?? 25);
        // Apoio intermediário (outra viga de concreto alinhada no nó): as barras que chegam a ele passam sem gancho e
        // entram ℓb no vizinho; o vizinho faz o mesmo, e a sobreposição de 2ℓb ≥ ℓ0t emenda as duas sobre o apoio
        // (18.3.2.4.1: contínuas ou emendadas sobre o apoio quando pode haver momento positivo, como com vento).
        var (continuesStart, continuesEnd) = (ContinuesAt(model, m, m.Start), ContinuesAt(model, m, m.End));
        // Posições na seção por face, olhando todas as marcas: cada camada tem n posições igualmente espaçadas (o maior
        // número de barras da face numa mesma seção, até o que cabe com o espaçamento livre de 18.3.2.2, pelo maior φ);
        // cada barra, na ordem das marcas, fica na primeira posição livre no trecho dela, cantos primeiro, camada 1
        // (junto à face) antes da 2. Assim duas marcas que se sobrepõem no comprimento nunca caem no mesmo lugar.
        foreach (var face in detail.Result.Bars.GroupBy(bar => bar.Bottom))
        {
            var bottom = face.Key;
            var phiMax = face.Max(bar => bar.Diameter);
            var gap = Math.Max(Math.Max(0.020, phiMax), 1.2 * aggregate);
            var free = b - 2 * (c + t) - phiMax; // entre os eixos das barras dos cantos
            // Quantas cabem: n·φ + (n − 1)·folga ≤ largura livre entre estribos, como na BarChoice (verificação CAMADAS).
            var perLayer = Math.Max(2, (int)Math.Floor((free + phiMax + gap) / (phiMax + gap) + 1e-9));
            var most = face.SelectMany(bar => new[] { bar.Start, bar.End }).Max(x => face.Where(o => o.Start <= x + 1e-9 && o.End >= x - 1e-9).Sum(o => o.Quantity));
            var taken = new List<(int Layer, int Slot, double From, double To)>();
            int SlotsIn(int layer) => Math.Max(1, Math.Min(perLayer, most - layer * perLayer));
            // Cantos primeiro e depois de fora para dentro: 0, n−1, 1, n−2, …
            static IEnumerable<int> Order(int n) => Enumerable.Range(0, n).Select(i => i % 2 == 0 ? i / 2 : n - 1 - i / 2);
            foreach (var bar in face)
            {
                var phi = bar.Diameter;
                var leg = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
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
                    var n0 = SlotsIn(layer);
                    var y = c + t + phiMax / 2 + (n0 == 1 ? free / 2 : free * slot / (n0 - 1));
                    var depth = c + t + phi / 2 + layer * (phiMax + gap);
                    var z = bottom ? depth : h - depth;
                    var points = new List<Vector3>();
                    if (bar.HookStart && !passStart) points.Add(At(bar.Start, y, z + up * leg));
                    points.Add(At(from, y, z));
                    points.Add(At(to, y, z));
                    if (bar.HookEnd && !passEnd) points.Add(At(bar.End, y, z + up * leg));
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
        foreach (var (from, to, s) in bands)
        {
            // Um conjunto por faixa, centrado nela; a faixa única guarda a contagem do detalhamento.
            var n = bands.Count == 1 ? detail.Result.StirrupCount : Math.Max(1, (int)Math.Floor((to - from) / s + 1e-9));
            var x0 = from + Math.Max(0, (to - from - (n - 1) * s) / 2);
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
    private static bool ContinuesAt(StructuralModel model, Member m, Node node)
    {
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        return model.Members.Any(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material)
            && model.EffectiveDesign(o).Role != MemberRole.Column
            && Math.Abs(Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) - 1) < 1e-6);
    }

    /// <summary>
    /// Faixas de estribo da viga para o detalhamento: nas pontas o espaçamento do detalhamento (cortante máximo) e no
    /// meio o que basta para o maior cortante do trecho central (L/4 a 3L/4), pelo modelo I (17.4.2.2) com o smáx do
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
            var shear = BeamShear.ModelI(b, d, Math.Abs(v), concrete);
            var sMax = Math.Abs(v) <= 0.67 * shear.VRd2 ? Math.Min(0.6 * d, 0.300) : Math.Min(0.3 * d, 0.200);
            var s = Math.Min(sMax, legs * Math.PI * t * t / 4 / shear.AswPerS);
            return Math.Max(Math.Floor(s * 100 + 1e-9) / 100, 0.05);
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
    /// Com <paramref name="forces"/>, entram as esperas do pilar de concreto que nasce em cada nó (22.6.4.1.2 e
    /// 22.7.4.1.4): as mesmas barras do pilar, do fundo (sobre as malhas) até o nó mais o traspasse comprimido
    /// (9.5.2.3), com gancho de 90° no pé virado para fora.
    /// Bloco com estacas numa linha só (22.7.4.1.5): estribos horizontais fechados no contorno ("F{id}.L") e barras
    /// superiores ao longo da linha com ganchos para baixo ("F{id}.S").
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
        var center = new Vector3(node.X + f.OffsetX, node.Y + f.OffsetY, node.Z - f.H);
        var c = f.Cover;
        var bars = f.Bars ?? [];
        var phiA = bars.Where(x => Is(x, "a") || Is(x, "tirante")).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var phiB = bars.Where(x => Is(x, "b")).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var piles = f.Kind == FoundationKind.PileCap ? f.Piles ?? [] : [];
        var list = new List<RebarPlacement>();
        foreach (var (bar, i) in bars.Select((x, i) => (x, i)))
        {
            var alongA = Is(bar, "a") || Is(bar, "tirante");
            if (!alongA && !Is(bar, "b"))
                continue;
            var (dir, across, length) = alongA ? (ua, ub, f.A) : (ub, ua, f.B);
            var phi = bar.Diameter;
            var z = c + (alongA ? 0 : phiA) + phi / 2;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi, f.H - 2 * c);
            var half = length / 2 - c - phi / 2;

            // Faixas (centro em "across", largura): uma fila por posição das estacas na direção transversal.
            var rows = piles.Count > 0
                ? piles.Select(p => alongA ? p.Y : p.X).Select(v => Math.Round(v, 3)).Distinct().Order()
                    .Select(v => (Center: v, Width: 1.2 * (f.PileDiameter ?? 0.3))).ToList()
                : [(Center: 0.0, Width: (alongA ? f.B : f.A) - 2 * c)];
            var perRow = (int)Math.Ceiling((double)bar.Count / rows.Count);
            foreach (var (row, k) in rows.Select((r, k) => (r, k)))
            {
                var n = Math.Min(perRow, bar.Count - k * perRow);
                if (n <= 0) break;
                var free = Math.Max(row.Width - (piles.Count > 0 ? 0 : phi), 0);
                var spacing = n > 1 ? free / (n - 1) : 0;
                var start = center + across * (row.Center - (n > 1 ? free / 2 : 0)) + up * z;
                list.Add(new RebarPlacement($"F{f.Id}.{i + 1}", RebarKind.Longitudinal, phi,
                    [start - dir * half + up * leg, start - dir * half, start + dir * half, start + dir * half + up * leg],
                    0, 0, BeamDetailing.MandrelDiameter(phi), n, spacing, across));
            }
        }

        // Linha única de estacas: todas com o mesmo y local (linha em a) ou o mesmo x (linha em b).
        var inLine = piles.Count >= 2 ? piles.All(p => Math.Abs(p.Y - piles[0].Y) < 1e-6) ? 'a'
            : piles.All(p => Math.Abs(p.X - piles[0].X) < 1e-6) ? 'b' : ' ' : ' ';
        if (inLine != ' ')
        {
            const double phiL = 0.008, phiS = 0.010, pitch = 0.20;
            var e = c + phiL / 2;
            var (zLow, zTop) = (c + phiA + phiB + phiL / 2, f.H - c - phiL / 2);
            Vector3 At(double a, double b, double z) => center + ua * a + ub * b + up * z;
            var loops = Math.Max(1, (int)Math.Floor((zTop - zLow) / pitch) + 1);
            list.Add(new RebarPlacement($"F{f.Id}.L", RebarKind.Stirrup, phiL,
                [At(-f.A / 2 + e, -f.B / 2 + e, zLow), At(f.A / 2 - e, -f.B / 2 + e, zLow), At(f.A / 2 - e, f.B / 2 - e, zLow), At(-f.A / 2 + e, f.B / 2 - e, zLow)],
                135, Math.Max(5 * phiL, 0.05), 3 * phiL, loops, pitch, up));

            var tie = bars.Where(x => inLine == 'a' ? Is(x, "a") || Is(x, "tirante") : Is(x, "b")).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
            var n = Math.Max(2, (int)Math.Ceiling(0.2 * tie / (Math.PI * phiS * phiS / 4)));
            var (dir, across, length, width) = inLine == 'a' ? (ua, ub, f.A, f.B) : (ub, ua, f.B, f.A);
            var half = length / 2 - c - phiL - phiS / 2;
            var free = width - 2 * (c + phiL) - phiS;
            var z = f.H - c - phiL - phiS / 2;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phiS) / 2 + phiS / 2 + 8 * phiS, f.H - 2 * c);
            var start = center + across * (-free / 2) + up * z;
            list.Add(new RebarPlacement($"F{f.Id}.S", RebarKind.Longitudinal, phiS,
                [start - dir * half - up * leg, start - dir * half, start + dir * half, start + dir * half - up * leg],
                0, 0, BeamDetailing.MandrelDiameter(phiS), n, free / (n - 1), across));
        }

        if (forces is not null)
        {
            var mesh = c + phiA + phiB;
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
                    var outward = new Vector3(foot.X - top.X, foot.Y - top.Y, 0) is { Length: > 1e-9 } o ? o.Normalized() : ua;
                    var (x, y) = (foot.X - outward.X * phi, foot.Y - outward.Y * phi);
                    var bottom = new Vector3(x, y, center.Z + mesh + phi / 2);
                    var leg = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
                    list.Add(new RebarPlacement($"F{f.Id}.E", RebarKind.Longitudinal, phi,
                        [bottom + outward * leg, bottom, new Vector3(x, y, top.Z + lap)], 0, 0, BeamDetailing.MandrelDiameter(phi)));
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
        SlabLayer? Pick(SlabBars? bars, double? area) =>
            bars is not null ? new SlabLayer(bars.Diameter, bars.Spacing)
            : area is { } a && double.IsFinite(a) ? SlabDetailing.Choose(a, plate.Thickness, main: true) : null;
        return (Pick(saved?.BottomX, required?.BottomX), Pick(saved?.BottomY, required?.BottomY),
            Pick(saved?.TopX, required?.TopX), Pick(saved?.TopY, required?.TopY));
    }

    // Do nó ao centroide em cada ponta: ponto de inserção e deslocamentos da disposição (ADR 0050), mesmo quando a
    // disposição é só desenho, porque a armadura vai onde o concreto está.
    private static (Vector3 Start, Vector3 End) AxisOffsets(Member m) =>
        m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
}
