using Reacao.Connections.Design;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Uma peça como faces planas em coordenadas globais (m), para a vista 3D da janela de ligações.</summary>
/// <param name="Part">Número da operação que criou a peça (chapa ou grupo de parafusos), ou −número da barra.</param>
/// <param name="Faces">Contornos das faces, cada um em ordem.</param>
public sealed record PartSolid(int Part, IReadOnlyList<Vector3[]> Faces);

/// <summary>Geometria 3D das peças da ligação genérica (8.5), a partir dos eixos locais das barras do modelo.</summary>
public static class ConnectionGeometry
{
    /// <summary>
    /// As chapas como prismas: face de baixo, face de cima e uma face lateral por lado do contorno, todas com a ordem dos
    /// vértices dando a normal para fora quando o contorno é anti-horário em (u, v).
    /// </summary>
    public static IReadOnlyList<PartSolid> Plates(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        return c.Operations.OfType<PlateOperation>()
            .Select(p => new PartSolid(p.Id, Prism(Frame(model, c.Node, p.At), p.Outline, 0, p.Thickness)))
            .Concat(c.Operations.OfType<StiffenerOperation>()
                .Select(s => new PartSolid(s.Id, Stiffener(model, c, s).SelectMany(x => Prism(x.Frame, x.Outline, 0, s.Thickness)).ToList())))
            .Concat(c.Operations.OfType<ProfileOperation>().Select(p => new PartSolid(p.Id, Profile(model, c, p))))
            .ToList();
    }

    /// <summary>
    /// As peças como em <see cref="Plates"/>, mas a chapa de contorno côncavo (entalhada) sai em triângulos, um prisma
    /// convexo cada: o teste de interferência (eixos separadores) só vale para convexos.
    /// </summary>
    internal static IReadOnlyList<PartSolid> ConvexPlates(StructuralModel model, GenericConnection c)
    {
        var prepared = ConnectionOperations.Prepared(model, c);
        var concave = prepared.Operations.OfType<PlateOperation>().Where(p => !Convex(p.Outline)).ToDictionary(p => p.Id);
        return Plates(model, c)
            .SelectMany(s => concave.TryGetValue(s.Part, out var p)
                ? Triangles(p.Outline).Select(t => new PartSolid(s.Part, Prism(Frame(model, c.Node, p.At), t, 0, p.Thickness)))
                : [s])
            .ToList();
    }

    private static double Cross((double U, double V) a, (double U, double V) b, (double U, double V) c) =>
        (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);

    private static bool Convex(IReadOnlyList<(double U, double V)> o)
    {
        var turns = o.Select((q, i) => Cross(o[(i + o.Count - 1) % o.Count], q, o[(i + 1) % o.Count])).Where(x => Math.Abs(x) > 1e-12).ToList();
        return turns.All(x => x > 0) || turns.All(x => x < 0);
    }

    /// <summary>Triângulos anti-horários do polígono simples, por corte de orelhas (vértices alinhados caem fora).</summary>
    internal static List<(double U, double V)[]> Triangles(IReadOnlyList<(double U, double V)> outline)
    {
        var area = outline.Select((q, i) => q.U * outline[(i + 1) % outline.Count].V - outline[(i + 1) % outline.Count].U * q.V).Sum();
        var ring = (area >= 0 ? outline : outline.Reverse()).ToList();
        var result = new List<(double U, double V)[]>();
        while (ring.Count > 3)
        {
            var cut = false;
            for (var i = 0; i < ring.Count && !cut; i++)
            {
                var (a, b, c) = (ring[(i + ring.Count - 1) % ring.Count], ring[i], ring[(i + 1) % ring.Count]);
                var turn = Cross(a, b, c);
                if (Math.Abs(turn) <= 1e-12)
                {
                    ring.RemoveAt(i);
                    cut = true;
                }
                else if (turn > 0 && !ring.Any(q => q != a && q != b && q != c && Cross(a, b, q) >= 0 && Cross(b, c, q) >= 0 && Cross(c, a, q) >= 0))
                {
                    result.Add([a, b, c]);
                    ring.RemoveAt(i);
                    cut = true;
                }
            }

            if (!cut)
            {
                break;
            }
        }

        if (ring.Count == 3 && Math.Abs(Cross(ring[0], ring[1], ring[2])) > 1e-12)
        {
            result.Add([.. ring]);
        }

        return result;
    }

