using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Scene;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Ligações do modelo no pacote do Revit, como ligação padrão dele (ADR 0180, 10.1d; tabela de <see cref="RevitConnections"/>).</summary>
public static class RevitJoints
{
    /// <summary>O pacote com as ligações que têm tipo no Revit; as outras ficam de fora, com o motivo no aviso.</summary>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        package = Seat(Ends(package, model), model);
        var (connections, left) = (new List<RevitConnection>(), new List<(int Id, string Reason)>());
        foreach (var spec in model.Connections.Select(c => RevitConnections.Map(model, c)))
        {
            // Dois trechos da mesma peça são um elemento só no Revit.
            var bars = spec.Members.Select(m => RevitExchange.ElementOf(package, model, m)).Distinct().ToList();
            if (spec.RevitType is null || bars.Count == 0)
            {
                left.Add((spec.Connection, spec.Missing ?? "sem barras"));
                continue;
            }

            if (bars.Count != RevitConnections.BarsOf(spec.RevitType) && !(spec.RevitType == "Side rail connection bolts" && bars.Count > 2))
            {
                left.Add((spec.Connection, $"{spec.RevitType} liga {RevitConnections.BarsOf(spec.RevitType)} elemento(s) dele, e aqui são {bars.Count}"));
                continue;
            }

            var node = model.GetNode(spec.Node);
            var values = spec.RevitType == "Gusset plate at one diagonal" ? Gusset(package, model, bars, node, spec.Values) : spec.Values;
            connections.Add(new RevitConnection(spec.Connection, spec.RevitType, bars, new RevitPoint(node.X, node.Y, node.Z),
                values, spec.Texts)
            {
                TypeId = RevitConnections.Guids[spec.RevitType],
                Gusset = values.ContainsKey("bolt.at") ? Across(package.Bars.Single(b => b.Id == bars[0]), model, spec.Connection) : null,
            });
        }

