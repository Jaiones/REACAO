using Vector3 = Reacao.Core.Model.Vector3;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Barra de alma (diagonal ou montante U) encaixada no banzo U: cordão por aba e perna do filete.</summary>
/// <param name="Brace">A barra de alma.</param>
/// <param name="WeldLength">Comprimento de cada um dos dois cordões, ao longo da borda da aba do banzo.</param>
/// <param name="Leg">Perna do filete.</param>
public sealed record ChannelWeb(int Brace, double WeldLength, double Leg);

public static partial class BracingTemplates
{
    private const string ChannelWeldName = "nas abas do banzo";

    /// <summary>
    /// Nó soldado de treliça leve de perfil U formado a frio: o banzo U deitado (alma na horizontal, abas para dentro da
    /// treliça) recebe as diagonais e montantes U encaixados entre as abas (largura de fora da barra ≤ vão livre entre as
    /// abas), com as abas deles por dentro das abas do banzo e um filete ao longo da borda de cada aba do banzo.
    /// </summary>
    /// <param name="through">A outra ponta do banzo, quando ele segue pelo nó (fica na ligação, sem verificação própria).</param>
    /// <param name="weights">Força de cada barra de alma (kN, pelo número), que divide a borda das abas entre as que se sobrepõem.</param>
    public static GenericConnection ChannelJoint(StructuralModel model, int id, int node, int chord, IReadOnlyList<ChannelWeb> webs, int? through = null,
        IReadOnlyDictionary<int, double>? weights = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(webs);
        if (webs.Count == 0)
        {
            throw new ArgumentException("Nó de treliça de U sem barra de alma.");
        }

        var ops = webs.Select((w, i) => (ConnectionOperation)new WeldOperation(i + 1, -w.Brace, chord, true, new FilletWeld(w.Leg, 2 * w.WeldLength, BracingDesign.Fw))
            { Name = $"Solda da barra {w.Brace} {ChannelWeldName}" }).ToList();
        if (model.Members.FirstOrDefault(m => m.Id == chord) is { } cm
            && ChannelLayout(model, cm, node, [.. webs.Select(w => model.Members.FirstOrDefault(m => m.Id == w.Brace)).OfType<Member>()], weights) is { } layout)
        {
            foreach (var (brace, _, planes) in layout)
            {
                foreach (var (plane, k) in planes.Select((p, k) => (p, k)))
                {
                    ops.Add(new ReferencePlaneOperation(ops.Count + 1, plane) { Name = $"Face do corte da barra {brace.Id}" });
                    // O primeiro plano é a face da alma do banzo; os outros, meias-esquadrias com a vizinha.
                    ops.Add(new CutOperation(ops.Count + 1, brace.Id, k == 0 ? 0 : ChannelGap / 2) { Part = ops.Count, Name = $"Corte da barra {brace.Id}" });
                }
            }
        }

        return new GenericConnection(id, node, chord, webs[0].Brace, SupportFace.ColumnFlange, ops,
            [.. webs.Skip(1).Select(w => w.Brace), .. through is { } t ? new[] { t } : []]) { Template = nameof(ChannelJoint) };
    }