    /// <summary>
    /// Planos de referência (formato 32) como um quadrado de lado <paramref name="size"/> centrado na origem da colocação,
    /// uma face só e sem espessura: na vista ficam como plano auxiliar, e cortam a barra como uma chapa
    /// (<see cref="ConnectionOperations.Start"/>). Part = número da operação.
    /// </summary>
    public static IReadOnlyList<PartSolid> ReferencePlanes(StructuralModel model, GenericConnection c, double size = 0.6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var h = size / 2;
        return ConnectionOperations.Prepared(model, c).Operations.OfType<ReferencePlaneOperation>()
            .Select(p => Frame(model, c.Node, p.At) is var f
                ? new PartSolid(p.Id, [new[] { f.Origin - f.U * h - f.V * h, f.Origin + f.U * h - f.V * h, f.Origin + f.U * h + f.V * h, f.Origin - f.U * h + f.V * h }])
                : null!)
            .ToList();
    }

    /// <summary>
    /// Perfil adicional (formato 32) como prisma da seção ao longo de u do plano, com a alma no plano: altura em v e
    /// largura na normal. Perfil que não está em nenhum catálogo não aparece.
    /// </summary>
    private static List<Vector3[]> Profile(StructuralModel model, GenericConnection c, ProfileOperation p)
    {
        var profile = ProfileCatalogs.WithUser.Select(x => x.TryFind(p.Profile, out var found) ? found : null).FirstOrDefault(x => x is not null);
        if (profile is null || Outline(profile) is not { } outline)
        {
            return [];
        }

        // Seção no plano (−normal, v), extrudada ao longo de u: −n × v = u, a ordem dos vértices segue para fora.
        var f = Frame(model, c.Node, p.At);
        var axis = (f.Origin, f.N * -1, f.V, f.U);
        return Prism(axis, outline, WeldedStart(model, c, p, axis, outline) ?? outline.Select(_ => 0.0).ToArray(), p.Length);
    }

    /// <summary>
    /// Perfil soldado de topo numa barra (toco de diagonal): a ponta de cada vértice no plano da face da barra voltada para
    /// ele, a mais próxima da origem, como o corte em esquadro de fábrica; nula se não houver solda numa barra nem face de frente.
    /// </summary>
    private static double[]? WeldedStart(StructuralModel model, GenericConnection c, ProfileOperation p,
        (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, IReadOnlyList<(double U, double V)> outline)
    {
        if (c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Part == p.Id && w.TargetIsMember) is not { } weld
            || Members(model, c).FirstOrDefault(m => m.Part == -weld.Target) is not { } target)
        {
            return null;
        }

        var faces = target.Faces.Select(q =>
            {
                var n = Vector3.Zero;
                for (var i = 0; i < q.Length; i++)
                {
                    n += Vector3.Cross(q[i], q[(i + 1) % q.Length]);
                }

                n = n.Normalized();
                return (N: n, D: Vector3.Dot(q[0] - f.Origin, n));
            })
            .Where(x => Vector3.Dot(x.N, f.N) < -0.5)
            .ToList();
        if (faces.Count == 0)
        {
            return null;
        }

        var (normal, distance) = faces.MinBy(x => Math.Abs(x.D));
        var along = Vector3.Dot(f.N, normal);
        return outline.Select(q => (distance - Vector3.Dot(f.U * q.U + f.V * q.V, normal)) / along).ToArray();
    }

