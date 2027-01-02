using GeometryGym.Ifc;

namespace Reacao.Interop.Ifc;

/// <summary>Pavimento do IFC de arquitetura: nome, cota (m) e prefixo das camadas das linhas dele.</summary>
public sealed record IfcPlanStorey(string Name, double Elevation);

/// <summary>Linha da planta cortada (m, no sistema do projeto), com a camada "pavimento · classe" e a cor 0xRRGGBB.</summary>
public sealed record IfcPlanLine(double X1, double Y1, double X2, double Y2, string Layer, uint Color)
{
    /// <summary>Identificador do elemento no IFC (GlobalId), para comparar duas versões do arquivo.</summary>
    public string? Element { get; init; }

    /// <summary>Nome do elemento ("Parede 3") ou, sem nome, a classe.</summary>
    public string? ElementName { get; init; }
}

/// <summary>Elemento que mudou entre duas versões do IFC: classe, nome e o pavimento (na versão nova; na antiga, se saiu).</summary>
public sealed record IfcPlanChange(string Storey, string Class, string Name);

/// <summary>
/// Comparação de duas versões do IFC de arquitetura pelo GlobalId: elementos novos, que saíram e que mudaram de forma ou
/// de lugar no corte. As linhas vão em camadas próprias "pavimento · Revisão: novo/alterado/removido" para a máscara.
/// </summary>
public sealed record IfcPlanRevision(IReadOnlyList<IfcPlanChange> Added, IReadOnlyList<IfcPlanChange> Removed, IReadOnlyList<IfcPlanChange> Changed,
    IReadOnlyList<IfcPlanLine> Lines)
{
    public bool IsEmpty => Added.Count == 0 && Removed.Count == 0 && Changed.Count == 0;

    /// <summary>Camadas das linhas da revisão (com o pavimento na frente).</summary>
    public const string NewLayer = "Revisão: novo", ChangedLayer = "Revisão: alterado", RemovedLayer = "Revisão: removido";

    /// <summary>Compara a versão anterior com a nova; elementos sem GlobalId ficam fora.</summary>
    public static IfcPlanRevision Compare(IfcPlan before, IfcPlan after)
    {
        static Dictionary<string, List<IfcPlanLine>> ById(IfcPlan p) => p.Lines.Where(l => l.Element is not null)
            .GroupBy(l => l.Element!).ToDictionary(g => g.Key, g => g.ToList());
        // Forma no corte, ao milímetro e sem depender do sentido nem da ordem dos trechos.
        static string Shape(List<IfcPlanLine> lines) => string.Join("|", lines.Select(l =>
        {
            var (a, b) = ((Math.Round(l.X1, 3), Math.Round(l.Y1, 3)), (Math.Round(l.X2, 3), Math.Round(l.Y2, 3)));
            return a.CompareTo(b) <= 0 ? $"{a}{b}" : $"{b}{a}";
        }).Order(StringComparer.Ordinal));
        static IfcPlanChange Change(List<IfcPlanLine> lines)
        {
            var parts = lines[0].Layer.Split(" · ");
            return new IfcPlanChange(parts[0], parts.Length > 1 ? parts[1] : "", lines[0].ElementName ?? "");
        }

        static IEnumerable<IfcPlanLine> Mark(List<IfcPlanLine> lines, string kind, uint color) =>
            lines.Select(l => l with { Layer = IfcPlan.Layer(l.Layer.Split(" · ")[0], kind), Color = color });

        var (old, now) = (ById(before), ById(after));
        var (added, removed, changed, marked) = (new List<IfcPlanChange>(), new List<IfcPlanChange>(), new List<IfcPlanChange>(), new List<IfcPlanLine>());
        foreach (var (id, lines) in now)
        {
            if (!old.TryGetValue(id, out var was))
            {
                added.Add(Change(lines));
                marked.AddRange(Mark(lines, NewLayer, 0x2E9E44));
            }
            else if (Shape(was) != Shape(lines))
            {
                changed.Add(Change(lines));
                marked.AddRange(Mark(lines, ChangedLayer, 0xE08A00));
            }
        }

        foreach (var (id, lines) in old.Where(x => !now.ContainsKey(x.Key)))
        {
            removed.Add(Change(lines));
            marked.AddRange(Mark(lines, RemovedLayer, 0xD03030));
        }

        return new IfcPlanRevision(added, removed, changed, marked);
    }
}

/// <summary>
/// Eixo de uma parede reta no corte (m): a linha do meio da espessura, de ponta a ponta, sem descontar portas e janelas.
/// </summary>
public sealed record IfcPlanWall(string Storey, string? Element, double X1, double Y1, double X2, double Y2, double Thickness)
{
    public double Length => double.Hypot(X2 - X1, Y2 - Y1);

    /// <summary>Pilar que a arquitetura desenhou como parede: tão curto quanto a espessura.</summary>
    public bool IsPillar => Length <= 1.25 * Thickness;

    /// <summary>Altura da parede (m), da base ao topo da forma; zero quando não se sabe.</summary>
    public double Height { get; init; }

    /// <summary>Cota da base da parede (m, no sistema do projeto).</summary>
    public double Base { get; init; }

    /// <summary>Portas e janelas da parede, ao longo do eixo a partir de (X1; Y1).</summary>
    public IReadOnlyList<IfcPlanOpening> Openings { get; init; } = [];

    /// <summary>Pset_WallCommon.LoadBearing da parede ou do tipo dela; nulo quando o arquivo não diz.</summary>
    public bool? LoadBearing { get; init; }

    /// <summary>Pset_WallCommon.IsExternal da parede ou do tipo dela; nulo quando o arquivo não diz.</summary>
    public bool? IsExternal { get; init; }

    /// <summary>Nome do tipo da parede (IfcWallType ou ObjectType), para o usuário reconhecer; nulo sem tipo.</summary>
    public string? TypeName { get; init; }
}

/// <summary>
/// Face do elemento em 3D (m, no sistema do projeto), para o IFC de fundo transparente na vista 3D: camada "pavimento ·
/// classe", cor 0xRRGGBB, contorno externo e a cota do piso do pavimento dele.
/// </summary>
public sealed record IfcPlanFace(string Layer, uint Color, IReadOnlyList<double[]> Points, double Floor);

/// <summary>Vão de porta ou janela numa parede (m): trecho do eixo (de <paramref name="From"/> a <paramref name="To"/>), topo e peitoril acima da base da parede.</summary>
public sealed record IfcPlanOpening(double From, double To, double Top, double Bottom = 0)
{
    /// <summary>Rasgo para viga ou forro: sem porta nem janela, longe do piso ou baixo demais para passar, num arquivo que diz as esquadrias.</summary>
    public bool Cutout { get; init; }
}