    /// <summary>O nó montado por <see cref="ChannelJoint"/>: banzo e barras de alma com os cordões; nulo se não for um.</summary>
    public static (Member Chord, IReadOnlyList<(Member Brace, ChannelWeb Web)> Webs)? ReadChannelJoint(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(ChannelJoint) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } chord)
        {
            return null;
        }

        var webs = c.Operations.OfType<WeldOperation>().Where(w => w.Enabled && w.Part < 0 && w.Target == chord.Id)
            .Select(w => (Brace: model.Members.FirstOrDefault(m => m.Id == -w.Part), Web: new ChannelWeb(-w.Part, Math.Round(w.Weld.Length / 2, 6), w.Weld.Leg)))
            .Where(x => x.Brace is not null).Select(x => (x.Brace!, x.Web)).ToList();
        return webs.Count == 0 ? null : (chord, webs);
    }

    /// <summary>
    /// Cordões das barras encaixadas no banzo: cada barra cobre, na borda da aba do banzo (a b_f − x̄ do eixo dele), o trecho
    /// b_f/sen θ em volta do ponto em que o eixo dela fura essa borda; onde duas se sobrepõem, a sobreposição sai metade de
    /// cada uma (a solda entre as duas barras fica de fora, a favor da segurança).
    /// </summary>
    internal static IReadOnlyList<(Member Brace, double Length)> ChannelFootprints(StructuralModel model, Member chord, int node, IReadOnlyList<Member> webs,
        IReadOnlyDictionary<int, double>? weights = null)
    {
        if (ChannelLayout(model, chord, node, webs, weights) is { } layout)
        {
            return [.. layout.Select(l => (l.Brace, l.Length))];
        }

        var cs = BracingDesign.Section(chord)!;
        var axis = Direction(chord, node);
        var reach = cs.Depth - cs.Eccentricity;
        var spans = webs.Select(w =>
        {
            var d = Direction(w, node);
            var a = Vector3.Dot(d, axis);
            var sin = Math.Sqrt(Math.Max(1e-12, 1 - a * a));
            var half = BracingDesign.Section(w)!.Depth / (2 * sin);
            var mid = reach * a / sin;
            return (w, Lo: mid - half, Hi: mid + half);
        }).ToList();
        return spans.Select(s => (s.w, Math.Round(spans.Where(o => o.w != s.w).Aggregate(s.Hi - s.Lo,
            (len, o) => len - Math.Max(0, Math.Min(s.Hi, o.Hi) - Math.Max(s.Lo, o.Lo)) / 2), 4))).ToList();
    }

    /// <summary>
    /// O nó como é montado, pelo retângulo envolvente das seções (achado da conferência pelo sólido, 26/12: com as pontas
    /// no nó, as barras furavam a alma do banzo e a vizinha). Cada barra de alma vai até a face de dentro da alma do banzo,
    /// antes da dobra; duas barras que se sobrepõem são cortadas em meia-esquadria, pelo plano que divide ao meio o ângulo
    /// entre as faces que se encaram (folga <see cref="ChannelGap"/>), e a sobreposição na borda da aba sai metade de cada.
    /// O cordão de cada barra é o trecho da borda da aba do banzo que ela cobre depois dos cortes. Nulo sem o retângulo (cai
    /// na conta de <see cref="ChannelFootprints"/> pelo eixo).
    /// </summary>
    /// <param name="weights">Força de cada barra (kN, pelo número), para dividir a borda entre as que se sobrepõem; nula = ao meio.</param>
    internal static IReadOnlyList<(Member Brace, double Length, IReadOnlyList<PartPlacement> Planes)>? ChannelLayout(
        StructuralModel model, Member chord, int node, IReadOnlyList<Member> webs, IReadOnlyDictionary<int, double>? weights = null)
    {
        if (Span(chord) is not { } c || Math.Abs(c.Lo + c.Hi) < 1e-4 || BracingDesign.Section(chord) is not { } cs || webs.Any(w => Span(w) is null))
        {
            return null;
        }

        var sigma = Math.Sign(c.Lo + c.Hi);
        var (x, y) = (Direction(chord, node), WebNormal(chord) * sigma);
        // Borda das abas (lado aberto) e face de dentro da alma, medidas a partir do eixo do banzo ao longo de y.
        var tip = y * Math.Max(Math.Abs(c.Lo), Math.Abs(c.Hi));
        var back = sigma > 0 ? c.Lo : c.Hi;
        // A barra para antes da dobra de dentro do banzo (raio interno ri do catálogo), sem entrar nela.
        var inner = Face(chord, back + sigma * (cs.Thickness + (InnerRadius(chord) ?? cs.Thickness)));
        var feet = new Dictionary<Member, (double Lo, double Hi)>();
        var planes = webs.ToDictionary(w => w, _ => new List<PartPlacement> { inner });
        foreach (var w in webs)
        {
            var (s, d, n) = (Span(w)!.Value, Direction(w, node), WebNormal(w));
            // Onde a fibra e da barra fura a borda das abas (x no eixo do banzo).
            double At(double e) => Vector3.Dot(d * (Vector3.Dot(tip - n * e, y) / Vector3.Dot(d, y)) + n * e, x);
            feet[w] = (Math.Min(At(s.Lo), At(s.Hi)), Math.Max(At(s.Lo), At(s.Hi)));
        }

        for (var i = 0; i < webs.Count; i++)
        {
            for (var j = i + 1; j < webs.Count; j++)
            {
                var (a, b) = (webs[i], webs[j]);
                var (na, nb) = (WebNormal(a), WebNormal(b));
                // Faces que se encaram: f > 0 do lado da outra barra.
                var (sa, sb) = (Vector3.Dot(Direction(b, node), na) >= 0 ? 1 : -1, Vector3.Dot(Direction(a, node), nb) >= 0 ? 1 : -1);
                var (ea, eb) = (sa > 0 ? Span(a)!.Value.Hi : Span(a)!.Value.Lo, sb > 0 ? Span(b)!.Value.Hi : Span(b)!.Value.Lo);
                // Plano pela interseção das faces, λ·f_a = (1 − λ)·f_b: b fica do lado g > 0, a do lado g < 0. λ = 1/2 é a
                // meia-esquadria; com as forças, λ dá a cada barra um trecho da borda na proporção da força dela.
                var (u, v) = (na * sa, nb * sb);
                ((double Lo, double Hi) A, (double Lo, double Hi) B, Vector3 G, double Offset)? Split(double lambda)
                {
                    var g = u * lambda - v * (1 - lambda);
                    var len = g.Length;
                    if (len < 1e-9)
                    {
                        return null;
                    }

                    g = g * (1 / len);
                    var offset = (lambda * sa * ea - (1 - lambda) * sb * eb) / len;
                    // Na borda das abas: g·p − offset = k·x + m0.
                    var (k, m0) = (Vector3.Dot(g, x), Vector3.Dot(g, tip) - offset);
                    var (fa, fb) = (feet[a], feet[b]);
                    if (Math.Abs(k) < 1e-9)
                    {
                        return (fa, fb, g, offset);
                    }

                    var split = -m0 / k;
                    var half = ChannelGap / 2 / Math.Abs(k);
                    return (k > 0 ? (fa.Lo, Math.Min(fa.Hi, split - half)) : (Math.Max(fa.Lo, split + half), fa.Hi),
                        k > 0 ? (Math.Max(fb.Lo, split + half), fb.Hi) : (fb.Lo, Math.Min(fb.Hi, split - half)), g, offset);
                }

                static double L((double Lo, double Hi) f) => Math.Max(0, f.Hi - f.Lo);
                var (wa, wb) = (weights?.GetValueOrDefault(a.Id) ?? 0, weights?.GetValueOrDefault(b.Id) ?? 0);
                var lam = 0.5;
                if (wa + wb > 1e-9)
                {
                    // N_a·L_b − N_b·L_a cai com λ (a fica com mais borda): bisseção.
                    double H(double l) => Split(l) is { } r ? wa * L(r.B) - wb * L(r.A) : 0;
                    var (lo, hi) = (0.0, 1.0);
                    lam = H(lo) <= 0 ? lo : H(hi) >= 0 ? hi : double.NaN;
                    for (var it = 0; double.IsNaN(lam) && it < 50; it++)
                    {
                        var mid = (lo + hi) / 2;
                        (lo, hi) = H(mid) > 0 ? (mid, hi) : (lo, mid);
                        lam = hi - lo < 1e-6 ? mid : double.NaN;
                    }

                    lam = double.IsNaN(lam) ? (lo + hi) / 2 : lam;
                }

                if (Split(lam) is not { } cut)
                {
                    continue;
                }

                // Plano quase paralelo a uma das barras (até ~3°): ela não se corta, então o plano vira a face dela (λ = 1 para a,
                // 0 para b), sem a lasca dela atravessar o plano da outra (galpão IBLab com a cortante na flecha, nós 114 e 194).
                if (Math.Abs(Vector3.Dot(cut.G, Direction(a, node))) <= 0.05 && lam < 1 && Split(1) is { } faceA)
                {
                    (lam, cut) = (1, faceA);
                }
                else if (Math.Abs(Vector3.Dot(cut.G, Direction(b, node))) <= 0.05 && lam > 0 && Split(0) is { } faceB)
                {
                    (lam, cut) = (0, faceB);
                }

                // Com λ em 0 ou 1 o plano é a face de uma delas, paralela a ela: essa fica inteira.
                foreach (var w in new[] { a, b }.Where(w => Math.Abs(Vector3.Dot(cut.G, Direction(w, node))) > 0.05))
                {
                    planes[w].Add(Plane(w, node, cut.G, cut.Offset));
                }
                (feet[a], feet[b]) = (cut.A, cut.B);
            }
        }

        return [.. webs.Select(w => (w, Math.Round(Math.Max(0, feet[w].Hi - feet[w].Lo), 4), (IReadOnlyList<PartPlacement>)planes[w]))];
    }

    /// <summary>
    /// Plano de normal <paramref name="g"/> (no plano da treliça) a <paramref name="offset"/> do nó, nos eixos da barra
    /// <paramref name="m"/>: o plano que contém o eixo de fora do plano, girado em torno dele pela inclinação (Tilt).
    /// </summary>
    private static PartPlacement Plane(Member m, int node, Vector3 g, double offset)
    {
        var (ax, n) = (Direction(m, node), WebNormal(m));
        var (gx, gn) = (Vector3.Dot(g, ax), Vector3.Dot(g, n));
        // Frame: XY girado de 90° e inclinado de β tem normal z·cos β + x·sen β; XZ, −y·cos β + x·sen β.
        return m.Section.AxisOnLocalY == SectionAxis.Y
            ? new PartPlacement(m.Id, offset * gx, 0, offset * gn, PartPlane.XY, Math.PI / 2) { Tilt = Math.Atan2(gx, gn) }
            : new PartPlacement(m.Id, offset * gx, offset * gn, 0, PartPlane.XZ, Math.PI / 2) { Tilt = Math.Atan2(gx, -gn) };
    }

    /// <summary>
    /// Perna do filete na borda da aba do banzo (m), em milímetro inteiro: a espessura da parte mais fina arredondada para
    /// cima. Com a barra acima de 2,5 mm, a garganta passa a limitar o filete (NBR 14762:2010, 10.2.3-c), e a perna vai até
    /// a espessura da aba do banzo, que é a borda soldada (perna máxima na borda, NBR 8800:2024, 6.2.6.2): galpão IBLab, nó junto ao apoio com montante e diagonal de 3,00 mm.
    /// </summary>
    internal static double ChannelLeg(double chord, double web)
    {
        var thin = Math.Ceiling(Math.Min(chord, web) * 1000 - 1e-9);
        return (web > 0.0025 ? Math.Max(thin, Math.Floor(chord * 1000 + 1e-9)) : thin) / 1000;
    }

    /// <summary>
    /// Excentricidade do cordão da barra de alma no nó gravado (m) e o módulo elástico dela à flexão no plano da treliça (m³):
    /// o trecho da borda das abas do banzo que a faixa da barra cobre, recortado pelos planos de corte gravados, e a distância
    /// do meio dele ao eixo da barra (conferência da Testes, 26/12: 26 mm na diagonal do nó junto ao apoio do galpão IBLab).
    /// Nulo sem o retângulo envolvente.
    /// </summary>
    public static (double Eccentricity, double Modulus)? ChannelEccentricity(StructuralModel model, GenericConnection c, Member web)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(web);
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } chord || Span(chord) is not { } cs
            || Math.Abs(cs.Lo + cs.Hi) < 1e-4 || Span(web) is not { } s)
        {
            return null;
        }

        var node = model.Nodes.First(n => n.Id == c.Node);
        var origin = new Vector3(node.X, node.Y, node.Z);
        var (x, y) = (Direction(chord, c.Node), WebNormal(chord) * Math.Sign(cs.Lo + cs.Hi));
        var tip = y * Math.Max(Math.Abs(cs.Lo), Math.Abs(cs.Hi));
        var (d, n) = (Direction(web, c.Node), WebNormal(web));
        double At(double e) => Vector3.Dot(d * (Vector3.Dot(tip - n * e, y) / Vector3.Dot(d, y)) + n * e, x);
        var (lo, hi) = (Math.Min(At(s.Lo), At(s.Hi)), Math.Max(At(s.Lo), At(s.Hi)));
        foreach (var cut in c.Operations.OfType<CutOperation>().Where(o => o.Member == web.Id && o.Part is { } p && p > 0))
        {
            if (c.Operations.OfType<ReferencePlaneOperation>().FirstOrDefault(p => p.Id == cut.Part) is not { } plane)
            {
                continue;
            }

            var f = ConnectionGeometry.Frame(model, c.Node, plane.At);
            var normal = Vector3.Dot(f.N, d) < 0 ? f.N * -1 : f.N;
            // Fica onde (p − O)·N ≥ folga, com p na borda das abas.
            var (k, m0) = (Vector3.Dot(normal, x), Vector3.Dot(origin + tip - f.Origin, normal) - cut.Distance);
            if (Math.Abs(k) < 1e-9)
            {
                continue;
            }

            (lo, hi) = k > 0 ? (Math.Max(lo, -m0 / k), hi) : (lo, Math.Min(hi, -m0 / k));
        }

        if (hi <= lo)
        {
            return null;
        }

        var mid = tip + x * ((lo + hi) / 2);
        var e = (mid - d * Vector3.Dot(mid, d)).Length;
        var inertia = Math.Min(web.Section.InertiaY, web.Section.InertiaZ);
        return (e, inertia / Math.Max(Math.Abs(s.Lo), Math.Abs(s.Hi)));
    }

    /// <summary>Raio interno de dobra do perfil formado a frio (m), do catálogo; nulo sem ele.</summary>
    private static double? InnerRadius(Member m) => m.Section.Profile is { } r
        && ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == r.Catalog) is { } catalog && catalog.TryFind(r.Designation, out var p)
        && p.Dimensions.TryGetValue("ri", out var mm) ? mm / 1000 : null;

    /// <summary>Folga entre a ponta cortada de uma barra de alma e a face da vizinha, no nó de U (m).</summary>
    private const double ChannelGap = 0.001;

    /// <summary>Faixa da seção ao longo de <see cref="WebNormal"/> (do dorso da alma à ponta das abas), pelo retângulo envolvente.</summary>
    private static (double Lo, double Hi)? Span(Member m) => m.Section.Bounds is not { } b ? null
        : m.Section.AxisOnLocalY == SectionAxis.Y ? (b.ZMin, b.ZMax) : (b.YMin, b.YMax);

    /// <summary>Plano paralelo à alma da barra, a <paramref name="e"/> do eixo dela ao longo de <see cref="WebNormal"/>.</summary>
    private static PartPlacement Face(Member m, double e) => m.Section.AxisOnLocalY == SectionAxis.Y
        ? new PartPlacement(m.Id, 0, 0, e, PartPlane.XY)
        : new PartPlacement(m.Id, 0, e, 0, PartPlane.XZ);

    /// <summary>
    /// A barra chega ao banzo U pelo lado da alma: encaixada, ela a atravessaria, e não haveria aba onde soldar (banzo de cima
    /// com as abas para cima; conferência pelo sólido, 26/12). O lado aberto vem do retângulo envolvente; sem ele, falso.
    /// </summary>
    public static bool ThroughWeb(Member chord, Member web, int node)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(web);
        if (chord.Section.Bounds is not { } b)
        {
            return false;
        }

        var sum = chord.Section.AxisOnLocalY == SectionAxis.Y ? b.ZMax + b.ZMin : b.YMax + b.YMin;
        return Math.Abs(sum) > 1e-4 && Math.Sign(sum) * Vector3.Dot(Direction(web, node), WebNormal(chord)) < 0.1;
    }

    /// <summary>Barra U formado a frio que cabe entre as abas do banzo U e está no plano da treliça dele.</summary>
    internal static bool Nests(Member chord, Member web, int node)
    {
        if (BracingDesign.Section(chord) is not { Shape: BraceShape.Channel, ThinWall: true } cs
            || BracingDesign.Section(web) is not { Shape: BraceShape.Channel, ThinWall: true } ws)
        {
            return false;
        }

        var side = FlangeNormal(chord);
        if (ThroughWeb(chord, web, node))
        {
            return false;
        }

        return ws.Width <= cs.Width - 2 * cs.Thickness + 1e-4
            && Math.Abs(Vector3.Dot(Direction(web, node), side)) < 0.1
            && Math.Abs(Vector3.Dot(WebNormal(web), side)) < 0.1
            && Math.Abs(Vector3.Dot(Direction(web, node), Direction(chord, node))) < Math.Cos(15 * Math.PI / 180);
    }

    /// <summary>
    /// Treliça leve de U (banzo U deitado com diagonais e montantes U encaixados): um <see cref="ChannelJoint"/> por nó, com o
    /// banzo que segue pelo nó (ou, sem pilar, o mais deitado que termina nele) e as barras U que cabem nele.
    /// </summary>
    private static void ChannelTruss(StructuralModel model, Func<Member, (string Combination, double Tension, double Compression)>? level, int node, List<Member> here, HashSet<(int, int)> existing,
        List<SteelConnection> created, Dictionary<int, string> keys, ref int next)
    {
        var channels = here.Where(m => m.Design?.Role is not (MemberRole.Purlin or MemberRole.Column)
            && BracingDesign.Section(m) is { Shape: BraceShape.Channel, ColdFormed: true }).ToList();
        if (channels.Count < 2)
        {
            return;
        }

        // Banzos: pares em linha da mesma seção; o resto, barras de alma que cabem num deles.
        var pairs = channels.SelectMany(a => channels.Where(b => b.Id > a.Id && a.Section.Name == b.Section.Name
            && Vector3.Dot(Direction(a, node), Direction(b, node)) < -Math.Cos(Kink)).Select(b => (A: a, B: (Member?)b))).ToList();
        // Banzo no eixo de um pilar I não passa por dentro dele: termina dos dois lados (ChannelEnd), e as barras de alma vão ao pilar.
        if (here.Any(m => m.Design?.Role == MemberRole.Column && ConnectionChecks.Dimension(m, "tf") is not null && Math.Abs(Direction(m, node).Z) > 0.99))
        {
            pairs.Clear();
        }

        if (pairs.Count == 0 && !here.Any(m => m.Design?.Role == MemberRole.Column))
        {
            var end = channels.Where(m => m.Design?.Role != MemberRole.Brace).OrderBy(m => Math.Abs(Direction(m, node).Z)).FirstOrDefault();
            if (end is not null)
            {
                pairs.Add((end, null));
            }
        }

        foreach (var (a, b) in pairs.ToList())
        {
            var webs = channels.Where(m => m != a && m != b && !existing.Contains((node, m.Id)) && !pairs.Any(p => p.A == m || p.B == m) && Nests(a, m, node)).ToList();
            if (webs.Count == 0)
            {
                continue;
            }

            var weights = level is null ? null : webs.ToDictionary(w => w.Id, w => level(w) is var g ? Math.Max(g.Tension, g.Compression) : 0);
            var feet = ChannelFootprints(model, a, node, webs, weights);
            var cs = BracingDesign.Section(a)!;
            var list = feet.Select(f => new ChannelWeb(f.Brace.Id, f.Length, ChannelLeg(cs.Thickness, BracingDesign.Section(f.Brace)!.Thickness))).ToList();
            int? through = b is not null && !existing.Contains((node, b.Id)) ? b.Id : null;
            created.Add(ChannelJoint(model, next, node, a.Id, list, through, weights));
            keys[next++] = $"no-u|{a.Section.Name}|{through is not null}|{string.Join("|", webs.Zip(list).Select(z => $"{z.First.Section.Name}|{z.Second.WeldLength}"))}";
            existing.Add((node, a.Id));
            if (b is not null)
            {
                existing.Add((node, b.Id));
            }

            foreach (var w in webs)
            {
                existing.Add((node, w.Id));
            }
        }
    }
}

