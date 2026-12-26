using Vector3 = Reacao.Core.Model.Vector3;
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
    public static GenericConnection ChannelJoint(StructuralModel model, int id, int node, int chord, IReadOnlyList<ChannelWeb> webs, int? through = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(webs);
        if (webs.Count == 0)
        {
            throw new ArgumentException("Nó de treliça de U sem barra de alma.");
        }

        var ops = webs.Select((w, i) => (ConnectionOperation)new WeldOperation(i + 1, -w.Brace, chord, true, new FilletWeld(w.Leg, 2 * w.WeldLength, BracingDesign.Fw))
            { Name = $"Solda da barra {w.Brace} {ChannelWeldName}" }).ToList();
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
    internal static IReadOnlyList<(Member Brace, double Length)> ChannelFootprints(StructuralModel model, Member chord, int node, IReadOnlyList<Member> webs)
    {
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
    private static void ChannelTruss(StructuralModel model, IDesignForces? forces, int node, List<Member> here, HashSet<(int, int)> existing,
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

            var feet = ChannelFootprints(model, a, node, webs);
            var cs = BracingDesign.Section(a)!;
            var list = feet.Select(f => new ChannelWeb(f.Brace.Id, f.Length,
                Math.Ceiling(Math.Min(cs.Thickness, BracingDesign.Section(f.Brace)!.Thickness) * 1000 - 1e-9) / 1000)).ToList();
            int? through = b is not null && !existing.Contains((node, b.Id)) ? b.Id : null;
            created.Add(ChannelJoint(model, next, node, a.Id, list, through));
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
