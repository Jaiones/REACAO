using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>
    /// Galpão com tesouras treliçadas no lugar das vigas de alma cheia: aplica <paramref name="shed"/> (o <see cref="Shed"/>
    /// de <paramref name="naves"/> naves de vão <paramref name="span"/>, de duas águas ou de uma, com ou sem pilaretes de oitão)
    /// e, em cada pórtico, troca as vigas pelo banzo superior (seção <paramref name="chord"/>, de pórtico, já dividido nas
    /// terças), põe o banzo inferior a <paramref name="depth"/> abaixo do beiral (reto na duas águas, paralelo ao de cima na uma
    /// água, para os montantes do lado alto não ficarem longos demais; os pilares se dividem nele: com os dois nós no pilar, a
    /// tesoura e os pilares fazem o pórtico) e montantes e diagonais rotulados (<paramref name="web"/>) em cada terça, no desenho
    /// <paramref name="pattern"/>, uma tesoura por nave. O oitão com pilaretes fica com a viga, sem tesoura: o topo do pilarete corre na
    /// vertical (só leva o vento), e a viga vence a nave inteira. O banzo inferior, que comprime na sucção do vento, fica travado fora do plano por escoras ao
    /// longo de Y em nós alternados (em todos, se o banzo passaria da esbeltez 200 entre elas), presas nos módulos das pontas por diagonais verticais (do nó de baixo da tesoura da ponta ao
    /// de cima do pórtico vizinho; com o módulo longo, dos dois nós de cima ao meio da escora), na seção do banzo, ou na da alma, ou num tubo do catálogo, a primeira que não passa da esbeltez 200 (<see cref="Strut"/>).
    /// Medidas em m.
    /// </summary>
    public static EditCommand TrussRafters(EditCommand shed, Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double depth,
        TrussPattern pattern, Section chord, Section web, Material material, int naves = 1, Section? gableRafter = null)
    {
        if (!double.IsFinite(depth) || depth <= DrawEdits.MergeTolerance || depth >= eave - origin.Z)
            throw new ArgumentException("A altura da tesoura no apoio precisa ser positiva e menor que o pé-direito.");
        const double tol = DrawEdits.MergeTolerance;
        var frames = new List<double> { origin.Y };
        foreach (var b in bays)
            frames.Add(frames[^1] + b);
        return shed with
        {
            NameKey = "edit.generateRoofTruss",
            Apply = d =>
            {
                d = shed.Apply(d);
                // Linhas de pilares: as pontas e as filas do meio entre naves. Cada nave tem a sua tesoura.
                var lines = Enumerable.Range(0, naves + 1).Select(k => origin.X + span * k).ToList();
                bool AtColumn(Node p) => lines.Any(x => Math.Abs(p.X - x) < tol);
                bool InFrame(Member m, double y) => Math.Abs(m.Start.Y - y) < tol && Math.Abs(m.End.Y - y) < tol;
                // Pórticos com pilaretes (oitão): viga de alma cheia, sem tesoura.
                var trussed = frames.Where(y => !d.Members.Values.Any(m => InFrame(m, y) && m.Design?.Role == MemberRole.Column
                    && Math.Abs(m.Start.X - m.End.X) < tol && !AtColumn(m.Start))).ToList();
                if (trussed.Count == 0)
                    throw new ArgumentException("Com pilaretes nos dois oitões, a tesoura treliçada precisa de pelo menos dois módulos.");
                static long Key(double x) => (long)Math.Round(x * 1e4);
                var bottomZ = new Dictionary<long, double>();
                var splits = new List<Vec3>();
                foreach (var y in frames)
                {
                    var rafters = d.Members.Values.Where(m => InFrame(m, y) && m.Design?.Role == MemberRole.Beam
                        && m.Start.Z >= eave - tol && m.End.Z >= eave - tol).ToList();
                    if (rafters.Count == 0)
                        throw new ArgumentException("Pórtico sem vigas para virar tesoura.");
                    // A viga do oitão de pilaretes leva o vento do oitão fora do plano até o contravento: com o tubo do banzo, as terças
                    // do módulo da ponta recebiam mais (101 %); fica com gableRafter (a seção dos pilaretes, na tela).
                    var section = trussed.Contains(y) ? chord : gableRafter ?? chord;
                    foreach (var r in rafters)
                        d = d with { Members = d.Members.SetItem(r.Id, r.With(section: section, material: material)) };
                    if (!trussed.Contains(y))
                        continue;
                    for (var k = 0; k < naves; k++)
                    {
                        var top = rafters.SelectMany(m => new[] { m.Start, m.End }).DistinctBy(n => n.Id)
                            .Where(n => n.X >= lines[k] - tol && n.X <= lines[k + 1] + tol).OrderBy(n => n.X).ToList();
                        if (top.Count < 3 || Math.Abs(top[0].X - lines[k]) > tol || Math.Abs(top[^1].X - lines[k + 1]) > tol)
                            throw new ArgumentException("A tesoura treliçada precisa das vigas da nave inteira, de pilar a pilar.");
                        // Uma água: as pontas em alturas diferentes.
                        var mono = Math.Abs(top[0].Z - top[^1].Z) > tol;
                        Vec3 Top(int i) => new(top[i].X, y, top[i].Z);
                        Vec3 Bottom(int i) => new(top[i].X, y, mono ? top[i].Z - depth : eave - depth);
                        for (var i = 0; i < top.Count; i++)
                            bottomZ[Key(top[i].X)] = Bottom(i).Z;
                        splits.Add(Bottom(0));
                        splits.Add(Bottom(top.Count - 1));
                        for (var i = 0; i + 1 < top.Count; i++)
                            d = DrawEdits.AddMember(Bottom(i), Bottom(i + 1), chord, material, MemberKind.Frame, MemberRole.Beam).Apply(d);
                        // Nas pontas o pilar faz o montante (ele passa pelos dois nós); no meio, um montante em cada terça.
                        for (var i = 1; i + 1 < top.Count; i++)
                            d = DrawEdits.AddMember(Bottom(i), Top(i), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                        var n = top.Count - 1;
                        for (var i = 0; i < n; i++)
                        {
                            // Metade do vão, não do número de painéis.
                            var leftHalf = (top[i].X + top[i + 1].X) / 2 < (lines[k] + lines[k + 1]) / 2;
                            var descending = pattern switch
                            {
                                TrussPattern.Pratt => leftHalf,
                                TrussPattern.Howe => !leftHalf,
                                _ => i % 2 == 1,
                            };
                            d = descending
                                ? DrawEdits.AddMember(Top(i), Bottom(i + 1), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d)
                                : DrawEdits.AddMember(Bottom(i), Top(i + 1), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                        }
                    }
                }

                // Pilares divididos no banzo inferior.
                foreach (var p in splits)
                    d = DrawEdits.EnsureNode(d, p).Doc;
                d = DrawEdits.SplitAtNodes(d, tol).Doc;

                // Banzos rotulados no pilar: a tesoura se liga ao pilar pelos dois nós (o pórtico vem do pilar contínuo entre eles),
                // e a ligação de cada banzo no pilar leva só esforço normal e cortante, como a cartela supõe.
                foreach (var m in d.Members.Values.Where(m => m.Section == chord && trussed.Any(y => InFrame(m, y)) && (AtColumn(m.Start) || AtColumn(m.End))).ToList())
                    d = d with { Members = d.Members.SetItem(m.Id, m.WithConnections(AtColumn(m.Start) ? EndConnection.Pinned : m.ConnectionAtStart,
                        AtColumn(m.End) ? EndConnection.Pinned : m.ConnectionAtEnd)) };

                // Escoras do banzo inferior ao longo de Y em nós alternados de cada nave, e diagonais verticais nos módulos das pontas.
                var interior = d.Nodes.Values.Where(p => Math.Abs(p.Y - trussed[0]) < tol && !AtColumn(p) && bottomZ.TryGetValue(Key(p.X), out var z) && Math.Abs(p.Z - z) < tol)
                    .Select(p => p.X).Order().ToList();
                var stations = Enumerable.Range(0, naves).SelectMany(k => interior.Where(x => x > lines[k] && x < lines[k + 1]).Where((_, i) => i % 2 == 1)).ToList();
                // Banzo esbelto, que passa da esbeltez 200 entre escoras em nós alternados: escora em todos os nós.
                var stops = lines.Concat(stations).Order().ToList();
                if (stops.Zip(stops.Skip(1)).Any(p => bottomZ.TryGetValue(Key(p.First), out var za) && bottomZ.TryGetValue(Key(p.Second), out var zb)
                        && Math.Sqrt(Math.Pow(p.Second - p.First, 2) + Math.Pow(zb - za, 2)) > 200 * R(chord)))
                    stations = interior.Where(x => lines.Any(l => x > l) && lines.Any(l => x < l)).ToList();
                var braces = new List<(Vec3 From, Vec3 To)>();
                var split = new List<(Vec3 From, Vec3 To)>(); // escoras com as duas diagonais no meio do vão
                // Escora de tubo passa por baixo das diagonais; em outro perfil, a diagonal fica no nó do banzo.
                var longest = Strut(stations.Count == 0 ? 0 : frames.Zip(frames.Skip(1)).Max(b => b.Second - b.First), chord, web);
                var tubular = Reacao.Editor.Catalog.ProfileFamilies.Of(longest)?.Current.Shape
                    is Reacao.Catalogs.Profiles.ProfileShape.CircularTube or Reacao.Catalogs.Profiles.ProfileShape.RectangularTube;
                foreach (var x in stations)
                {
                    var zb = bottomZ[Key(x)];
                    Node? Top(double y) => d.Nodes.Values.FirstOrDefault(p => Math.Abs(p.X - x) < tol && Math.Abs(p.Y - y) < tol && p.Z > zb + tol
                        && d.Members.Values.Any(m => m.Design?.Role == MemberRole.Beam && (m.Start.Id == p.Id || m.End.Id == p.Id) && m.Start.Z >= eave - tol && m.End.Z >= eave - tol));
                    var struts = Enumerable.Range(0, trussed.Count - 1)
                        .Select(k => (From: new Vec3(x, trussed[k], zb), To: new Vec3(x, trussed[k + 1], zb))).ToList();
                    foreach (var (from, to) in new[] { End(0, -1), End(trussed.Count - 1, +1) }.Distinct())
                    {
                        if (Top(to) is not { } far)
                            continue;
                        // Diagonal muito deitada (módulo longo): ela e a escora ficam quase paralelas no banzo de baixo, e as duas
                        // cartelas não montam. As diagonais descem então dos dois nós de cima ao meio da escora.
                        var flat = tubular && Math.Abs(to - from) > FlatBrace * (far.Z - zb);
                        var bay = struts.FindIndex(b => Math.Min(from, to) > b.From.Y - tol && Math.Max(from, to) < b.To.Y + tol);
                        if (flat && bay >= 0 && Top(from) is { } near)
                        {
                            split.Add(struts[bay]);
                            struts.RemoveAt(bay);
                            var middle = new Vec3(x, (from + to) / 2, zb);
                            braces.Add((At(near), middle));
                            braces.Add((At(far), middle));
                        }
                        else
                            braces.Add((new Vec3(x, from, zb), At(far)));
                    }
                    braces.AddRange(struts);
                }
                var all = braces.Concat(split).ToList();
                var strut = all.Count == 0 ? chord : Strut(all.Max(b => (b.To - b.From).Length), chord, web);
                // A escora com as diagonais no meio passa contínua por esse nó (rotulada só nas pontas) e, de lado, flamba no módulo inteiro.
                foreach (var (from, to) in split)
                    d = SplitStrut(d, from, to, strut, material);
                foreach (var (from, to) in braces)
                    d = DrawEdits.AddMember(from, to, strut, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                return OutOfPlaneLength(d, chord, trussed, lines, stations, bottomZ, tol);

                // Da tesoura da ponta ao pórtico vizinho de dentro; com uma tesoura só (dois módulos e pilaretes nos dois oitões), ao
                // oitão. Para o oitão de pilaretes ela empurrava o banzo de cima dele e as terças do módulo da ponta (a 111 %).
                (double From, double To) End(int t, int outward)
                {
                    var at = frames.IndexOf(trussed[t]);
                    var inward = at - outward;
                    return (trussed[t], frames[trussed.Contains(frames[Math.Clamp(inward, 0, frames.Count - 1)]) && inward >= 0 && inward < frames.Count ? inward : at + outward]);
                }
            },
        };
    }

    /// <summary>
    /// Fora do plano da tesoura o banzo inferior só fica preso nas escoras e nos pilares (nós alternados): o comprimento de
    /// flambagem fora do plano de cada trecho vai de uma escora à outra, não só de nó a nó (NBR 8800:2008, Anexo E, E.2, K = 1 entre
    /// pontos contidos). O eixo é o local (y ou z) que fica ao longo de Y global.
    /// </summary>
    internal static ModelDocument OutOfPlaneLength(ModelDocument d, Section chord, IReadOnlyList<double> trussed, IReadOnlyList<double> lines,
        IReadOnlyList<double> stations, IReadOnlyDictionary<long, double> bottomZ, double tol)
    {
        var stops = lines.Concat(stations).Order().ToList();
        var changes = new Dictionary<int, (MemberDesign, SectionPlacement)>();
        foreach (var m in d.Members.Values.Where(m => m.Section == chord && trussed.Any(y => Math.Abs(m.Start.Y - y) < tol && Math.Abs(m.End.Y - y) < tol)))
        {
            var (x0, x1) = (Math.Min(m.Start.X, m.End.X), Math.Max(m.Start.X, m.End.X));
            if (x1 - x0 < tol || !bottomZ.TryGetValue((long)Math.Round(x0 * 1e4), out var z0) || Math.Abs(m.Start.X < m.End.X ? m.Start.Z - z0 : m.End.Z - z0) > tol)
                continue;
            var from = stops.LastOrDefault(x => x <= x0 + tol);
            var to = stops.FirstOrDefault(x => x >= x1 - tol);
            var length = (to - from) * m.Length / (x1 - x0);
            if (to - from <= x1 - x0 + tol)
                continue;
            var e = m.LocalAxes();
            var design = CriterionEdits.Effective(d, m);
            design = Math.Abs(e[1, 1]) >= Math.Abs(e[2, 1])
                ? design with { BucklingZ = BucklingAxis.WithLength(length) }
                : design with { BucklingY = BucklingAxis.WithLength(length) };
            changes[m.Id] = (design, m.Placement ?? new SectionPlacement());
        }
        return changes.Count == 0 ? d : MemberDesignEdits.Set(changes).Apply(d);
    }

    /// <summary>Módulo sobre a altura da diagonal vertical a partir do qual ela não cabe junto da escora no banzo de baixo (18°).</summary>
    private const double FlatBrace = 3;

    private static Vec3 At(Node p) => new(p.X, p.Y, p.Z);

    private static ModelDocument SplitStrut(ModelDocument d, Vec3 from, Vec3 to, Section strut, Material material)
    {
        var middle = new Vec3((from.X + to.X) / 2, (from.Y + to.Y) / 2, (from.Z + to.Z) / 2);
        var before = d.Members.Keys.ToHashSet();
        d = DrawEdits.AddMember(from, middle, strut, material, MemberKind.Frame, MemberRole.Brace).Apply(d);
        d = DrawEdits.AddMember(middle, to, strut, material, MemberKind.Frame, MemberRole.Brace).Apply(d);
        var halves = d.Members.Values.Where(m => !before.Contains(m.Id)).ToList();
        bool Outer(Node p) => (At(p) - middle).Length > DrawEdits.MergeTolerance;
        foreach (var m in halves)
            d = d with { Members = d.Members.SetItem(m.Id, m.WithConnections(Outer(m.Start) ? EndConnection.Pinned : m.ConnectionAtStart,
                Outer(m.End) ? EndConnection.Pinned : m.ConnectionAtEnd)) };
        // O eixo local que fica na vertical é o da flambagem de lado.
        return MemberDesignEdits.Set(halves.ToDictionary(m => m.Id, m =>
        {
            var member = d.Members[m.Id];
            var design = CriterionEdits.Effective(d, member);
            var side = BucklingAxis.WithLength((to - from).Length);
            return (Math.Abs(member.LocalAxes()[1, 2]) >= Math.Abs(member.LocalAxes()[2, 2]) ? design with { BucklingY = side } : design with { BucklingZ = side },
                member.Placement ?? new SectionPlacement());
        })).Apply(d);
    }

    private static double R(Section s) => Math.Sqrt(Math.Min(s.InertiaY, s.InertiaZ) / s.Area);

    /// <summary>
    /// Seção das escoras e diagonais do banzo inferior, de comprimento <paramref name="length"/>: o banzo, se passar da esbeltez
    /// 200 (NBR 8800 5.3.4); senão a alma; senão o tubo circular mais leve do catálogo que passa. Banzo em U de 50 mm de aba
    /// (IBLab) tem r ≈ 1,5 cm: com 5 m daria esbeltez 346.
    /// </summary>
    internal static Section Strut(double length, Section chord, Section web)
    {
        var need = length / 200;
        if (R(chord) >= need)
            return chord;
        if (R(web) >= need)
            return web;
        var tube = Reacao.Catalogs.Profiles.ProfileCatalogs.Meincol.Profiles
            .Where(p => p.Shape == Reacao.Catalogs.Profiles.ProfileShape.CircularTube && p.Properties.Rmin >= need)
            .MinBy(p => p.MassPerMeter);
        return tube is null ? chord : Reacao.Catalogs.CoreAdapters.ToCoreSection(tube);
    }
}
