using Reacao.Core.IO;
using Reacao.Core.Meshing;
using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>Trecho de uma barra do modelo no modelo de análise: a fração [Start, End] da barra original.</summary>
public sealed record MemberPiece(int MemberId, double Start, double End);

/// <summary>
/// Modelo de análise (ADR 0050): cópia do modelo em que as entidades de projeto viram entrada do solver. O modelo do
/// usuário não muda. Em ordem:
/// <list type="number">
/// <item>as cargas dos panos viram cargas distribuídas nas barras (<see cref="PanelLoadDistribution"/>);</item>
/// <item>a disposição da seção com "considerar no cálculo" vira trecho rígido, somado ao da barra;</item>
/// <item>cada placa é malhada (<see cref="PanelMesher.Polygon"/>), as cargas da placa viram pressões nas cascas e as
/// barras de pórtico que recebem nós da malha são divididas nesses nós, com as cargas repartidas;</item>
/// <item>com <see cref="AnalysisSettings.MemberDivisions"/> maior que 1, cada barra de pórtico prismática é dividida
/// em partes iguais (<see cref="PanelMesher.SubdivideMembers"/>), para o P-Delta, a flambagem e a modal pegarem a
/// curvatura dentro da barra; os trechos ficam em <see cref="MemberPieces"/>.</item>
/// </list>
/// Sem placas, panos, disposição considerada nem divisões, a cópia é igual ao modelo. Os casos e as combinações estão na mesma
/// ordem do modelo do usuário.
/// </summary>
public sealed class AnalysisModel
{
    private AnalysisModel(
        StructuralModel model,
        IReadOnlyDictionary<int, IReadOnlyList<int>> plateShells,
        IReadOnlyDictionary<int, IReadOnlyList<MemberPiece>> memberPieces,
        IReadOnlyList<string> notes)
    {
        Model = model;
        PlateShells = plateShells;
        MemberPieces = memberPieces;
        Notes = notes;
    }

    /// <summary>Modelo pronto para o solver.</summary>
    public StructuralModel Model { get; }

    /// <summary>Elementos de casca gerados para cada placa, pelo número da placa.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> PlateShells { get; }

    /// <summary>
    /// Barras do modelo de análise que vieram de cada barra dividida: número da barra original → trechos, do início
    /// para o fim. O primeiro trecho mantém o número da barra. Barras não divididas não aparecem.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<MemberPiece>> MemberPieces { get; }

    /// <summary>Observações para o usuário (carga de pano sem barra, barra que não pôde ser dividida…).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Verdadeiro quando o modelo tem algo que só o modelo de análise leva ao solver.</summary>
    public static bool IsNeeded(StructuralModel model) =>
        model.Plates.Count > 0 || model.LoadPanels.Count > 0
        || model.Members.Any(m => m.Placement is { AffectsAnalysis: true, IsNeutral: false })
        || model.LoadCases.Any(c => c.PlatePressures.Count > 0 || c.PanelLoads.Count > 0)
        || model.Analysis.MemberDivisions > 1;

    /// <summary>Monta o modelo de análise.</summary>
    /// <param name="model">Modelo do usuário (não é alterado).</param>
    /// <param name="panelResolution">Divisões da grade dos panos de carga.</param>
    /// <param name="tolerance">Distância para nós coincidentes e barras no plano (m).</param>
    public static AnalysisModel Build(StructuralModel model, int panelResolution = PanelLoadDistribution.DefaultResolution, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(model);
        var copy = ModelFile.FromJson(ModelFile.ToJson(model), out _);
        var notes = new List<string>();

        DistributePanels(copy, panelResolution, tolerance, notes);
        ApplyPlacements(copy);
        var plateShells = new Dictionary<int, IReadOnlyList<int>>();
        var pieces = new Dictionary<int, IReadOnlyList<MemberPiece>>();
        if (copy.Plates.Count > 0)
        {
            MeshPlates(copy, plateShells, tolerance, notes);
            SplitMembers(copy, pieces, tolerance, notes);
        }

        Subdivide(copy, copy.Analysis.MemberDivisions, pieces, tolerance);

        foreach (var c in copy.LoadCases)
        {
            c.ClearAreaLoads();
        }

        return new AnalysisModel(copy, plateShells, pieces, notes);
    }