public static partial class BracingTemplates
{
    /// <summary>
    /// Ponta do banzo U deitado da treliça leve no pilar I: soldada em todo o contorno (alma e abas) na mesa ou na alma do
    /// pilar, sem chapa. Com <paramref name="extend"/> &gt; 0 (topo do pilar no eixo do banzo), o pilar passa do nó essa
    /// distância, para o banzo assentar inteiro nele.
    /// </summary>
    public static GenericConnection ChannelEnd(StructuralModel model, int id, int node, int column, int chord, double leg, double extend = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        var c = model.Members.First(m => m.Id == chord);
        var col = model.Members.First(m => m.Id == column);
        var cs = BracingDesign.Section(c) ?? throw new ArgumentException($"O banzo {chord} não é U.");
        var ops = new List<ConnectionOperation>
        {
            // Diagonal inclinada tem contorno real maior que b_w + 2·b_f: contar o reto fica a favor da segurança.
            new WeldOperation(1, -chord, column, true, new FilletWeld(leg, cs.Width + 2 * cs.Depth, BracingDesign.Fw)) { Name = "Solda da ponta do U no pilar (contorno)" },
        };
        if (extend > 0)
        {
            ops.Add(new ExtendOperation(2, column, extend) { Name = "Prolongamento do pilar" });
        }

        var face = Math.Abs(Vector3.Dot(Direction(c, node), WebNormal(col))) > 0.7 ? SupportFace.ColumnWeb : SupportFace.ColumnFlange;
        // O U é cortado pelo plano da face do pilar voltada para ele (formato 32): em esquadro no banzo, em viés na diagonal.
        if (ConnectionChecks.Dimension(col, "d") is { } d && ConnectionChecks.Dimension(col, "tw") is { } tw)
        {
            var axes = col.LocalAxes();
            var away = Direction(c, node);
            double Along(int k) => away.X * axes[k, 0] + away.Y * axes[k, 1] + away.Z * axes[k, 2];
            var plane = face == SupportFace.ColumnWeb
                ? new PartPlacement(column, 0, Math.Sign(Along(1)) * tw / 2, 0, PartPlane.XZ)
                : new PartPlacement(column, 0, 0, Math.Sign(Along(2)) * d / 2, PartPlane.XY);
            var at = ops.Count + 1;
            ops.Add(new ReferencePlaneOperation(at, plane) { Name = "Face do pilar" });
            ops.Add(new CutOperation(at + 1, chord, 0) { Part = at, Name = "Corte do U na face do pilar" });
        }

        return new GenericConnection(id, node, column, chord, face, ops) { Template = nameof(ChannelEnd) };
    }