/// <summary>Planta cortada do IFC: pavimentos em ordem de cota, linhas e avisos do que não foi desenhado.</summary>
public sealed record IfcPlan(IReadOnlyList<IfcPlanStorey> Storeys, IReadOnlyList<IfcPlanLine> Lines, IReadOnlyList<string> Warnings)
{
    /// <summary>Camada dos eixos das paredes (com o pavimento na frente); a máscara a importa oculta.</summary>
    public const string AxesLayer = "Eixos das paredes";

    /// <summary>Eixos das paredes retas, por pavimento (também desenhados na camada <see cref="AxesLayer"/>).</summary>
    public IReadOnlyList<IfcPlanWall> Walls { get; init; } = [];

    /// <summary>Faces 3D dos elementos (sem recortar as aberturas), para a vista 3D.</summary>
    public IReadOnlyList<IfcPlanFace> Faces { get; init; } = [];

    /// <summary>
    /// Deslocamento (m) já somado a todas as coordenadas, para trazer um IFC em coordenadas geográficas para perto da
    /// origem; zero quando o desenho já estava perto. Ponto do arquivo = ponto da planta − deslocamento.
    /// </summary>
    public (double X, double Y) Offset { get; init; }

    /// <summary>Camada de uma linha do pavimento: "pavimento · classe".</summary>
    public static string Layer(string storey, string ifcClass) => storey + " · " + ifcClass;
}

/// <summary>
/// Lê um IFC de arquitetura (ou de outra disciplina) como planta de referência para lançar a estrutura por cima: cada
/// elemento é cortado por um plano horizontal 1,20 m acima do piso do pavimento dele (no meio da altura, quando o
/// elemento fica todo abaixo ou acima do corte, como lajes e vigas), como na planta de arquitetura. Só desenho: nada vira
/// barra, nó ou carga.
/// </summary>
public static class IfcPlanCut
{
    /// <summary>Altura do corte acima do piso do pavimento (m), a usual das plantas de arquitetura.</summary>
    public const double CutHeight = 1.2;

    private const string NoStorey = "Sem pavimento";

    /// <summary>Distância da origem (m) acima da qual o desenho é trazido para perto dela.</summary>
    public const double FarAway = 10_000;

    /// <param name="offset">
    /// Deslocamento a usar num IFC longe da origem (o de outro IFC da mesma obra, para os dois ficarem alinhados); sem ele,
    /// vale o ponto do terreno (IfcSite), o mesmo em todos os arquivos da obra, ou o canto do desenho arredondado ao quilômetro.
    /// </param>
    public static IfcPlan Read(string text, (double X, double Y)? offset = null)
    {
        DatabaseIfc db;
        using (var reader = new StringReader(IfcImporter.Normalized(text)))
            db = new DatabaseIfc(reader);
        var warnings = new List<string>();
        var length = IfcImporter.Units(db, warnings).Length;

        // Pavimento de cada elemento: o que o contém, ou o do elemento de que ele é parte (parede-cortina, escada).
        var storeys = db.OfType<IfcBuildingStorey>().Select(s => (Storey: s, Elevation: Elevation(s) * length))
            .OrderBy(s => s.Elevation).ToList();
        // Cota do pavimento no arquivo (Elevation) contra a da geometria (posicionamento): no Esplanades o terreno sobe 14,3 m
        // e as peças ficam 14,3 m acima das cotas dos pavimentos, e nenhuma parede chegava ao piso do corte. A geometria desce.
        var dz = storeys.Where(s => s.Storey.ObjectPlacement is not null)
            .Select(s => IfcImporter.Placement(s.Storey.ObjectPlacement)([0, 0, 0])[2] * length - s.Elevation).OrderBy(v => v).ToList() is { Count: > 0 } diffs
            ? diffs[diffs.Count / 2] : 0;
        if (Math.Abs(dz) < 1e-6)
            dz = 0;
        double[] Down(double[] p)
        {
            p[2] -= dz;
            return p;
        }

        string Name(IfcBuildingStorey s) => string.IsNullOrWhiteSpace(s.Name) ? $"Pavimento {storeys.FindIndex(x => x.Storey == s) + 1}" : s.Name.Trim();
        IfcBuildingStorey? StoreyOf(IfcObjectDefinition o)
        {
            for (var guard = 0; o is not null && guard < 32; guard++)
            {
                if (o is IfcBuildingStorey s)
                    return s;
                // Contido num ambiente ou no terreno: sobe por ele até o pavimento.
                if (o is IfcElement { ContainedInStructure.RelatingStructure: { } container })
                    o = container;
                else if (o.Decomposes?.RelatingObject is { } parent)
                    o = parent;
                else
                    return null;
            }

            return null;
        }

        var lines = new List<IfcPlanLine>();
        var walls = new List<IfcPlanWall>();
        var solids = new List<IfcPlanFace>();
        var filled = db.OfType<IfcRelFillsElement>().Any();
        var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var element in db.OfType<IfcElement>())
        {
            if (element is IfcFeatureElementSubtraction or IfcVirtualElement || element.Representation is null)
                continue;
            var faces = new List<List<List<double[]>>>();
            var cutters = new List<List<List<List<double[]>>>>();
            var clips = new List<(List<List<List<double[]>>> Part, HalfSpace Space)>();
            var place = IfcImporter.Placement(element.ObjectPlacement);
            foreach (var rep in element.Representation.Representations.Where(r => r.RepresentationIdentifier is "Body" or "Facetation" or null or ""))
                foreach (var item in rep.Items)
                    Collect(item, p => Down(Scale(place(p), length)), faces, skipped, cutters, clips);
            if (faces.Count == 0)
                continue;

            var storey = StoreyOf(element);
            var floor = storey is null ? 0 : storeys.First(s => s.Storey == storey).Elevation;
            var zs = faces.SelectMany(f => f).SelectMany(l => l).Select(p => p[2]).ToList();
            var (zMin, zMax) = (zs.Min(), zs.Max());
            var cut = floor + CutHeight;
            // Elemento todo abaixo ou acima do corte (laje, viga, sapata): corte no meio da altura dele, para aparecer.
            if (cut <= zMin || cut >= zMax)
                cut = (zMin + zMax) / 2;
            var layer = IfcPlan.Layer(storey is null ? NoStorey : Name(storey), element.StepClassName);
            var color = Color(element);
            var holes3D = new List<List<double[]>>();
            var segments = faces.SelectMany(f => Cut(f, cut)).ToList();
            // Parede que começa acima do corte (sanca, testeira, fechamento sobre o forro) não desce ao piso: fica no desenho,
            // mas não tem eixo, para a proposta não pôr viga nem pilar sobre ela (no Duplex, pilar no meio da sala).
            var axis = element is IfcWall && zMin < floor + CutHeight ? Axis(segments) : null;
            var openings = new List<IfcPlanOpening>();
            // Parede aparada pelo telhado (semiespaço): faces aparadas no 3D (no corte o semiespaço entra como recorte por sólido,
            // abaixo); altura e eixo continuam os da extrusão, para a proposta não mudar.
            if (clips.Count > 0)
                faces = Apply(faces, clips);

            // Recortes booleanos da própria forma, depois do eixo (o eixo continua o da extrusão, até o encontro das paredes)
            foreach (var cutter in cutters)
                if (cutter.SelectMany(f => Cut(f, cut)).ToList() is { Count: > 0 } trim)
                    segments = Trim(segments, trim);

            // Aberturas (porta, janela) cortadas no mesmo plano: a parede para no vão e fecha nos batentes.
            foreach (var opening in element.HasOpenings.Select(v => v.RelatedOpeningElement).Where(o => o?.Representation is not null))
            {
                var holeFaces = new List<List<List<double[]>>>();
                var at = IfcImporter.Placement(opening.ObjectPlacement);
                foreach (var rep in opening.Representation.Representations)
                    foreach (var item in rep.Items)
                        Collect(item, p => Down(Scale(at(p), length)), holeFaces, skipped);
                holes3D.Add(holeFaces.SelectMany(f => f).SelectMany(l => l).ToList());
                var hole = holeFaces.SelectMany(f => Cut(f, cut)).ToList();
                if (hole.Count > 0)
                    segments = Subtract(segments, hole);
                if (axis is { } w && holeFaces.Count > 0)
                {
                    var len = double.Hypot(w.X2 - w.X1, w.Y2 - w.Y1);
                    var pts = holeFaces.SelectMany(f => f).SelectMany(l => l).ToList();
                    var along = pts.Select(p => ((p[0] - w.X1) * (w.X2 - w.X1) + (p[1] - w.Y1) * (w.Y2 - w.Y1)) / len).ToList();
                    // abertura que não chega à altura do corte (basculante alto) também conta: o que importa é o topo
                    var (from, to) = (Math.Max(along.Min(), 0), Math.Min(along.Max(), len));
                    if (to - from > 0.05)
                        {
                        var (sill, top) = (Math.Max(pts.Min(p => p[2]) - zMin, 0), pts.Max(p => p[2]) - zMin);
                        // sem esquadria, só é passagem a que sai do piso e tem altura de porta
                        var passage = sill <= 0.3 && top - sill >= 1.8;
                        openings.Add(new IfcPlanOpening(from, to, top, sill) { Cutout = filled && !passage && opening is IfcOpeningElement { HasFillings.Count: 0 } });
                    }
                }
            }

            // Faces do 3D: o contorno externo de cada face, com os vãos de porta e janela vazados nas faces verticais retangulares
            // (parede), para a viga que passa pela janela aparecer. Face com furo próprio (B-rep) fica cheia.
            foreach (var f in faces.Where(f => f.Count > 0 && f[0].Count >= 3))
                solids.AddRange(Pierce(f[0], holes3D).Select(piece => new IfcPlanFace(layer, color, piece, floor)));

            if (axis is { } ax)
            {
                var wall = new IfcPlanWall(storey is null ? NoStorey : Name(storey), element.GlobalId, ax.X1, ax.Y1, ax.X2, ax.Y2, ax.Thickness)
                {
                    Height = zMax - zMin,
                    Base = zMin,
                    Openings = openings,
                    LoadBearing = Flag(element, "LoadBearing"),
                    IsExternal = Flag(element, "IsExternal"),
                    TypeName = (element.IsTypedBy?.RelatingType?.Name ?? element.ObjectType) is { } tn && !string.IsNullOrWhiteSpace(tn) ? tn.Trim() : null,
                };
                walls.Add(wall);
                lines.Add(new IfcPlanLine(wall.X1, wall.Y1, wall.X2, wall.Y2, IfcPlan.Layer(wall.Storey, IfcPlan.AxesLayer), 0x6080C0));
            }

            foreach (var (a, b) in segments)
                lines.Add(new IfcPlanLine(a[0], a[1], b[0], b[1], layer, color)
                {
                    Element = element.GlobalId,
                    ElementName = string.IsNullOrWhiteSpace(element.Name) ? element.StepClassName : element.Name.Trim(),
                });
        }

