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
        foreach (var bar in detail.Result.Bars)
        {
            var phi = bar.Diameter;
            var gap = Math.Max(Math.Max(0.020, phi), 1.2 * aggregate);
            var free = b - 2 * (c + t) - phi;
            var perLayer = bar.Bottom ? Math.Max(2, (int)Math.Floor((free + gap) / (phi + gap) + 1e-9)) : bar.Quantity;
            var leg = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 8 * phi;
            var up = bar.Bottom ? 1 : -1;
            for (var i = 0; i < bar.Quantity; i++)
            {
                var (layer, k) = (i / perLayer, i % perLayer);
                var inLayer = Math.Min(perLayer, bar.Quantity - layer * perLayer);
                var y = c + t + phi / 2 + (inLayer == 1 ? free / 2 : free * k / (inLayer - 1));
                var z = bar.Bottom ? c + t + phi / 2 + layer * (phi + gap) : h - c - t - phi / 2;
                var points = new List<Vector3>();
                if (bar.HookStart) points.Add(At(bar.Start, y, z + up * leg));
                points.Add(At(bar.Start, y, z));
                points.Add(At(bar.End, y, z));
                if (bar.HookEnd) points.Add(At(bar.End, y, z + up * leg));
                list.Add(new RebarPlacement(bar.Mark, RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi)));
            }
        }

        var s = detail.Stirrups.Spacing;
        var n = detail.Result.StirrupCount;
        var x0 = Math.Max(0, (m.Length - (n - 1) * s) / 2);
        var e = c + t / 2;
        list.Add(new RebarPlacement($"N{detail.Result.Bars.Count + 1}", RebarKind.Stirrup, t,
            [At(x0, e, e), At(x0, b - e, e), At(x0, b - e, h - e), At(x0, e, h - e)], 135, Math.Max(5 * t, 0.05),
            (t <= 0.010 + 1e-9 ? 3 : 4) * t, n, s, ex));
        return new MemberRebars(memberId, c, list);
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
    /// shortcut: armaduras lateral e superior do bloco em linha (22.7.4.1.5) e de distribuição (22.7.4.1.2) não estão
    /// no registro; entram quando a tela de Fundações as gravar.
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

    /// <summary>
    /// Barras da laje para o Revit, nos eixos locais da placa (x = <see cref="Plate.LocalAxisX"/> projetado no plano, ou
    /// o X global projetado; z = normal do contorno): cada camada como conjunto, barras em x correndo no retângulo que
    /// envolve o contorno e repetidas em y. Inferiores 4 cm além do contorno (eixo dos apoios, 20.1), x por baixo da y;
    /// superiores de borda a borda menos o cobrimento, x por cima. Altura pelo plano médio ± h/2 e o cobrimento de laje.
    /// shortcut: malha no retângulo envolvente, sem recortar aberturas nem contorno irregular, e superior corrida (os
    /// negativos sobre os apoios com comprimento pelo diagrama vêm depois).
    /// </summary>
    public static MemberRebars? SlabRebars(StructuralModel model, int plateId, (double BottomX, double BottomY, double TopX, double TopY)? required = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material))
            return null;
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        try
        {
            // Como a verificação das lajes: o primeiro critério de concreto (as configurações do módulo gravam em todos).
            if (model.DesignCriteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)?.Options is { } o)
                cover = ConcreteCriteria.FromOptions(o).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        }
        catch (FormatException)
        {
        }

        var ez = PlaneGeometry.Normal(plate.Outline);
        var guess = plate.LocalAxisX ?? new Vector3(1, 0, 0);
        var ex = guess - ez * Vector3.Dot(guess, ez);
        if (ex.Length < 1e-6) ex = Vector3.Cross(new Vector3(0, 1, 0), ez);
        ex = ex.Normalized();
        var ey = Vector3.Cross(ez, ex);
        var origin = plate.Outline[0];
        var xs = plate.Outline.Select(p => Vector3.Dot(p - origin, ex)).ToList();
        var ys = plate.Outline.Select(p => Vector3.Dot(p - origin, ey)).ToList();
        var (x0, x1, y0, y1) = (xs.Min(), xs.Max(), ys.Min(), ys.Max());
        var h = plate.Thickness;
        var (bx, by, tx, ty) = SlabLayers(model, plateId, required);
        var list = new List<RebarPlacement>();
        void Add(string mark, SlabLayer? layer, bool alongX, double z, double extension)
        {
            if (layer is null) return;
            var (dir, across, from, to, a0, a1) = alongX ? (ex, ey, x0, x1, y0, y1) : (ey, ex, y0, y1, x0, x1);
            var count = (int)Math.Floor((a1 - a0 - 2 * cover) / layer.Spacing + 1e-9) + 1;
            var first = origin + across * (a0 + cover) + ez * z;
            list.Add(new RebarPlacement(mark, RebarKind.Longitudinal, layer.Diameter,
                [first + dir * (from - extension), first + dir * (to + extension)], 0, 0, BeamDetailing.MandrelDiameter(layer.Diameter),
                count, layer.Spacing, across));
        }

        var bottom = -h / 2 + cover;
        Add("N1", bx, true, bottom + (bx?.Diameter ?? 0) / 2, SlabDetailing.SupportExtension);
        Add("N2", by, false, bottom + (bx?.Diameter ?? 0) + (by?.Diameter ?? 0) / 2, SlabDetailing.SupportExtension);
        var top = h / 2 - cover;
        Add("N3", tx, true, top - (tx?.Diameter ?? 0) / 2, -cover);
        Add("N4", ty, false, top - (tx?.Diameter ?? 0) - (ty?.Diameter ?? 0) / 2, -cover);
        return new MemberRebars(plateId, cover, list);
    }

    // Do nó ao centroide em cada ponta: ponto de inserção e deslocamentos da disposição (ADR 0050), mesmo quando a
    // disposição é só desenho, porque a armadura vai onde o concreto está.
    private static (Vector3 Start, Vector3 End) AxisOffsets(Member m) =>
        m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
}