    private static void DistributePanels(StructuralModel model, int resolution, double tolerance, List<string> notes)
    {
        foreach (var c in model.LoadCases)
        {
            foreach (var load in c.PanelLoads)
            {
                if (model.FindLoadPanel(load.Panel) is not { } panel)
                {
                    notes.Add($"Caso \"{c.Name}\": o pano {load.Panel} não existe; a carga foi ignorada.");
                    continue;
                }

                var result = PanelLoadDistribution.Distribute(model, panel, load, resolution, tolerance);
                foreach (var l in result.Loads)
                {
                    c.Add(l);
                }

                var total = Math.Abs(load.Value) * PlaneGeometry.Area(panel.Outline);
                if (Math.Abs(result.Unassigned) > 1e-9 * Math.Max(1, total))
                {
                    notes.Add($"Caso \"{c.Name}\", pano {panel.Id}: {Math.Abs(result.Unassigned):0.###} kN não acharam barra e ficaram fora da análise.");
                }
            }
        }
    }

    private static void ApplyPlacements(StructuralModel model)
    {
        foreach (var m in model.Members.Where(m => m.Placement is { AffectsAnalysis: true, IsNeutral: false }).ToList())
        {
            var (start, end) = m.Placement!.AxisOffsets(m, m.Section.Bounds);
            var placed = Copy(m, m.Id, m.Start, m.End, m.ConnectionAtStart, m.ConnectionAtEnd, m.OffsetAtStart + start, m.OffsetAtEnd + end, m.Foundation);
            Replace(model, m, new[] { (placed, 0.0, 1.0) });
        }
    }

    /// <summary>Elementos reservados a cada placa: a placa n fica com os números n·<see cref="PlateShellBlock"/> + 1 em diante.</summary>
    public const int PlateShellBlock = 100_000;

