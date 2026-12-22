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
        var list = positions.Select(p => new RebarPlacement("N1", RebarKind.Longitudinal, bars.Diameter,
            [At(bottom, p.Y, p.Z), At(top + ex * detail.Lap, p.Y, p.Z)], 0, 0, BeamDetailing.MandrelDiameter(bars.Diameter))).ToList();

        var t = stirrups.Diameter;
        var e = c + t / 2;
        var count = (int)Math.Floor(m.Length / stirrups.Spacing + 1e-9) + 1;
        var hook = Math.Max(5 * t, 0.05);
        // Pino dos estribos (Tabela 9.2): 3φt até 10 mm, 4φt até 20 mm.
        var pin = (t <= 0.010 + 1e-9 ? 3 : 4) * t;
        list.Add(detail.Circle
            ? new RebarPlacement("N2", RebarKind.Stirrup, t, [At(bottom, b / 2, b / 2)], 135, hook, pin, count, stirrups.Spacing, ex, b / 2 - e)
            : new RebarPlacement("N2", RebarKind.Stirrup, t, [At(bottom, e, e), At(bottom, b - e, e), At(bottom, b - e, h - e), At(bottom, e, h - e)],
                135, hook, pin, count, stirrups.Spacing, ex));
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
    /// pilar. "a" corre na direção a e se repete em b, "b" o contrário, por cima da camada "a"; "tirante" do bloco corre
    /// em a numa faixa da largura da estaca no centro. Barras retas de face a face menos os cobrimentos.
    /// shortcut: sem ganchos nas pontas nem tirantes sobre cada par de estacas; posições de outro nome ficam de fora.
    /// </summary>
    public static MemberRebars? FoundationRebars(StructuralModel model, int foundationId)
    {
        if (model.Foundations.FirstOrDefault(f => f.Id == foundationId) is not { Columns: [var first, ..] } f)
            return null;
        var node = model.GetNode(first.Node);
        var (ua, ub) = (new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0), new Vector3(-Math.Sin(f.Rotation), Math.Cos(f.Rotation), 0));
        var center = new Vector3(node.X + f.OffsetX, node.Y + f.OffsetY, node.Z - f.H);
        var c = f.Cover;
        var bars = f.Bars ?? [];
        var phiA = bars.Where(x => Is(x, "a") || Is(x, "tirante")).Select(x => x.Diameter).DefaultIfEmpty(0).Max();
        var list = new List<RebarPlacement>();
        foreach (var (bar, i) in bars.Select((x, i) => (x, i)))
        {
            var alongA = Is(bar, "a") || Is(bar, "tirante");
            if (!alongA && !Is(bar, "b"))
                continue;
            var (dir, across, length, width) = alongA ? (ua, ub, f.A, f.B) : (ub, ua, f.B, f.A);
            if (Is(bar, "tirante"))
                width = Math.Max(f.PileDiameter ?? 0.2, 0.2) + 2 * c;
            var z = c + (alongA ? 0 : phiA) + bar.Diameter / 2;
            var free = width - 2 * c - bar.Diameter;
            var spacing = bar.Count > 1 ? free / (bar.Count - 1) : 0;
            var start = center + across * (bar.Count > 1 ? -free / 2 : 0) + new Vector3(0, 0, z);
            var half = length / 2 - c;
            list.Add(new RebarPlacement($"F{f.Id}.{i + 1}", RebarKind.Longitudinal, bar.Diameter, [start - dir * half, start + dir * half],
                0, 0, BeamDetailing.MandrelDiameter(bar.Diameter), bar.Count, spacing, across));
        }

        return new MemberRebars(f.Id, c, list);

        static bool Is(FoundationBars b, string name) => b.Position.Trim().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    // Do nó ao centroide em cada ponta: ponto de inserção e deslocamentos da disposição (ADR 0050), mesmo quando a
    // disposição é só desenho, porque a armadura vai onde o concreto está.
    private static (Vector3 Start, Vector3 End) AxisOffsets(Member m) =>
        m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
}
