using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Interop.Revit;

/// <summary>Modelo lido do pacote do Revit e o que não pôde ser aproveitado.</summary>
public sealed record RevitImportResult(StructuralModel Model, IReadOnlyList<string> Warnings);

/// <summary>Pacote para o Revit e o que ficou de fora.</summary>
public sealed record RevitExportResult(RevitPackage Package, IReadOnlyList<string> Warnings);

/// <summary>
/// Troca do modelo com o add-in do Revit (ADR 0180). O Revit tem uma barra por elemento físico e o Reação, uma por
/// trecho entre nós: na leitura a barra é dividida nos nós que caem sobre ela e os trechos viram uma peça
/// (<see cref="MemberPiece"/>); na escrita a peça volta a ser uma barra só. O primeiro trecho guarda o número do
/// elemento e os outros recebem números acima de todos, então o menor número da peça é o do elemento.
/// </summary>
public static partial class RevitExchange
{
    /// <summary>Pontas a menos disto viram o mesmo nó, e nó a menos disto do eixo divide a barra (m).</summary>
    public const double Tolerance = 0.005;

    /// <summary>Aviso da leitura sem apoios; a atualização de um modelo que já tem apoios o dispensa.</summary>
    public const string NoSupports = "O Revit não trouxe apoios: lance os apoios no Reação antes de calcular.";

    /// <param name="compose">Seção dos tipos que são de mais de um perfil (caixão, cantoneira dupla); nulo devolvido = perfil simples.</param>
    public static RevitImportResult Import(RevitPackage package, Func<RevitSection, Section?>? compose = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var warnings = new List<string>(package.Warnings);
        var model = new StructuralModel();
        if (package.Project.Length > 0)
            model.Project = new ProjectInfo { Work = package.Project };
        References(model, package, warnings);

        // Ligação de terça no Revit diz o papel da viga que ela prende, mesmo sem o uso estrutural marcado nela.
        var purlins = package.Connections.Where(c => c.Type.Contains("purlin", StringComparison.OrdinalIgnoreCase) || c.Type.Contains("terça", StringComparison.OrdinalIgnoreCase))
            .SelectMany(c => c.Bars.Skip(1)).ToHashSet();
        package = package with { Bars = [.. package.Bars.Select(b => purlins.Contains(b.Id) ? b with { Purlin = true } : b)] };

        // Retângulo e círculo não dizem o material: madeira quando todas as barras da seção são de madeira.
        var timber = package.Bars.GroupBy(b => b.Section).Where(g => g.All(b => package.MaterialOf(b).Kind == RevitMaterialKind.Timber)).Select(g => g.Key).ToHashSet();
        var sections = package.Sections.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => compose?.Invoke(g.First()) ?? SectionOf(g.First(), timber.Contains(g.Key)));
        var used = package.Bars.Select(b => b.Section).ToHashSet();
        foreach (var s in package.Sections.Where(s => used.Contains(s.Name)).DistinctBy(s => s.Name))
        {
            if (sections[s.Name] is { } section && ProfileOf(s.Name) is { } profile)
            {
                if (Differences(s, profile, section) is { Length: > 0 } differences)
                    warnings.Add($"Tipo {s.Name} do Revit com medida diferente do {profile.Designation} do catálogo ({differences}); vale o do catálogo.");
            }
            else if (sections[s.Name] is { } drawn && s.Shape == RevitShape.Rectangle && SizeInName().Match(s.Name) is { Success: true } size
                && (Off(s.Width, double.Parse(size.Groups[1].Value) / 1000) || Off(s.Height, double.Parse(size.Groups[2].Value) / 1000)))
            {
                // Sem as dimensões gravadas a barra volta "não verificada" até o usuário escolher a seção; a rigidez e o peso são os do desenho.
                sections[s.Name] = drawn with { Name = s.Name, Profile = null, Bounds = null };
                warnings.Insert(0, $"Tipo {s.Name} do Revit desenhado com {s.Width * 1000:0.#} x {s.Height * 1000:0.#} mm: as barras dele ficam não verificadas até você escolher a seção certa em Propriedades.");
            }
            else if (sections[s.Name] is { } typed && AreaDifference(s, typed) is { } area)
                warnings.Add($"Tipo {s.Name} do Revit com área diferente da lida pelas cotas ({area}): confira a seção e o peso próprio.");
            else if (ProfileOf(s.Name) is null && !IsConsistent(s))
                warnings.Add($"Tipo {s.Name} do Revit com inércia que não combina com a área e a altura: " + (sections[s.Name] is null
                    ? "barras puladas. Corrija o tipo no Revit ou cadastre o perfil."
                    : "calculada pelas medidas do perfil, sem os raios de concordância."));
        }