        if (dz != 0)
            warnings.Add($"As peças do IFC estavam {dz:0.###} m acima das cotas dos pavimentos (terreno ou edifício posicionado acima do zero): desceram para casar com os pavimentos.");
        foreach (var (kind, count) in skipped)
            warnings.Add($"{count} forma(s) {kind} não desenhada(s) na planta de referência.");

        // Coordenadas geográficas (UTM a milhares de km): o desenho longe do modelo e com pouca precisão no 3D. Tudo anda junto
        // (linhas, paredes, faces), para a proposta de estrutura e a interferência continuarem casando com o desenho.
        var shift = (X: 0.0, Y: 0.0);
        if (lines.Count > 0)
        {
            var (cx, cy) = ((lines.Min(l => Math.Min(l.X1, l.X2)) + lines.Max(l => Math.Max(l.X1, l.X2))) / 2,
                (lines.Min(l => Math.Min(l.Y1, l.Y2)) + lines.Max(l => Math.Max(l.Y1, l.Y2))) / 2);
            if (double.Hypot(cx, cy) > FarAway)
            {
                var site = db.OfType<IfcSite>().Select(x => IfcImporter.Placement(x.ObjectPlacement)([0, 0, 0])).Select(q => (X: q[0] * length, Y: q[1] * length))
                    .FirstOrDefault(q => double.Hypot(cx - q.X, cy - q.Y) < FarAway);
                var (ox, oy) = offset ?? (site != default ? site : (Math.Floor(lines.Min(l => Math.Min(l.X1, l.X2)) / 1000) * 1000,
                    Math.Floor(lines.Min(l => Math.Min(l.Y1, l.Y2)) / 1000) * 1000));
                shift = (-ox, -oy);
                for (var i = 0; i < lines.Count; i++)
                    lines[i] = lines[i] with { X1 = lines[i].X1 - ox, Y1 = lines[i].Y1 - oy, X2 = lines[i].X2 - ox, Y2 = lines[i].Y2 - oy };
                for (var i = 0; i < walls.Count; i++)
                    walls[i] = walls[i] with { X1 = walls[i].X1 - ox, Y1 = walls[i].Y1 - oy, X2 = walls[i].X2 - ox, Y2 = walls[i].Y2 - oy };
                foreach (var point in solids.SelectMany(f => f.Points).Distinct(ReferenceEqualityComparer.Instance).Cast<double[]>())
                    (point[0], point[1]) = (point[0] - ox, point[1] - oy);
                warnings.Insert(0, $"IFC em coordenadas geográficas: o desenho foi trazido para perto da origem, deslocado de "
                    + $"{-ox:0.###} m em x e {-oy:0.###} m em y ({(offset is not null ? "o mesmo do outro IFC da obra" : site != default ? "o ponto do terreno, IfcSite" : "canto do desenho arredondado ao quilômetro")}).");
            }
        }