    /// <summary>
    /// Contornos (anti-horários em u, v) do enrijecedor de cada lado da alma, com os cantos junto à alma e às mesas
    /// chanfrados, e o plano da face de baixo: a seção a <see cref="StiffenerOperation.Position"/> da ponta da barra
    /// (depois dos cortes), menos meia espessura. u na largura (lado da frente = +u), v na altura, normal ao longo da barra.
    /// </summary>
    internal static IEnumerable<((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) Frame, (double U, double V)[] Outline)> Stiffener(
        StructuralModel model, GenericConnection c, StiffenerOperation s)
    {
        var m = model.Members.First(x => x.Id == s.Member);
        double D(string n) => Design.ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {c.Id}: o enrijecedor {s.Id} precisa de barra com perfil I de catálogo.");
        var (h, b, w, k) = (D("d") / 2 - D("tf"), D("bf") / 2, D("tw") / 2, s.Chamfer);
        var f = MemberFrame(model, c, m);
        f.Origin += f.N * (s.Position - s.Thickness / 2);
        (double U, double V)[] front = new[] { (w, -h + k), (w + k, -h), (b, -h), (b, h), (w + k, h), (w, h - k) };
        front = front.Where((q, i) => i == 0 || q != front[i - 1]).ToArray();
        foreach (var side in s.BothSides ? new[] { 1, -1 } : new[] { s.Side == PartSide.Front ? 1 : -1 })
        {
            yield return (f, side > 0 ? front : front.Select(q => (-q.U, q.V)).Reverse().ToArray());
        }
    }

    /// <summary>Eixos do trecho da barra: origem na ponta (depois dos cortes), u na largura, v na altura, normal ao longo da barra.</summary>
    internal static (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) MemberFrame(StructuralModel model, GenericConnection c, Member m)
    {
        var start = ConnectionOperations.Start(model, c, m.Id);
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
        return Frame(model, c.Node, new PartPlacement(m.Id, start, 0, 0, PartPlane.YZ, lying));
    }

    /// <summary>
    /// As barras da ligação (as adicionais do formato 31 também) como prismas do perfil (I pelas cotas, os outros pelo contorno do catálogo), do corte (ou do nó) até
    /// <paramref name="length"/> ao longo da barra. Part = −número da barra, para não colidir com as operações. Barra sem
    /// perfil de catálogo fica de fora.
    /// </summary>
    public static IReadOnlyList<PartSolid> Members(StructuralModel model, GenericConnection c, double length = 0.6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        var solids = new List<PartSolid>();
        foreach (var id in new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers ?? []).Where(x => x != 0).Distinct())
        {
            var m = model.Members.First(x => x.Id == id);
            if (Outline(m) is not { } outline)
            {
                continue;
            }

            // Pilar contínuo (a outra barra, alinhada e com o mesmo perfil, chega ao nó): o sólido passa do nó até o mesmo
            // comprimento do outro lado, como uma barra só.
            var through = id == c.SupportingMember && Continuation(model, c) is not null;
            var start = through ? -length : ConnectionOperations.Start(model, c, id);
            if (start >= length)
            {
                continue;
            }

            // Perfil deitado: a alma fica no y local.
            var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
            // Ponta de cada vértice (corte pela chapa: plano inclinado), medida do corte no eixo.
            var ends = ConnectionOperations.Ends(model, c, id);
            var frame = Frame(model, c.Node, new PartPlacement(id, start, 0, 0, PartPlane.YZ, lying));
            if (!through && Slot(model, c, m, frame) is { } slot)
            {
                // Tubo com rasgo: as duas metades de cada lado da chapa até o fim do rasgo, o tubo inteiro depois (até 0,1 m além dele).
                var faces = Prism(frame, outline, slot.Length, Math.Max(length - start, slot.Length + 0.1));
                foreach (var half in new[] { Clip(outline, slot.Nu, slot.Nv, slot.Hi, 1), Clip(outline, slot.Nu, slot.Nv, slot.Lo, -1) }.Where(x => x.Count >= 3))
                {
                    faces.AddRange(Prism(frame, half, 0, slot.Length));
                }

                solids.Add(new PartSolid(-id, faces));
                continue;
            }

            // Mesas recortadas na ponta: o contorno que sobra até o fim de cada recorte, e a seção inteira depois.
            var copes = through ? [] : c.Operations.OfType<CopeOperation>().Where(o => o.Member == id && o.Length < length - start).ToList();
            if (copes.Count > 0)
            {
                var half = outline.Max(q => q.Item2);
                var pieces = new List<Vector3[]>();
                var from = 0.0;
                foreach (var to in copes.Select(o => o.Length).Distinct().Order().Append(length - start))
                {
                    var left = copes.Where(o => o.Length > from + 1e-9).Aggregate((IReadOnlyList<(double U, double V)>)outline,
                        (q, o) => o.Top ? Clip(q, 0, 1, half - o.Depth, -1) : Clip(q, 0, 1, o.Depth - half, 1));
                    if (left.Count >= 3)
                        pieces.AddRange(Prism(frame, left, left.Select(q => from > 0 ? from : ends(q.U, q.V) - start).ToArray(), to));
                    from = to;
                }

                solids.Add(new PartSolid(-id, pieces));
                continue;
            }

            solids.Add(new PartSolid(-id, Prism(frame, outline, outline.Select(q => through ? 0 : ends(q.Item1, q.Item2) - start).ToArray(), length - start)));
        }

