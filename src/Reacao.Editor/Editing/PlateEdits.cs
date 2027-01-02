using System.Collections.Immutable;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Placa a lançar: espessura (m), material, tamanho máximo do elemento (m) e se divide as barras nos nós da malha.</summary>
public sealed record PlateSpec(double Thickness, Material Material, double MeshSize, bool SplitMembers = true);

/// <summary>
/// O que a última placa criou (para a mensagem): elementos, nós novos, barras divididas, barras que ficaram sem dividir
/// e se a placa toca alguma barra ou apoio (solta = nenhum nó em comum: dá mecanismo no cálculo).
/// </summary>
public sealed record PlateReport(int Shells, int NewNodes, int SplitMembers, IReadOnlyList<int> NotSplit, bool Connected = true);

/// <summary>
/// Placas pela tela (item 6 da segunda avaliação de 03/12, ADR 0029). A malha é a do núcleo (<see cref="PanelMesher"/>):
/// contorno de quatro cantos vira malha regular de quadriláteros; outro contorno, triângulos (Delaunay). Os nós que já
/// existem sobre o contorno e no interior são reaproveitados, e as barras de pórtico sob a placa são divididas nos nós
/// da malha para a laje ficar ligada a elas. A placa não é um objeto do arquivo (isso pede o formato 7): o que fica são
/// os elementos de casca.
/// </summary>
public static class PlateEdits
{
    /// <summary>Por que o contorno não serve, ou nulo (chave do texto).</summary>
    public static string? Problem(IReadOnlyList<Vec3> outline, PlateSpec spec)
    {
        if (outline.Count < 3)
            return "plate.error.points";
        if (spec.Thickness <= 0 || spec.MeshSize <= 0)
            return "plate.error.values";
        var n = Normal(outline);
        if (n.Length < 1e-9)
            return "plate.error.collinear";
        var u = n.Normalized();
        var tolerance = 1e-3 * Math.Max(1, Extent(outline));
        return outline.All(p => Math.Abs(Vec3.Dot(p - outline[0], u)) <= tolerance) ? null : "plate.error.flat";
    }

    /// <summary>Gera a malha da placa (uma edição, com desfazer). <paramref name="report"/> recebe o resumo.</summary>
    public static EditCommand Create(IReadOnlyList<Vec3> outline, PlateSpec spec, Action<PlateReport>? report = null) =>
        new("edit.addPlate", d =>
        {
            if (Problem(outline, spec) is { } p)
                throw new InvalidOperationException(p);
            var model = ModelBridge.ToModel(d);
            var props = new PanelProperties(spec.Thickness, spec.Material);
            var pts = outline.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList();
            int shells;
            if (pts.Count == 4)
                shells = PanelMesher.QuadrilateralBySize(model, pts[0], pts[1], pts[2], pts[3], spec.MeshSize, props, tolerance: 1e-4).Shells.Count;
            else
                shells = PanelMesher.Polygon(model, pts, spec.MeshSize, props, tolerance: 1e-4).Shells.Count;

            var pieces = spec.SplitMembers ? PanelMesher.SplitMembersAtNodes(model, 1e-4) : new Dictionary<int, IReadOnlyList<Member>>();

            // Barras de pórtico com nó da malha no meio do eixo que não foram divididas (seção variável ou
            // empenamento restringido): a placa só se liga a elas nas pontas.
            var notSplit = model.Members
                .Where(m => m.Behavior == MemberBehavior.Frame && !pieces.ContainsKey(m.Id) && HasInnerNode(model, m))
                .Select(m => m.Id).OrderBy(i => i).ToList();

            // Os trechos novos herdam a camada da barra dividida.
            var layers = d.LayerAssignments.ToBuilder();
            foreach (var (id, parts) in pieces)
            {
                if (d.LayerAssignments.TryGetValue((LayerTarget.Member, id), out var layer))
                    foreach (var part in parts.Where(x => x.Id != id))
                        layers[(LayerTarget.Member, part.Id)] = layer;
            }

            var plateNodes = model.Shells.Skip(d.Shells.Count).SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
            var connected = model.Members.Any(m => plateNodes.Contains(m.Start.Id) || plateNodes.Contains(m.End.Id))
                            || model.Supports.Any(s => plateNodes.Contains(s.Node.Id));
            report?.Invoke(new PlateReport(shells, model.Nodes.Count - d.Nodes.Count, pieces.Count, notSplit, connected));
            return d with
            {
                Nodes = model.Nodes.ToImmutableSortedDictionary(n => n.Id, n => n),
                Members = model.Members.ToImmutableSortedDictionary(m => m.Id, m => m),
                Shells = model.Shells.ToImmutableSortedDictionary(s => s.Id, s => s),
                // As cargas das barras divididas foram repartidas pelos trechos no modelo (mesma ordem de casos).
                LoadCases = pieces.Count == 0 ? d.LoadCases : d.LoadCases.Select((c, i) => c with { Loads = ModelBridge.LoadsOf(model.LoadCases[i]) }).ToImmutableList(),
                LayerAssignments = layers.ToImmutable(),
            };
        }, outline.Count);