        if (lines.Count == 0)
            warnings.Add("O arquivo não tem elementos com forma que o Reação saiba cortar (extrusão, malha de faces ou B-rep facetado).");
        return new IfcPlan(storeys.Select(s => new IfcPlanStorey(Name(s.Storey), s.Elevation)).ToList(), lines, warnings) { Walls = walls, Faces = solids, Offset = shift };
    }

    /// <summary>Propriedade booleana do Pset_WallCommon na própria parede (vale primeiro) ou no tipo dela.</summary>
    private static bool? Flag(IfcElement element, string name)
    {
        var own = element.IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>();
        var type = element.IsTypedBy?.RelatingType?.HasPropertySets.OfType<IfcPropertySet>() ?? [];
        return own.Concat(type).Where(x => x.Name == "Pset_WallCommon").SelectMany(x => x.HasProperties.Values).OfType<IfcPropertySingleValue>()
            .Where(p => p.Name == name).Select(p => p.NominalValue?.Value is bool b ? b : (bool?)null).FirstOrDefault(b => b is not null);
    }

    /// <summary>Faixa de espessura que conta como parede (m): abaixo é revestimento ou shaft, acima o corte não tem eixo único.</summary>
    private const double MinWallThickness = 0.06, MaxWallThickness = 0.6;

    /// <summary>
    /// Eixo de parede reta pelo contorno do corte: direção do maior trecho, extensão das pontas nela e meio da espessura.
    /// Nulo quando o contorno não é de parede reta (espessura grande, ou contorno mais largo que comprido).
    /// shortcut: parede curva ou em L numa peça só fica sem eixo; dividir pelo contorno quando aparecer em modelo real.
    /// </summary>
    internal static (double X1, double Y1, double X2, double Y2, double Thickness)? Axis(List<(double[] A, double[] B)> segments)
    {
        if (segments.Count == 0)
            return null;
        var (a0, b0) = segments.MaxBy(x => double.Hypot(x.B[0] - x.A[0], x.B[1] - x.A[1]));
        var len = double.Hypot(b0[0] - a0[0], b0[1] - a0[1]);
        if (len < 1e-6)
            return null;
        var (ux, uy) = ((b0[0] - a0[0]) / len, (b0[1] - a0[1]) / len);
        var pts = segments.SelectMany(x => new[] { x.A, x.B }).ToList();
        var s = pts.Select(p => (p[0] - a0[0]) * ux + (p[1] - a0[1]) * uy).ToList();
        var t = pts.Select(p => -(p[0] - a0[0]) * uy + (p[1] - a0[1]) * ux).ToList();
        var (sMin, sMax, tMin, tMax) = (s.Min(), s.Max(), t.Min(), t.Max());
        var thickness = tMax - tMin;
        if (thickness < MinWallThickness || thickness > MaxWallThickness || sMax - sMin <= thickness)
            return null;
        var tMid = (tMin + tMax) / 2;
        return (a0[0] + ux * sMin - uy * tMid, a0[1] + uy * sMin + ux * tMid, a0[0] + ux * sMax - uy * tMid, a0[1] + uy * sMax + ux * tMid, thickness);
    }

#pragma warning disable CS0618 // Elevation saiu no IFC4.3, mas os arquivos IFC2x3/IFC4 de arquitetura ainda o gravam.
    private static double Elevation(IfcBuildingStorey s) =>
        !double.IsNaN(s.Elevation) ? s.Elevation : IfcImporter.Placement(s.ObjectPlacement)([0, 0, 0])[2];
