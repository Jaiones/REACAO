using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>A terça, a seção e as medidas de uma ligação montada por <see cref="PurlinTemplates.Cleat"/>.</summary>
public sealed record PurlinRead(Member Purlin, PurlinSection Section, PurlinLayout Layout);

/// <summary>
/// Terça na chapa de apoio (cleat) soldada na mesa superior da tesoura ou viga (ADR 0165, itens "Purlin connection" e
/// "Two purlins" da lista do Revit). Uma ou duas terças em linha dividem a chapa; a segunda vai nas barras adicionais
/// (formato 31).
/// </summary>
public static class PurlinTemplates
{
    /// <summary>
    /// A chapa de apoio na barra <paramref name="support"/> e as terças <paramref name="purlins"/> (uma ou duas em linha),
    /// cada uma cortada a <see cref="PurlinLayout.Gap"/> do eixo do apoio e parafusada pela alma.
    /// </summary>
    // shortcut: a terça fica no eixo do nó como no modelo de barras, e a chapa e os parafusos ficam acima da mesa, onde a terça de verdade se apoia; desenhar a terça deslocada quando a vista pedir.
    public static GenericConnection Cleat(StructuralModel model, int id, int node, int support, IReadOnlyList<int> purlins, PurlinLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        if (purlins.Count is < 1 or > 2 || purlins.Distinct().Count() != purlins.Count)
        {
            throw new ArgumentException("A chapa de apoio recebe uma ou duas terças.");
        }

        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var first = model.Members.FirstOrDefault(m => m.Id == purlins[0]) ?? throw new ArgumentException($"Barra {purlins[0]} fora do modelo.");
        var s = PurlinDesign.Section(first) ?? throw new ArgumentException($"A barra {first.Id} não é terça de catálogo (formada a frio ou U laminado).");
        var (plane, up, top) = WebPlane(model, node, first, a);
        var (w, h) = (l.Width / 2, l.Height(s));
        var back = Back(model, node, first, plane, s, a);
        double V(double height) => up * (top + height);
        var foot = l.BoltedSeat || l.Tee ? l.Cleat : 0;
        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, new[] { (-w, V(foot)), (w, V(foot)), (w, V(h)), (-w, V(h)) }, l.Cleat, PurlinDesign.Steel, Place(first.Id, plane, 0, 0, back.Plate(-l.Cleat, l.Cleat)))
                { Name = l.BoltedSeat || l.Tee ? SeatNames[l.Seat].Standing : "Chapa de apoio" },
        };
        if (l.Tee)
        {
            // Mesa do tê sobre a mesa da tesoura, centrada na alma do tê: de o = −e − t/2 − Leg a o = −e − t/2 + Leg.
            var c = back.At(-l.Cleat / 2);
            var (o0, o1) = (c - l.Leg, c + l.Leg);
            var at = plane == PartPlane.XY
                ? new PartPlacement(first.Id, 0, up > 0 ? top + l.Cleat : -top, 0, PartPlane.XZ)
                : new PartPlacement(first.Id, 0, 0, up > 0 ? top : -top - l.Cleat, PartPlane.XY);
            var outline = plane == PartPlane.XY ? new[] { (-w, o0), (w, o0), (w, o1), (-w, o1) } : new[] { (-w, -o1), (w, -o1), (w, -o0), (-w, -o0) };
            ops.Add(new PlateOperation(ops.Count + 1, outline, l.Cleat, PurlinDesign.Steel, at) { Name = SeatNames[l.Seat].Lying });
            ops.Add(new ContactOperation(ops.Count + 1, 1, 2, ContactKind.Welded) { Name = "Alma e mesa do tê" });
            ops.Add(new WeldOperation(ops.Count + 1, 2, support, true, new FilletWeld(l.WeldLeg, l.Width, BracingDesign.Fw)) { Name = "Solda da mesa do tê na mesa" });
        }
        if (l.Tee)
        {
        }
        else if (l.BoltedSeat)
        {
            // Aba deitada sobre a mesa, do lado oposto ao da terça: de o = −e − Leg até o = −e (passa sob a aba em pé).
            var (o0, o1) = (Math.Min(back.At(-l.Leg), back.At(0)), Math.Max(back.At(-l.Leg), back.At(0)));
            var bolt = back.At(-l.Cleat - l.SeatGauge);
            // Na alma em XY (v = y), a aba fica no plano XZ (normal −y); na alma em XZ (v = z), no plano XY (normal +z).
            var (at, boltsAt, outline) = plane == PartPlane.XY
                ? (new PartPlacement(first.Id, 0, up > 0 ? top + l.Cleat : -top, 0, PartPlane.XZ), new PartPlacement(first.Id, 0, up * top, bolt, PartPlane.XZ),
                    new[] { (-w, o0), (w, o0), (w, o1), (-w, o1) })
                : (new PartPlacement(first.Id, 0, 0, up > 0 ? top : -top - l.Cleat, PartPlane.XY), new PartPlacement(first.Id, 0, -bolt, up * top, PartPlane.XY),
                    new[] { (-w, -o1), (w, -o1), (w, -o0), (-w, -o0) });
            ops.Add(new PlateOperation(2, outline, l.Cleat, PurlinDesign.Steel, at) { Name = SeatNames[l.Seat].Lying });
            ops.Add(new ContactOperation(3, 1, 2, ContactKind.Welded) { Name = l.Seat == PurlinSeat.Folded ? "Dobra" : "Canto da cantoneira" });
            var u = PurlinLayout.Gap + l.EndDistance;
            ops.Add(new BoltOperation(4, new BoltGroup(l.Diameter, PurlinDesign.Grade, 1, 2, 0, 2 * u, l.SeatGauge, l.EndDistance), boltsAt, new[] { 2, -support })
                { Name = "Parafusos na mesa" });
        }
        else
        {
            ops.Add(new WeldOperation(2, 1, support, true, new FilletWeld(l.WeldLeg, l.Width, BracingDesign.Fw)) { Name = "Solda da chapa na mesa" });
        }

        var dir = Direction(first, node);
        foreach (var id2 in purlins)
        {
            var p = model.Members.FirstOrDefault(m => m.Id == id2) ?? throw new ArgumentException($"Barra {id2} fora do modelo.");
            if (p.Id != first.Id && Vector3.Dot(Direction(p, node), dir) > -0.99)
            {
                throw new ArgumentException($"A terça {p.Id} não está em linha com a {first.Id}.");
            }

            // A segunda terça vem do outro lado: no referencial dela, u cresce para o lado oposto.
            var (pp, pu, _) = WebPlane(model, node, p, a);
            ops.Add(new CutOperation(ops.Count + 1, p.Id, PurlinLayout.Gap) { Name = $"Corte da terça {p.Id}" });
            if (l.Welded)
            {
                ops.Add(new WeldOperation(ops.Count + 1, 1, p.Id, true, new FilletWeld(s.Thickness, PurlinLayout.WebWeld(s), BracingDesign.Fw)) { Name = $"Solda da terça {p.Id} na chapa" });
                continue;
            }

            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Diameter, PurlinDesign.Grade, l.Bolts, l.Columns, l.Pitch, l.Gauge, l.EndDistance, l.EndDistance),
                Place(p.Id, pp, l.Lever, pu * (top + PurlinLayout.BoltHeight(s)), Back(model, node, p, pp, s, a).At(0)), new[] { 1, -p.Id }) { Name = $"Parafusos da terça {p.Id}" });
        }

        return new GenericConnection(id, node, support, purlins[0], SupportFace.ColumnFlange, ops, otherMembers: purlins.Skip(1).ToList())
        {
            MemberModels = purlins.Select(p => new ConnectionMemberModel(p, ForceComponents.N | ForceComponents.Vy | ForceComponents.Vz)).ToList(),
            Template = nameof(Cleat),
        };
    }

    /// <summary>
    /// Linha de corrente: as barras redondas <paramref name="rods"/> passam por um furo na alma da terça
    /// <paramref name="purlin"/> (diâmetro da barra + 1,5 mm, no eixo do nó) e fecham com porca e arruela. O mesmo vale
    /// para o X de barra redonda da cobertura na alma da viga I (arruela biselada do lado em que a barra chega inclinada). As outras
    /// partes da terça contínua no nó vão em <paramref name="others"/>.
    /// </summary>
    // shortcut: porcas e arruelas não viram peça (o formato não tem porca); o furo é só dado e a vista não o recorta.
    public static GenericConnection SagRod(StructuralModel model, int id, int node, int purlin, IReadOnlyList<int> rods, IReadOnlyList<int>? others = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rods);
        if (rods.Count == 0)
        {
            throw new ArgumentException("A linha de corrente precisa de ao menos uma barra.");
        }

        var d = rods.Select(r => model.Members.FirstOrDefault(m => m.Id == r) is { } m ? SagRodDesign.Diameter(m) : null).Max()
            ?? throw new ArgumentException("As correntes precisam ser barras redondas de catálogo.");
        var ops = new ConnectionOperation[] { new HoleOperation(1, -purlin, 0, 0, d + 0.0015) { Name = "Furo da corrente" } };
        return new GenericConnection(id, node, purlin, rods[0], SupportFace.ColumnWeb, ops, [.. rods.Skip(1), .. others ?? []])
        {
            MemberModels = rods.Select(r => new ConnectionMemberModel(r, ForceComponents.N)).ToList(),
            Template = nameof(SagRod),
        };
    }

    /// <summary>
    /// Mão-francesa (<see cref="FlyBraceDesign"/>): em cada terça <paramref name="purlins"/> que apoia na tesoura
    /// <paramref name="rafter"/> (viga I), uma cantoneira a 45° no plano da alma da terça, aparafusada nela à meia altura
    /// (a terça apoia sobre a mesa de cima, como em <see cref="Cleat"/>) e, embaixo, numa chapa soldada na alma e na mesa inferior da tesoura, do lado da terça.
    /// </summary>
    // shortcut: a cantoneira fica no plano do eixo da terça (a vista a cruza com a alma); afastar pela espessura da alma
    // quando a terça for desenhada na face de cima da tesoura.
    public static GenericConnection FlyBrace(StructuralModel model, int id, int node, int rafter, IReadOnlyList<int> purlins, FlyBraceLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var r = model.Members.FirstOrDefault(m => m.Id == rafter) ?? throw new ArgumentException($"Barra {rafter} fora do modelo.");
        var (inner, outer, low, _) = FlyGeometry(r).Geometry ?? throw new ArgumentException("A mão-francesa precisa de tesoura em perfil I de catálogo.");
        var ops = new List<ConnectionOperation>();
        var axes = r.LocalAxes();
        var ry = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
        var leg = FlyBraceDesign.Profile(l.Angle).Section is Reacao.Catalogs.Sections.AngleSection s ? Math.Max(s.A, s.B) : 0;
        foreach (var p in purlins)
        {
            var purlin = model.Members.First(m => m.Id == p);
            var reach = FlyGeometry(r, purlin).Geometry!.Value.Reach;
            var rise = reach + low + FlyBraceLayout.FinHole;
            var side = Vector3.Dot(BracingTemplates.Away(purlin, node), ry) >= 0 ? 1.0 : -1.0;
            // O canto da cantoneira, a 45°, não pode entrar na alma da tesoura: em mesa estreita o furo vai para fora e a chapa passa da mesa.
            var (y, tilt, finAt, gauge) = FlyFace(r, node, purlin, l);
            var at = Math.Max((inner + outer) / 2, inner + 0.002 + (l.Edge + leg / 2 + Math.Abs(gauge)) / Math.Sqrt(2));
            var tip = Math.Max(outer, at + (outer - inner) / 2);
            var plate = ops.Count + 1;
            ops.Add(new PlateOperation(plate, [(side * inner, low), (side * tip, low), (side * tip, low + 2 * FlyBraceLayout.FinHole), (side * inner, low + 2 * FlyBraceLayout.FinHole)],
                FlyBraceLayout.Fin, BracingDesign.Steel, new PartPlacement(rafter, finAt, 0, 0, PartPlane.YZ)) { Name = "Chapa da mão-francesa" });
            ops.Add(new WeldOperation(ops.Count + 1, plate, rafter, true, new FilletWeld(0.005, outer - inner + 2 * FlyBraceLayout.FinHole, BracingDesign.Fw)) { Name = "Solda da chapa na tesoura" });
            var angle = ops.Count + 1;
            // A cantoneira passa l.Edge de cada parafuso (distância à ponta), ao longo do eixo a 45°.
            var e = l.Edge / Math.Sqrt(2);
            ops.Add(new ProfileOperation(angle, l.Angle, BracingDesign.Steel, reach * Math.Sqrt(2) + 2 * l.Edge,
                new PartPlacement(p, at + reach + e, y, rise + e, PartPlane.XZ, -0.75 * Math.PI) { Tilt = tilt }) { Name = "Mão-francesa" });
            // Os parafusos na linha de furação da aba encostada: a v do plano da cantoneira (girada, e invertida com a inclinação).
            var (gx, gz) = (gauge * Math.Sin(-0.75 * Math.PI), -gauge * Math.Cos(-0.75 * Math.PI));
            (gx, gz) = tilt == 0 ? (-gx, -gz) : (gx, gz);
            var group = new BoltGroup(l.Bolt, BracingDesign.Grade, 1, 1, 0, 0, l.Edge, l.Edge);
            // Os da terça em linha no eixo da cantoneira, do primeiro para o lado da tesoura.
            var inward = (l.PurlinBolts - 1) * l.Pitch / 2 / Math.Sqrt(2);
            ops.Add(new BoltOperation(ops.Count + 1, group with { Columns = l.PurlinBolts, Gauge = l.PurlinBolts > 1 ? l.Pitch : 0 },
                new PartPlacement(p, at + reach - inward + gx, 0, rise + gz - inward, PartPlane.XZ, l.PurlinBolts > 1 ? -0.75 * Math.PI : 0), [angle, -p]) { Name = "Parafuso na terça" });
            ops.Add(new BoltOperation(ops.Count + 1, group, new PartPlacement(p, at + gx, 0, low + FlyBraceLayout.FinHole + gz, PartPlane.XZ), [angle, plate]) { Name = "Parafuso na chapa" });
        }

        return new GenericConnection(id, node, rafter, purlins[0], SupportFace.ColumnWeb, ops, purlins.Skip(1).ToList()) { Template = nameof(FlyBrace) };
    }

    /// <summary>
    /// Onde a cantoneira encosta na terça de U: costas da aba na face de fora da alma, a outra aba para fora, e a chapa da
    /// tesoura com a face no mesmo plano da alma, do lado de dentro. Devolve o y local da cantoneira na terça, a
    /// inclinação (π com a alma do lado −y), o x da chapa na tesoura e a posição da linha de furação (gramil a meia aba)
    /// em relação ao centro de gravidade, na v do contorno. Terça simétrica (I, Z) ou tesoura fora do esquadro: como antes,
    /// no eixo da terça (a vista cruza a cantoneira com a alma).
    /// </summary>
    private static (double Y, double Tilt, double Fin, double Gauge) FlyFace(Member rafter, int node, Member purlin, FlyBraceLayout l)
    {
        var none = (0.0, 0.0, -FlyBraceLayout.Fin / 2, 0.0);
        if (purlin.Section.AxisOnLocalY == SectionAxis.Y || ConnectionGeometry.Outline(purlin) is not { } po || ConnectionGeometry.Outline(l.Angle) is not { } ao)
        {
            return none;
        }

        var (u0, u1) = (po.Min(q => q.U), po.Max(q => q.U));
        if (Math.Abs(u0 + u1) < 0.001)
        {
            return none;
        }

        // U: a alma é a borda mais perto do centro de gravidade.
        var web = Math.Abs(u0) <= Math.Abs(u1) ? u0 : u1;
        var ra = rafter.LocalAxes();
        var pa = purlin.LocalAxes();
        var sign = rafter.Start.Id == node ? 1.0 : -1.0;
        var k = sign * (ra[0, 0] * pa[1, 0] + ra[0, 1] * pa[1, 1] + ra[0, 2] * pa[1, 2]);
        if (Math.Abs(k) < 0.9)
        {
            return none;
        }

        var lo = web < 0 ? web : web - FlyBraceLayout.Fin;
        var fin = k > 0 ? lo : -(lo + FlyBraceLayout.Fin);
        var a0 = ao.Min(q => q.U);
        var (v0, v1) = (ao.Min(q => q.V), ao.Max(q => q.V));
        var heel = ao.MaxBy(q => q.U).V;
        var (back, toe) = Math.Abs(heel - v0) <= Math.Abs(heel - v1) ? (v0, 1.0) : (v1, -1.0);
        var gauge = back + toe * (v1 - v0) / 2;
        return web < 0 ? (web + a0, Math.PI, fin, gauge) : (web - a0, 0.0, fin, gauge);
    }

    /// <summary>
    /// Medidas da mão-francesa na tesoura <paramref name="rafter"/> (m): faixa lateral da chapa (t_w/2 a b_f/2), face de
    /// cima da mesa inferior (−(d/2 − t_f)) e projeção horizontal a da cantoneira a 45°, do furo da chapa até a meia altura da
    /// <paramref name="purlin"/> apoiada na mesa de cima; e h_o = d − t_f.
    /// </summary>
    internal static ((double Inner, double Outer, double Low, double Reach)? Geometry, double H0) FlyGeometry(Member rafter, Member? purlin = null)
    {
        if (ConnectionChecks.Dimension(rafter, "d") is not { } d || ConnectionChecks.Dimension(rafter, "bf") is not { } bf
            || ConnectionChecks.Dimension(rafter, "tw") is not { } tw || ConnectionChecks.Dimension(rafter, "tf") is not { } tf)
        {
            return (null, 0);
        }

        var h = d / 2 - tf;
        return ((tw / 2, bf / 2, -h, h - FlyBraceLayout.FinHole + d / 2 + (purlin is null ? 0 : PurlinDesign.Section(purlin)?.Depth ?? 0) / 2), d - tf);
    }

    /// <summary>Do furo à borda da chapa da <see cref="FlyBrace"/> na direção da cantoneira (m): meia largura da chapa a 45°.</summary>
    internal static double? FlyFinEdge(Member rafter) => FlyGeometry(rafter).Geometry is { } g ? (g.Outer - g.Inner) / 2 * Math.Sqrt(2) : null;

    /// <summary>Tesoura, terças, cantoneira e medidas de uma <see cref="FlyBrace"/>; nulo para outra ligação.</summary>
    public static (Member Rafter, IReadOnlyList<Member> Purlins, FlyBraceLayout Layout, double Length, double Reach, double H0)? ReadFlyBrace(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(FlyBrace) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } rafter
            || FlyGeometry(rafter) is not ({ }, var h0)
            || c.Operations.OfType<ProfileOperation>().FirstOrDefault() is not { } angle || c.Operations.OfType<BoltOperation>().FirstOrDefault() is not { } bolt)
        {
            return null;
        }

        var purlins = new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i)).OfType<Member>().ToList();
        // Comprimento entre parafusos: a cantoneira passa de cada um o recuo da ponta ao parafuso no eixo (zero nos arquivos antigos).
        var (cos, sin) = (Math.Cos(angle.At.Rotation), Math.Sin(angle.At.Rotation));
        var edge = Math.Max(0, (bolt.At.X - angle.At.X) * cos + (bolt.At.Z - angle.At.Z) * sin - (bolt.Layout.Columns - 1) * bolt.Layout.Gauge / 2);
        // A ligação gravada antes de 02/01/2027 tem a cantoneira só até o eixo da tesoura: a verificação usa a que chega à terça.
        var length = Math.Max(angle.Length - 2 * edge, purlins.Max(p => FlyGeometry(rafter, p).Geometry!.Value.Reach) * Math.Sqrt(2));
        return (rafter, purlins, new FlyBraceLayout(angle.Profile, bolt.Layout.Diameter, bolt.Layout.Columns, bolt.Layout.EndDistance), length, length / Math.Sqrt(2), h0);
    }

    /// <summary>
    /// A barra atravessada (terça, ou viga I no X de barra redonda da cobertura), a espessura da alma dela e as barras
    /// redondas de uma <see cref="SagRod"/>; nulo para outra ligação.
    /// </summary>
    public static (Member Purlin, double Web, IReadOnlyList<Member> Rods, double Diameter)? ReadSagRod(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(SagRod) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } purlin
            || (PurlinDesign.Section(purlin)?.Thickness ?? ConnectionChecks.Dimension(purlin, "tw")) is not { } s)
        {
            return null;
        }

        var rods = new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i))
            .Where(m => m is not null && SagRodDesign.Diameter(m) is not null).Select(m => m!).ToList();
        return rods.Count == 0 ? null : (purlin, s, rods, rods.Max(r => SagRodDesign.Diameter(r)!.Value));
    }

    /// <summary>
    /// A chapa de apoio de <see cref="Cleat"/> ou <see cref="Lap"/> que cruza uma chapa de outra ligação do nó (a chapa de
    /// topo do pilar no beiral, mais alta que a mesa da tesoura): a base sobe até a face de cima dessa chapa, onde é soldada.
    /// Os parafusos ficam onde estão; se não sobra a distância à borda abaixo deles, a chapa e os parafusos sobem juntos o
    /// que falta.
    /// </summary>
    // shortcut: a verificação segue com o braço da altura cheia (BoltHeight) e a solda no apoio, a favor da segurança; ler a base subida quando a chapa curta pesar.
    public static GenericConnection Clear(StructuralModel model, GenericConnection c, IEnumerable<SteelConnection> others)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(others);
        var weld = c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == c.SupportingMember);
        var plate = c.Operations.OfType<PlateOperation>().FirstOrDefault(p => p.Id == weld?.Part);
        if (c.Template is not (nameof(Cleat) or nameof(Lap)) || plate is null)
        {
            return c;
        }

        var f = ConnectionGeometry.Frame(model, c.Node, plate.At);
        double V(Vector3 p) => Vector3.Dot(p - f.Origin, f.V);
        var vs = plate.Outline.Select(q => q.V).Distinct().ToList();
        var (bottom, top) = (vs.MinBy(Math.Abs), vs.MaxBy(Math.Abs));
        var up = Math.Sign(top - bottom);
        var mine = ConnectionGeometry.Plates(model, c).First(p => p.Part == plate.Id).Faces;
        var points = mine.SelectMany(x => x).ToList();
        var need = others.Where(o => o.Node == c.Node && o.Id != c.Id).SelectMany(o => ConnectionInterference.Plates(model, o))
            .SelectMany(p => ConnectionInterference.Bodies(p.Faces))
            .Where(b => ConnectionInterference.Penetration(mine, points, b, [.. b.SelectMany(x => x)]) is not null)
            .Select(b => b.SelectMany(x => x).Max(p => up * V(p)))
            .DefaultIfEmpty(up * bottom).Max();
        if (need <= up * bottom)
        {
            return c;
        }

        // O parafuso mais baixo (grupo centrado na altura dele) precisa da distância à borda acima da base nova.
        var lowest = c.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(plate.Id))
            .Select(b => Math.Abs(b.At.Plane == PartPlane.XY ? b.At.Y : b.At.Z) - (b.Layout.Rows - 1) * b.Layout.Pitch / 2 - b.Layout.EndDistance)
            .DefaultIfEmpty(up * (top + bottom) / 2).Min();
        // Sem a distância à borda (topo de pilar do joelho, chapa de extremidade da cumeeira): a chapa e os parafusos sobem
        // juntos, a terça apoiada em cima da outra chapa.
        // shortcut: a verificação segue com o braço BoltHeight, sem a subida (alguns centímetros); somar a subida ao braço da cortante lateral se pesar.
        var lift = Math.Max(0, need - lowest);
        var raised = plate with { Outline = [.. plate.Outline.Select(q => q.V == bottom ? (q.U, up * need) : q.V == top ? (q.U, top + up * lift) : q)] };
        ConnectionOperation Lift(ConnectionOperation o) => o switch
        {
            _ when o.Id == plate.Id => raised,
            BoltOperation b when lift > 0 && b.Parts.Contains(plate.Id) => b with
            {
                At = b.At.Plane == PartPlane.XY ? b.At with { Y = b.At.Y + Math.Sign(b.At.Y) * lift } : b.At with { Z = b.At.Z + Math.Sign(b.At.Z) * lift },
            },
            _ => o,
        };
        return new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face,
            [.. c.Operations.Select(Lift)], c.OtherMembers) { MemberModels = c.MemberModels, Template = c.Template };
    }

    /// <summary>
    /// Duas terças em linha transpassadas sobre o apoio: a chapa de apoio de <see cref="Cleat"/> (os parafusos dela
    /// atravessam as duas almas), cada terça prolongada L/2 além do nó e, em cada ponta do transpasse, uma linha de
    /// <paramref name="endBolts"/> parafusos ligando as duas almas.
    /// </summary>
    public static GenericConnection Lap(StructuralModel model, int id, int node, int support, int a, int b, PurlinLayout l, double lap, int endBolts)
    {
        var cleat = Cleat(model, id, node, support, new[] { a, b }, l);
        var ma = model.Members.First(m => m.Id == a);
        var s = PurlinDesign.Section(ma)!;
        var ops = cleat.Operations.Where(o => o is not CutOperation).Select(o => o is BoltOperation x ? x with { Parts = new[] { 1, -a, -b } } : o).ToList();
        foreach (var m in new[] { a, b })
        {
            var pm = model.Members.First(x => x.Id == m);
            var plane = pm.Section.AxisOnLocalY == SectionAxis.Y ? PartPlane.XY : PartPlane.XZ;
            var (_, up, top) = WebPlane(model, node, pm, model.Members.First(x => x.Id == support));
            ops.Add(new ExtendOperation(ops.Max(o => o.Id) + 1, m, lap / 2) { Name = $"Prolongamento da terça {m}" });
            // A ponta da terça prolongada fica do outro lado do nó: u = −(L/2 − e) no referencial dela.
            ops.Add(new BoltOperation(ops.Max(o => o.Id) + 1, new BoltGroup(l.Diameter, PurlinDesign.Grade, endBolts, 1, l.Pitch, 0, l.EndDistance, l.EndDistance),
                Place(m, plane, -(lap / 2 - l.EndDistance), up * (top + PurlinLayout.BoltHeight(s)), Back(model, node, pm, plane, s, model.Members.First(x => x.Id == support)).At(0)), new[] { -a, -b }) { Name = $"Parafusos da ponta da terça {m}" });
        }

        return new GenericConnection(id, node, support, a, SupportFace.ColumnFlange, ops, otherMembers: new[] { b }) { MemberModels = cleat.MemberModels, Template = nameof(Lap) };
    }

    /// <summary>O transpasse montado por <see cref="Lap"/>: terças, seção, chapa, comprimento e parafusos por ponta; nulo se não for um.</summary>
    public static (Member A, Member B, PurlinSection Section, PurlinLayout Cleat, double Lap, int EndBolts)? ReadLap(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var extends = ops.OfType<ExtendOperation>().ToList();
        var a = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var b = c.OtherMembers is [var other] ? model.Members.FirstOrDefault(m => m.Id == other) : null;
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == c.SupportingMember);
        var cleat = ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == weld?.Part);
        if (a is null || b is null || weld is null || cleat is null || extends.Count != 2 || PurlinDesign.Section(a) is not { } s)
        {
            return null;
        }

        var onCleat = ops.OfType<BoltOperation>().FirstOrDefault(x => x.Parts.Contains(cleat.Id));
        var ends = ops.OfType<BoltOperation>().FirstOrDefault(x => !x.Parts.Contains(cleat.Id));
        if (onCleat is null || ends is null)
        {
            return null;
        }

        var g = onCleat.Layout;
        return (a, b, s, new PurlinLayout(g.Rows, g.Diameter, g.Pitch, g.EndDistance, cleat.Thickness, weld.Weld.Leg), 2 * extends[0].Distance, ends.Layout.Rows);
    }

    /// <summary>
    /// Emenda de duas terças em linha num nó sem apoio: chapa no plano das almas, centrada no nó, com duas colunas de
    /// parafusos em cada terça. A primeira terça fica como barra de apoio da ligação.
    /// </summary>
    public static GenericConnection Splice(StructuralModel model, int id, int node, int a, int b, PurlinSpliceLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var ma = model.Members.FirstOrDefault(m => m.Id == a) ?? throw new ArgumentException($"Barra {a} fora do modelo.");
        var mb = model.Members.FirstOrDefault(m => m.Id == b) ?? throw new ArgumentException($"Barra {b} fora do modelo.");
        var s = PurlinDesign.Section(ma) ?? throw new ArgumentException($"A barra {a} não é terça de catálogo (formada a frio ou U laminado).");
        if (Vector3.Dot(Direction(ma, node), Direction(mb, node)) > -0.99)
        {
            throw new ArgumentException($"As terças {a} e {b} não estão em linha.");
        }

        var plane = ma.Section.AxisOnLocalY == SectionAxis.Y ? PartPlane.XY : PartPlane.XZ;
        var (w, h) = (l.Length / 2, l.Height / 2);
        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, new[] { (-w, -h), (w, -h), (w, h), (-w, h) }, l.Plate, PurlinDesign.Steel, Place(a, plane, 0, 0, Back(model, node, ma, plane, s).Plate(-l.Plate, l.Plate)))
                { Name = "Chapa de emenda" },
        };
        foreach (var m in new[] { ma, mb })
        {
            var pm = m.Section.AxisOnLocalY == SectionAxis.Y ? PartPlane.XY : PartPlane.XZ;
            ops.Add(new CutOperation(ops.Count + 1, m.Id, PurlinLayout.Gap) { Name = $"Corte da terça {m.Id}" });
            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Diameter, PurlinDesign.Grade, l.Rows, 2, l.Pitch, l.Pitch, l.EndDistance, l.EndDistance),
                Place(m.Id, pm, l.Lever, 0, Back(model, node, m, pm, s).At(0)), new[] { 1, -m.Id }) { Name = $"Parafusos da terça {m.Id}" });
        }

        return new GenericConnection(id, node, a, b, SupportFace.ColumnFlange, ops)
        {
            Template = nameof(Splice),
            MemberModels = new[] { a, b }.Select(x => new ConnectionMemberModel(x, ForceComponents.N | ForceComponents.Vy | ForceComponents.Vz | ForceComponents.My | ForceComponents.Mz)).ToList(),
        };
    }

    /// <summary>A emenda montada por <see cref="Splice"/>: as duas terças, a seção e as medidas; nula se não for uma.</summary>
    public static (Member A, Member B, PurlinSection Section, PurlinSpliceLayout Layout)? ReadSplice(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var a = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        var b = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (a?.Design?.Role != MemberRole.Purlin || b?.Design?.Role != MemberRole.Purlin || PurlinDesign.Section(a) is not { } s)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plates = ops.OfType<PlateOperation>().ToList();
        var bolts = ops.OfType<BoltOperation>().ToList();
        if (plates.Count != 1 || ops.OfType<WeldOperation>().Any() || bolts.Count != 2
            || bolts.Any(x => x.Layout.Columns != 2 || !x.Parts.Contains(plates[0].Id)) || !bolts.Any(x => x.Parts.Contains(-a.Id)) || !bolts.Any(x => x.Parts.Contains(-b.Id)))
        {
            return null;
        }

        var g = bolts[0].Layout;
        return (a, b, s, new PurlinSpliceLayout(g.Rows, g.Diameter, g.Pitch, g.EndDistance, plates[0].Thickness));
    }

    /// <summary>
    /// Terças em perfil I (uma, ou duas em linha) assentadas na mesa do apoio I e parafusadas mesa com mesa, cada uma cortada a
    /// <see cref="PurlinLayout.Gap"/> do eixo do apoio. Como na chapa de apoio, a terça fica no eixo do nó e os parafusos, na face do apoio.
    /// </summary>
    public static GenericConnection FlangePurlin(StructuralModel model, int id, int node, int support, IReadOnlyList<int> purlins, FlangePurlinLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var ops = new List<ConnectionOperation>();
        foreach (var p in purlins.Select(i => model.Members.FirstOrDefault(m => m.Id == i) ?? throw new ArgumentException($"Barra {i} fora do modelo.")))
        {
            if (!SitsOnFlange(model, node, p, a))
            {
                throw new ArgumentException($"A terça {p.Id} e o apoio {a.Id} precisam ser perfis I de catálogo, mesa com mesa.");
            }

            var (plane, up, top) = WebPlane(model, node, p, a);
            var at = plane == PartPlane.XY ? new PartPlacement(p.Id, l.Lever, up * top, 0, PartPlane.XZ) : new PartPlacement(p.Id, l.Lever, 0, up * top, PartPlane.XY);
            ops.Add(new CutOperation(ops.Count + 1, p.Id, PurlinLayout.Gap) { Name = $"Corte da terça {p.Id}" });
            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Diameter, l.Grade, 2, 1, l.Gauge, 0, (ConnectionChecks.Dimension(p, "bf")!.Value - l.Gauge) / 2, l.EndDistance, ThreadsInShearPlane: true),
                at, new[] { -p.Id, -support }) { Name = $"Parafusos da terça {p.Id}" });
        }

        return new GenericConnection(id, node, support, purlins[0], SupportFace.ColumnFlange, ops, otherMembers: purlins.Skip(1).ToList()) { Template = nameof(FlangePurlin) };
    }

    /// <summary>
    /// Terças em perfil I (uma, ou duas em linha) sobre banzo de tubo circular: chapa em pé de través no tubo, soldada nele, e em cima
    /// dela a chapa deitada onde a mesa das terças é parafusada. Os parafusos ficam dos dois lados da chapa em pé.
    /// </summary>
    public static GenericConnection FlangeSeat(StructuralModel model, int id, int node, int support, IReadOnlyList<int> purlins, FlangeSeatLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var members = purlins.Select(i => model.Members.FirstOrDefault(m => m.Id == i) ?? throw new ArgumentException($"Barra {i} fora do modelo.")).ToList();
        if (members.Any(p => !SitsOnTube(node, p, a)))
        {
            throw new ArgumentException($"O assento em tê recebe terça I em esquadro com o tubo {a.Id}.");
        }

        var (plane, up, top) = WebPlane(model, node, members[0], a);
        var (w, half, h) = (l.Length / 2, l.Width / 2, top + FlangeSeatLayout.Height);
        // O pé da chapa é recortado no contorno do tubo circular, até a meia altura dele; no retangular, apoia na face.
        var round = BracingDesign.Section(a)!.Shape == BraceShape.CircularTube;
        var foot = !round ? [(-w, up * top), (w, up * top)] : Enumerable.Range(-12, 25).Select(k => k * Math.PI / 24).Select(t => (U: top * Math.Sin(t), V: up * top * Math.Cos(t))).ToList();
        if (round && w > top)
        {
            foot = [(-w, 0), .. foot, (w, 0)];
        }

        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, [.. foot, (w, up * h), (-w, up * h)], l.Stub, PurlinDesign.Steel, Place(members[0].Id, plane, 0, 0, -l.Stub / 2)) { Name = "Chapa em pé do assento" },
            // A chapa cresce para −y no plano XZ e para +z no XY.
            new PlateOperation(2, [(-w, -half), (w, -half), (w, half), (-w, half)], l.Plate, PurlinDesign.Steel,
                Flat(members[0], plane, 0, 1, plane == PartPlane.XY ? up > 0 ? h + l.Plate : -h : up > 0 ? h : -h - l.Plate)) { Name = "Chapa deitada do assento" },
            new WeldOperation(3, 1, support, true, new FilletWeld(l.Weld, l.Length, BracingDesign.Fw)) { Name = "Solda do assento no banzo" },
            new ContactOperation(4, 1, 2, ContactKind.Welded) { Name = "Solda entre as chapas do assento" },
        };
        foreach (var p in members)
        {
            var (pp, pu, _) = WebPlane(model, node, p, a);
            ops.Add(new CutOperation(ops.Count + 1, p.Id, PurlinLayout.Gap) { Name = $"Corte da terça {p.Id}" });
            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Bolts.Diameter, l.Bolts.Grade, 2, 1, l.Bolts.Gauge, 0, (l.Width - l.Bolts.Gauge) / 2, l.Bolts.EndDistance, ThreadsInShearPlane: true),
                Flat(p, pp, l.Bolts.Lever, pu, h + l.Plate), new[] { 2, -p.Id }) { Name = $"Parafusos da terça {p.Id}" });
        }

        return new GenericConnection(id, node, support, purlins[0], SupportFace.ColumnFlange, ops, otherMembers: purlins.Skip(1).ToList()) { Template = nameof(FlangeSeat) };
    }

    /// <summary>
    /// Longarina I do lado da alma do pilar (canto do galpão): chapa entre as mesas, rente às pontas delas e soldada na face de dentro de cada
    /// uma, onde a mesa da longarina é parafusada.
    /// </summary>
    public static GenericConnection FlangeInfill(StructuralModel model, int id, int node, int support, IReadOnlyList<int> purlins, FlangeInfillLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var members = purlins.Select(i => model.Members.FirstOrDefault(m => m.Id == i) ?? throw new ArgumentException($"Barra {i} fora do modelo.")).ToList();
        if (members.Any(p => !SitsOnTips(node, p, a)))
        {
            throw new ArgumentException($"A longarina precisa chegar pelo lado da alma do pilar I {a.Id}.");
        }

        var (plane, up, top) = WebPlane(model, node, members[0], a);
        var (w, half) = (ConnectionChecks.Dimension(a, "d")!.Value / 2 - ConnectionChecks.Dimension(a, "tf")!.Value, l.Width / 2);
        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, [(-w, -half), (w, -half), (w, half), (-w, half)], l.Plate, PurlinDesign.Steel,
                Flat(members[0], plane, 0, 1, plane == PartPlane.XY ? up > 0 ? top : l.Plate - top : up > 0 ? top - l.Plate : -top)) { Name = "Chapa entre as mesas" },
            new WeldOperation(2, 1, support, true, new FilletWeld(l.Weld, 2 * l.Width, BracingDesign.Fw)) { Name = "Solda da chapa nas mesas" },
        };
        foreach (var p in members)
        {
            var (pp, pu, _) = WebPlane(model, node, p, a);
            ops.Add(new CutOperation(ops.Count + 1, p.Id, PurlinLayout.Gap) { Name = $"Corte da terça {p.Id}" });
            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Bolts.Diameter, l.Bolts.Grade, 2, 1, l.Bolts.Gauge, 0, (l.Width - l.Bolts.Gauge) / 2, l.Bolts.EndDistance, ThreadsInShearPlane: true),
                Flat(p, pp, l.Bolts.Lever, pu, top), new[] { 1, -p.Id }) { Name = $"Parafusos da terça {p.Id}" });
        }

        return new GenericConnection(id, node, support, purlins[0], SupportFace.ColumnWeb, ops, otherMembers: purlins.Skip(1).ToList()) { Template = nameof(FlangeInfill) };
    }

    private static PartPlacement Flat(Member p, PartPlane web, double u, double sign, double height) =>
        web == PartPlane.XY ? new PartPlacement(p.Id, u, sign * height, 0, PartPlane.XZ) : new PartPlacement(p.Id, u, 0, sign * height, PartPlane.XY);

    /// <summary>A longarina I corre sobre as pontas das duas mesas do pilar I, em esquadro com ele.</summary>
    internal static bool SitsOnTips(int node, Member purlin, Member support) =>
        FlangePurlinDesign.Fits(purlin) && FlangePurlinDesign.Fits(support) && Math.Abs(Vector3.Dot(Direction(purlin, node), Direction(support, node))) < 0.1
        && Math.Abs(Vector3.Dot(Web(purlin), Web(support))) < 0.05 && Math.Abs(Vector3.Dot(Direction(purlin, node), Web(support))) > 0.99;

    /// <summary>As longarinas, o pilar e as medidas de uma ligação montada por <see cref="FlangeInfill"/>; nula se não for uma.</summary>
    public static (IReadOnlyList<Member> Purlins, Member Column, FlangeInfillLayout Layout)? ReadInfill(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(FlangeInfill) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } column)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var purlins = new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i)).OfType<Member>().ToList();
        var (plates, bolts) = (ops.OfType<PlateOperation>().ToList(), ops.OfType<BoltOperation>().ToList());
        if (plates.Count != 1 || ops.OfType<WeldOperation>().FirstOrDefault() is not { } weld || purlins.Count != 1 + (c.OtherMembers?.Count ?? 0)
            || bolts.Count != purlins.Count || purlins.Any(p => !SitsOnTips(c.Node, p, column) || !bolts.Any(b => b.Parts.Contains(-p.Id))))
        {
            return null;
        }

        var g = bolts[0];
        return (purlins, column, new FlangeInfillLayout(new(g.Layout.Grade, g.Layout.Diameter, g.Layout.Pitch, g.At.X), plates[0].Thickness, weld.Weld.Leg,
            plates[0].Outline.Max(q => q.V) - plates[0].Outline.Min(q => q.V)));
    }

    /// <summary>A terça I chega em esquadro por cima de um banzo de tubo deitado.</summary>
    internal static bool SitsOnTube(int node, Member purlin, Member support) =>
        FlangePurlinDesign.Fits(purlin) && BracingDesign.Section(support) is { Tube: true } && support.Section.Bounds is not null
        && Math.Abs(Direction(support, node).Z) < 0.9 && Math.Abs(Vector3.Dot(Direction(purlin, node), Direction(support, node))) < 0.1;

    /// <summary>As terças, o banzo e as medidas de uma ligação montada por <see cref="FlangeSeat"/>; nula se não for uma.</summary>
    public static (IReadOnlyList<Member> Purlins, Member Chord, FlangeSeatLayout Layout)? ReadSeat(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(FlangeSeat) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } chord)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var purlins = new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i)).OfType<Member>().ToList();
        var (plates, bolts) = (ops.OfType<PlateOperation>().ToList(), ops.OfType<BoltOperation>().ToList());
        if (plates.Count != 2 || ops.OfType<WeldOperation>().FirstOrDefault() is not { } weld || purlins.Count != 1 + (c.OtherMembers?.Count ?? 0)
            || bolts.Count != purlins.Count || purlins.Any(p => !SitsOnTube(c.Node, p, chord) || !bolts.Any(b => b.Parts.Contains(-p.Id))))
        {
            return null;
        }

        var (g, lying) = (bolts[0], plates[1].Outline);
        return (purlins, chord, new FlangeSeatLayout(new(g.Layout.Grade, g.Layout.Diameter, g.Layout.Pitch, g.At.X), plates[1].Thickness, plates[0].Thickness, weld.Weld.Leg,
            lying.Max(q => q.U) - lying.Min(q => q.U), lying.Max(q => q.V) - lying.Min(q => q.V)));
    }

    /// <summary>A mesa da terça I assenta na mesa do apoio I: a alma da terça fica na direção da alma do apoio, e não sobre as bordas das mesas dele.</summary>
    internal static bool SitsOnFlange(StructuralModel model, int node, Member purlin, Member support)
    {
        if (!FlangePurlinDesign.Fits(purlin) || !FlangePurlinDesign.Fits(support) || Math.Abs(Vector3.Dot(Direction(purlin, node), Direction(support, node))) > 0.1)
        {
            return false;
        }

        return Math.Abs(Vector3.Dot(Web(purlin), Web(support))) > 0.95;
    }

    /// <summary>Direção da altura do perfil I.</summary>
    private static Vector3 Web(Member m)
    {
        var r = m.LocalAxes();
        var i = m.Section.AxisOnLocalY == SectionAxis.Y ? 1 : 2;
        return new(r[i, 0], r[i, 1], r[i, 2]);
    }

    /// <summary>As terças e as medidas de uma ligação montada por <see cref="FlangePurlin"/>; vazia se não for uma.</summary>
    public static IReadOnlyList<(Member Purlin, Member Support, FlangePurlinLayout Layout)> ReadFlange(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(FlangePurlin) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support || !FlangePurlinDesign.Fits(support))
        {
            return [];
        }

        var reads = new List<(Member, Member, FlangePurlinLayout)>();
        foreach (var id in new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []))
        {
            if (model.Members.FirstOrDefault(m => m.Id == id) is not { } p || !FlangePurlinDesign.Fits(p)
                || c.Operations.OfType<BoltOperation>().FirstOrDefault(b => b.Enabled && b.Parts.Contains(-id)) is not { } b)
            {
                return [];
            }

            reads.Add((p, support, new FlangePurlinLayout(b.Layout.Grade, b.Layout.Diameter, b.Layout.Pitch, b.At.X)));
        }

        return reads;
    }

    /// <summary>Nomes das duas abas do apoio parafusado: a leitura reconhece a chapa dobrada pelo nome.</summary>
    private static readonly Dictionary<PurlinSeat, (string Standing, string Lying)> SeatNames = new()
    {
        [PurlinSeat.Angle] = ("Aba em pé da cantoneira", "Aba deitada da cantoneira"),
        [PurlinSeat.Folded] = ("Aba em pé da chapa dobrada", "Aba deitada da chapa dobrada"),
        [PurlinSeat.Tee] = ("Alma do tê", "Mesa do tê"),
    };

    /// <summary>Cada terça de uma ligação montada por <see cref="Cleat"/>; vazia se não for uma.</summary>
    public static IReadOnlyList<PurlinRead> Read(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == c.SupportingMember);
        var cleat = ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == weld?.Part);
        var teeLeg = 0.0;
        if (cleat?.Name == SeatNames[PurlinSeat.Tee].Lying && ops.OfType<ContactOperation>().FirstOrDefault(k => k.PartA == cleat.Id || k.PartB == cleat.Id) is { } web)
        {
            // Tê: a solda prende a mesa; a alma (unida a ela) é a chapa da terça.
            teeLeg = Math.Round(Math.Abs(cleat.Outline.Max(q => q.V) - cleat.Outline.Min(q => q.V)) / 2, 6);
            cleat = ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == (web.PartA == cleat.Id ? web.PartB : web.PartA));
        }
        // Apoio parafusado: a aba deitada presa à mesa e a aba em pé unida a ela.
        var seatBolts = weld is null ? ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.Contains(-c.SupportingMember)) : null;
        var lying = ops.OfType<PlateOperation>().FirstOrDefault(p => seatBolts?.Parts.Contains(p.Id) == true);
        var seat = PurlinSeat.Welded;
        var leg = 0.0;
        if (lying is not null && ops.OfType<ContactOperation>().FirstOrDefault(k => k.PartA == lying.Id || k.PartB == lying.Id) is { } joint)
        {
            cleat = ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == (joint.PartA == lying.Id ? joint.PartB : joint.PartA));
            seat = lying.Name == SeatNames[PurlinSeat.Folded].Lying ? PurlinSeat.Folded : PurlinSeat.Angle;
            leg = Math.Round(lying.Height, 6);
        }

        if (teeLeg > 0)
        {
            (seat, leg) = (PurlinSeat.Tee, teeLeg);
        }

        if ((weld is null && seat == PurlinSeat.Welded) || cleat is null)
        {
            return [];
        }

        var reads = new List<PurlinRead>();
        foreach (var id in new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []))
        {
            var p = model.Members.FirstOrDefault(m => m.Id == id);
            var bolts = ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.Contains(cleat.Id) && b.Parts.Contains(-id));
            var onPurlin = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == id && w.Part == cleat.Id);
            if (p is null || p.Design?.Role != MemberRole.Purlin || PurlinDesign.Section(p) is not { } s || (bolts is null && onPurlin is null))
            {
                return [];
            }

            if (bolts is null)
            {
                // Soldada: a largura da chapa devolve a distância além da ponta (b = 2·(folga + 2·e)).
                var e = Math.Round((cleat.Outline.Max(q => q.U) - PurlinLayout.Gap) / 2, 6);
                reads.Add(new PurlinRead(p, s, new PurlinLayout(0, 0, 0, e, cleat.Thickness, weld!.Weld.Leg, seat, leg)));
                continue;
            }

            var g = bolts.Layout;
            reads.Add(new PurlinRead(p, s, new PurlinLayout(g.Rows, g.Diameter, g.Pitch, g.EndDistance, cleat.Thickness, weld?.Weld.Leg ?? 0, seat, leg) { Columns = g.Columns, Gauge = g.Columns > 1 ? g.Gauge : 0 }));
        }

        return reads;
    }

    /// <summary>
    /// Terças (papel de terça, U ou Z formado a frio, U laminado ou perfil I) chegando a uma barra I quase perpendicular: uma chapa por apoio,
    /// com até duas terças em linha. Pula terças já ligadas.
    /// </summary>
    public static IEnumerable<(int Node, int Support, IReadOnlyList<Member> Purlins)> Find(StructuralModel model, int node, ISet<(int Node, int Member)> existing)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(existing);
        var here = model.Members.Where(m => m.Start.Id == node || m.End.Id == node).OrderBy(m => m.Id).ToList();
        var purlins = here.Where(m => m.Design?.Role == MemberRole.Purlin && (PurlinDesign.Section(m) is not null || FlangePurlinDesign.Fits(m)) && !existing.Contains((node, m.Id))).ToList();
        // No beiral (pilar e tesoura no nó) a terça se apoia na tesoura: a barra mais deitada primeiro.
        // Apoio: perfil I, ou banzo de treliça em cantoneira (simples ou 2L) ou tubo, com a chapa na face de cima.
        // Diagonal ou tirante (a mão-francesa que trava o banzo de baixo e chega na terça) não apoia a terça: a ligação dela é a cartela.
        var support = here.Where(m => m.Design?.Role is not (MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie)
                && (ConnectionChecks.Dimension(m, "d") is not null
                    || (m.Section.Bounds is not null && BracingDesign.Section(m) is { Shape: BraceShape.Angle or BraceShape.DoubleAngle or BraceShape.Channel } or { Tube: true })))
            // Longarina (terça de fechamento lateral): sem barra deitada, apoia no pilar.
            .Where(m => purlins.Count > 0 && Math.Abs(Vector3.Dot(Direction(m, node), Direction(purlins[0], node))) < 0.5)
            .OrderBy(m => Math.Abs(Direction(m, node).Z)).FirstOrDefault();
        if (support is null)
        {
            yield break;
        }

        while (purlins.Count > 0)
        {
            var p = purlins[0];
            var mate = purlins.Skip(1).FirstOrDefault(q => Vector3.Dot(Direction(q, node), Direction(p, node)) < -0.99 && q.Section.Name == p.Section.Name);
            var group = mate is null ? new[] { p } : new[] { p, mate };
            purlins.RemoveAll(group.Contains);
            yield return (node, support.Id, group);
        }
    }

    /// <summary>
    /// Plano da alma da terça no referencial dela (XY se a alma vai em y local), o sinal de "para fora" ao longo de v e a
    /// distância do eixo do apoio à face onde a chapa é soldada. Na tesoura, para cima e d/2. No pilar (longarina), para
    /// o lado de fora do modelo (longe do centro dos nós) e a meia dimensão da seção na direção da alma da longarina.
    /// </summary>
    /// <summary>
    /// Dorso da alma da terça ao longo da normal do plano dela (z local no XY, −y no XZ), pelo retângulo envolvente da seção:
    /// o lado mais perto do centro, oposto às abas. As chapas ficam do lado de fora dele. Achado da Testes, 26/12: com −e fixo,
    /// no XZ a chapa saía do lado das abas, 37 mm longe dos parafusos; e −e não contava os enrijecedores de borda.
    /// </summary>
    private sealed record WebBack(double Face, bool Low)
    {
        /// <summary>Cota ao longo da normal a <paramref name="delta"/> do dorso, para fora da terça (delta ≤ 0).</summary>
        public double At(double delta) => Low ? Face + delta : Face - delta;

        /// <summary>Início da chapa de espessura <paramref name="t"/> que vai de <paramref name="delta"/> até delta + t para fora do dorso.</summary>
        public double Plate(double delta, double t) => Low ? Face + delta : Face - delta - t;
    }

    private static WebBack Back(StructuralModel model, int node, Member purlin, PartPlane plane, PurlinSection s, Member? support = null)
    {
        if (purlin.Section.Bounds is not { } b)
        {
            return new WebBack(-s.Eccentricity, true);
        }

        var (lo, hi) = plane == PartPlane.XZ ? (-b.YMax, -b.YMin) : (b.ZMin, b.ZMax);
        if (Math.Abs(lo + hi) < 1e-4)
        {
            // Seção simétrica (dois U pelas almas, em I): a chapa encosta na alma do meio, do lado do apoio (na cumeeira, o
            // banzo que começa no nó; achado da conferência pelo sólido, 26/12: com o dorso pela envolvente ela ia além da aba).
            var n = ConnectionGeometry.Frame(model, node, new PartPlacement(purlin.Id, 0, 0, 0, plane)).N;
            var side = support is null || Vector3.Dot(Direction(support, node), n) >= 0 ? 1 : -1;
            return side > 0 ? new WebBack(s.Thickness, false) : new WebBack(-s.Thickness, true);
        }

        return Math.Abs(lo) <= Math.Abs(hi) ? new WebBack(lo, true) : new WebBack(hi, false);
    }

    private static (PartPlane Plane, double Up, double Top) WebPlane(StructuralModel model, int node, Member purlin, Member support)
    {
        var plane = purlin.Section.AxisOnLocalY == SectionAxis.Y ? PartPlane.XY : PartPlane.XZ;
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(purlin.Id, 0, 0, 0, plane));
        var r = support.LocalAxes();
        var (y, z) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        var lying = support.Section.AxisOnLocalY == SectionAxis.Y;
        var (d, bf) = ((ConnectionChecks.Dimension(support, "d") ?? 0) / 2, (ConnectionChecks.Dimension(support, "bf") ?? 0) / 2);
        if (Math.Abs(Direction(support, node).Z) > 0.9)
        {
            var n = model.Nodes.First(x => x.Id == node);
            var center = new Vector3((float)model.Nodes.Average(x => x.X), (float)model.Nodes.Average(x => x.Y), (float)model.Nodes.Average(x => x.Z));
            var outward = new Vector3((float)n.X, (float)n.Y, (float)n.Z) - center;
            var (hy, hz) = lying ? (d, bf) : (bf, d);
            return (plane, Vector3.Dot(f.V, outward) >= 0 ? 1 : -1, Math.Abs(Vector3.Dot(f.V, y)) * hy + Math.Abs(Vector3.Dot(f.V, z)) * hz);
        }

        // Face de cima do apoio: o eixo local mais perto da vertical. Banzo U deitado (abas para cima ou para baixo): o z
        // local, com a meia altura da envolvente, e não a meia altura do U em pé (a chapa flutuava 37 mm; Testes, 26/12).
        var onY = Math.Abs(y.Z) > Math.Abs(z.Z);
        var web = onY ? y : z;
        var flip = web.Z < 0;
        if (flip)
        {
            web *= -1;
        }

        if (support.Section.Bounds is { } b)
        {
            var (lo, hi) = onY ? (b.YMin, b.YMax) : (b.ZMin, b.ZMax);
            d = flip ? -lo : hi;
        }
        else
        {
            d = onY == lying ? d : bf;
        }

        return (plane, Vector3.Dot(f.V, web) >= 0 ? 1 : -1, d);
    }

    /// <summary>
    /// Largura do apoio sob a chapa da terça, ao longo dela: a projeção da seção do apoio na direção da terça (b_f na
    /// tesoura I, a mesa de 50 mm do banzo U de treliça). A solda e a seção engastada da chapa ficam nessa largura.
    /// </summary>
    public static double SeatWidth(StructuralModel model, int node, Member purlin, Member support)
    {
        ArgumentNullException.ThrowIfNull(purlin);
        ArgumentNullException.ThrowIfNull(support);
        var p = Direction(purlin, node);
        var r = support.LocalAxes();
        var (y, z) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        var (wy, wz) = support.Section.Bounds is { } b ? (b.YMax - b.YMin, b.ZMax - b.ZMin)
            : (ConnectionChecks.Dimension(support, "bf"), ConnectionChecks.Dimension(support, "d")) is ({ } bf, { } d)
                ? support.Section.AxisOnLocalY == SectionAxis.Y ? (d, bf) : (bf, d)
                : (double.PositiveInfinity, double.PositiveInfinity);
        return Math.Abs(Vector3.Dot(p, y)) * wy + Math.Abs(Vector3.Dot(p, z)) * wz;
    }

    private static PartPlacement Place(int member, PartPlane plane, double u, double v, double o) =>
        plane == PartPlane.XY ? new PartPlacement(member, u, v, o, PartPlane.XY) : new PartPlacement(member, u, -o, v, PartPlane.XZ);

    private static Vector3 Direction(Member m, int node)
    {
        var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var d = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        return d * (1 / d.Length);
    }
}