    /// <summary>
    /// Cria a laje como objeto do formato 7 (lote B de 05/12, ADR 0036): um contorno, espessura, material e tamanho da
    /// malha. Nada de nós e cascas no documento: o modelo de análise gera a malha de elementos finitos a cada cálculo e
    /// divide as barras sob a laje nos nós dela, como faz o CYPE 3D. <paramref name="report"/> recebe a malha que o
    /// cálculo vai usar (quantos elementos e se a laje toca barra ou apoio).
    /// </summary>
    public static EditCommand AddPlate(IReadOnlyList<Vec3> outline, PlateSpec spec, Action<PlateReport>? report = null,
        PlateKind kind = PlateKind.Slab) =>
        new(kind == PlateKind.Wall ? "edit.addWall" : "edit.addPlate", d =>
        {
            if (Problem(outline, spec) is { } p)
                throw new InvalidOperationException(p);
            var id = d.Plates.IsEmpty ? 1 : d.Plates.Keys.Max() + 1;
            var plate = new Plate(id, outline.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList(), spec.Thickness, spec.Material, spec.MeshSize) { Kind = kind };
            if (plate.Validate() is { Count: > 0 } errors)
                throw new InvalidOperationException(errors[0]);
            var next = NamingEdits.NameNewSlabs(ConcreteSettingsEdits.WithDefaultNonlinearity(d, ModelBridge.SlabsFacingUp(d with { Plates = d.Plates.Add(id, plate) }), [], [id]), [id]);
            if (report is not null)
            {
                var mesh = Mesh(next, id);
                report(new PlateReport(mesh.Shells, 0, 0, [], mesh.Connected));
            }

            return next;
        }, outline.Count);

    /// <summary>
    /// Contorno da parede (7.1d, ADR 0241): retângulo vertical sobre a linha de base <paramref name="a"/>→<paramref name="b"/>,
    /// subindo <paramref name="height"/> a partir da cota de <paramref name="a"/> (a cota de <paramref name="b"/> é ignorada).
    /// </summary>
    public static IReadOnlyList<Vec3> WallOutline(Vec3 a, Vec3 b, double height)
    {
        var b0 = new Vec3(b.X, b.Y, a.Z);
        var up = new Vec3(0, 0, height);
        return [a, b0, b0 + up, a + up];
    }