        var materials = package.Materials.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => MaterialOf(g.First()));
        var points = new NodeFinder(model);
        var bars = new List<(RevitBar Bar, Section Section, Material Material, Node Start, Node End)>();
        var (noSection, noMaterial) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        foreach (var b in package.Bars.OrderBy(b => b.Id))
        {
            if (!sections.TryGetValue(b.Section, out var section))
                sections[b.Section] = section = compose?.Invoke(new RevitSection(b.Section)) ?? SectionOf(new RevitSection(b.Section), false);
            var material = materials.GetValueOrDefault(b.Material) ?? MaterialOf(new RevitMaterial(b.Material));
            if (section is null)
                noSection.Add(b.Section);
            if (material is null)
                noMaterial.Add(b.Material.Length > 0 ? b.Material : "sem nome");
            if (section is null || material is null)
                continue;
            if (b.Length <= 2 * Tolerance)
            {
                warnings.Add($"Barra {b.Id}: comprimento nulo, pulada.");
                continue;
            }

            bars.Add((b, section, material, points.At(OnAxis(b.Start, b)), points.At(OnAxis(b.End, b))));
        }

        // Ponta que quase encosta no meio de outra barra vai para o eixo dela, para a barra contínua não ficar quebrada. Entre
        // vários eixos vale o mais afastado: nos outros a ponta já está, e no cruzamento ela só anda ao longo deles.
        RevitPoint OnAxis(RevitPoint p, RevitBar own)
        {
            var best = p;
            foreach (var o in package.Bars)
            {
                if (o.Id != own.Id && o.Length > 2 * Tolerance && Along(o.Start, o.End, p) is { } t)
                {
                    var k = t / o.Length;
                    var q = new RevitPoint(o.Start.X + k * (o.End.X - o.Start.X), o.Start.Y + k * (o.End.Y - o.Start.Y), o.Start.Z + k * (o.End.Z - o.Start.Z));
                    if (q.DistanceTo(p) > best.DistanceTo(p))
                        best = q;
                }
            }

            return best;
        }

        if (noSection.Count > 0)
            warnings.Add($"Seções fora do catálogo e sem propriedades no Revit, barras puladas: {string.Join(", ", noSection)}.");
        if (noMaterial.Count > 0)
            warnings.Add($"Materiais sem módulo de elasticidade no Revit, barras puladas: {string.Join(", ", noMaterial)}.");

        var next = package.Bars.Select(b => b.Id).DefaultIfEmpty(0).Max() + 1;
        // shortcut: cada barra varre todos os nós e cada ponta, todas as barras; passar para uma grade se modelos com dezenas de milhares de barras ficarem lentos.
        var chains = bars.Select(b => (b.Bar, b.Section, b.Material, Nodes: model.Nodes.Where(n => n != b.Start && n != b.End)
            .Select(n => (Node: n, T: Along(PointOf(b.Start), PointOf(b.End), PointOf(n)))).Where(x => x.T is not null).OrderBy(x => x.T).Select(x => x.Node)
            .Prepend(b.Start).Append(b.End).ToList())).ToList();

        // Barra repetida no Revit: fica a mais comprida. A outra sai inteira, porque cortada voltaria menor ao Revit.
        var pairs = new HashSet<(int, int)>();
        var repeated = new SortedSet<int>();
        foreach (var c in chains.OrderByDescending(c => c.Bar.Length).ThenBy(c => c.Bar.Id))
        {
            var own = c.Nodes.Zip(c.Nodes.Skip(1), (a, b) => (Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id))).ToList();
            if (own.Any(pairs.Contains))
                repeated.Add(c.Bar.Id);
            else
                pairs.UnionWith(own);
        }

        if (repeated.Count > 0)
            warnings.Add($"Barras sobre outra mais comprida no Revit, puladas; confira se estão repetidas: {string.Join(", ", repeated)}.");
        foreach (var (b, section, material, chain) in chains.Where(c => !repeated.Contains(c.Bar.Id)))
        {
            var ids = new List<int>();
            for (var i = 0; i + 1 < chain.Count; i++)
            {
                var id = i == 0 ? b.Id : next++;
                model.AddMember(Segment(id, chain[i], chain[i + 1], section, material, b, i == 0, i + 2 == chain.Count));
                ids.Add(id);
            }

            if (ids.Count > 1 && MemberPieces.Chain(model, ids).Members is { } ordered)
                model.SetPiece(new MemberPiece($"Revit {b.Id}", ordered));
            else if (ids.Count > 1)
                warnings.Add($"Barra {b.Id}: os nós sobre ela não ficaram alinhados e ela virou {ids.Count} barras; ao voltar para o Revit, iriam {ids.Count} barras no lugar de uma.");
        }

        foreach (var s in package.Supports)
        {
            if (points.Find(s.Point) is not { } node || !model.Members.Any(m => m.Start == node || m.End == node))
                warnings.Add($"Apoio em ({s.Point.X:0.###}; {s.Point.Y:0.###}; {s.Point.Z:0.###}) sem barra, pulado.");
            else if (model.GetSupport(node.Id) is null)
                model.AddSupport(new Support(node, s.Fixed));
        }

        if (model.Members.Count > 0 && model.Supports.Count == 0)
            warnings.Add(NoSupports);
        return new RevitImportResult(model, warnings);
    }

    /// <summary>Número do elemento do Revit que tem este trecho: o próprio ou o menor da peça.</summary>
    public static int ElementOf(RevitPackage package, StructuralModel model, int member)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        return package.Bars.Any(b => b.Id == member) ? member : model.PieceOf(member)?.Members.Min() ?? member;
    }

    public static RevitExportResult Export(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var warnings = new List<string>();
        var bars = new List<RevitBar>();
        var used = new List<Member>();
        var done = new HashSet<int>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            if (!done.Add(m.Id))
                continue;
            var (first, last) = (m, m);
            if (model.PieceOf(m.Id) is { } piece && MemberPieces.Chain(model, piece.Members).Members is { } ids)
            {
                var chain = ids.Select(model.GetMember).ToList();
                if (chain.All(x => SameBar(x, m)))
                {
                    done.UnionWith(ids);
                    (first, last) = (chain[0], chain[^1]);
                }
            }

            if (!m.IsPrismatic)
                warnings.Add($"Barra {m.Id}: seção variável, vai só com a seção inicial.");
            bars.Add(BarOf(model, m, first, last));
            used.Add(m);
        }

        var slabs = model.Plates.Where(IsFlatSlab).ToList();
        var ignored = new (int Count, string Name)[]
        {
            (model.Plates.Count - slabs.Count, "placas (só vão as lajes de concreto na horizontal)"), (model.Shells.Count, "cascas"), (model.Solids.Count, "sólidos"), (model.LoadCases.Count, "casos de carga"),
        };
        if (ignored.Any(i => i.Count > 0))
            warnings.Add($"Não vão para o Revit: {string.Join(", ", ignored.Where(i => i.Count > 0).Select(i => $"{i.Count} {i.Name}"))}.");

        if (slabs.Where(p => p.Regions is { Count: > 0 }).Select(p => p.Id).ToList() is { Count: > 0 } regions)
            warnings.Add($"Capitéis, rebaixos e regiões maciças não vão para o Revit; lajes: {string.Join(", ", regions)}.");

        if (slabs.Where(p => LowerOf(p).Thickness > 0).Select(p => p.Id).ToList() is { Count: > 0 } layered)
            warnings.Add($"Lajes aliviadas vão como piso de duas camadas, sem o desenho das nervuras: {string.Join(", ", layered)}. No Revit, o volume da camada de baixo não é só concreto.");
        if (slabs.Where(p => p.System is { Type: not (SlabType.Solid or SlabType.PostTensioned or SlabType.PrecastPlank) } && LowerOf(p).Thickness == 0).Select(p => p.Id).ToList() is { Count: > 0 } massive)
            warnings.Add($"Lajes sem as medidas da capa e da altura vão como maciças: {string.Join(", ", massive)}.");
        if (slabs.Where(p => p.Tendons is { Count: > 0 }).Select(p => p.Id).ToList() is { Count: > 0 } tendons)
            warnings.Add($"Os cabos de protensão não vão para o Revit; lajes: {string.Join(", ", tendons)}.");

        var concrete = new Dictionary<int, Material>();
        foreach (var f in model.Foundations)
            concrete[f.Id] = Concrete.FromFck(f.Fck / 1000).ToCoreMaterial();
        if (model.Foundations.Where(f => f.Kind == FoundationKind.EdgeFooting).Select(f => f.Id).ToList() is { Count: > 0 } levers)
            warnings.Add($"A viga alavanca não vai para o Revit; fundações: {string.Join(", ", levers)}.");
        if (model.Foundations.Any(f => f.Piles is { Count: > 0 }))
            warnings.Add("O Reação não guarda o comprimento das estacas: elas saem com o da família; acerte no Revit.");

        return new RevitExportResult(
            new RevitPackage
            {
                Project = model.Project.Work,
                Levels = model.Levels.Select(l => new RevitLevel(l.Name, l.Elevation)).ToList(),
                Grids = model.GridAxes.Select(g => new RevitGrid(g.Name, g.StartX, g.StartY, g.EndX, g.EndY)).ToList(),
                Sections = [.. used.DistinctBy(m => NameOf(m.Section)).Select(m => SectionTo(m.Section)), .. model.Foundations.Where(f => f.Pedestal(model).Height > 0).Select(PedestalSection).DistinctBy(s => s.Name)],
                Materials = used.Select(m => m.Material).Concat(concrete.Values).Concat(slabs.Select(p => p.Material)).DistinctBy(m => m.Name).Select(MaterialTo).ToList(),
                Bars = bars,
                Slabs = [.. model.Foundations.Select(f => SlabOf(model, f, concrete[f.Id].Name)), .. slabs.Select(SlabOf)],
                Supports = model.Supports.Select(s => new RevitSupport(PointOf(s.Node), s.Fixes)).ToList(),
                LastNumber = model.Members.Select(m => m.Id).DefaultIfEmpty(0).Max(),
                Warnings = warnings,
            },
            warnings);
    }

    private static bool IsFlatSlab(Plate p) => p.Kind == PlateKind.Slab
        && p.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && p.Outline.All(q => Math.Abs(q.Z - p.Outline[0].Z) < 1e-3);

    /// <summary>
    /// Concreto da nervurada sobre o volume cheio: a capa, as nervuras (o cruzamento conta uma vez) e as regiões maciças. Zero nas outras
    /// aliviadas, em que a vigota, o painel ou a chapa não dizem o volume.
    /// </summary>
    private static double ShareOf(Plate p)
    {
        if (p.System is not { Type: SlabType.Ribbed, RibSpacing: > 0 and var s, RibWidth: > 0 and var b, Topping: { } cover } system)
            return 0;
        var ribs = system.TwoWay ? (2 * b * s - b * b) / (s * s) : b / s;
        var area = PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
        var solid = Math.Min(1, (p.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid).Sum(r => PlaneGeometry.Area(r.Outline)) / area);
        var height = cover + LowerOf(p).Thickness;
        return Math.Min(1, (cover + LowerOf(p).Thickness * (solid + (1 - solid) * ribs)) / height);
    }

    /// <summary>O que fica embaixo da capa na laje aliviada; espessura zero na maciça e na que não tem as medidas.</summary>
    private static (double Thickness, string Name) LowerOf(Plate p)
    {
        if (p.System is not { Type: not (SlabType.Solid or SlabType.PostTensioned or SlabType.PrecastPlank) } s || (s.TotalHeight ?? p.Thickness) - s.Topping is not (> 1e-3 and var depth) || !(s.Topping > 0))
            return default;
        var ribs = s is { RibSpacing: > 0, RibWidth: > 0 } ? $" {s.RibWidth * 100:0.#}/{s.RibSpacing * 100:0.#} cm" : "";
        return (depth, s.Type switch
        {
            SlabType.Ribbed => $"Nervuras{ribs}",
            SlabType.HollowCore => $"Painel alveolar {s.Product}",
            SlabType.SteelDeck => $"Steel deck {s.Product}",
            _ => $"Vigotas{ribs} {s.Product}",
        });
    }

    /// <summary>A placa do modelo é o plano médio, salvo o alinhamento do desenho (formato 52), como no IFC.</summary>
    private static RevitSlab SlabOf(Plate p)
    {
        var up = PlaneGeometry.Normal(p.Outline).Z;
        List<RevitPoint> Top(IReadOnlyList<Vector3> loop) =>
            loop.Select(q => new RevitPoint(q.X, q.Y, p.Outline[0].Z + p.Thickness / 2 + p.MidPlaneOffset * up)).ToList();
        var (lower, name) = LowerOf(p);
        return new RevitSlab(p.Id, Foundation: false, Top(p.Outline), lower > 0 ? lower + p.System!.Topping!.Value : p.Thickness, p.Material.Name)
        {
            LowerThickness = lower,
            LowerMaterial = name?.Trim() ?? "",
            ConcreteShare = lower > 0 ? ShareOf(p) : 1,
            Openings = (p.Openings ?? []).Select(Top).ToList(),
        };
    }

    // Com cálice, o colarinho com o pilar dentro, maciço, pelas medidas de fora.
    private static RevitSection PedestalSection(Foundation f)
    {
        var c = f.Outline(f.Columns[0]);
        return new($"{(f.Socket is null ? "Pilarete" : "Cálice")} {c.Ap * 100:0.#} x {c.Bp * 100:0.#} cm", "", RevitShape.Rectangle, c.Ap, c.Bp, c.Ap * c.Bp);
    }

    private static RevitSlab SlabOf(StructuralModel model, Foundation f, string material)
    {
        // O nó do primeiro pilar fica na face de cima; a armadura usa a mesma posição (ConcreteMemberDesigner.FoundationRebars).
        var node = model.GetNode(f.Columns[0].Node);
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        // Com pilarete (pilar de aço sobre aterro), o nó fica no topo dele e a face de cima hp abaixo.
        var hp = f.Pedestal(model).Height;
        RevitPoint At(double a, double b, double z) => new(node.X + f.OffsetX + a * cos - b * sin, node.Y + f.OffsetY + a * sin + b * cos, node.Z - hp + z);
        var (halfA, halfB) = (f.A / 2, f.B / 2);
        // O pilar nos eixos da sapata; sem folga gravada, a padrão da ADR 0267.
        var (ca, cb) = (-f.OffsetX * cos - f.OffsetY * sin, f.OffsetX * sin - f.OffsetY * cos);
        var margin = f.TopMargin ?? 0.025;
        var (ta, tb) = (f.Columns[0].Ap / 2 + margin, f.Columns[0].Bp / 2 + margin);
        return new RevitSlab(f.Id, Foundation: true, [At(-halfA, -halfB, 0), At(halfA, -halfB, 0), At(halfA, halfB, 0), At(-halfA, halfB, 0)], f.H, material)
        {
            Piles = f.Kind == FoundationKind.PileCap ? (f.Piles ?? []).Select(p => At(p.X, p.Y, -f.H)).ToList() : [],
            PileDiameter = f.PileDiameter ?? 0,
            Pedestal = hp > 0 ? new RevitBar(-f.Id, RevitBarKind.Column, new(node.X, node.Y, node.Z - hp), new(node.X, node.Y, node.Z), new(-sin, cos, 0), PedestalSection(f).Name, material) : null,
            EdgeThickness = f.IsSloped ? f.EdgeHeight!.Value : 0,
            Plateau = f.IsSloped ? [At(ca - ta, cb - tb, 0), At(ca + ta, cb - tb, 0), At(ca + ta, cb + tb, 0), At(ca - ta, cb + tb, 0)] : [],
        };
    }

    /// <summary>Níveis e eixos; nome repetido ou eixo sem comprimento fica de fora com aviso.</summary>
    private static void References(StructuralModel model, RevitPackage package, List<string> warnings)
    {
        void Try(Action add)
        {
            try
            {
                add();
            }
            catch (ArgumentException e)
            {
                warnings.Add(e.Message);
            }
        }

        foreach (var l in package.Levels)
            Try(() => model.AddLevel(new Level(l.Name, l.Elevation)));
        foreach (var g in package.Grids)
            Try(() => model.AddGridAxis(new GridAxis(g.Name, g.StartX, g.StartY, g.EndX, g.EndY)));
    }

    /// <summary>Giro que põe a altura da seção da barra na direção <paramref name="up"/>.</summary>
    public static double RollFor(Member member, RevitPoint up)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(up);
        var axes = new Member(member.Id, member.Start, member.End, member.Section, member.Material)
        {
            OffsetAtStart = member.OffsetAtStart,
            OffsetAtEnd = member.OffsetAtEnd,
        }.LocalAxes();
        var (y, z) = (Dot(1), Dot(2));
        double Dot(int row) => axes[row, 0] * up.X + axes[row, 1] * up.Y + axes[row, 2] * up.Z;
        if (Math.Sqrt(y * y + z * z) <= 1e-6)
            return 0;

        // z local girado de θ é −sen θ·y + cos θ·z, e y é cos θ·y + sen θ·z (Member.LocalAxes); deitado, a altura fica no −y.
        var roll = member.Section.AxisOnLocalY == SectionAxis.Y ? Math.Atan2(-z, -y) : Math.Atan2(-y, z);
        return Math.Abs(roll) < 1e-9 ? 0 : roll;
    }

    private static Member Segment(int id, Node a, Node b, Section section, Material material, RevitBar bar, bool first, bool last)
    {
        var (start, end) = (first ? ConnectionOf(bar.ReleasesAtStart) : EndConnection.Rigid, last ? ConnectionOf(bar.ReleasesAtEnd) : EndConnection.Rigid);

        // Torção solta nas duas pontas deixa a barra girar no próprio eixo; o "Pinned" do Revit solta as duas.
        if (first && last && start.Mx == 0 && end.Mx == 0)
            start = start with { Mx = EndConnection.RigidStiffness };
        return new Member(id, a, b, section, material)
        {
            RollAngle = RollFor(new Member(id, a, b, section, material), bar.Up),
            ConnectionAtStart = start,
            ConnectionAtEnd = end,
            Design = new MemberDesign { Role = bar.Kind switch { RevitBarKind.Column => MemberRole.Column, RevitBarKind.Brace => MemberRole.Brace, _ => bar.Purlin ? MemberRole.Purlin : MemberRole.Beam } },
            Placement = section.Bounds is null || bar.Justification == RevitJustification.Centroid
                ? null
                : new SectionPlacement
                {
                    Point = bar.Justification switch
                    {
                        RevitJustification.Top => InsertionPoint.TopCenter,
                        RevitJustification.Bottom => InsertionPoint.BottomCenter,
                        _ => InsertionPoint.MiddleCenter,
                    },
                },
        };
    }

    private static RevitBar BarOf(StructuralModel model, Member m, Member first, Member last)
    {
        var axes = m.LocalAxes();
        var flat = m.Section.AxisOnLocalY == SectionAxis.Y;

        // Perfil deitado: a altura da seção fica no −y local (CoreAdapters.ToCoreSection).
        var up = flat ? new RevitPoint(-axes[1, 0], -axes[1, 1], -axes[1, 2]) : new RevitPoint(axes[2, 0], axes[2, 1], axes[2, 2]);
        var role = model.EffectiveDesign(m).Role;
        var kind = role == MemberRole.Column || (role == MemberRole.Generic && Math.Abs(axes[0, 2]) > 0.999) ? RevitBarKind.Column
            : role is MemberRole.Brace or MemberRole.Tie ? RevitBarKind.Brace
            : RevitBarKind.Beam;

        // Pontas da peça: o nó que o trecho vizinho não usa. A barra segue o sentido do trecho de menor número.
        var (a, b) = (m.Start, m.End);
        var (atStart, atEnd) = (m.ConnectionAtStart, m.ConnectionAtEnd);
        if (first != last)
        {
            (Node Node, EndConnection Connection) Tip(Member end)
            {
                var free = model.PieceOf(m.Id)!.Members.Count(id => id != end.Id && Uses(model.GetMember(id), end.Start)) == 0;
                return free ? (end.Start, end.ConnectionAtStart) : (end.End, end.ConnectionAtEnd);
            }

            var (p, q) = (Tip(first), Tip(last));
            var forward = (q.Node.X - p.Node.X) * axes[0, 0] + (q.Node.Y - p.Node.Y) * axes[0, 1] + (q.Node.Z - p.Node.Z) * axes[0, 2] > 0;
            ((a, atStart), (b, atEnd)) = forward ? (p, q) : (q, p);
        }

        // O Revit centra na linha a caixa da seção; no Reação passa ali o centroide.
        var (offset, side) = (0.0, 0.0);
        if (kind != RevitBarKind.Column && m.Placement is null && m.Section.Bounds is { } box)
        {
            var (y, z) = ((box.YMin + box.YMax) / 2, (box.ZMin + box.ZMax) / 2);
            var c = new Vector3(y * axes[1, 0] + z * axes[2, 0], y * axes[1, 1] + z * axes[2, 1], y * axes[1, 2] + z * axes[2, 2]);
            var u = new Vector3(up.X, up.Y, up.Z);
            var along = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
            (offset, side) = (Math.Round(Vector3.Dot(c, u), 9), Math.Round(Vector3.Dot(c, Vector3.Cross(u, along)) / Math.Sqrt(Vector3.Dot(along, along)), 9));
        }

        return new RevitBar(m.Id, kind, PointOf(a), PointOf(b), up, NameOf(m.Section), m.Material.Name)
        {
            Offset = offset,
            Side = side,
            Justification = flat ? RevitJustification.Centroid : m.Placement?.Point switch
            {
                InsertionPoint.TopLeft or InsertionPoint.TopCenter or InsertionPoint.TopRight => RevitJustification.Top,
                InsertionPoint.MiddleLeft or InsertionPoint.MiddleCenter or InsertionPoint.MiddleRight => RevitJustification.Center,
                InsertionPoint.BottomLeft or InsertionPoint.BottomCenter or InsertionPoint.BottomRight => RevitJustification.Bottom,
                _ => RevitJustification.Centroid,
            },
            Purlin = role == MemberRole.Purlin,
            Mark = MarkOf(model, m.Id),
            ReleasesAtStart = ReleasesOf(atStart, m.Behavior),
            ReleasesAtEnd = ReleasesOf(atEnd, m.Behavior),
        };
    }

    /// <summary>
    /// Nome da peça ou, sem ele, do grupo da barra, quando é nome de prancha: uma ou duas letras e um número ("V12", "P3", "V101a"). Lances do
    /// mesmo pilar ficam num grupo, porque cada um é uma barra só.
    /// </summary>
    private static string MarkOf(StructuralModel model, int member) =>
        new[] { model.PieceOf(member)?.Name, model.MemberGroupOf(member)?.Name }
            .FirstOrDefault(n => n is not null && Mark().IsMatch(n)) ?? "";

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Z]{1,2}\d{1,4}[A-Za-z]?$")]
    private static partial System.Text.RegularExpressions.Regex Mark();

    private static bool Uses(Member m, Node n) => m.Start.Id == n.Id || m.End.Id == n.Id;

    /// <summary>Trechos da mesma barra física: mesma seção, mesmo material e mesma direção da altura.</summary>
    private static bool SameBar(Member a, Member b)
    {
        var (p, q) = (a.LocalAxes(), b.LocalAxes());
        var cos = p[2, 0] * q[2, 0] + p[2, 1] * q[2, 1] + p[2, 2] * q[2, 2];
        return a.Section == b.Section && a.Material == b.Material && a.IsPrismatic && b.IsPrismatic && Math.Abs(cos) > 0.9999;
    }

    private static EndConnection ConnectionOf(IReadOnlyList<bool>? released)
    {
        if (released is null)
            return EndConnection.Rigid;
        double K(int i) => released[i] ? 0 : EndConnection.RigidStiffness;
        return new EndConnection(K(0), K(1), K(2), K(3), K(4), K(5));
    }

    private static bool[]? ReleasesOf(EndConnection c, MemberBehavior behavior)
    {
        var r = c.Stiffnesses.Select(k => k == 0).ToArray();
        if (behavior == MemberBehavior.Truss)
            (r[4], r[5]) = (true, true);
        return r.Any(x => x) ? r : null;
    }

    /// <summary>Perfil pela designação métrica, pela em polegadas ("W18X55") ou do cadastro do usuário.</summary>
    public static CatalogProfile? ProfileOf(string name) => ProfileCatalogs.FindAll(name).FirstOrDefault() ?? RevitTypeMap.Find(name) ?? OfUser(RevitTypeMap.BaseName(name));

    private static CatalogProfile? OfUser(string name) => ProfileCatalogs.User is { } user && user.TryFind(name, out var profile) ? profile : null;

    /// <summary>Cotas do tipo do Revit a mais de 3% das do catálogo: o nome do tipo diz uma coisa e a geometria, outra.</summary>
    private static string Differences(RevitSection s, CatalogProfile profile, Section section)
    {
        // Família do template: pelos parâmetros dela, sem os raios, que vêm repetidos de outra bitola.
        var own = RevitTypeMap.TemplateFamilies.TryGetValue(s.Family, out var map)
            ? RevitTypeMap.TypeFor(profile, map).Parameters.Where(v => v.Key is not ("r" or "R") && s.Parameters.TryGetValue(v.Key, out var drawn) && Off(drawn, v.Value))
                .Select(v => $"{(v.Key == "t" ? "espessura" : v.Key)} {s.Parameters[v.Key] * 1000:0.##} e {v.Value * 1000:0.##} mm")
            : [];
        // Na seção dupla as cotas gerais do tipo não são as do perfil de cada peça.
        var simple = section.Profile?.Arrangement is null ? Bounds(s, profile) : [];
        return string.Join("; ", own.Concat(simple).Concat(AreaDifference(s, section) is { } area ? [area] : []));
    }

    private static bool Off(double value, double expected) => value > 0 && expected > 0 && Math.Abs(value / expected - 1) > 0.03;

    /// <summary>Área do tipo no Revit a mais de 3% da lida: o peso próprio também sai diferente.</summary>
    private static string? AreaDifference(RevitSection s, Section section) =>
        Off(s.Area, section.Area) ? $"área {s.Area * 1e4:0.##} e {section.Area * 1e4:0.##} cm²" : null;

    [GeneratedRegex(@"^\s*(\d+)\s*[x×]\s*(\d+)\s*(?:mm)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SizeInName();

    private static IEnumerable<string> Bounds(RevitSection s, CatalogProfile profile)
    {
        var (width, height) = profile.ToCoreSection().Bounds is { } b ? (b.YMax - b.YMin, b.ZMax - b.ZMin) : (0, 0);
        double Dim(string key) => profile.Dimensions.TryGetValue(key, out var mm) ? mm / 1000 : 0;
        return new[] { ("altura", s.Height, height), ("largura", s.Width, width), ("mesa", s.FlangeThickness, Dim("tf")), ("alma", s.WebThickness, Dim("tw")) }
            .Where(x => Off(x.Item2, x.Item3))
            .Select(x => $"{x.Item1} {x.Item2 * 1000:0.##} e {x.Item3 * 1000:0.##} mm");
    }

    /// <summary>Seção pelo nome no catálogo; senão pelas cotas (retângulo e círculo) ou pelas propriedades do Revit.</summary>
    private static Section? SectionOf(RevitSection s, bool timber)
    {
        if (ProfileOf(s.Name) is { } profile)
            return profile.ToCoreSection();
        if (s.Shape == RevitShape.Rectangle && s.Width > 0 && s.Height > 0)
            return ConcreteSections.Create(timber ? ProfileShape.TimberRectangle : ProfileShape.ConcreteRectangle, Millimeters(("b", s.Width), ("h", s.Height))).ToCoreSection();
        if (s.Shape == RevitShape.Round && s.Height > 0)
            return ConcreteSections.Create(timber ? ProfileShape.TimberCircle : ProfileShape.ConcreteCircle, Millimeters(("d", s.Height))).ToCoreSection();
        if (!IsConsistent(s))
        {
            if (!(s.Width > 0 && s.FlangeThickness > 0 && s.WebThickness > 0))
                return null;
            var i = ConcreteSections.Create(ProfileShape.ParallelFlangeI,
                Millimeters(("d", s.Height), ("bf", s.Width), ("tw", s.WebThickness), ("tf", s.FlangeThickness))).ToCoreSection();
            return new Section(s.Name, i.Area, i.InertiaY, i.InertiaZ, i.TorsionConstant, WarpingConstant: i.WarpingConstant) { AxisOnLocalY = SectionAxis.X };
        }

        return s.Area > 0 && s.StrongInertia > 0 && s.WeakInertia > 0 && s.Torsion > 0
            ? new Section(s.Name, s.Area, s.StrongInertia, s.WeakInertia, s.Torsion, WarpingConstant: s.Warping) { AxisOnLocalY = SectionAxis.X }
            : null;
    }

    /// <summary>
    /// Inércia possível para a área e a altura. O raio de giração não passa de h/2, e os perfis de aço ficam perto de
    /// 0,4h; abaixo de 0,2h a inércia é de outro tipo, como nas famílias W do modelo de exemplo do Revit 2026.
    /// </summary>
    private static bool IsConsistent(RevitSection s)
    {
        if (!(s.Area > 0 && s.StrongInertia > 0 && s.Height > 0) || s.Shape != RevitShape.Other)
            return true;
        var ratio = s.StrongInertia / (s.Area * s.Height * s.Height);
        return ratio is > 0.04 and < 0.25 || (s.Width > s.Height && s.StrongInertia < 0.25 * s.Area * s.Width * s.Width && ratio >= 0.25);
    }

    private static Dictionary<string, double> Millimeters(params (string Name, double Meters)[] dims) =>
        dims.ToDictionary(d => d.Name, d => Math.Round(d.Meters * 1000, 3));

    /// <summary>Aço e madeira pelo nome na biblioteca, concreto pelo fck; senão, as propriedades do Revit.</summary>
    private static Material? MaterialOf(RevitMaterial m)
    {
        var name = RevitNames.MaterialKey(m.Name);
        var steel = m.Kind is RevitMaterialKind.Steel or RevitMaterialKind.Other
            ? SteelGrades.All.OrderByDescending(g => g.Name.Length).FirstOrDefault(g => name.Contains(RevitNames.MaterialKey(g.Name)))
            : null;
        if (steel is not null)
            return steel.ToCoreMaterial();
        var concrete = m.Kind is RevitMaterialKind.Concrete or RevitMaterialKind.PrecastConcrete;
        if (concrete && m.Fck is >= 20 and <= 90)
            return Concrete.FromFck(Math.Round(m.Fck, 1)).ToCoreMaterial(m.Kind == RevitMaterialKind.PrecastConcrete);
        if (!(m.ElasticModulus > 0) || !(m.ShearModulus > 0))
            return null;
        return new Material(m.Name, m.ElasticModulus, m.UnitWeight, m.ShearModulus, m.ThermalExpansion, m.UnitWeight / 9.80665)
        {
            Kind = m.Kind switch
            {
                RevitMaterialKind.Steel => MaterialKind.Steel,
                RevitMaterialKind.Concrete => MaterialKind.CastInPlaceConcrete,
                RevitMaterialKind.PrecastConcrete => MaterialKind.PrecastConcrete,
                RevitMaterialKind.Timber => MaterialKind.Timber,
                RevitMaterialKind.Aluminum => MaterialKind.Aluminum,
                _ => MaterialKind.Unspecified,
            },
        };
    }

    /// <summary>Nome no Revit: o do perfil e, no caixão e na cantoneira dupla, com o símbolo do template, que a volta reconhece.</summary>
    private static string NameOf(Section s) => s.Profile switch
    {
        { Arrangement: null } p => p.Designation,
        { Second: null, Arrangement: { } a } p when Symbols.TryGetValue(a, out var symbol) && RevitTypeMap.Arrangement(s.Name).ToString() != a => $"{symbol} {p.Designation}",
        _ => s.Name,
    };

    private static readonly Dictionary<string, string> Symbols = new()
    {
        [nameof(CompositeArrangement.DoubleBox)] = "▢",
        [nameof(CompositeArrangement.DoubleTee)] = "└ ┘",
    };

    private static RevitSection SectionTo(Section s)
    {
        var profile = ProfileCatalogs.FindAll(NameOf(s)).FirstOrDefault() ?? OfUser(NameOf(s));
        var shape = profile?.Shape switch
        {
            ProfileShape.ConcreteRectangle or ProfileShape.TimberRectangle => RevitShape.Rectangle,
            ProfileShape.ConcreteCircle or ProfileShape.TimberCircle or ProfileShape.RoundBar => RevitShape.Round,
            _ => RevitShape.Other,
        };
        var flat = s.AxisOnLocalY == SectionAxis.Y;
        var (y, z) = s.Bounds is { } b ? (b.YMax - b.YMin, b.ZMax - b.ZMin) : (0, 0);

        // Seção digitada ("Retângulo 0,3 x 0,3") não está no catálogo: a área e a inércia dizem se é cheia.
        bool Is(double value, double expected) => expected > 0 && Math.Abs(value / expected - 1) < 1e-3;
        if (profile is null && Is(s.Area, y * z) && Is(s.InertiaY, y * z * z * z / 12) && Is(s.InertiaZ, z * y * y * y / 12))
            shape = RevitShape.Rectangle;
        else if (profile is null && Is(y, z) && Is(s.Area, Math.PI * z * z / 4) && Is(s.InertiaY, Math.PI * z * z * z * z / 64))
            shape = RevitShape.Round;
        return new RevitSection(NameOf(s), "", shape, flat ? z : y, flat ? y : z, s.Area, flat ? s.InertiaZ : s.InertiaY, flat ? s.InertiaY : s.InertiaZ,
            s.TorsionConstant, s.WarpingConstant)
        {
            Alias = profile?.Alias ?? "",
            Recipes = RecipesOf(s),
            FlangeThickness = I("tf"),
            WebThickness = I("tw"),
        };

        // Só o I de catálogo: com as espessuras o add-in cria o tipo W que falta.
        double I(string dimension) => profile is { Shape: ProfileShape.ParallelFlangeI } && s.Profile?.Arrangement is null ? profile.Dimensions.GetValueOrDefault(dimension) / 1000 : 0;
    }

    /// <summary>Famílias do template que fazem o perfil, pelo formato e pela disposição (simples, caixão ou dupla).</summary>
    private static List<RevitTypeRecipe> RecipesOf(Section s)
    {
        if (s.Profile is null or { Second: not null } || (ProfileCatalogs.FindAll(s.Profile.Designation).FirstOrDefault() ?? OfUser(s.Profile.Designation)) is not { } profile)
            return [];
        var centroid = profile.Properties;
        (string Family, (string, double)[] Centroid)? recipe = (profile.Shape, s.Profile.Arrangement) switch
        {
            (ProfileShape.ColdFormedChannel, null) => ("Perfil Tipo U - Simples", [("ey", centroid.CentroidX)]),
            (ProfileShape.ColdFormedChannel, nameof(CompositeArrangement.DoubleBox)) => ("Perfil Tipo U- Duplo Caixão", [("ey", centroid.CentroidX)]),
            (ProfileShape.ColdFormedLippedChannel, null) => ("Perfil Tipo C - Simples", [("ey", centroid.CentroidX)]),
            (ProfileShape.ColdFormedLippedZ, null) => ("Perfil Tipo Z - Simples", []),
            (ProfileShape.Angle, null) when !profile.Dimensions.ContainsKey("a") => ("Cantoneira - Simples", [("x", centroid.CentroidX), ("y", centroid.CentroidY)]),
            (ProfileShape.Angle, nameof(CompositeArrangement.DoubleTee)) when !profile.Dimensions.ContainsKey("a") => ("Cantoneira - Dupla",
                s.Profile.Data?.GetValueOrDefault(nameof(CompositeData.Separation)) is > 0 and var gap
                    // Separação em mm; na família o parâmetro é de cada cantoneira até o meio (medido no Revit em 26/12: 8 mm deram vão de 16).
                    ? [("y", centroid.CentroidY), ("Distancia entre Perfis", gap / 2000), ("x", profile.Dimensions["b"] / 1000 + gap / 2000)]
                    : [("y", centroid.CentroidY)]),
            _ => null,
        };
        if (recipe is not { } found)
            return [];

        // Raios e centroide entram ao criar, mas não identificam o tipo: no template eles vêm repetidos de outra bitola.
        var values = RevitTypeMap.TypeFor(profile, RevitTypeMap.TemplateFamilies[found.Family]).Parameters;
        return
        [
            new RevitTypeRecipe(found.Family, values.Where(v => v.Key is not ("r" or "R")).ToDictionary())
            {
                Derived = values.Where(v => v.Key is "r" or "R").Select(v => (v.Key, v.Value)).Concat(found.Centroid).ToDictionary(v => v.Item1, v => v.Item2),
            },
        ];
    }

    private static RevitMaterial MaterialTo(Material m) => new(
        m.Name,
        m.Kind switch
        {
            MaterialKind.Steel => RevitMaterialKind.Steel,
            MaterialKind.CastInPlaceConcrete => RevitMaterialKind.Concrete,
            MaterialKind.PrecastConcrete => RevitMaterialKind.PrecastConcrete,
            MaterialKind.Timber => RevitMaterialKind.Timber,
            MaterialKind.Aluminum => RevitMaterialKind.Aluminum,
            _ => RevitMaterialKind.Other,
        },
        m.ElasticModulus, m.ShearModulus, m.UnitWeight, m.ThermalExpansion,
        // O modelo não guarda o fck: vem do nome que Concrete dá ("C30").
        m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && m.Name.StartsWith('C')
            && double.TryParse(m.Name.AsSpan(1), System.Globalization.CultureInfo.CurrentCulture, out var fck) ? fck : 0)
    {
        // O modelo também não guarda a resistência do aço: vem da biblioteca, pelo nome.
        Fy = GradeOf(m)?.Fy ?? 0,
        Fu = GradeOf(m)?.Fu ?? 0,
    };

    private static SteelGrade? GradeOf(Material m) => SteelGrades.All.FirstOrDefault(g => RevitNames.MaterialKey(g.Name) == RevitNames.MaterialKey(m.Name));

    private static RevitPoint PointOf(Node n) => new(n.X, n.Y, n.Z);

    /// <summary>Posição do ponto ao longo da barra (m) se ele cai sobre o eixo, longe das pontas; senão, nulo.</summary>
    private static double? Along(RevitPoint a, RevitPoint b, RevitPoint n)
    {
        var (dx, dy, dz) = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var (px, py, pz) = (n.X - a.X, n.Y - a.Y, n.Z - a.Z);
        var t = (px * dx + py * dy + pz * dz) / length;
        if (t <= Tolerance || t >= length - Tolerance)
            return null;
        var off = Math.Sqrt(Math.Max(0, px * px + py * py + pz * pz - t * t));
        return off <= Tolerance ? t : null;
    }

    /// <summary>Junta pontas próximas num nó, procurando nas células vizinhas para não separar as que caem na divisa.</summary>
    private sealed class NodeFinder(StructuralModel model)
    {
        private readonly Dictionary<(long, long, long), List<Node>> _cells = [];

        public Node At(RevitPoint p)
        {
            if (Find(p) is { } found)
                return found;
            var node = model.AddNode(model.Nodes.Count + 1, p.X, p.Y, p.Z);
            var key = Cell(p);
            if (!_cells.TryGetValue(key, out var list))
                _cells[key] = list = [];
            list.Add(node);
            return node;
        }

        public Node? Find(RevitPoint p)
        {
            var (x, y, z) = Cell(p);
            return (from i in new[] { x - 1, x, x + 1 }
                    from j in new[] { y - 1, y, y + 1 }
                    from k in new[] { z - 1, z, z + 1 }
                    where _cells.ContainsKey((i, j, k))
                    from n in _cells[(i, j, k)]
                    let d = PointOf(n).DistanceTo(p)
                    where d <= Tolerance
                    orderby d
                    select n).FirstOrDefault();
        }

        private static (long, long, long) Cell(RevitPoint p) =>
            ((long)Math.Floor(p.X / Tolerance), (long)Math.Floor(p.Y / Tolerance), (long)Math.Floor(p.Z / Tolerance));
    }
}