    private static void MeshPlates(StructuralModel model, Dictionary<int, IReadOnlyList<int>> plateShells, double tolerance, List<string> notes)
    {
        // Numeração estável: cada placa tem a sua faixa, que não depende das outras placas nem da ordem de malha.
        var stable = model.Shells.All(s => s.Id < PlateShellBlock) && model.Nodes.All(n => n.Id < PlateShellBlock)
            && model.Plates.All(p => p.Id > 0 && p.Id < int.MaxValue / PlateShellBlock - 1);
        if (!stable)
        {
            notes.Add($"Os nós e os elementos das placas ficam com a numeração da malha, que pode mudar entre cálculos: há nó ou casca do usuário com número a partir de {PlateShellBlock} ou placa com número fora da faixa.");
        }

        foreach (var plate in model.Plates.OrderBy(p => p.Id))
        {
            var normal = PlaneGeometry.Normal(plate.Outline);
            var origin = plate.Outline[0];
            var polygon = plate.Outline;
            var through = model.Nodes
                .Select(n => new Vector3(n.X, n.Y, n.Z))
                .Where(p => Math.Abs(Vector3.Dot(p - origin, normal)) <= tolerance && InsidePlate(plate, p, tolerance))
                .ToList();
            var lastNode = model.Nodes.Count == 0 ? 0 : model.Nodes.Max(n => n.Id);
            var (membrane, bending) = SlabThickness(plate, notes);
            var properties = new PanelProperties(membrane, plate.Material) { BendingThickness = bending, MaterialDirection = plate.LocalAxisX };
            var shells = QuadMesh(model, plate, properties, tolerance)
                ?? OrthogonalMesh(model, plate, properties, tolerance)
                ?? PanelMesher.Polygon(model, polygon, plate.MeshSize, properties, plate.Openings, through, tolerance).Shells;
            // Nós novos desta placa (na ordem da malha), com a mesma faixa dos elementos: os de outras placas e os do
            // usuário que a malha reaproveita ficam como estão.
            var fresh = model.Nodes.Where(n => n.Id > lastNode).OrderBy(n => n.Id).ToList();
            if (stable && shells.Count < PlateShellBlock && fresh.Count < PlateShellBlock)
            {
                foreach (var s in shells)
                {
                    model.RemoveShell(s.Id);
                }

                var renamed = new Dictionary<Node, Node>(ReferenceEqualityComparer.Instance);
                foreach (var n in fresh)
                {
                    model.RemoveNode(n.Id);
                }

                for (var k = 0; k < fresh.Count; k++)
                {
                    renamed[fresh[k]] = model.AddNode(plate.Id * PlateShellBlock + k + 1, fresh[k].X, fresh[k].Y, fresh[k].Z);
                }

                shells = shells.Select((s, k) => model.AddShell(s.WithId(plate.Id * PlateShellBlock + k + 1,
                    s.Nodes.Select(n => renamed.GetValueOrDefault(n, n)).ToList()))).ToList();
            }
            else if (stable)
            {
                notes.Add($"Placa {plate.Id}: a malha passa de {PlateShellBlock - 1} nós ou elementos e fica com a numeração da malha.");
            }

            shells = SlabRegions(model, plate, shells, notes);
            plateShells[plate.Id] = shells.Select(s => s.Id).ToList();
            if (plate.Kind == PlateKind.Wall)
            {
                SupportWallBase(model, plate, tolerance, notes);
            }

            foreach (var c in model.LoadCases)
            {
                foreach (var load in c.PlatePressures.Where(l => l.Plate == plate.Id))
                {
                    foreach (var shell in shells)
                    {
                        c.Add(new ShellPressure(shell, load.Value, load.Direction));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Malha de quadriláteros da placa de quatro cantos sem aberturas (issue #98), ou nulo quando ela não cabe:
    /// <list type="bullet">
    /// <item>retângulo: grade com linhas por todos os nós do modelo que estão dentro da placa ou sobre o contorno
    /// (pilares, nós das vigas de borda), que assim entram na malha;</item>
    /// <item>quadrilátero convexo qualquer: malha mapeada, só se não houver outro nó do modelo dentro dele ou sobre
    /// os lados além dos cantos (a malha mapeada não passa por pontos dados); senão fica a de triângulos.</item>
    /// </list>
    /// </summary>
    private static IReadOnlyList<ShellElement>? QuadMesh(StructuralModel model, Plate plate, PanelProperties properties, double tolerance)
    {
        var o = plate.Outline;
        if (o.Count != 4 || plate.Openings is { Count: > 0 })
        {
            return null;
        }

        var normal = PlaneGeometry.Normal(o);
        var u = (o[1] - o[0]).Normalized();
        var v = Vector3.Cross(normal, u);
        (double U, double V) To2D(Vector3 q) => (Vector3.Dot(q - o[0], u), Vector3.Dot(q - o[0], v));
        var corners = o.Select(To2D).ToArray();

        // Sentido de giro e distância com sinal de cada ponto a cada lado (positiva para dentro).
        double Cross(int i, (double U, double V) p)
        {
            var (a, b) = (corners[i], corners[(i + 1) % 4]);
            return (b.U - a.U) * (p.V - a.V) - (b.V - a.V) * (p.U - a.U);
        }

        var turn = Math.Sign(Cross(0, corners[2]));
        double Inward(int i, (double U, double V) p) => turn * Cross(i, p) / (o[(i + 1) % 4] - o[i]).Length;
        if (turn == 0 || Enumerable.Range(0, 4).Any(i => Inward(i, corners[(i + 2) % 4]) <= tolerance || Inward(i, corners[(i + 3) % 4]) <= tolerance))
        {
            return null; // não convexo ou degenerado
        }

        var inPlate = model.Nodes
            .Select(n => new Vector3(n.X, n.Y, n.Z))
            .Where(p => Math.Abs(Vector3.Dot(p - o[0], normal)) <= tolerance && Enumerable.Range(0, 4).All(i => Inward(i, To2D(p)) >= -tolerance))
            .ToList();
        var rectangle = Enumerable.Range(0, 4).All(i =>
            Math.Abs(Vector3.Dot(o[(i + 1) % 4] - o[i], o[(i + 2) % 4] - o[(i + 1) % 4])) <= tolerance * (o[(i + 1) % 4] - o[i]).Length);
        if (rectangle)
        {
            return PanelMesher.Rectilinear(model, o, plate.MeshSize, properties, through: inPlate, tolerance: tolerance).Shells;
        }

        return inPlate.All(p => o.Any(c => (c - p).Length <= tolerance))
            ? PanelMesher.QuadrilateralBySize(model, o[0], o[1], o[2], o[3], plate.MeshSize, properties, tolerance: tolerance).Shells
            : null;
    }

    /// <summary>
    /// Malha de quadriláteros da placa de contorno ortogonal (em L, T, U, com reentrâncias) e aberturas retangulares,
    /// todos os lados paralelos ou perpendiculares ao primeiro (<see cref="PanelMesher.Rectilinear"/>, ADR 00195). A
    /// grade passa pelos vértices e pelos nós do modelo dentro da placa ou sobre os lados. Nulo quando há lado
    /// inclinado: fica a malha de triângulos.
    /// </summary>
    private static IReadOnlyList<ShellElement>? OrthogonalMesh(StructuralModel model, Plate plate, PanelProperties properties, double tolerance)
    {
        var o = plate.Outline;
        var openings = plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>();
        var u = (o[1] - o[0]).Normalized();
        var normal = PlaneGeometry.Normal(o);
        var v = Vector3.Cross(normal, u);
        bool Orthogonal(IReadOnlyList<Vector3> polygon) => Enumerable.Range(0, polygon.Count).All(i =>
        {
            var side = polygon[(i + 1) % polygon.Count] - polygon[i];
            return Math.Abs(Vector3.Dot(side, u)) <= tolerance || Math.Abs(Vector3.Dot(side, v)) <= tolerance;
        });

        if (o.Count < 4 || !Orthogonal(o) || !openings.All(Orthogonal))
        {
            return null;
        }

        static bool OnSides(IReadOnlyList<Vector3> polygon, Vector3 p, double tolerance) => Enumerable.Range(0, polygon.Count).Any(i =>
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            var ab = b - a;
            var t = Math.Clamp(Vector3.Dot(p - a, ab) / Vector3.Dot(ab, ab), 0, 1);
            return (a + ab * t - p).Length <= tolerance;
        });

        var through = model.Nodes
            .Select(n => new Vector3(n.X, n.Y, n.Z))
            .Where(p => Math.Abs(Vector3.Dot(p - o[0], normal)) <= tolerance
                && (InsidePlate(plate, p, tolerance) || OnSides(o, p, tolerance) || openings.Any(h => OnSides(h, p, tolerance))))
            .ToList();
        return PanelMesher.Rectilinear(model, o, plate.MeshSize, properties, openings, through, tolerance).Shells;
    }

    /// <summary>
    /// Parede apoiada na base (formato 17, ADR 0241): nos lados horizontais mais baixos do contorno, os nós da malha
    /// entre dois nós apoiados vizinhos com as mesmas restrições (sem molas nem eixos inclinados) recebem essas
    /// restrições, como a parede sobre a fundação entre os apoios lançados. Sem dois apoios assim, nada muda.
    /// </summary>
    private static void SupportWallBase(StructuralModel model, Plate plate, double tolerance, List<string> notes)
    {
        var o = plate.Outline;
        var bottom = o.Min(p => p.Z);
        var supports = model.Supports.ToDictionary(s => s.Node.Id);
        static bool Simple(Support s) => s.Axes is null && s.Springs.All(k => k == 0);
        var added = 0;
        for (var i = 0; i < o.Count; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Count]);
            if (Math.Abs(a.Z - bottom) > tolerance || Math.Abs(b.Z - bottom) > tolerance)
            {
                continue;
            }

            var ab = b - a;
            var length = ab.Length;
            var line = model.Nodes
                .Select(n => (Node: n, T: Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - a, ab) / (length * length)))
                .Where(x => x.T >= -tolerance / length && x.T <= 1 + tolerance / length
                    && (a + ab * x.T - new Vector3(x.Node.X, x.Node.Y, x.Node.Z)).Length <= tolerance)
                .OrderBy(x => x.T)
                .ToList();
            var held = line.Select((x, k) => (k, Support: supports.GetValueOrDefault(x.Node.Id))).Where(x => x.Support is not null).ToList();
            for (var j = 0; j + 1 < held.Count; j++)
            {
                var (left, right) = (held[j].Support!, held[j + 1].Support!);
                if (!Simple(left) || !Simple(right) || !left.Fixes.SequenceEqual(right.Fixes))
                {
                    continue;
                }

                for (var k = held[j].k + 1; k < held[j + 1].k; k++)
                {
                    var support = model.AddSupport(new Support(line[k].Node, left.Fixes));
                    supports[support.Node.Id] = support;
                    added++;
                }
            }
        }

        if (added > 0)
        {
            notes.Add($"Parede {plate.Id}: {added} nós da malha na base apoiados como os apoios lançados nas pontas.");
        }
    }

    /// <summary>
    /// Espessuras de membrana e de flexão da casca pelo tipo de laje (ADR 0132, item 3). Nervurada bidirecional: a de
    /// membrana (e de peso) é o volume de concreto por área, mesa mais as nervuras das duas direções sem contar o
    /// cruzamento duas vezes; a de flexão é a da maciça com a inércia da seção T por metro, h_eq = ∛(12·I/s), como
    /// <c>SlabGeometry.EquivalentBendingThickness</c> no Reacao.Codes. Sem sistema, ou maciça: a espessura da placa.
    /// </summary>
    private static (double Membrane, double? Bending) SlabThickness(Plate plate, List<string> notes)
    {
        switch (plate.System)
        {
            case null or { Type: SlabType.Solid }:
                return (plate.Thickness, null);
            case { Type: SlabType.Ribbed, TwoWay: true, RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf }:
                var web = h - hf;
                var membrane = hf + web * (2 * bw * s - bw * bw) / (s * s);
                var (aFlange, aWeb) = (s * hf, bw * web);
                var y = (aFlange * hf / 2 + aWeb * (hf + web / 2)) / (aFlange + aWeb);
                var inertia = s * hf * hf * hf / 12 + aFlange * (y - hf / 2) * (y - hf / 2) + bw * web * web * web / 12 + aWeb * Math.Pow(hf + web / 2 - y, 2);
                return (membrane, Math.Cbrt(12 * inertia / s));
            default:
                // shortcut: grelha das unidirecionais, alveolar e steel deck vêm nas próximas partes da ADR 0132.
                notes.Add($"Placa {plate.Id}: a laje do tipo {plate.System.Type}{(plate.System.TwoWay ? " bidirecional" : "")} ainda é calculada como maciça de {plate.Thickness:0.###} m.");
                return (plate.Thickness, null);
        }
    }

    /// <summary>
    /// Regiões da laje (ADR 0132): o elemento cujo centro cai numa região maciça ou num capitel fica com a espessura
    /// dela, cheia na flexão. A região segue a malha (pelo centro do elemento). O rebaixo ainda não desloca o plano.
    /// </summary>
    private static IReadOnlyList<ShellElement> SlabRegions(StructuralModel model, Plate plate, IReadOnlyList<ShellElement> shells, List<string> notes)
    {
        var regions = plate.Regions ?? Array.Empty<SlabRegion>();
        if (regions.Any(r => r.Kind == SlabRegionKind.Recess))
        {
            notes.Add($"Placa {plate.Id}: o rebaixo ainda não desloca o plano da laje na análise.");
        }

        var thick = regions.Where(r => r.Kind != SlabRegionKind.Recess && r.Thickness is not null).ToList();
        if (thick.Count == 0)
        {
            return shells;
        }

        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var u = (plate.Outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);
        (double, double) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v));
        var polygons = thick.Select(r => (Region: r, Polygon: r.Outline.Select(To2D).ToArray())).ToList();
        var result = new List<ShellElement>(shells.Count);
        var changed = 0;
        foreach (var shell in shells)
        {
            var c = shell.Nodes.Aggregate(Vector3.Zero, (a, n) => a + new Vector3(n.X, n.Y, n.Z)) * (1.0 / shell.Nodes.Count);
            var center = To2D(c);
            // Capitel ganha da região maciça quando as duas cobrem o elemento.
            var hit = polygons.Where(p => PanelLoadDistribution.Inside(p.Polygon, center))
                .OrderByDescending(p => p.Region.Kind == SlabRegionKind.Drop).Select(p => p.Region).FirstOrDefault();
            if (hit is null)
            {
                result.Add(shell);
                continue;
            }

            model.RemoveShell(shell.Id);
            result.Add(model.AddShell(shell.WithThickness(hit.Thickness!.Value, null)));
            changed++;
        }

        notes.Add($"Placa {plate.Id}: {changed} elementos da malha nas regiões maciças e capitéis, com a espessura da região.");
        return result;
    }