    /// <summary>Por que a parede não serve, ou nulo (chave do texto): base sem comprimento em planta ou altura nula.</summary>
    public static string? WallProblem(Vec3 a, Vec3 b, double height, PlateSpec spec) =>
        Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) < 1e-6 ? "wall.error.length"
        : height <= 0 ? "wall.error.height"
        : Problem(WallOutline(a, b, height), spec);

    /// <summary>Cria a parede: placa de papel <see cref="PlateKind.Wall"/> no plano vertical da linha de base.</summary>
    public static EditCommand AddWall(Vec3 a, Vec3 b, double height, PlateSpec spec, Action<PlateReport>? report = null) =>
        AddPlate(WallOutline(a, b, height), spec, report, PlateKind.Wall);

    /// <summary>A malha que o cálculo vai gerar para a laje: elementos, contornos (para mostrar) e se toca barra ou apoio.</summary>
    public static (int Shells, IReadOnlyList<IReadOnlyList<Vec3>> Elements, bool Connected) Mesh(ModelDocument d, int plateId)
    {
        var analysis = Analysis(d);
        if (!analysis.PlateShells.TryGetValue(plateId, out var ids))
            return (0, [], false);
        var shells = ids.Select(analysis.Model.GetShell).ToList();
        var nodes = shells.SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
        // Laje apoiada sem continuidade: a borda tem nós próprios, ligados aos do apoio.
        nodes.UnionWith(analysis.Model.EqualConstraints.Where(c => c.Nodes.Any(n => nodes.Contains(n.Id))).SelectMany(c => c.Nodes).Select(n => n.Id).ToList());
        var connected = analysis.Model.Members.Any(m => nodes.Contains(m.Start.Id) || nodes.Contains(m.End.Id))
                        || analysis.Model.Supports.Any(s => nodes.Contains(s.Node.Id));
        return (shells.Count, shells.Select(s => (IReadOnlyList<Vec3>)s.Nodes.Select(n => new Vec3(n.X, n.Y, n.Z)).ToList()).ToList(), connected);
    }

    // Montar a malha do prédio inteiro leva ~1 s no Superleste: uma vez por versão do documento, para o inspetor e a malha.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelDocument, Reacao.Core.Preprocessing.AnalysisModel> Meshes = [];

    private static Reacao.Core.Preprocessing.AnalysisModel Analysis(ModelDocument d) =>
        Meshes.GetValue(d, doc => Reacao.Core.Preprocessing.AnalysisModel.Build(ModelBridge.ToModel(doc)));

    /// <summary>Contornos de todos os elementos que o cálculo gera para as lajes (para "mostrar malha").</summary>
    public static IReadOnlyList<IReadOnlyList<Vec3>> MeshAll(ModelDocument d)
    {
        if (d.Plates.IsEmpty)
            return [];
        var analysis = Analysis(d);
        return analysis.PlateShells.Values.SelectMany(ids => ids).Select(analysis.Model.GetShell)
            .Select(s => (IReadOnlyList<Vec3>)s.Nodes.Select(n => new Vec3(n.X, n.Y, n.Z)).ToList()).ToList();
    }

    /// <summary>Troca espessura, tamanho da malha, material e continuidade no apoio das lajes (nulo mantém).</summary>
    public static EditCommand SetPlates(IReadOnlyCollection<int> ids, double? thickness = null, double? meshSize = null, Material? material = null, bool? hinged = null) =>
        new("edit.setPlates", d =>
        {
            var plates = d.Plates;
            foreach (var id in ids.Where(d.Plates.ContainsKey))
            {
                var old = d.Plates[id];
                var p = old with { Thickness = thickness ?? old.Thickness, Material = material ?? old.Material, MeshSize = meshSize ?? old.MeshSize, Hinged = hinged ?? old.Hinged };
                if (p.Validate() is { Count: > 0 } errors)
                    throw new InvalidOperationException(errors[0]);
                plates = plates.SetItem(id, p);
            }

            return plates == d.Plates ? d : d with { Plates = plates };
        }, ids.Count);

    /// <summary>Radier: coeficiente de reação do solo sob as lajes (kN/m³); nulo tira o solo e a tensão admissível dele.</summary>
    public static EditCommand SetSoilModulus(IReadOnlyCollection<int> ids, double? modulus) =>
        SetSoil(ids, p => p with { FoundationModulus = modulus, SoilPressure = modulus is null ? null : p.SoilPressure });

    /// <summary>
    /// Radier: tensão admissível do solo sob as lajes (kN/m²); nulo = não informada. Na laje ainda sem coeficiente de reação, ou com
    /// <paramref name="newModulus"/>, ele sai da tabela pela tensão (<see cref="SoilSubgrade"/>).
    /// </summary>
    public static EditCommand SetSoilPressure(IReadOnlyCollection<int> ids, double? pressure, bool newModulus = false) => SetSoil(ids, p => p with
    {
        SoilPressure = pressure,
        FoundationModulus = pressure is not { } q || (p.FoundationModulus is not null && !newModulus) ? p.FoundationModulus
            : SoilSubgrade.Modulus(q) is { } k ? Math.Round(k) : throw new InvalidOperationException("Tensão admissível fora da tabela do coeficiente de reação (25 a 390 kN/m²): digite o coeficiente."),
    });

    private static EditCommand SetSoil(IReadOnlyCollection<int> ids, Func<Plate, Plate> change) =>
        new("edit.setPlates", d =>
        {
            var plates = d.Plates;
            foreach (var id in ids.Where(d.Plates.ContainsKey))
            {
                var p = change(d.Plates[id]);
                if (p.Validate() is { Count: > 0 } errors)
                    throw new InvalidOperationException(errors[0]);
                plates = plates.SetItem(id, p);
            }

            return d with { Plates = plates };
        }, ids.Count);

    /// <summary>
    /// Troca o contorno da placa (7.1d): os cantos em sequência, no mesmo plano. Devolve o problema da validação da placa
    /// (aberturas fora do contorno, parede fora do plano vertical...) em vez de editar.
    /// </summary>
    public static string? OutlineProblem(ModelDocument d, int plateId, IReadOnlyList<Vec3> outline) =>
        d.Plates.TryGetValue(plateId, out var p)
            ? (p with { Outline = outline.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList() }).Validate().FirstOrDefault()
            : null;

    /// <summary>Troca o contorno da placa (uma edição); contorno que não passa na validação não muda nada.</summary>
    public static EditCommand SetOutline(int plateId, IReadOnlyList<Vec3> outline) =>
        new("edit.plateOutline", d => OutlineProblem(d, plateId, outline) is null && d.Plates.TryGetValue(plateId, out var p)
            ? ModelBridge.SlabsFacingUp(d with { Plates = d.Plates.SetItem(plateId, p with { Outline = outline.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList() }) })
            : d, plateId);

    /// <summary>
    /// Contorno com um canto novo no meio do lado que sai do canto <paramref name="after"/> (índice a partir de 0), para depois
    /// levá-lo ao lugar; null se o índice não existe.
    /// </summary>
    public static IReadOnlyList<Vec3>? WithCornerAfter(ModelDocument d, int plateId, int after)
    {
        if (!d.Plates.TryGetValue(plateId, out var p) || after < 0 || after >= p.Outline.Count)
            return null;
        var corners = p.Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList();
        var (a, b) = (corners[after], corners[(after + 1) % corners.Count]);
        corners.Insert(after + 1, new Vec3((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2));
        return corners;
    }

    /// <summary>Contorno sem o canto <paramref name="index"/> (a partir de 0); null se o índice não existe ou sobrariam menos de 3.</summary>
    public static IReadOnlyList<Vec3>? WithoutCorner(ModelDocument d, int plateId, int index) =>
        d.Plates.TryGetValue(plateId, out var p) && index >= 0 && index < p.Outline.Count && p.Outline.Count > 3
            ? [.. p.Outline.Where((_, i) => i != index).Select(v => new Vec3(v.X, v.Y, v.Z))]
            : null;

    /// <summary>Troca o papel (laje ou parede) das placas; parede fora de plano vertical não muda.</summary>
    public static EditCommand SetKind(IReadOnlyCollection<int> ids, PlateKind kind) =>
        new("edit.plateKind", d =>
        {
            var plates = d.Plates;
            foreach (var id in ids.Where(d.Plates.ContainsKey))
            {
                var p = d.Plates[id] with { Kind = kind };
                if (p.Kind != d.Plates[id].Kind && p.Validate().Count == 0)
                    plates = plates.SetItem(id, p);
            }

            return plates == d.Plates ? d : d with { Plates = plates };
        }, ids.Count);

    /// <summary>Carga por área na laje (kN/m²) no caso, numa direção (eixos globais ou o z local da laje), somada às que houver.</summary>
    public static EditCommand AddPlatePressure(int plateId, int caseKey, double value, ShellLoadDirection direction = ShellLoadDirection.GlobalZ) =>
        new("edit.addPlatePressure", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (value == 0 || i < 0 || !d.Plates.ContainsKey(plateId))
                return d;
            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.Add(new PlatePressure(plateId, value, direction)) }) };
        }, plateId);

    /// <summary>
    /// Laje horizontal que tem em planta as duas pontas da linha (até 1 cm fora do contorno conta), a de cota mais perto da
    /// primeira ponta; nula se nenhuma tem as duas.
    /// </summary>
    public static Plate? SlabUnder(ModelDocument d, Vec3 a, Vec3 b) =>
        d.Plates.Values.Where(p => p.Kind == PlateKind.Slab && Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.999
                && InPlan(p.Outline, a) && InPlan(p.Outline, b))
            .OrderBy(p => Math.Abs(p.Outline[0].Z - a.Z)).ThenBy(p => p.Id).FirstOrDefault();

    private static bool InPlan(IReadOnlyList<Vector3> outline, Vec3 q, double tolerance = 0.01)
    {
        var inside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var (pi, pj) = (outline[i], outline[j]);
            var (ex, ey) = (pi.X - pj.X, pi.Y - pj.Y);
            var len2 = ex * ex + ey * ey;
            var t = len2 > 0 ? Math.Clamp(((q.X - pj.X) * ex + (q.Y - pj.Y) * ey) / len2, 0, 1) : 0;
            if (Math.Pow(q.X - pj.X - t * ex, 2) + Math.Pow(q.Y - pj.Y - t * ey, 2) <= tolerance * tolerance)
                return true; // sobre o lado
            if ((pi.Y > q.Y) != (pj.Y > q.Y) && q.X < pj.X + (q.Y - pj.Y) * ex / ey)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// Carga em linha (kN/m, vertical: negativa para baixo) na laje que tem as duas pontas, no caso, como a parede sobre a laje
    /// sem viga (formato 60). As pontas vão para a cota da laje. Sem laje com as duas pontas, nada muda.
    /// </summary>
    public static EditCommand AddLineLoad(int caseKey, Vec3 a, Vec3 b, double value, Action<Plate>? placed = null) =>
        new("edit.addPlateLineLoad", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (value == 0 || i < 0 || Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) < 1e-3 || SlabUnder(d, a, b) is not { } slab)
                return d;
            var z = slab.Outline[0].Z;
            placed?.Invoke(slab);
            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.Add(new PlateLineLoad(slab.Id, new Vector3(a.X, a.Y, z), new Vector3(b.X, b.Y, z), value)) }) };
        });

    /// <summary>A mesma carga por área em várias lajes, num passo de desfazer.</summary>
    public static EditCommand AddPlatePressure(IReadOnlyCollection<int> plateIds, int caseKey, double value, ShellLoadDirection direction = ShellLoadDirection.GlobalZ) =>
        new("edit.addPlatePressure", d => plateIds.Aggregate(d, (x, id) => AddPlatePressure(id, caseKey, value, direction).Apply(x)), plateIds.Count);

    /// <summary>Inverte o sentido da carga de laje (por área ou em linha) na posição <paramref name="index"/> do caso.</summary>
    public static EditCommand FlipPlatePressure(int caseKey, int index) =>
        new("edit.flipPlatePressure", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (i < 0 || index < 0 || index >= d.LoadCases[i].Loads.Count || (d.LoadCases[i].Loads[index] switch
            {
                PlatePressure pp => pp.Times(-1),
                PlateLineLoad pl => pl with { Value = -pl.Value },
                _ => (object?)null,
            }) is not { } flipped)
                return d;
            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.SetItem(index, flipped) }) };
        }, 1);

    /// <summary>
    /// Laje que recebe a abertura de contorno <paramref name="outline"/>: a menor cujo plano contém todos os cantos, com eles
    /// dentro do contorno e fora das aberturas que já existem. Nulo com a chave do texto quando nenhuma serve.
    /// </summary>
    public static (int? Plate, string? Problem) OpeningTarget(ModelDocument d, IReadOnlyList<Vec3> outline)
    {
        if (outline.Count < 3)
            return (null, "plate.error.points");
        if (Normal(outline).Length < 1e-9)
            return (null, "plate.error.collinear");
        var target = d.Plates.Values
            .Where(p => p.Outline.Count >= 3)
            .Select(p => (Plate: p, Corners: p.Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList()))
            .Where(x =>
            {
                var n = Normal(x.Corners).Normalized();
                var tolerance = 1e-3 * Math.Max(1, Extent(x.Corners));
                if (!outline.All(v => Math.Abs(Vec3.Dot(v - x.Corners[0], n)) <= tolerance))
                    return false;
                var holes = (x.Plate.Openings ?? []).Select(o => o.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList()).ToList();
                return outline.All(v => Inside(x.Corners, n, v) && !holes.Any(h => Inside(h, n, v)))
                    && holes.All(h => h.All(v => !Inside(outline, n, v)));
            })
            .OrderBy(x => Core.Model.PlaneGeometry.Area(x.Plate.Outline))
            .Select(x => (int?)x.Plate.Id)
            .FirstOrDefault();
        return target is null ? (null, "plate.opening.outside") : (target, null);
    }

    /// <summary>Abre a abertura na laje que a contém (uma edição); sem laje que a contenha, nada muda.</summary>
    public static EditCommand AddOpening(IReadOnlyList<Vec3> outline) =>
        new("edit.addOpening", d =>
        {
            if (OpeningTarget(d, outline).Plate is not { } id)
                return d;
            var p = d.Plates[id];
            IReadOnlyList<Vector3> hole = outline.Select(v => new Vector3(v.X, v.Y, v.Z)).ToList();
            return d with { Plates = d.Plates.SetItem(id, p with { Openings = [.. p.Openings ?? [], hole] }) };
        }, 1);

    /// <summary>Tira a abertura <paramref name="index"/> da laje (uma edição).</summary>
    public static EditCommand RemoveOpening(int plateId, int index) =>
        new("edit.removeOpening", d =>
        {
            if (!d.Plates.TryGetValue(plateId, out var p) || p.Openings is not { } o || index < 0 || index >= o.Count)
                return d;
            var rest = o.Where((_, i) => i != index).ToList();
            return d with { Plates = d.Plates.SetItem(plateId, p with { Openings = rest.Count == 0 ? null : rest }) };
        }, 1);

    /// <summary>Ponto dentro do polígono (no plano de normal <paramref name="n"/>), pela regra par-ímpar; a borda conta como dentro.</summary>
    private static bool Inside(IReadOnlyList<Vec3> polygon, Vec3 n, Vec3 p)
    {
        var u = (polygon[1] - polygon[0]).Normalized();
        var v = Vec3.Cross(n, u);
        (double X, double Y) Flat(Vec3 q) => (Vec3.Dot(q - polygon[0], u), Vec3.Dot(q - polygon[0], v));
        var pts = polygon.Select(Flat).ToList();
        var (x, y) = Flat(p);
        var inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
        {
            var (a, b) = (pts[i], pts[j]);
            var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
            if (Math.Abs(cross) <= 1e-9 && x >= Math.Min(a.X, b.X) - 1e-9 && x <= Math.Max(a.X, b.X) + 1e-9
                && y >= Math.Min(a.Y, b.Y) - 1e-9 && y <= Math.Max(a.Y, b.Y) + 1e-9)
                return true;
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>Apaga as lajes e as cargas delas em todos os casos.</summary>
    public static EditCommand DeletePlates(IReadOnlyCollection<int> ids) =>
        new("edit.deletePlates", d =>
        {
            var set = ids.Where(d.Plates.ContainsKey).ToHashSet();
            if (set.Count == 0)
                return d;
            return d with
            {
                Plates = d.Plates.RemoveRange(set),
                LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => (l is PlatePressure pp && set.Contains(pp.Plate)) || (l is PlateLineLoad pl && set.Contains(pl.Plate))) }).ToImmutableList(),
            };
        }, ids.Count);

    /// <summary>Cascas cujos nós estão todos na seleção (para carregar ou apagar uma placa escolhida por janela).</summary>
    public static IReadOnlyList<int> ShellsWithin(ModelDocument d, IReadOnlySet<int> nodes) =>
        d.Shells.Values.Where(s => s.Nodes.All(n => nodes.Contains(n.Id))).Select(s => s.Id).ToList();

    /// <summary>Pressão (kN/m², eixo z local; negativa empurra contra a normal) nas cascas, no caso indicado.</summary>
    public static EditCommand AddPressure(int caseKey, IReadOnlyCollection<int> shellIds, double value, ShellLoadDirection direction = ShellLoadDirection.GlobalZ) =>
        new("edit.addShellPressure", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (i < 0 || value == 0)
                return d;
            var loads = shellIds.Where(d.Shells.ContainsKey).Select(id => (object)new ShellPressure(d.Shells[id], value, direction)).ToList();
            if (loads.Count == 0)
                return d;
            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
        }, shellIds.Count);

    /// <summary>Apaga as cascas (e as cargas delas); os nós ficam.</summary>
    public static EditCommand DeleteShells(IReadOnlyCollection<int> ids) =>
        new("edit.deleteShells", d =>
        {
            var set = ids.Where(d.Shells.ContainsKey).ToHashSet();
            if (set.Count == 0)
                return d;
            bool Dead(object l) => l switch
            {
                ShellPressure p => set.Contains(p.Shell.Id),
                ShellTemperature t => set.Contains(t.Shell.Id),
                ShellPointLoad pl => set.Contains(pl.Shell.Id),
                ShellEdgeLoad e => set.Contains(e.Shell.Id),
                _ => false,
            };
            return d with
            {
                Shells = d.Shells.RemoveRange(set),
                LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(Dead) }).ToImmutableList(),
            };
        }, ids.Count);

    private static bool HasInnerNode(StructuralModel model, Member m)
    {
        var a = new Vec3(m.Start.X, m.Start.Y, m.Start.Z);
        var b = new Vec3(m.End.X, m.End.Y, m.End.Z);
        var ab = b - a;
        var len = ab.Length;
        if (len <= 0)
            return false;
        var u = ab * (1 / len);
        foreach (var n in model.Nodes)
        {
            if (n.Id == m.Start.Id || n.Id == m.End.Id)
                continue;
            var p = new Vec3(n.X, n.Y, n.Z) - a;
            var t = Vec3.Dot(p, u);
            if (t > 1e-4 && t < len - 1e-4 && (p - u * t).Length < 1e-4)
                return true;
        }

        return false;
    }

    private static Vec3 Normal(IReadOnlyList<Vec3> pts)
    {
        // Newell: normal de um polígono qualquer (zero se os pontos estão alinhados).
        var n = new Vec3(0, 0, 0);
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            n += new Vec3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        return n;
    }

    private static double Extent(IReadOnlyList<Vec3> pts) =>
        pts.SelectMany(p => pts.Select(q => (p - q).Length)).DefaultIfEmpty(0).Max();
}