        return solids;
    }

    /// <summary>
    /// Rasgo do tubo: as chapas soldadas na barra de tubo no plano do eixo dela (cartela ou chapa no rasgo). Direção da
    /// normal das chapas no plano da seção (u, v), faixa ocupada por elas (com 1 mm de folga de cada lado) e comprimento
    /// do rasgo a partir da ponta (o maior cordão). Nulo se a barra não é tubo ou não tem chapa no rasgo.
    /// </summary>
    private static (double Nu, double Nv, double Lo, double Hi, double Length)? Slot(StructuralModel model, GenericConnection c, Member m,
        (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f)
    {
        if (Design.BracingDesign.Section(m) is not { Tube: true })
        {
            return null;
        }

        var plates = c.Operations.OfType<PlateOperation>().Where(x => x.Enabled).ToDictionary(x => x.Id);
        var slot = c.Operations.OfType<WeldOperation>()
            .Where(w => w.Enabled && w.TargetIsMember && w.Target == m.Id && plates.ContainsKey(w.Part))
            .Select(w => (Weld: w, Plate: plates[w.Part], Frame: Frame(model, c.Node, plates[w.Part].At)))
            .Where(x => Math.Abs(Vector3.Dot(x.Frame.N, f.N)) < 0.1)
            .ToList();
        if (slot.Count == 0)
        {
            return null;
        }

        var n = slot[0].Frame.N;
        var faces = slot.SelectMany(x =>
        {
            var o = Vector3.Dot(x.Frame.Origin - f.Origin, n);
            var t = x.Plate.Thickness * Math.Sign(Vector3.Dot(x.Frame.N, n));
            return new[] { o, o + t };
        }).ToList();
        return (Vector3.Dot(n, f.U), Vector3.Dot(n, f.V), faces.Min() - 0.001, faces.Max() + 0.001, slot.Max(x => x.Weld.Weld.Length));
    }

    /// <summary>
    /// Parte do contorno do lado <paramref name="side"/> (1: s ≥ <paramref name="at"/>; −1: s ≤) da reta s = u·nu + v·nv
    /// (Sutherland–Hodgman com um semiplano).
    /// </summary>
    private static List<(double U, double V)> Clip(IReadOnlyList<(double U, double V)> outline, double nu, double nv, double at, int side)
    {
        double S((double U, double V) q) => side * (q.U * nu + q.V * nv - at);
        var result = new List<(double U, double V)>();
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            var (sa, sb) = (S(a), S(b));
            if (sa >= 0)
            {
                result.Add(a);
            }

            if ((sa >= 0) != (sb >= 0))
            {
                var k = sa / (sa - sb);
                result.Add((a.U + k * (b.U - a.U), a.V + k * (b.V - a.V)));
            }
        }

        return result;
    }

    /// <summary>
    /// Contorno da seção da barra no plano y–z local do perfil em pé (centroide na origem): o I pelas cotas do catálogo e
    /// os outros perfis (cantoneira, U, tubo, formados a frio) pelo contorno do catálogo. Tubo: um laço só, com o furo
    /// ligado ao contorno externo por uma ponte de ida e volta, para as tampas saírem como um polígono. Nulo = sem catálogo.
    /// </summary>
    /// <summary>Contorno da seção do perfil de catálogo pela designação (m, centro de gravidade na origem); nulo fora do catálogo.</summary>
    internal static IReadOnlyList<(double U, double V)>? Outline(string designation) =>
        ProfileCatalogs.WithUser.Select(x => x.TryFind(designation, out var found) ? found : null).FirstOrDefault(x => x is not null) is { } profile
            ? Outline(profile)
            : null;

    internal static IReadOnlyList<(double U, double V)>? Outline(Member m) =>
        m.Section.Profile is { } reference
        && ProfileCatalogs.WithUser.FirstOrDefault(x => x.Name == reference.Catalog) is { } catalog
        && catalog.TryFind(reference.Designation, out var profile)
            ? Outline(profile)
            : null;

    /// <summary>Contorno da seção (m): o I pelas cotas, os outros pelo contorno do catálogo (com um só contorno externo).</summary>
    private static IReadOnlyList<(double U, double V)>? Outline(CatalogProfile profile)
    {
        double? D(string n) => profile.Dimensions.TryGetValue(n, out var mm) ? mm / 1000 : null;
        if (profile.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI
            && D("d") is { } d && D("bf") is { } bf && D("tw") is { } tw && D("tf") is { } tf)
        {
            var (h, b, w, f) = (d / 2, bf / 2, tw / 2, tf);
            return new[]
            {
                (-b, -h), (b, -h), (b, -h + f), (w, -h + f), (w, h - f), (b, h - f),
                (b, h), (-b, h), (-b, h - f), (-w, h - f), (-w, -h + f), (-b, -h + f),
            };
        }

        if (profile.Properties.Contour is not { } contour || contour.Loops.Where(l => !l.IsHole).ToList() is not [var outer])
        {
            return null;
        }

        var points = outer.Points.ToList();
        foreach (var hole in contour.Loops.Where(l => l.IsHole))
        {
            var k = hole.Points.Select((q, i) => (i, Math.Pow(q.X - points[0].X, 2) + Math.Pow(q.Y - points[0].Y, 2))).MinBy(x => x.Item2).i;
            points.Add(points[0]);
            points.AddRange(hole.Points.Skip(k).Concat(hole.Points.Take(k)).Append(hole.Points[k]));
        }

        return points;
    }

    /// <summary>A outra barra do pilar contínuo: chega ao mesmo nó, alinhada com a que apoia e com a mesma seção.</summary>
    internal static int? Continuation(StructuralModel model, GenericConnection c)
    {
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (support is null)
        {
            return null;
        }

        Vector3 Away(Member m) => m.Start.Id == c.Node ? new Vector3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z).Normalized()
            : new Vector3(m.Start.X - m.End.X, m.Start.Y - m.End.Y, m.Start.Z - m.End.Z).Normalized();
        var dir = Away(support);
        return model.Members
            .Where(m => m.Id != support.Id && m.Id != c.SupportedMember && (m.Start.Id == c.Node || m.End.Id == c.Node) && m.Section.Name == support.Section.Name)
            .FirstOrDefault(m => Vector3.Dot(Away(m), dir) < -0.999)?.Id;
    }

    /// <summary>
    /// Os cordões de solda como prismas triangulares (Part = número da solda): cada aresta de uma das duas peças que
    /// encosta numa face da outra (a ponta da viga na chapa de extremidade, a borda da chapa na mesa do pilar) ganha um
    /// filete com a perna da solda na face e ao longo da peça. Duas soldas entre as mesmas peças (mesas e alma, como nos
    /// modelos prontos) repartem as arestas: as da alma (na altura do perfil, no plano dela) vão para a segunda, as outras para a primeira.
    /// </summary>
    public static IReadOnlyList<PartSolid> Welds(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        var parts = Plates(model, c).Concat(Members(model, c)).ToDictionary(p => p.Part);
        var welds = c.Operations.OfType<WeldOperation>().ToList();
        var solids = new List<PartSolid>();
        foreach (var pair in welds.GroupBy(w => (w.Part, Target: w.TargetIsMember ? -w.Target : w.Target)))
        {
            if (!parts.TryGetValue(pair.Key.Part, out var a) || !parts.TryGetValue(pair.Key.Target, out var b))
            {
                continue;
            }

            var ops = pair.ToList();
            // Direção da altura do perfil da barra do par (para repartir mesas e alma): a barra soldada, se for barra
            // (formato 30), senão o alvo.
            var bar = pair.Key.Part < 0 ? pair.Key.Part : pair.Key.Target;
            var member = bar < 0 ? model.Members.First(m => m.Id == -bar) : null;
            var frame = member is null ? ((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N)?)null : MemberFrame(model, c, member);
            var web = member is null ? 0 : Design.ConnectionChecks.Dimension(member, "tw") ?? 0;
            var faces = ops.ToDictionary(o => o.Id, _ => new List<Vector3[]>());
            foreach (var (p, q, leg, along) in Contacts(a, b).Concat(Contacts(b, a)))
            {
                var dir = (q - p).Normalized();
                // Aresta da alma: na altura do perfil e junto ao plano da alma (as bordas das mesas também correm na altura).
                var onWeb = ops.Count > 1 && frame is { } f && Math.Abs(Vector3.Dot(dir, f.V)) > 0.9
                    && Math.Abs(Vector3.Dot((p + q) * 0.5 - f.Origin, f.U)) <= web / 2 + 1e-6;
                var op = onWeb ? ops[1] : ops[0];
                var size = op.Weld.Leg;
                var (p1, p2) = (p + leg * size, p + along * size);
                var (q1, q2) = (q + leg * size, q + along * size);
                faces[op.Id].AddRange(new[]
                {
                    new[] { p, p1, p2 }, new[] { q, q2, q1 },
                    new[] { p, q, q1, p1 }, new[] { p, p2, q2, q }, new[] { p1, q1, q2, p2 },
                });
            }

            solids.AddRange(faces.Where(x => x.Value.Count > 0).Select(x => new PartSolid(x.Key, x.Value)));
        }

        return solids;
    }

    /// <summary>
    /// Arestas de <paramref name="owner"/> deitadas numa face de <paramref name="other"/>, com as direções das pernas do
    /// filete: na face, para longe da peça dona, e pela normal da face, para fora da outra peça.
    /// </summary>
    private static IEnumerable<(Vector3 P, Vector3 Q, Vector3 Leg, Vector3 Along)> Contacts(PartSolid owner, PartSolid other)
    {
        const double tol = 1e-6;
        var (so, sa) = (Orientation(owner), Orientation(other));
        var edges = owner.Faces
            .SelectMany(f => f.Select((p, i) => (P: p, Q: f[(i + 1) % f.Length], Face: f)))
            .GroupBy(e => Key(e.P, e.Q))
            .Select(g => (g.First().P, g.First().Q, Faces: g.Select(x => x.Face).ToList()));
        foreach (var (p, q, sides) in edges)
        {
            if ((q - p).Length < tol)
            {
                continue;
            }

            foreach (var face in other.Faces)
            {
                var n = Normal(face) * sa;
                if (Math.Abs(Vector3.Dot(p - face[0], n)) > tol || Math.Abs(Vector3.Dot(q - face[0], n)) > tol
                    || !Inside(face, n, p) || !Inside(face, n, q))
                {
                    continue;
                }

                // A face lateral da peça dona que sai da aresta: a normal dela, para fora, é a perna na face da outra.
                var side = sides.Select(x => Normal(x) * so).FirstOrDefault(x => Math.Abs(Vector3.Dot(x, n)) < 0.9);
                if (side == Vector3.Zero)
                {
                    break;
                }

                yield return (p, q, side, n);
                break;
            }
        }

        static (long, long, long, long, long, long) Key(Vector3 a, Vector3 b)
        {
            static (long, long, long) R(Vector3 v) => ((long)Math.Round(v.X * 1e6), (long)Math.Round(v.Y * 1e6), (long)Math.Round(v.Z * 1e6));
            var (x, y) = (R(a), R(b));
            return x.CompareTo(y) <= 0 ? (x.Item1, x.Item2, x.Item3, y.Item1, y.Item2, y.Item3) : (y.Item1, y.Item2, y.Item3, x.Item1, x.Item2, x.Item3);
        }
    }

    /// <summary>+1 se as faces do sólido estão com a normal para fora (volume pelo teorema da divergência positivo), −1 se para dentro.</summary>
    private static double Orientation(PartSolid s) =>
        s.Faces.Sum(f => Vector3.Dot(f[0], Newell(f))) >= 0 ? 1 : -1;

    /// <summary>Normal de Newell do contorno, unitária.</summary>
    private static Vector3 Normal(Vector3[] f) => Newell(f).Normalized();

    /// <summary>Vetor de Newell: normal com o dobro da área do contorno.</summary>
    private static Vector3 Newell(Vector3[] f)
    {
        var n = Vector3.Zero;
        for (var i = 0; i < f.Length; i++)
        {
            var (a, b) = (f[i], f[(i + 1) % f.Length]);
            n += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        return n;
    }

    /// <summary>O ponto (no plano da face) cai dentro do contorno ou na borda, pela regra do raio no plano.</summary>
    private static bool Inside(Vector3[] face, Vector3 n, Vector3 p)
    {
        var u = (face[1] - face[0]).Normalized();
        var w = Vector3.Cross(n, u);
        (double X, double Y) P(Vector3 v) => (Vector3.Dot(v - face[0], u), Vector3.Dot(v - face[0], w));
        var pts = face.Select(P).ToArray();
        var (x, y) = P(p);
        var inside = false;
        for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
        {
            var (a, b) = (pts[i], pts[j]);
            // Na borda conta como dentro.
            var (ex, ey) = (b.X - a.X, b.Y - a.Y);
            var len = Math.Sqrt(ex * ex + ey * ey);
            if (len > 0 && Math.Abs(ex * (y - a.Y) - ey * (x - a.X)) / len < 1e-6
                && (x - a.X) * (x - b.X) + (y - a.Y) * (y - b.Y) <= 1e-12)
            {
                return true;
            }

            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Os parafusos (e os chumbadores) de cada grupo como um só sólido por operação (Part = número da operação): fuste em prisma de 12
    /// lados, cabeça e porca sextavadas, na grade do grupo centrada na posição da operação.
    /// </summary>
    public static IReadOnlyList<PartSolid> Bolts(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        var solids = new List<PartSolid>();
        foreach (var op in c.Operations.OfType<BoltOperation>())
        {
            var frame = Frame(model, c.Node, op.At);
            var g = op.Layout;
            var r = g.Diameter / 2;
            // shortcut: fuste de 1,5·d para cada lado do plano, cabeça e porca de 0,65·d; trocar pela pega real quando a
            // espessura das peças atravessadas entrar no cálculo.
            var half = 1.5 * g.Diameter;
            var faces = new List<Vector3[]>();
            for (var i = 0; i < g.Rows; i++)
            {
                for (var j = 0; j < g.Columns; j++)
                {
                    var (u, v) = ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
                    faces.AddRange(Prism(frame, Circle(u, v, r, 12), -half, half));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), half, half + 0.65 * g.Diameter));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), -half - 0.65 * g.Diameter, -half));
                }
            }

            solids.Add(new PartSolid(op.Id, faces));
        }

        // Chumbadores: barra do topo (porca sobre a placa) até a ancoragem no concreto, do lado de −normal.
        foreach (var op in c.Operations.OfType<AnchorOperation>())
        {
            var frame = Frame(model, c.Node, op.At);
            var g = op.Layout;
            var r = g.Diameter / 2;
            var top = c.Operations.OfType<PlateOperation>().Where(p => op.Parts.Contains(p.Id)).Select(p => p.Thickness).DefaultIfEmpty(0).Max();
            var faces = new List<Vector3[]>();
            for (var i = 0; i < g.Rows; i++)
            {
                for (var j = 0; j < g.Columns; j++)
                {
                    var (u, v) = ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
                    faces.AddRange(Prism(frame, Circle(u, v, r, 12), -op.Embedment, top + 1.5 * g.Diameter));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), top, top + 0.8 * g.Diameter));
                }
            }

            solids.Add(new PartSolid(op.Id, faces));
        }

        return solids;
    }

    private static (double, double)[] Circle(double u, double v, double r, int sides) =>
        Enumerable.Range(0, sides).Select(k => (u + r * Math.Cos(2 * Math.PI * k / sides), v + r * Math.Sin(2 * Math.PI * k / sides))).ToArray();

    /// <summary>Prisma do contorno (anti-horário em u, v) entre as alturas <paramref name="h0"/> e <paramref name="h1"/> da normal.</summary>
    private static List<Vector3[]> Prism((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, IReadOnlyList<(double U, double V)> outline, double h0, double h1) =>
        Prism(f, outline, outline.Select(_ => h0).ToArray(), h1);

    /// <summary>Prisma com a face de baixo inclinada: altura de baixo própria em cada vértice (plana se for afim em u, v).</summary>
    private static List<Vector3[]> Prism((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, IReadOnlyList<(double U, double V)> outline, double[] h0, double h1)
    {
        Vector3 At(double a, double b, double h) => f.Origin + f.U * a + f.V * b + f.N * h;
        var bottom = outline.Select((q, i) => At(q.U, q.V, h0[i])).ToArray();
        var top = outline.Select(q => At(q.U, q.V, h1)).ToArray();
        var faces = new List<Vector3[]> { bottom.Reverse().ToArray(), top };
        for (var i = 0; i < outline.Count; i++)
        {
            var j = (i + 1) % outline.Count;
            var (a, b) = (outline[i], outline[j]);
            faces.Add(new[] { At(a.U, a.V, h0[i]), At(b.U, b.V, h0[j]), At(b.U, b.V, h1), At(a.U, a.V, h1) });
        }

        return faces;
    }

    /// <summary>
    /// Altura do eixo da viga em relação ao nó, pela disposição da seção, no encontro só de vigas I no nível (a secundária com o
    /// topo no nível da principal). shortcut: com pilar, diagonal ou terça no nó, a barra segue desenhada pelo eixo dos nós,
    /// porque as peças presas no apoio se posicionam por ele; trocar quando os modelos prontos lerem o nível da viga.
    /// </summary>
    private static double Rise(StructuralModel model, Member member, int nodeId)
    {
        if (BeamNotch.Level(member, nodeId) is var level && Math.Abs(level) < 1e-9)
        {
            return 0;
        }

        return model.Members.Where(m => m.Start.Id == nodeId || m.End.Id == nodeId)
            .All(m => Math.Abs(m.End.Z - m.Start.Z) < 0.0175 * m.Length && ConnectionChecks.Dimension(m, "tf") is not null && ConnectionChecks.Dimension(m, "bf") is not null) ? level : 0;
    }

    /// <summary>
    /// Origem e eixos (u, v, normal) da peça: x local da barra apontando do nó para dentro dela, y e z locais.
    /// </summary>
    internal static (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) Frame(StructuralModel model, int nodeId, PartPlacement at)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == at.Member)
            ?? throw new ArgumentException($"Barra {at.Member} fora do modelo.");
        var r = member.LocalAxes();
        var sign = member.Start.Id == nodeId ? 1.0 : member.End.Id == nodeId ? -1.0
            : throw new ArgumentException($"A barra {member.Id} não chega ao nó {nodeId}.");
        var x = new Vector3(r[0, 0], r[0, 1], r[0, 2]) * sign;
        var y = new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var z = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var node = model.Nodes.First(n => n.Id == nodeId);
        var origin = new Vector3(node.X, node.Y, node.Z + Rise(model, member, nodeId)) + x * at.X + y * at.Y + z * at.Z;
        var (u, v, normal) = at.Plane switch
        {
            PartPlane.XY => (x, y, z),
            PartPlane.XZ => (x, z, y * -1),
            _ => (y, z, x),
        };
        var (cos, sin) = (Math.Cos(at.Rotation), Math.Sin(at.Rotation));
        var (ru, rv) = (u * cos + v * sin, v * cos - u * sin);
        // Formato 31: o plano gira em torno de u (já girado no plano), v e a normal juntos.
        var (ct, st) = (Math.Cos(at.Tilt), Math.Sin(at.Tilt));
        return (origin, ru, rv * ct + normal * st, normal * ct - rv * st);
    }
}