    private static bool InsidePlate(Plate plate, Vector3 p, double tolerance)
    {
        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var u = (plate.Outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);
        (double, double) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v));
        var point = To2D(p);
        bool In(IReadOnlyList<Vector3> polygon) => PanelLoadDistribution.Inside(polygon.Select(To2D).ToArray(), point);
        return In(plate.Outline) && !(plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>()).Any(In);
    }

    /// <summary>
    /// Divide as barras de pórtico nos nós que caem sobre o eixo (nós da malha das placas), como
    /// <see cref="PanelMesher.SplitMembersAtNodes"/>, mas repartindo as cargas das barras entre os trechos.
    /// </summary>
    private static void SplitMembers(StructuralModel model, Dictionary<int, IReadOnlyList<MemberPiece>> result, double tolerance, List<string> notes)
    {
        var nextId = model.Members.Count == 0 ? 1 : model.Members.Max(m => m.Id) + 1;
        foreach (var m in model.Members.OrderBy(m => m.Id).ToList())
        {
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
            var length = axis.Length;
            if (length <= tolerance)
            {
                continue;
            }

            var cuts = new List<(double T, Node Node)>();
            foreach (var n in model.Nodes)
            {
                if (ReferenceEquals(n, m.Start) || ReferenceEquals(n, m.End))
                {
                    continue;
                }

                var p = new Vector3(n.X, n.Y, n.Z) - a;
                var t = Vector3.Dot(p, axis) / (length * length);
                if (t > tolerance / length && t < 1 - tolerance / length && (p - axis * t).Length <= tolerance)
                {
                    cuts.Add((t, n));
                }
            }

            if (cuts.Count == 0)
            {
                continue;
            }

            // Empenamento impedido: o fator de Vlasov da barra inteira (torque constante) vai para a torção de cada
            // trecho, e os trechos em série dão a mesma rigidez à torção da barra. Seção variável: cada trecho leva as
            // seções da barra nas pontas dele e as intermediárias que caem nele.
            var warping = m.Behavior == MemberBehavior.Frame && m.IsPrismatic ? Member.WarpingFactor(m, m.Length) : 1.0;
            var modifiers = warping == 1.0 ? m.Modifiers
                : (m.Modifiers ?? new StiffnessModifiers()) with { Torsion = (m.Modifiers?.Torsion ?? 1.0) * warping };
            var deformable = m.Length;
            cuts.Sort((x, y) => x.T.CompareTo(y.T));
            var stations = new List<(double T, Node Node)> { (0.0, m.Start) };
            stations.AddRange(cuts);
            stations.Add((1.0, m.End));
            Vector3 Offset(double t) => m.OffsetAtStart * (1 - t) + m.OffsetAtEnd * t;
            var parts = new List<(Member Piece, double T0, double T1)>();
            for (var i = 0; i + 1 < stations.Count; i++)
            {
                var (t0, n0) = stations[i];
                var (t1, n1) = stations[i + 1];
                ElasticFoundation? foundation = null;
                if (m.Foundation is { } f)
                {
                    var k0 = f.At(t0);
                    var k1 = f.At(t1);
                    foundation = new ElasticFoundation(k0[1], k0[2], k0[0], k1[1], k1[2], k1[0]) { Contact = f.Contact };
                }

                var piece = Copy(m, i == 0 ? m.Id : nextId++, n0, n1,
                    i == 0 ? m.ConnectionAtStart : EndConnection.Rigid,
                    i + 2 == stations.Count ? m.ConnectionAtEnd : EndConnection.Rigid,
                    Offset(t0), Offset(t1), foundation);
                if (!m.IsPrismatic || m.WarpingRestraint != WarpingRestraint.None)
                {
                    // A barra deformável é linear em t (trechos rígidos interpolados), então a posição nela é t·L.
                    var (x0, x1) = (t0 * deformable, t1 * deformable);
                    piece = new Member(piece.Id, n0, n1, m.SectionAt(x0), m.Material, m.Behavior)
                    {
                        RollAngle = piece.RollAngle,
                        ConnectionAtStart = piece.ConnectionAtStart,
                        ConnectionAtEnd = piece.ConnectionAtEnd,
                        OffsetAtStart = piece.OffsetAtStart,
                        OffsetAtEnd = piece.OffsetAtEnd,
                        SectionAtEnd = m.IsPrismatic ? null : m.SectionAt(x1),
                        SectionStations = m.IsPrismatic ? null : m.SectionStations?
                            .Where(st => st.Position > x0 && st.Position < x1).Select(st => st with { Position = st.Position - x0 }).ToList(),
                        InertiaVariation = m.InertiaVariation,
                        AxialLimit = m.AxialLimit,
                        Modifiers = modifiers,
                        Foundation = foundation,
                        Design = m.Design,
                        Criterion = m.Criterion,
                        Placement = m.Placement,
                    };
                }

                parts.Add((piece, t0, t1));
            }

            Replace(model, m, parts);
            result[m.Id] = parts.Select(p => new MemberPiece(p.Piece.Id, p.T0, p.T1)).ToList();
        }
    }

    /// <summary>
    /// Divide cada barra em <paramref name="divisions"/> partes iguais e junta os trechos aos da divisão pelas placas:
    /// a fração de cada trecho novo é medida na barra do usuário.
    /// </summary>
    private static void Subdivide(StructuralModel model, int divisions, Dictionary<int, IReadOnlyList<MemberPiece>> pieces, double tolerance)
    {
        if (divisions <= 1)
        {
            return;
        }

        // Barra atual → (barra do usuário, fração inicial e final nela) e geometria antes da divisão.
        var owner = model.Members.ToDictionary(m => m.Id, m => (Original: m.Id, T0: 0.0, T1: 1.0));
        foreach (var (original, list) in pieces)
        {
            foreach (var p in list)
            {
                owner[p.MemberId] = (original, p.Start, p.End);
            }
        }

        static Vector3 At(Node n) => new(n.X, n.Y, n.Z);
        var geometry = model.Members.ToDictionary(m => m.Id, m => (Start: At(m.Start), Length: (At(m.End) - At(m.Start)).Length));

        foreach (var (id, parts) in PanelMesher.SubdivideMembers(model, divisions, tolerance))
        {
            var (original, t0, t1) = owner[id];
            var (a, length) = geometry[id];
            double T(Node n) => t0 + (t1 - t0) * (At(n) - a).Length / length;
            var list = pieces.TryGetValue(original, out var existing) ? existing.ToList() : new List<MemberPiece> { new(original, 0, 1) };
            var index = list.FindIndex(p => p.MemberId == id);
            list.RemoveAt(index);
            list.InsertRange(index, parts.Select(m => new MemberPiece(m.Id, T(m.Start), T(m.End))));
            pieces[original] = list;
        }
    }

    /// <summary>Troca a barra pelos trechos no modelo e nas cargas de todos os casos.</summary>
    private static void Replace(StructuralModel model, Member old, IReadOnlyList<(Member Piece, double T0, double T1)> parts)
    {
        model.RemoveMember(old.Id);
        foreach (var (piece, _, _) in parts)
        {
            model.AddMember(piece);
        }

        foreach (var c in model.LoadCases)
        {
            c.ReplaceMember(old, parts);
        }
    }

    private static Member Copy(
        Member m, int id, Node start, Node end, EndConnection atStart, EndConnection atEnd, Vector3 offsetAtStart, Vector3 offsetAtEnd,
        ElasticFoundation? foundation) =>
        new(id, start, end, m.Section, m.Material, m.Behavior)
        {
            RollAngle = m.RollAngle,
            ConnectionAtStart = atStart,
            ConnectionAtEnd = atEnd,
            OffsetAtStart = offsetAtStart,
            OffsetAtEnd = offsetAtEnd,
            WarpingRestraint = m.WarpingRestraint,
            SectionAtEnd = m.SectionAtEnd,
            SectionStations = m.SectionStations,
            InertiaVariation = m.InertiaVariation,
            AxialLimit = m.AxialLimit,
            Modifiers = m.Modifiers,
            Foundation = foundation,
            Design = m.Design,
            Criterion = m.Criterion,
            Placement = m.Placement,
        };
}