#pragma warning restore CS0618

    private static double[] Scale(double[] p, double f) => [p[0] * f, p[1] * f, p[2] * f];

    private static uint Color(IfcElement e) => e switch
    {
        IfcWall or IfcCurtainWall => 0x404040,
        IfcColumn => 0x8B0000,
        IfcBeam or IfcMember => 0xB22222,
        IfcSlab or IfcRoof or IfcCovering => 0x909090,
        IfcDoor or IfcWindow => 0x1E64C8,
        IfcStair or IfcStairFlight or IfcRamp or IfcRampFlight or IfcRailing => 0x2E8B57,
        _ => 0x707070,
    };

    /// <summary>
    /// Semiespaço de um recorte, no sistema do projeto: plano pelo ponto <c>O</c> com a normal <c>N</c> virada para o material que sai;
    /// no semiespaço limitado, só sai o que fica dentro do prisma do contorno <c>Boundary</c> ao longo de <c>Along</c>.
    /// </summary>
    internal sealed record HalfSpace(double[] O, double[] N, double[][]? Boundary = null, double[]? Along = null);

    private static HalfSpace Space(IfcHalfSpaceSolid h, IfcPlane plane, Func<double[], double[]> place)
    {
        var at = Axis(plane.Position, place);
        var o = at([0, 0, 0]);
        var n = Unit(Sub(at([0, 0, 1]), o), [0, 0, 1]);
        // AgreementFlag verdadeiro: a normal do plano aponta para fora do material do semiespaço
        if (h.AgreementFlag)
            n = Mul(n, -1);
        if (h is not IfcPolygonalBoundedHalfSpace { PolygonalBoundary: { } boundary } b)
            return new HalfSpace(o, n);
        var frame = Axis(b.Position, place);
        var origin = frame([0, 0, 0]);
        return new HalfSpace(o, n, [.. Curve(boundary).Select(p => frame([p[0], p[1], 0]))], Unit(Sub(frame([0, 0, 1]), origin), [0, 0, 1]));
    }

    /// <summary>
    /// O material do semiespaço como sólido fechado, para o corte da planta: prisma do contorno (no ilimitado, um quadrado de 2 km no
    /// plano) do plano até 100 m para o lado do material. Prisma paralelo ao plano não dá sólido.
    /// </summary>
    private static List<List<List<double[]>>> Solid(HalfSpace h)
    {
        var (boundary, along) = (h.Boundary, h.Along);
        if (boundary is not { Length: >= 3 } || along is null)
        {
            var ex = Unit(Cross(h.N, Math.Abs(h.N[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0]), [1, 0, 0]);
            var ey = Cross(h.N, ex);
            const double Half = 1000;
            boundary = [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(k => new[]
            {
                h.O[0] + Half * (k.Item1 * ex[0] + k.Item2 * ey[0]), h.O[1] + Half * (k.Item1 * ex[1] + k.Item2 * ey[1]), h.O[2] + Half * (k.Item1 * ex[2] + k.Item2 * ey[2]),
            })];
            along = h.N;
        }

        var slope = Dot(along, h.N);
        if (Math.Abs(slope) < 1e-6)
            return [];
        var near = boundary.Select(b => Sub(b, Mul(along, Dot(Sub(b, h.O), h.N) / slope))).ToList();
        var far = near.Select(p => Sub(p, Mul(along, -100 * Math.Sign(slope)))).ToList();
        var solid = new List<List<List<double[]>>> { new() { near }, new() { far } };
        for (var i = 0; i < near.Count; i++)
        {
            var j = (i + 1) % near.Count;
            solid.Add([[near[i], near[j], far[j], far[i]]]);
        }

        return solid;
    }

    /// <summary>Faces do elemento com os semiespaços aplicados às faces de cada operando (o recorte de dentro primeiro).</summary>
    private static List<List<List<double[]>>> Apply(List<List<List<double[]>>> faces, List<(List<List<List<double[]>>> Part, HalfSpace Space)> clips)
    {
        var map = new Dictionary<List<List<double[]>>, List<List<List<double[]>>>>(ReferenceEqualityComparer.Instance);
        IEnumerable<List<List<double[]>>> Now(List<List<double[]>> f) => map.TryGetValue(f, out var r) ? r.SelectMany(Now) : [f];
        foreach (var (part, space) in clips)
            foreach (var f in part.SelectMany(Now).ToList())
                if (Clip(f, space) is var kept && !(kept.Count == 1 && ReferenceEquals(kept[0], f)))
                    map[f] = kept;
        return [.. faces.SelectMany(Now)];
    }

    /// <summary>
    /// O que fica da face fora do semiespaço (a face inteira, a mesma lista, quando ele não a toca). A face não é fechada no plano do
    /// recorte. shortcut: recorte de polígono por plano (Sutherland–Hodgman), certo em face convexa (lados e topo de parede reta);
    /// face côncava cortada e furo de face no semiespaço limitado saem aproximados. Trocar por recorte de polígono geral se aparecer.
    /// </summary>
    internal static List<List<List<double[]>>> Clip(List<List<double[]>> face, HalfSpace h)
    {
        const double Eps = 1e-9;
        if (face.Count == 0 || face[0].All(p => Dot(Sub(p, h.O), h.N) <= Eps))
            return [face];
        if (h.Boundary is not { Length: >= 3 } boundary || h.Along is not { } along)
        {
            var loops = face.Select(l => Side(l, h.O, h.N)).ToList();
            return loops[0].Count >= 3 ? [[.. loops.Where(l => l.Count >= 3)]] : [];
        }

        // Limitado: o lado do material é repartido pelos planos dos lados do prisma; sai o pedaço com o centro dentro do contorno.
        var kept = new List<List<List<double[]>>>();
        if (Side(face[0], h.O, h.N) is { Count: >= 3 } below)
            kept.Add([below]);
        var pieces = new List<List<double[]>> { Side(face[0], h.O, Mul(h.N, -1)) };
        for (var i = 0; i < boundary.Length; i++)
        {
            var (a, c) = (boundary[i], boundary[(i + 1) % boundary.Length]);
            var m = Cross(along, Sub(c, a));
            if (Dot(m, m) < 1e-18)
                continue;
            pieces = [.. pieces.SelectMany(p => new[] { Side(p, a, m), Side(p, a, Mul(m, -1)) }).Where(p => p.Count >= 3)];
        }

        var ex = Unit(Cross(along, Math.Abs(along[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0]), [1, 0, 0]);
        var ey = Cross(along, ex);
        var ring = boundary.Select(p => (U: Dot(p, ex), V: Dot(p, ey))).ToList();
        var removed = false;
        foreach (var piece in pieces)
        {
            var c = Mul(piece.Aggregate(new double[3], (s, p) => [s[0] + p[0], s[1] + p[1], s[2] + p[2]]), 1.0 / piece.Count);
            var (u, v) = (Dot(c, ex), Dot(c, ey));
            var inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if ((ring[i].V > v) != (ring[j].V > v) && u < (ring[j].U - ring[i].U) * (v - ring[i].V) / (ring[j].V - ring[i].V) + ring[i].U)
                    inside = !inside;
            if (inside)
                removed = true;
            else
                kept.Add([piece]);
        }

        return removed ? kept : [face];
    }

    /// <summary>Parte do laço do lado de trás do plano (distância com sinal ≤ 0 pela normal <paramref name="n"/>).</summary>
    private static List<double[]> Side(List<double[]> loop, double[] o, double[] n)
    {
        var result = new List<double[]>();
        for (var i = 0; i < loop.Count; i++)
        {
            var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
            var (da, db) = (Dot(Sub(a, o), n), Dot(Sub(b, o), n));
            if (da <= 0)
                result.Add(a);
            if ((da < 0 && db > 0) || (da > 0 && db < 0))
                result.Add([.. a.Zip(b, (x, y) => x + (y - x) * da / (da - db))]);
        }

        return result;
    }

    /// <summary>Faces (laços de pontos já no sistema do projeto, em m) de um item da forma.</summary>
    private static void Collect(IfcRepresentationItem item, Func<double[], double[]> place, List<List<List<double[]>>> faces, SortedDictionary<string, int> skipped,
        List<List<List<List<double[]>>>>? cutters = null, List<(List<List<List<double[]>>> Part, HalfSpace Space)>? clips = null)
    {
        switch (item)
        {
            case IfcExtrudedAreaSolid x when Profile(x.SweptArea) is { Count: > 0 } loops:
            {
                var at = Axis(x.Position, place);
                var d = x.ExtrudedDirection;
                var dir = new[] { d.DirectionRatioX, d.DirectionRatioY, double.IsNaN(d.DirectionRatioZ) ? 0 : d.DirectionRatioZ };
                var n = Math.Sqrt(dir.Sum(v => v * v));
                var step = dir.Select(v => v / n * x.Depth).ToArray();
                var bottoms = loops.Select(loop => loop.Select(p => at([p[0], p[1], 0])).ToList()).ToList();
                var tops = loops.Select(loop => loop.Select(p => at([p[0] + step[0], p[1] + step[1], step[2]])).ToList()).ToList();
                faces.Add(bottoms);
                faces.Add(tops);
                for (var k = 0; k < loops.Count; k++)
                {
                    var (bottom, top) = (bottoms[k], tops[k]);
                    for (var i = 0; i < bottom.Count; i++)
                    {
                        var j = (i + 1) % bottom.Count;
                        faces.Add([[bottom[i], bottom[j], top[j], top[i]]]);
                    }
                }

                break;
            }

            case IfcTriangulatedFaceSet t:
            {
                var points = Points(t.Coordinates, place);
                foreach (var tri in t.CoordIndex)
                    faces.Add([[points[tri.Item1 - 1], points[tri.Item2 - 1], points[tri.Item3 - 1]]]);
                break;
            }

            case IfcPolygonalFaceSet ps:
            {
                var points = Points(ps.Coordinates, place);
                foreach (var f in ps.Faces)
                    faces.Add([f.CoordIndex.Select(i => points[i - 1]).ToList()]);
                break;
            }

            case IfcFacetedBrep b:
                foreach (var f in b.Outer.CfsFaces)
                    faces.Add(Loops(f, place));
                break;

#pragma warning disable CS0618 // obsoleta no IFC4, mas é a forma das janelas e portas de arquivos IFC2x3 (Duplex, Clínica)
            case IfcFaceBasedSurfaceModel fb:
                foreach (var shell in fb.FbsmFaces)
                    foreach (var f in shell.CfsFaces)
                        faces.Add(Loops(f, place));
                break;
#pragma warning restore CS0618

            case IfcBoundingBox box:
            {
                // Caixa (objeto sem forma detalhada): as seis faces.
                var corner = Point(box.Corner);
                double[] P(int i, int j, int k) => place([corner[0] + i * box.XDim, corner[1] + j * box.YDim, corner[2] + k * box.ZDim]);
                faces.Add([[P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0)]]);
                faces.Add([[P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1)]]);
                faces.Add([[P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1)]]);
                faces.Add([[P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1)]]);
                faces.Add([[P(0, 0, 0), P(0, 1, 0), P(0, 1, 1), P(0, 0, 1)]]);
                faces.Add([[P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1)]]);
                break;
            }

            case IfcShellBasedSurfaceModel s:
                foreach (var shell in s.SbsmBoundary.OfType<IfcConnectedFaceSet>())
                    foreach (var f in shell.CfsFaces)
                        faces.Add(Loops(f, place));
                break;

            case IfcBooleanResult r when r.FirstOperand is IfcRepresentationItem first:
                if (clips is not null && r.Operator == IfcBooleanOperator.DIFFERENCE && r.SecondOperand is IfcHalfSpaceSolid { BaseSurface: IfcPlane plane } h)
                {
                    var part = new List<List<List<double[]>>>();
                    Collect(first, place, part, skipped, cutters, clips);
                    faces.AddRange(part);
                    var space = Space(h, plane, place);
                    clips.Add((part, space));
                    if (cutters is not null && Solid(space) is { Count: > 0 } solid)
                        cutters.Add(solid);
                    break;
                }

                Collect(first, place, faces, skipped, cutters, clips);
                // Recorte por sólido (ArchiCAD apara a parede no encontro com outra por um B-rep ou uma extrusão): vai para o
                // corte como uma abertura. Semiespaço (parede aparada pelo telhado) apara as faces, acima.
                if (cutters is not null && r.Operator == IfcBooleanOperator.DIFFERENCE && r.SecondOperand is IfcRepresentationItem second
                    and not IfcHalfSpaceSolid)
                {
                    var cutter = new List<List<List<double[]>>>();
                    Collect(second, place, cutter, skipped);
                    if (cutter.Count > 0)
                        cutters.Add(cutter);
                }

                break;

            case IfcMappedItem m when m.MappingSource is { } source:
            {
                var origin = Inverse(source.MappingOrigin as IfcAxis2Placement3D);
                var target = Operator(m.MappingTarget as IfcCartesianTransformationOperator3D);
                foreach (var inner in source.MappedRepresentation.Items)
                    Collect(inner, p => place(target(origin(p))), faces, skipped, cutters, clips);
                break;
            }

            default:
                var name = item.StepClassName;
                skipped[name] = skipped.TryGetValue(name, out var c) ? c + 1 : 1;
                break;
        }
    }

    /// <summary>
    /// Face vertical retangular sem os vãos que a atravessam (caixa do vão no plano da face), em até quatro retângulos por
    /// vão: esquerda, direita, abaixo e acima. Outra face volta inteira.
    /// </summary>
    internal static List<List<double[]>> Pierce(List<double[]> face, IReadOnlyList<List<double[]>> holes)
    {
        if (holes.Count == 0 || face.Count != 4)
            return [face];
        // Normal horizontal da face (Newell); face inclinada ou deitada fica inteira.
        var (nx, ny, nz) = (0.0, 0.0, 0.0);
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (face[i], face[(i + 1) % 4]);
            nx += (a[1] - b[1]) * (a[2] + b[2]);
            ny += (a[2] - b[2]) * (a[0] + b[0]);
            nz += (a[0] - b[0]) * (a[1] + b[1]);
        }

        var n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (n < 1e-12 || Math.Abs(nz / n) > 1e-6)
            return [face];
        (nx, ny) = (nx / n, ny / n);
        var (ux, uy) = (-ny, nx);
        double U(double[] p) => p[0] * ux + p[1] * uy;
        double D(double[] p) => (p[0] - face[0][0]) * nx + (p[1] - face[0][1]) * ny;
        var (u0, u1, v0, v1) = (face.Min(U), face.Max(U), face.Min(p => p[2]), face.Max(p => p[2]));
        const double tol = 1e-6;
        if (face.Any(p => (Math.Abs(U(p) - u0) > tol && Math.Abs(U(p) - u1) > tol) || (Math.Abs(p[2] - v0) > tol && Math.Abs(p[2] - v1) > tol)))
            return [face];

        // Ponto do plano com u = 0 e z = 0: dele sai cada canto (u, z).
        var (ox, oy) = (face[0][0] - U(face[0]) * ux, face[0][1] - U(face[0]) * uy);
        List<double[]> Rect(double a0, double a1, double b0, double b1) =>
            [[ox + a0 * ux, oy + a0 * uy, b0], [ox + a1 * ux, oy + a1 * uy, b0], [ox + a1 * ux, oy + a1 * uy, b1], [ox + a0 * ux, oy + a0 * uy, b1]];

        var pieces = new List<(double A0, double A1, double B0, double B1)> { (u0, u1, v0, v1) };
        foreach (var hole in holes.Where(h => h.Count > 0 && h.Min(D) <= tol && h.Max(D) >= -tol))
        {
            var (h0, h1, k0, k1) = (hole.Min(U), hole.Max(U), hole.Min(p => p[2]), hole.Max(p => p[2]));
            var next = new List<(double, double, double, double)>();
            foreach (var (a0, a1, b0, b1) in pieces)
            {
                var (c0, c1, d0, d1) = (Math.Max(a0, h0), Math.Min(a1, h1), Math.Max(b0, k0), Math.Min(b1, k1));
                if (c1 - c0 <= tol || d1 - d0 <= tol)
                {
                    next.Add((a0, a1, b0, b1));
                    continue;
                }

                foreach (var r in new[] { (a0, c0, b0, b1), (c1, a1, b0, b1), (c0, c1, b0, d0), (c0, c1, d1, b1) })
                    if (r.Item2 - r.Item1 > tol && r.Item4 - r.Item3 > tol)
                        next.Add(r);
            }

            pieces = next;
        }

        return pieces.Count == 1 && pieces[0] == (u0, u1, v0, v1) ? [face] : pieces.Select(r => Rect(r.A0, r.A1, r.B0, r.B1)).ToList();
    }

    private static List<List<double[]>> Loops(IfcFace f, Func<double[], double[]> place) =>
        f.Bounds.Select(b => b.Bound).OfType<IfcPolyLoop>().Select(l => l.Polygon.Select(p => place(Point(p))).ToList()).ToList();

    private static double[] Point(IfcCartesianPoint p) => [p.CoordinateX, p.CoordinateY, double.IsNaN(p.CoordinateZ) ? 0 : p.CoordinateZ];

    private static List<double[]> Points(IfcCartesianPointList list, Func<double[], double[]> place) => list switch
    {
        IfcCartesianPointList3D l => l.CoordList.Select(c => place([c.Item1, c.Item2, c.Item3])).ToList(),
        IfcCartesianPointList2D l => l.CoordList.Select(c => place([c.Item1, c.Item2, 0])).ToList(),
        _ => [],
    };

    /// <summary>Laços (contorno e furos) do perfil no plano xy do perfil; vazio quando o tipo de perfil não é lido.</summary>
    private static List<List<double[]>> Profile(IfcProfileDef profile)
    {
        switch (profile)
        {
            case IfcRectangleProfileDef r:
            {
                var (a, b) = (r.XDim / 2, r.YDim / 2);
                return [Place2D(r.Position, [[-a, -b], [a, -b], [a, b], [-a, b]])];
            }

            case IfcCircleProfileDef c:
            {
                var points = Enumerable.Range(0, 24).Select(i => new[] { c.Radius * Math.Cos(i * Math.PI / 12), c.Radius * Math.Sin(i * Math.PI / 12) }).ToList();
                return [Place2D(c.Position, points)];
            }

            case IfcArbitraryProfileDefWithVoids v:
            {
                var loops = new List<List<double[]>> { Curve(v.OuterCurve) };
                loops.AddRange(v.InnerCurves.Select(Curve));
                return loops.Where(l => l.Count >= 3).ToList();
            }

            case IfcArbitraryClosedProfileDef a:
                return Curve(a.OuterCurve) is { Count: >= 3 } outer ? [outer] : [];

            default:
                return [];
        }
    }

    private static List<double[]> Place2D(IfcAxis2Placement2D? at, List<double[]> points)
    {
        if (at is null)
            return points;
        var o = at.Location is { } l ? new[] { l.CoordinateX, l.CoordinateY } : [0.0, 0.0];
        var x = at.RefDirection is { } d ? new[] { d.DirectionRatioX, d.DirectionRatioY } : [1.0, 0.0];
        var n = Math.Sqrt(x[0] * x[0] + x[1] * x[1]);
        x = [x[0] / n, x[1] / n];
        return points.Select(p => new[] { o[0] + x[0] * p[0] - x[1] * p[1], o[1] + x[1] * p[0] + x[0] * p[1] }).ToList();
    }

    /// <summary>Pontos da curva do perfil (trechos curvos entram pelos pontos que os definem); o último igual ao primeiro sai.</summary>
    private static List<double[]> Curve(IfcCurve curve)
    {
        var points = curve switch
        {
            IfcPolyline p => p.Points.Select(Point).ToList(),
            IfcIndexedPolyCurve ip when ip.Points is IfcCartesianPointList2D l => l.CoordList.Select(c => new[] { c.Item1, c.Item2, 0 }).ToList(),
            IfcIndexedPolyCurve ip when ip.Points is IfcCartesianPointList3D l => l.CoordList.Select(c => new[] { c.Item1, c.Item2, c.Item3 }).ToList(),
            IfcCompositeCurve cc => cc.Segments.SelectMany(s => s is IfcCompositeCurveSegment { ParentCurve: IfcCurve inner } ? Curve(inner) : []).ToList(),
            _ => [],
        };
        if (points.Count > 1 && points[0][0] == points[^1][0] && points[0][1] == points[^1][1])
            points.RemoveAt(points.Count - 1);
        return points;
    }

    private static Func<double[], double[]> Axis(IfcAxis2Placement3D? a, Func<double[], double[]> parent)
    {
        if (a is null)
            return parent;
        var (o, x, y, z) = Frame(a);
        return p => parent([o[0] + x[0] * p[0] + y[0] * p[1] + z[0] * p[2], o[1] + x[1] * p[0] + y[1] * p[1] + z[1] * p[2], o[2] + x[2] * p[0] + y[2] * p[1] + z[2] * p[2]]);
    }

    private static Func<double[], double[]> Inverse(IfcAxis2Placement3D? a)
    {
        if (a is null)
            return p => p;
        var (o, x, y, z) = Frame(a);
        return p =>
        {
            var d = new[] { p[0] - o[0], p[1] - o[1], p[2] - o[2] };
            return [Dot(x, d), Dot(y, d), Dot(z, d)];
        };
    }

    private static Func<double[], double[]> Operator(IfcCartesianTransformationOperator3D? t)
    {
        if (t is null)
            return p => p;
        var o = t.LocalOrigin is { } l ? Point(l) : new double[3];
        var s = double.IsNaN(t.Scale) || t.Scale == 0 ? 1 : t.Scale;
        var z = Unit(t.Axis3, [0, 0, 1]);
        var x = Unit(t.Axis1, [1, 0, 0]);
        x = Unit(Sub(x, Mul(z, Dot(x, z))), [1, 0, 0]);
        var y = Cross(z, x);
        return p => [o[0] + s * (x[0] * p[0] + y[0] * p[1] + z[0] * p[2]), o[1] + s * (x[1] * p[0] + y[1] * p[1] + z[1] * p[2]), o[2] + s * (x[2] * p[0] + y[2] * p[1] + z[2] * p[2])];
    }

    private static (double[] O, double[] X, double[] Y, double[] Z) Frame(IfcAxis2Placement3D a)
    {
        var o = a.Location is { } l ? Point(l) : new double[3];
        var z = Unit(a.Axis, [0, 0, 1]);
        var x = Unit(a.RefDirection, Math.Abs(z[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0]);
        x = Unit(Sub(x, Mul(z, Dot(x, z))), [1, 0, 0]);
        return (o, x, Cross(z, x), z);
    }

    private static double[] Unit(IfcDirection? d, double[] fallback) =>
        d is null ? fallback : Unit([d.DirectionRatioX, d.DirectionRatioY, double.IsNaN(d.DirectionRatioZ) ? 0 : d.DirectionRatioZ], fallback);

    private static double[] Unit(double[] v, double[] fallback)
    {
        var n = Math.Sqrt(Dot(v, v));
        return n > 1e-12 ? Mul(v, 1 / n) : fallback;
    }

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
    private static double[] Mul(double[] a, double s) => [a[0] * s, a[1] * s, a[2] * s];
    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    /// <summary>
    /// Trechos da face plana (contorno e furos) dentro do plano z = <paramref name="z"/>: os pontos onde as arestas cruzam o plano, em ordem
    /// ao longo da reta de corte, ligados dois a dois (vale para face não convexa). Face horizontal não dá linha.
    /// </summary>
    internal static IEnumerable<(double[] A, double[] B)> Cut(IReadOnlyList<IReadOnlyList<double[]>> face, double z)
    {
        var hits = new List<double[]>();
        foreach (var loop in face.Where(l => l.Count >= 3))
        for (var i = 0; i < loop.Count; i++)
        {
            var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
            // Ponto no plano conta como acima: cada travessia é contada uma vez.
            var (sa, sb) = (a[2] >= z, b[2] >= z);
            if (sa == sb)
                continue;
            var t = (z - a[2]) / (b[2] - a[2]);
            hits.Add([a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])]);
        }

        if (hits.Count < 2)
            yield break;
        var dx = hits.Max(h => h[0]) - hits.Min(h => h[0]);
        var dy = hits.Max(h => h[1]) - hits.Min(h => h[1]);
        var ordered = dx >= dy ? hits.OrderBy(h => h[0]).ThenBy(h => h[1]).ToList() : hits.OrderBy(h => h[1]).ThenBy(h => h[0]).ToList();
        for (var i = 0; i + 1 < ordered.Count; i += 2)
            if (Math.Abs(ordered[i][0] - ordered[i + 1][0]) + Math.Abs(ordered[i][1] - ordered[i + 1][1]) > 1e-9)
                yield return (ordered[i], ordered[i + 1]);
    }

    /// <summary>
    /// Contorno do elemento menos a abertura, os dois já cortados (trechos que fecham laços): fica o que está fora da
    /// abertura, mais o contorno da abertura que está dentro do elemento (os batentes).
    /// </summary>
    internal static List<(double[] A, double[] B)> Subtract(List<(double[] A, double[] B)> solid, List<(double[] A, double[] B)> hole) =>
        [.. Clip(solid, hole, keepInside: false), .. Clip(hole, solid, keepInside: true)];

    /// <summary>
    /// Diferença booleana no plano (peça menos recorte): fica cada pedaço de borda, da peça ou do recorte, que tem de um lado
    /// "dentro da peça e fora do recorte" e do outro não. Ao contrário de <see cref="Subtract"/>, face da peça rente à face do
    /// recorte que a cobre sai (parede aparada no encontro com a outra).
    /// </summary>
    internal static List<(double[] A, double[] B)> Trim(List<(double[] A, double[] B)> solid, List<(double[] A, double[] B)> cutter)
    {
        var result = new List<(double[] A, double[] B)>();
        bool Kept(double[] p) => Inside(p, solid) && !Inside(p, cutter);
        void Pieces(List<(double[] A, double[] B)> lines, List<(double[] A, double[] B)> other, bool skipOnOther)
        {
            foreach (var (a, b) in lines)
            {
                var (dx, dy) = (b[0] - a[0], b[1] - a[1]);
                var len2 = dx * dx + dy * dy;
                if (len2 < 1e-18)
                    continue;
                var ts = new List<double> { 0, 1 };
                foreach (var (c, d) in other)
                {
                    if (Cross(a, b, c, d) is { } t)
                        ts.Add(t);
                    // ponta do outro sobre este trecho (faces rentes, paralelas): também divide
                    foreach (var q in (double[][])[c, d])
                        if (OnEdge(q, [(a, b)]))
                            ts.Add(((q[0] - a[0]) * dx + (q[1] - a[1]) * dy) / len2);
                }

                ts.Sort();
                var len = Math.Sqrt(len2);
                var (nx, ny) = (-dy / len * 1e-5, dx / len * 1e-5);
                for (var i = 0; i + 1 < ts.Count; i++)
                {
                    if (ts[i + 1] - ts[i] < 1e-9)
                        continue;
                    double[] At(double t) => [a[0] + t * dx, a[1] + t * dy];
                    var mid = At((ts[i] + ts[i + 1]) / 2);
                    if (skipOnOther && OnEdge(mid, other))
                        continue;
                    if (Kept([mid[0] + nx, mid[1] + ny]) != Kept([mid[0] - nx, mid[1] - ny]))
                        result.Add((At(ts[i]), At(ts[i + 1])));
                }
            }
        }

        Pieces(solid, cutter, skipOnOther: false);
        Pieces(cutter, solid, skipOnOther: true);
        return result;
    }

    /// <summary>Partes dos trechos dentro (ou fora) da região fechada pelos trechos de <paramref name="region"/> (par-ímpar).</summary>
    private static IEnumerable<(double[] A, double[] B)> Clip(List<(double[] A, double[] B)> lines, List<(double[] A, double[] B)> region, bool keepInside)
    {
        foreach (var (a, b) in lines)
        {
            var ts = new List<double> { 0, 1 };
            foreach (var (c, d) in region)
                if (Cross(a, b, c, d) is { } t)
                    ts.Add(t);
            ts.Sort();
            for (var i = 0; i + 1 < ts.Count; i++)
            {
                if (ts[i + 1] - ts[i] < 1e-9)
                    continue;
                double[] At(double t) => [a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])];
                var mid = At((ts[i] + ts[i + 1]) / 2);
                // Trecho sobre a borda da região (batente rente à face) conta como fora: a face da parede fica.
                if (Inside(mid, region) == keepInside && !OnEdge(mid, region))
                    yield return (At(ts[i]), At(ts[i + 1]));
            }
        }
    }

    /// <summary>Parâmetro em ab onde ab cruza cd (estritamente dentro de cd); nulo se paralelos ou sem cruzar.</summary>
    private static double? Cross(double[] a, double[] b, double[] c, double[] d)
    {
        var (rx, ry, sx, sy) = (b[0] - a[0], b[1] - a[1], d[0] - c[0], d[1] - c[1]);
        var den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-14)
            return null;
        var t = ((c[0] - a[0]) * sy - (c[1] - a[1]) * sx) / den;
        var u = ((c[0] - a[0]) * ry - (c[1] - a[1]) * rx) / den;
        return t > 1e-12 && t < 1 - 1e-12 && u >= -1e-12 && u <= 1 + 1e-12 ? t : null;
    }

    private static bool Inside(double[] p, List<(double[] A, double[] B)> region)
    {
        var inside = false;
        foreach (var (a, b) in region)
            if ((a[1] > p[1]) != (b[1] > p[1]) && p[0] < a[0] + (p[1] - a[1]) * (b[0] - a[0]) / (b[1] - a[1]))
                inside = !inside;
        return inside;
    }

    private static bool OnEdge(double[] p, List<(double[] A, double[] B)> region) => region.Any(e =>
    {
        var (dx, dy) = (e.B[0] - e.A[0], e.B[1] - e.A[1]);
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-12)
            return false;
        var t = ((p[0] - e.A[0]) * dx + (p[1] - e.A[1]) * dy) / (len * len);
        return t >= -1e-9 && t <= 1 + 1e-9 && Math.Abs((p[0] - e.A[0]) * dy - (p[1] - e.A[1]) * dx) / len < 1e-7;
    });
}