        // Um aviso por motivo: o galpão de exemplo tem dezenas de correntes iguais.
        var warnings = left.GroupBy(l => l.Reason, l => l.Id).Select(g => g.Count() == 1 ? $"Ligação {g.First()} não vai para o Revit: {g.Key}."
            : $"Ligações que não vão para o Revit ({g.Count()}): {g.Key}. São as de número {string.Join(", ", g)}.");
        return package with { Sections = Contours(package, model), Connections = connections, Plates = Plates(package, model), Warnings = [.. package.Warnings, .. warnings] };
    }

    /// <summary>As chapas que prolongam as abas do banzo nos nós de treliça de U, com a forma do cálculo.</summary>
    private static List<RevitPlate> Plates(RevitPackage package, StructuralModel model) =>
        model.Connections.OfType<GenericConnection>().Where(c => c.Template == nameof(BracingTemplates.ChannelJoint)).SelectMany(c =>
        {
            var bar = RevitExchange.ElementOf(package, model, c.SupportingMember);
            return c.Operations.OfType<PlateOperation>().Where(o => o.Enabled).Zip(ConnectionGeometry.Plates(model, c), (o, solid) =>
            {
                var (contour, normal) = Middle(solid);
                return new RevitPlate(bar, contour.ConvertAll(At), At(normal), o.Thickness, o.Steel);
            });
        }).ToList();

    /// <summary>Contorno da chapa no meio da espessura e a normal dela.</summary>
    private static (List<Vector3> Contour, Vector3 Normal) Middle(PartSolid plate)
    {
        // As duas faces da chapa: a primeira vem com os cantos na ordem contrária.
        var faces = plate.Faces;
        return (faces[1].Zip(faces[0].Reverse(), (a, b) => (a + b) * 0.5).ToList(), (faces[1][0] - faces[0][^1]).Normalized());
    }

    private static RevitPoint At(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// Com o que o Revit monta a cartela na medida do cálculo: quanto ela passa da aba de cada lado, e a folga até o apoio, que ele mede na
    /// perpendicular ao apoio e o Reação, ao longo da diagonal. Vão também a direção da diagonal e o centro dos parafusos nela: no banzo U o Revit
    /// encosta a chapa na alma, dentro do U, e as cartelas dos dois lados se cruzam.
    /// </summary>
    private static IReadOnlyDictionary<string, double> Gusset(RevitPackage package, StructuralModel model, List<int> bars, Node node, IReadOnlyDictionary<string, double> values)
    {
        var (support, brace) = (package.Bars.Single(b => b.Id == bars[0]), package.Bars.Single(b => b.Id == bars[1]));
        // Só a cantoneira de abas iguais foi conferida no Revit: nela, a aba na cartela é uma das duas, tanto faz qual.
        if (!values.TryGetValue("plate.height", out var height) || model.GetMember(brace.Id).Section is not { Profile: null or { Arrangement: null }, Bounds: { } b }
            || BracingDesign.Section(model.GetMember(brace.Id)) is not { Shape: BraceShape.Angle } || Math.Abs(b.YMax - b.YMin - (b.ZMax - b.ZMin)) > 1e-4)
            return values;
        var along = new RevitPoint((brace.End.X - brace.Start.X) / brace.Length, (brace.End.Y - brace.Start.Y) / brace.Length, (brace.End.Z - brace.Start.Z) / brace.Length);
        var made = new Dictionary<string, double>(values)
        {
            ["plate.side"] = (height - (b.YMax - b.YMin)) / 2,
            ["plate.gap"] = BracingTemplates.Gap * Math.Abs(Dot(along, support.Up)),
        };
        if (values.TryGetValue("bolt.1.x", out var at))
        {
            var point = new RevitPoint(node.X, node.Y, node.Z);
            var away = brace.End.DistanceTo(point) < brace.Start.DistanceTo(point) ? -1 : 1;
            // A terça que subiu leva a cartela junto, e a diagonal continua no nó: os parafusos andam nela o que a face da terça andou.
            var raised = support.Purlin && Math.Abs(Dot(along, support.Up)) > 0.1 ? support.Offset / (away * Dot(along, support.Up)) : 0;
            (made["bolt.at"], made["brace.x"], made["brace.y"], made["brace.z"]) = (at + raised, away * along.X, away * along.Y, away * along.Z);
        }

        return made;
    }

    /// <summary>A cartela perpendicular ao apoio, com a borda soldada nele; nula quando ela está no plano das duas barras, que é o da ligação do Revit.</summary>
    private static RevitGusset? Across(RevitBar support, StructuralModel model, int connection)
    {
        if (model.Connections.First(c => c.Id == connection) is not GenericConnection made || made.Operations.OfType<PlateOperation>().Count() != 1 || made.Operations.OfType<BoltOperation>().Count() != 1)
            return null;
        var (contour, normal) = Middle(ConnectionGeometry.Plates(model, made)[0]);
        var along = new Vector3(support.End.X - support.Start.X, support.End.Y - support.Start.Y, support.End.Z - support.Start.Z).Normalized();
        if (Math.Abs(Vector3.Dot(normal, along)) < Math.Cos(20 * Math.PI / 180))
            return null;

        // A borda soldada é a mais comprida das que encostam numa face do apoio: a alma, dentro do U, ou o lado de fora da aba.
        // A borda pode passar um pouco da parte plana, sobre o raio da raiz: basta o meio dela estar na face.
        static bool On(Vector3[] face, Vector3 a, Vector3 b)
        {
            var (across, middle) = (Vector3.Cross(face[1] - face[0], face[2] - face[0]).Normalized(), (a + b) * 0.5);
            return Math.Max(Math.Abs(Vector3.Dot(a - face[0], across)), Math.Abs(Vector3.Dot(b - face[0], across))) < 1e-4
                && new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) }
                    .All(d => Vector3.Dot(middle, d) > face.Min(q => Vector3.Dot(q, d)) - 1e-4 && Vector3.Dot(middle, d) < face.Max(q => Vector3.Dot(q, d)) + 1e-4);
        }

        var sides = ConnectionGeometry.Members(model, made).Where(m => m.Part == -made.SupportingMember).SelectMany(m => m.Faces).ToList();
        var touching = contour.Zip(contour.Skip(1).Append(contour[0])).Where(e => sides.Exists(f => On(f, e.First, e.Second))).ToList();
        if (touching.Count == 0)
            return null;
        var (from, to) = touching.MaxBy(e => (e.Second - e.First).Length);
        // Só o pedaço da borda dentro da largura do apoio leva solda: embaixo da alma, a chapa passa dela para o lado da diagonal.
        var edge = (to - from).Normalized();
        var reach = sides.SelectMany(f => f).Select(q => Vector3.Dot(q - from, edge)).ToList();
        var (start, end) = (from + edge * Math.Max(0, reach.Min()), from + edge * Math.Min((to - from).Length, reach.Max()));
        // O desenho dos parafusos é simétrico em volta do centro do grupo.
        var bolts = ConnectionGeometry.Bolts(model, made)[0].Faces.SelectMany(f => f).ToList();
        return new RevitGusset(contour.ConvertAll(At), At(normal), At(start), At(end), At(bolts.Aggregate((a, b) => a + b) * (1.0 / bolts.Count)),
            made.Operations.OfType<CutOperation>().FirstOrDefault(o => o.Part is null)?.Distance ?? 0);
    }

    /// <summary>Seção dupla que o template não tem (dois Ue costas com costas) leva o contorno, e o add-in cria a família dela.</summary>
    private static List<RevitSection> Contours(RevitPackage package, StructuralModel model)
    {
        var composite = model.Members.Select(m => m.Section).Where(s => s.Profile?.Arrangement is not null).DistinctBy(s => s.Name).ToDictionary(s => s.Name);
        return package.Sections.Select(s => s.Recipes.Count == 0 && composite.TryGetValue(s.Name, out var section) && CatalogOutlineSource.Instance.Find(section) is { } outline
            ? s with { Contour = outline.Loops.Select(l => (IReadOnlyList<double>)l.Points.SelectMany(p => new[] { Math.Round(p.U, 6), Math.Round(p.V, 6) }).ToList()).ToList() } : s).ToList();
    }

    /// <summary>
    /// No modelo a terça passa pelo eixo do banzo; na obra ela fica em cima dele, e as ligações de terça do Revit só montam as peças certas assim. A
    /// linha da barra não muda: só a seção sobe. As correntes sobem com a terça.
    /// </summary>
    private static RevitPackage Seat(RevitPackage package, StructuralModel model)
    {
        var bars = package.Bars.ToDictionary(b => b.Id);
        var raised = new Dictionary<int, double>();
        void Raise(int member, double by)
        {
            var id = RevitExchange.ElementOf(package, model, member);
            if (bars.ContainsKey(id) && by > raised.GetValueOrDefault(id))
                raised[id] = by;
        }

        var made = model.Connections.OfType<GenericConnection>().ToList();
        foreach (var c in made.Where(c => c.Template is nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) or nameof(PurlinTemplates.FlangePurlin) or nameof(PurlinTemplates.FlangeSeat) or nameof(PurlinTemplates.FlangeInfill)))
        {
            var support = model.GetMember(c.SupportingMember);
            if (Math.Abs(support.End.Z - support.Start.Z) >= 0.9 * support.Length)
                continue;
            foreach (var id in new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []))
            {
                if (bars.GetValueOrDefault(RevitExchange.ElementOf(package, model, id)) is not { } bar)
                    continue;
                var own = HalfAlong(model.GetMember(id), bar.Up);
                // A terça girada de meia volta tem a altura para baixo.
                var (up, bottom) = bar.Up.Z < 0 ? (new RevitPoint(-bar.Up.X, -bar.Up.Y, -bar.Up.Z), RevitJustification.Top) : (bar.Up, RevitJustification.Bottom);
                Raise(id, Reach(support, up) + (bar.Justification is RevitJustification.Top or RevitJustification.Bottom ? bar.Justification == bottom ? 0 : 2 * own : own));
            }
        }

        foreach (var c in made.Where(c => c.Template == nameof(PurlinTemplates.SagRod)))
        {
            var ids = new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers ?? []).Where(id => id != 0).ToList();
            var purlin = ids.Select(id => RevitExchange.ElementOf(package, model, id)).FirstOrDefault(raised.ContainsKey);
            if (purlin == 0)
                continue;
            foreach (var id in ids.Where(id => bars.GetValueOrDefault(RevitExchange.ElementOf(package, model, id)) is { Purlin: false } rod && Math.Abs(Dot(rod.Up, bars[purlin].Up)) > 0.9))
                Raise(id, raised[purlin]);
        }

        return raised.Count == 0 ? package : package with { Bars = package.Bars.Select(b => raised.TryGetValue(b.Id, out var by) ? b with { Offset = b.Up.Z < 0 ? -by : by } : b).ToList() };
    }

    /// <summary>O banzo e a viga soldados na ponta param na face do pilar. O Revit não os corta lá (o banzo não tem ligação padrão, e a "Moment connection" só solda): o corte vai na barra.</summary>
    private static RevitPackage Ends(RevitPackage package, StructuralModel model)
    {
        var bars = package.Bars.ToDictionary(b => b.Id);
        foreach (var c in model.Connections.OfType<GenericConnection>().Where(c => c.Template is nameof(BracingTemplates.ChannelEnd) or nameof(ClassicTemplates.WeldedBeam)))
        {
            var (node, column) = (model.GetNode(c.Node), model.GetMember(c.SupportingMember));
            var id = RevitExchange.ElementOf(package, model, c.SupportedMember);
            if (bars.GetValueOrDefault(id) is not { } bar)
                continue;
            var at = new RevitPoint(node.X, node.Y, node.Z);
            var (start, end) = (bar.Start.DistanceTo(at) < RevitPlan.Tolerance, bar.End.DistanceTo(at) < RevitPlan.Tolerance);
            // O nó no meio da peça contínua não tem ponta.
            if (!start && !end)
                continue;
            var (dx, dy) = ((bar.End.X - bar.Start.X) / bar.Length, (bar.End.Y - bar.Start.Y) / bar.Length);
            var flat = Math.Sqrt(dx * dx + dy * dy);
            if (flat < 0.1)
                continue;
            var half = c.Face == SupportFace.ColumnWeb ? (ConnectionChecks.Dimension(column, "tw") ?? 0) / 2 : HalfAlong(column, new RevitPoint(dx / flat, dy / flat, 0));
            var face = half / flat;
            var rise = Math.Abs(bar.End.Z - bar.Start.Z) / bar.Length;
            if (rise < 0.02)
            {
                bars[id] = start ? bar with { CutAtStart = face } : bar with { CutAtEnd = face };
                continue;
            }

            // Em esquadro, um canto da diagonal entra no pilar e o outro não chega nele: a seção vai até o canto curto passar da face, e o corte é nela.
            var up = Math.Sign(bar.End.Z - bar.Start.Z);
            var beyond = Farthest(model.GetMember(c.SupportedMember), new RevitPoint(-up * rise * dx / flat, -up * rise * dy / flat, flat)) * rise / flat;
            bars[id] = start ? bar with { CutAtStart = face - beyond, FaceAtStart = face } : bar with { CutAtEnd = face - beyond, FaceAtEnd = face };
        }

        return package with { Bars = package.Bars.Select(b => bars[b.Id]).ToList() };
    }

    /// <summary>Metade da seção na direção dada (m), pelo retângulo que a envolve.</summary>
    private static double HalfAlong(Member member, RevitPoint direction)
    {
        var axes = member.LocalAxes();
        double Along(int axis) => Math.Abs(axes[axis, 0] * direction.X + axes[axis, 1] * direction.Y + axes[axis, 2] * direction.Z);
        return member.Section.Bounds is { } b ? (Along(1) * (b.YMax - b.YMin) + Along(2) * (b.ZMax - b.ZMin)) / 2 : 0;
    }

    /// <summary>Do eixo à face da seção no sentido dado (m): no U deitado com as abas para cima, à ponta delas.</summary>
    private static double Reach(Member member, RevitPoint direction)
    {
        var axes = member.LocalAxes();
        double Along(int axis) => axes[axis, 0] * direction.X + axes[axis, 1] * direction.Y + axes[axis, 2] * direction.Z;
        return member.Section.Bounds is { } b ? Math.Max(Along(1) * b.YMin, Along(1) * b.YMax) + Math.Max(Along(2) * b.ZMin, Along(2) * b.ZMax) : 0;
    }

    /// <summary>Do eixo ao canto mais longe da seção na direção dada (m), para qualquer dos dois lados.</summary>
    private static double Farthest(Member member, RevitPoint direction)
    {
        var axes = member.LocalAxes();
        double Along(int axis) => Math.Abs(axes[axis, 0] * direction.X + axes[axis, 1] * direction.Y + axes[axis, 2] * direction.Z);
        return member.Section.Bounds is { } b ? Along(1) * Math.Max(-b.YMin, b.YMax) + Along(2) * Math.Max(-b.ZMin, b.ZMax) : 0;
    }

    private static double Dot(RevitPoint a, RevitPoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    /// <summary>
    /// Ligações do Revit que o modelo ainda não tem, como modelo pronto do Reação do mesmo tipo: as medidas são as iniciais pelos
    /// perfis, porque as do Revit não vêm no pacote. A que já existe no nó fica como está.
    /// </summary>
    public static (IReadOnlyList<SteelConnection> New, IReadOnlyList<string> Warnings) Read(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        var (added, warnings) = (new List<SteelConnection>(), new List<string>());
        var next = model.Connections.Select(c => c.Id).Concat(package.Connections.Select(c => c.Number)).DefaultIfEmpty(0).Max() + 1;
        foreach (var c in package.Connections)
        {
            var type = RevitConnections.Guids.FirstOrDefault(g => g.Value == c.TypeId).Key ?? c.Type;
            // A terça parafusada na cantoneira do Revit entra como a chapa em pé, o modelo pronto mais perto dela.
            if (type == "Purlin connection")
                type = "Single purlin plate";
            if (c.Number > 0 && model.Connections.FirstOrDefault(x => x.Id == c.Number) is { } here)
            {
                if (RevitConnections.Map(model, here).RevitType != type)
                    warnings.Add($"Ligação {c.Number}: no Revit ela é \"{type}\"; mantida a do Reação.");
                continue;
            }

            // Um elemento do Revit pode ser uma peça de vários trechos: vale o que chega ao nó, o de cima ou da frente se são dois.
            var pieces = c.Bars.Select(b => model.Members.Where(m => RevitExchange.ElementOf(package, model, m.Id) == b).ToList()).ToList();
            var node = pieces.SelectMany(p => p).SelectMany(m => new[] { m.Start, m.End }).Distinct()
                .Where(n => pieces.All(p => p.Exists(m => m.Start.Id == n.Id || m.End.Id == n.Id))).MinBy(n => c.Point.DistanceTo(new RevitPoint(n.X, n.Y, n.Z)));
            if (node is null)
            {
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: elas não se encontram num nó do modelo; não entrou.");
                continue;
            }

            var members = pieces.ConvertAll(p => p.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).MaxBy(m => m.Id)!);
            if (model.Connections.Concat(added).Any(x => x.Node == node.Id
                && (x.SupportedMember == members[^1].Id || (x as GenericConnection)?.OtherMembers?.Contains(members[^1].Id) == true)))
                continue;
            var id = c.Number > 0 ? c.Number : next++;
            if (Candidates(model, id, node.Id, members).FirstOrDefault(x => RevitConnections.Map(model, x).RevitType == type) is { } made)
                added.Add(made);
            else
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: o Reação não tem modelo pronto dela para essas barras; não entrou.");
        }

        if (added.Count > 0)
            warnings.Add($"{added.Count} ligação(ões) do Revit entraram com as medidas iniciais do Reação: confira chapas e parafusos em Ligações.");
        return (added, warnings);
    }

    /// <summary>Modelos prontos para as barras no nó. O apoio é a primeira no catálogo do Revit; se não servir, uma das outras.</summary>
    private static IEnumerable<SteelConnection> Candidates(StructuralModel model, int id, int node, List<Member> members)
    {
        if (members.Count == 1)
            return [ConnectionDefaults.ColumnBase(model, id, node, members[0].Id)];
        var orders = members.Select(s => (Support: s, Others: members.Where(m => m != s).ToList())).ToList();
        var two = members.Count != 2 ? [] : orders.SelectMany(p =>
        {
            var (support, beam) = (p.Support.Id, p.Others[0].Id);
            var face = ConnectionGenerator.FaceAt(p.Support, p.Others[0], node);
            return ConnectionLibrary.Options(model, id, node, support, beam, face).Where(o => o.Fits).Select(o => o.Connection).OfType<SteelConnection>()
                .Concat(ClassicTemplates.Options(model, id, node, support, beam, face).Select(o => o.Connection))
                .Append(ConnectionDefaults.Splice(model, id, node, support, beam));
        });
        return two.Concat(orders.SelectMany(p => Shared(model, id, node, p.Support.Id, p.Others)).Concat(Crossings(model, id, node, members)).Select(Try).OfType<SteelConnection>());
    }

    /// <summary>Modelos em que a primeira barra apoia as outras: duas vigas numa alma, diagonais numa cartela, terças na mesa.</summary>
    private static IEnumerable<Func<SteelConnection>> Shared(StructuralModel model, int id, int node, int support, List<Member> others)
    {
        var ids = others.ConvertAll(m => m.Id);
        if (ids.Count == 2)
        {
            yield return () => ClassicTemplates.DoubleSidedEndPlate(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.DoubleSidedClipAngles(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.ThroughPlate(model, id, node, support, ids[0], ids[1]);
            yield return () => ClassicTemplates.MomentBeamToBeam(model, id, node, support, ids[0], ids[1]);
        }

        foreach (var braces in Layouts(others))
            yield return () => ids.Count == 1 ? BracingTemplates.Brace(model, id, node, ids[0], support, braces[0].Layout) : BracingTemplates.Gusset(model, id, node, support, braces);
        foreach (var braces in Layouts(others).Where(b => b.Count == 1 && !b[0].Layout.Welded && !b[0].Layout.Sandwich))
            yield return () => BracingTemplates.AngleCleat(model, id, node, ids[0], support, braces[0].Layout, BracingDesign.CleatDefault(braces[0].Layout));
        foreach (var braces in Layouts(others).Where(b => b.Count == 1 && !b[0].Layout.Welded))
            if (BracingDesign.Section(others[0]) is { Shape: BraceShape.ISection } ib && BracingDesign.FlangeAngleDefault(ib, braces[0].Layout) is { } fa)
                yield return () => BracingTemplates.IAngleSplice(model, id, node, ids[0], support, braces[0].Layout, fa);
        if (ids.Count == 1 && BracingDesign.Section(others[0]) is { Shape: BraceShape.ISection })
            yield return () => BracingTemplates.IStub(model, id, node, ids[0], support, BracingTemplates.IStubDefault(model, ids[0]));
        if (ids.Count == 1 && BracingDesign.Section(others[0]) is { Shape: BraceShape.Flat } flat)
            yield return () => BracingTemplates.TensionBolt(model, id, node, ids[0], support, TensionBoltDesign.Default(flat.Width));
        if (ids.Count > 2 || PurlinDesign.Section(others[0]) is not { } purlin)
            yield break;
        foreach (var layout in new[] { PurlinDesign.Ladder(purlin), PurlinDesign.Ladder(purlin, true), PurlinDesign.Ladder(purlin, false, PurlinSeat.Angle), PurlinDesign.Ladder(purlin, false, PurlinSeat.Folded), PurlinDesign.Ladder(purlin, false, PurlinSeat.Tee) })
            yield return () => PurlinTemplates.Cleat(model, id, node, support, ids, layout.First());
        if (ids.Count == 2)
            yield return () => PurlinTemplates.Lap(model, id, node, support, ids[0], ids[1], PurlinDesign.Ladder(purlin).First(), PurlinDesign.Laps[0], 2);
    }

    /// <summary>Três ou mais diagonais numa chapa no meio, sem barra de apoio.</summary>
    private static IEnumerable<Func<SteelConnection>> Crossings(StructuralModel model, int id, int node, List<Member> members) =>
        members.Count < 3 ? [] : Layouts(members).Select(b => (Func<SteelConnection>)(() => BracingTemplates.Crossing(model, id, node, b)));

    /// <summary>As medidas iniciais das diagonais: parafusadas, soldadas e entre duas chapas. Vazio se alguma não é perfil de diagonal.</summary>
    private static IEnumerable<IReadOnlyList<(int Brace, BraceLayout Layout)>> Layouts(List<Member> braces)
    {
        var sections = braces.ConvertAll(BracingDesign.Section);
        if (sections.Contains(null))
            yield break;
        foreach (var pick in new Func<BraceSection, BraceLayout?>[]
            { s => BracingDesign.Ladder(s, false).First(), s => BracingDesign.Ladder(s, true).First(), s => BracingDesign.Ladder(s, false).FirstOrDefault(l => l.Sandwich) })
        {
            var layouts = sections.ConvertAll(s => pick(s!));
            if (!layouts.Contains(null))
                yield return braces.Zip(layouts, (m, l) => (m.Id, l!)).ToList();
        }
    }

    /// <summary>Os modelos prontos recusam barras que não servem (perfil, ângulo, plano) com exceção: aqui é só passar ao próximo.</summary>
    private static SteelConnection? Try(Func<SteelConnection> make)
    {
        try
        {
            return make();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