    /// <summary>A ligação montada por <see cref="ChannelEnd"/>: pilar, banzo, perna e comprimento do contorno; nula se não for uma.</summary>
    public static (Member Column, Member Chord, double Leg, double Contour)? ReadChannelEnd(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Template != nameof(ChannelEnd) || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } column
            || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } chord
            || c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.Part == -chord.Id) is not { } weld)
        {
            return null;
        }

        return (column, chord, weld.Weld.Leg, weld.Weld.Length);
    }

    /// <summary>Banzos U deitados (não diagonais, quase horizontais) que terminam no nó de um pilar I: <see cref="ChannelEnd"/>.</summary>
    private static void ChannelEnds(StructuralModel model, int node, List<Member> here, HashSet<(int, int)> existing,
        List<SteelConnection> created, Dictionary<int, string> keys, ref int next)
    {
        var column = here.Where(m => m.Design?.Role == MemberRole.Column && ConnectionChecks.Dimension(m, "tf") is not null
            && Math.Abs(Direction(m, node).Z) > 0.99).OrderBy(m => Direction(m, node).Z).FirstOrDefault();
        if (column is null)
        {
            return;
        }

        var top = here.All(m => m.Design?.Role != MemberRole.Column || Direction(m, node).Z < 0);
        // A corrente (SagRod) só fura o banzo, não liga a ponta dele: o banzo que ela usa como apoio ainda precisa da ponta no pilar.
        var held = model.Connections.Concat(created).Where(c => c.Node == node && c is not GenericConnection { Template: nameof(PurlinTemplates.SagRod) })
            .SelectMany(c => new[] { c.SupportingMember, c.SupportedMember }.Concat((c as GenericConnection)?.OtherMembers ?? [])).ToHashSet();
        var first = true;
        // Diagonal U da mesma treliça que chega ao pilar também vai soldada pelo contorno: a cartela dela, com o nó do banzo a meio metro, cruza o banzo.
        var truss = here.Any(m => m.Design?.Role is not (MemberRole.Brace or MemberRole.Column or MemberRole.Purlin)
            && BracingDesign.Section(m) is { Shape: BraceShape.Channel, ThinWall: true });
        foreach (var c in here.Where(m => m.Design?.Role is not (MemberRole.Column or MemberRole.Purlin) && !held.Contains(m.Id)
            && BracingDesign.Section(m) is { Shape: BraceShape.Channel, ThinWall: true }
            && (m.Design?.Role == MemberRole.Brace ? truss && Math.Abs(Direction(m, node).Z) < Math.Cos(15 * Math.PI / 180) : Math.Abs(Direction(m, node).Z) < Math.Sin(25 * Math.PI / 180))).ToList())
        {
            var cs = BracingDesign.Section(c)!;
            var leg = Math.Ceiling(cs.Thickness * 1000 - 1e-9) / 1000;
            var brace = c.Design?.Role == MemberRole.Brace;
            var extend = top && first && !brace ? Math.Ceiling(cs.Depth / 0.010 - 1e-9) * 0.010 : 0;
            created.Add(ChannelEnd(model, next, node, column.Id, c.Id, leg, extend));
            keys[next++] = $"ponta-u|{column.Section.Name}|{c.Section.Name}|{extend}";
            existing.Add((node, c.Id));
            first &= brace;
        }
    }
}
