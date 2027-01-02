using System.Globalization;
using System.Text;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.OpenFoam;

/// <summary>Nível de malha para o estudo de convergência (ADR 0230, decisão 7).</summary>
public enum MeshLevel
{
    Coarse,
    Medium,
    Fine,
}

/// <summary>
/// Domínio do túnel virtual no referencial do caso: vento soprando em +x, terreno em z = 0, centro da base da
/// edificação na origem.
/// </summary>
/// <param name="CellSize">Lado da célula da malha de fundo (m).</param>
/// <param name="Blockage">Área frontal da caixa envolvente da edificação sobre a seção do domínio.</param>
public sealed record CaseDomain(
    double XMin, double XMax, double YMin, double YMax, double ZTop, double CellSize, int Nx, int Ny, int Nz, int SurfaceLevel,
    double BuildingHeight, double Blockage);

/// <summary>
/// Caso do OpenFOAM pronto para gravar: arquivos (caminho relativo → conteúdo), domínio, perfil de entrada e a
/// transformação do modelo para o caso. Cada pano de carga vira um patch <c>pano_&lt;número&gt;</c>, e é por ele que a
/// F.3 lê as pressões.
/// </summary>
/// <param name="Direction">Direção do vento (graus a partir de +X do modelo, anti-horário visto de +Z), como no 5.1c.</param>
/// <param name="Origin">Ponto do modelo levado à origem do caso (centro da base da edificação).</param>
public sealed record OpenFoamCase(
    IReadOnlyDictionary<string, string> Files, OpenFoamLine Line, double Direction, Vector3 Origin, CaseDomain Domain,
    InletProfile Inlet, IReadOnlyList<int> Panels, IReadOnlyList<string> Warnings)
{
    /// <summary>Nome do patch do pano no caso.</summary>
    public static string PatchName(int panel) => $"pano_{panel}";

    /// <summary>Patch do verso de um pano solto (a face oposta à normal do contorno).</summary>
    public static string BackName(int panel) => $"pano_{panel}_verso";

    /// <summary>Início do aviso dos panos soltos, que também vai para as mensagens do resultado.</summary>
    public const string FreePanelsNote = "Panos soltos";

    /// <summary>Início da mensagem das frestas fechadas só no túnel.</summary>
    public const string ClosedGapsNote = "Frestas fechadas só na geometria do túnel";

    /// <summary>
    /// Panos soltos (platibanda, marquise, parede de edificação aberta): ar dos dois lados. Na malha ganham espessura
    /// e o Cp é o líquido, frente menos verso, sem Cpi.
    /// </summary>
    public IReadOnlyList<int> FreePanels { get; init; } = [];

    /// <summary>Frestas fechadas só na geometria do túnel (o modelo não muda); vai para as mensagens do resultado.</summary>
    public string? ClosedGaps { get; init; }

    /// <summary>Utilitário que resolve o escoamento: <c>simpleFoam</c> na OpenCFD, <c>foamRun</c> na Foundation.</summary>
    public string Solver => Line == OpenFoamLine.OpenCfd ? "simpleFoam" : "foamRun";

    /// <summary>Grava os arquivos em <paramref name="directory"/> (criada se faltar).</summary>
    public void WriteTo(string directory)
    {
        foreach (var (path, text) in Files)
        {
            var full = Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text.ReplaceLineEndings("\n"));
            if (path == "Allrun" && !OperatingSystem.IsWindows())
                File.SetUnixFileMode(full, File.GetUnixFileMode(full) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
    }
}

/// <summary>
/// Gera o caso de vento do OpenFOAM a partir dos panos de carga (F.2, ADR 0230): STL com um sólido por pano, malha de
/// fundo por <c>blockMesh</c> com o domínio das diretrizes COST 732 e AIJ (10H a montante, 15H a jusante, 5H nas
/// laterais e acima, obstrução até 3%), ajuste por <c>snappyHexMesh</c>, perfil de entrada da NBR 6123 e RANS
/// permanente k-ω SST. Os dicionários são escritos aqui, sem copiar tutoriais do OpenFOAM.
/// </summary>
public static class OpenFoamCaseBuilder
{
    /// <summary>Obstrução máxima (Franke et al., 2007, COST 732).</summary>
    public const double MaxBlockage = 0.03;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Gera o caso com os dados de vento gravados no modelo (<see cref="StructuralModel.Wind"/>, formato 15).</summary>
    public static OpenFoamCase Build(StructuralModel model, double direction, OpenFoamLine line, MeshLevel level = MeshLevel.Medium, int? iterations = null,
        bool closeGaps = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        var w = model.Wind ?? throw new InvalidOperationException("O modelo não tem dados de vento.");
        var errors = w.Validate();
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        var code = w.Edition switch
        {
            "NBR6123:2023" => Nbr6123.Edition2023,
            "NBR6123:1988" => Nbr6123.Edition1988,
            _ => throw new InvalidOperationException($"Edição \"{w.Edition}\" da NBR 6123 não cadastrada."),
        };
        return Build(
            model, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category),
            w.BuildingClass is null ? null : Enum.Parse<BuildingClass>(w.BuildingClass), w.S3Group, direction, line, level, w.Panels, iterations, closeGaps);
    }

    public static OpenFoamCase Build(
        StructuralModel model, Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass? buildingClass,
        int s3Group, double direction, OpenFoamLine line, MeshLevel level = MeshLevel.Medium, IReadOnlyList<int>? panels = null,
        int? iterations = null, bool closeGaps = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(code);
        var selected = model.LoadPanels.Where(p => panels is null || panels.Contains(p.Id)).OrderBy(p => p.Id).ToList();
        if (selected.Count == 0) throw new ArgumentException("Nenhum pano de carga para o túnel virtual.", nameof(panels));
        var warnings = new List<string>();
        var gaps = Gaps(selected, closeGaps);
        string? closed = null;
        if (gaps.Count > 0 && closeGaps)
        {
            selected = gaps.Closed;
            closed = OpenFoamCase.ClosedGapsNote + " (o modelo não mudou): " + GapList(gaps.List, "movido") + ".";
            warnings.Add(closed);
        }
        else if (gaps.Count > 0)
            warnings.Add(GapText(gaps.List));

        var all = selected.SelectMany(p => p.Outline).ToList();
        // O chão é o nó mais baixo do modelo, como no gerador: a cobertura isolada fica no alto, não apoiada no chão.
        var ground = model.Nodes.Select(n => n.Z).Append(all.Min(p => p.Z)).Min();
        var origin = new Vector3((all.Min(p => p.X) + all.Max(p => p.X)) / 2, (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2, ground);
        var rad = direction * Math.PI / 180;
        var (cos, sin) = (Math.Cos(rad), Math.Sin(rad));
        // Gira o modelo de −direção em torno da origem: o vento do 5.1c, que sopra para (cos, sin), passa a soprar em +x.
        Vector3 ToCase(Vector3 p)
        {
            var d = p - origin;
            return new Vector3(d.X * cos + d.Y * sin, -d.X * sin + d.Y * cos, d.Z);
        }

        var outlines = selected.Select(p => (p.Id, Points: p.Outline.Select(ToCase).ToList())).ToList();
        var free = FreePanels(selected);
        var pts = outlines.SelectMany(o => o.Points).ToList();
        var (bx0, bx1, by0, by1, h) = (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y), pts.Max(p => p.Z));
        if (h <= 1e-6 || by1 - by0 <= 1e-6) throw new ArgumentException("Os panos não formam um volume.", nameof(panels));
        if (outlines.Any(o => o.Points.Count < 3)) throw new ArgumentException("Pano com menos de três vértices.", nameof(panels));

        var domain = Domain(bx0, bx1, by0, by1, h, level);
        // Pano solto vira chapa de duas células de refino de espessura, para a malha enxergar os dois lados.
        var thickness = 2 * domain.CellSize / (1 << domain.SurfaceLevel);
        var solids = outlines.SelectMany(o => free.Contains(o.Id) ? Plate(o.Id, o.Points, thickness) : [(OpenFoamCase.PatchName(o.Id), o.Points)]).ToList();
        solids.AddRange(Neighbors(model, ToCase, domain, warnings));
        if (free.Count > 0)
            warnings.Add(string.Create(PtBr, $"{OpenFoamCase.FreePanelsNote} (ar dos dois lados: platibanda, marquise ou edificação aberta): {string.Join(", ", free)}. " +
                         $"Na malha ganham {thickness:0.##} m de espessura, e o Cp é o líquido, frente menos verso, sem Cpi."));
        var cells = (double)domain.Nx * domain.Ny * domain.Nz;
        if (cells > 5e6) warnings.Add(string.Create(PtBr, $"Malha de fundo com {cells:#,0} células: confira a memória da máquina."));

        var cls = buildingClass ?? code.ClassFor(Math.Max(Math.Max(bx1 - bx0, by1 - by0), h));
        var inlet = InletProfile.FromNbr6123(code, v0, s1, category, cls, s3Group, h, domain.ZTop);
        // Texto para quem lê (a tela e o memorial): vírgula decimal sempre, qualquer que seja a língua da máquina.
        warnings.Add(string.Create(PtBr,
            $"Entrada: Vk(z) = V0·S1·S2(z)·S3 da {code.Designation}:{code.Edition}, categoria {category}, classe {cls}; " +
            $"Vk(h = {h:0.##} m) = {inlet.ReferenceSpeed:0.##} m/s; turbulência pela lei logarítmica (Richards e Hoxey) com u* = {inlet.FrictionVelocity:0.###} m/s, " +
            $"z0 = {inlet.RoughnessLength:0.####} m."));

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["constant/triSurface/edificacao.stl"] = Stl(solids),
            ["system/blockMeshDict"] = BlockMesh(domain),
            ["system/snappyHexMeshDict"] = SnappyHexMesh(domain, solids.Select(o => o.Name), bx0, bx1, by0, by1, line),
            ["system/controlDict"] = ControlDict(line, iterations ?? level switch { MeshLevel.Coarse => 300, MeshLevel.Medium => 800, _ => 1200 },
                solids.Select(o => o.Name).Where(n => n.StartsWith("pano_", StringComparison.Ordinal) && !n.EndsWith("_borda", StringComparison.Ordinal)), h),
            // O número de partes é trocado pelo de núcleos na hora de rodar (OpenFoamRunner).
            ["system/decomposeParDict"] = Header("dictionary", "decomposeParDict", "system") + "numberOfSubdomains 1;\nmethod scotch;\n",
            ["system/fvSchemes"] = FvSchemes(),
            ["system/fvSolution"] = FvSolution(),
            ["constant/boundaryData/inlet/points"] = InletPoints(domain, inlet),
            ["constant/boundaryData/inlet/0/U"] = InletValues(inlet, z => $"({F(inlet.Speeds[z])} 0 0)"),
            ["constant/boundaryData/inlet/0/omega"] = InletValues(inlet, z => F(inlet.SpecificDissipation(inlet.Heights[z]))),
            ["0/U"] = Field("volVectorField", "U", "[0 1 -1 0 0 0 0]", $"({F(inlet.ReferenceSpeed)} 0 0)",
                "inlet", "type timeVaryingMappedFixedValue;",
                "outlet", "type inletOutlet; inletValue uniform (0 0 0); value $internalField;",
                "wall", "type noSlip;"),
            ["0/p"] = Field("volScalarField", "p", "[0 2 -2 0 0 0 0]", "0",
                "inlet", "type zeroGradient;",
                "outlet", "type fixedValue; value uniform 0;",
                "wall", "type zeroGradient;"),
            ["0/k"] = Field("volScalarField", "k", "[0 2 -2 0 0 0 0]", F(inlet.TurbulentKineticEnergy),
                "inlet", $"type fixedValue; value uniform {F(inlet.TurbulentKineticEnergy)};",
                "outlet", "type inletOutlet; inletValue $internalField; value $internalField;",
                "wall", "type kqRWallFunction; value $internalField;"),
            ["0/omega"] = Field("volScalarField", "omega", "[0 0 -1 0 0 0 0]", F(inlet.SpecificDissipation(h)),
                "inlet", "type timeVaryingMappedFixedValue;",
                "outlet", "type inletOutlet; inletValue $internalField; value $internalField;",
                "wall", "type omegaWallFunction; value $internalField;"),
            ["0/nut"] = Field("volScalarField", "nut", "[0 2 -1 0 0 0 0]", "0",
                "inlet", "type calculated; value uniform 0;",
                "outlet", "type calculated; value uniform 0;",
                "wall", "type nutkWallFunction; value uniform 0;"),
            ["Allrun"] = Allrun(line),
        };
        foreach (var (name, text) in Physics(line)) files[name] = text;

        return new OpenFoamCase(files, line, direction, origin, domain, inlet, outlines.Select(o => o.Id).ToList(), warnings)
        {
            FreePanels = free.Order().ToList(),
            ClosedGaps = closed,
        };
    }

    /// <summary>Distância máxima, em metros, entre um vértice e o pano vizinho para contar como fresta (acima disso é afastamento de propósito).</summary>
    public const double GapLimit = 0.5;

    /// <summary>Fresta: vértice de um pano a mais de 1 mm e até <see cref="GapLimit"/> do pano mais próximo.</summary>
    public sealed record PanelGap(int Panel, Vector3 Vertex, int Other, Vector3 Closest)
    {
        public double Distance => (Closest - Vertex).Length;
    }

    /// <summary>
    /// Frestas entre os panos (como água do telhado que não encosta na parede): o túnel vê a edificação aberta por elas.
    /// Os vértices com fresta próximos entre si formam um grupo e vão todos ao ponto do grupo onde mais panos já se
    /// encontram (o canto parede–oitão puxa a borda da água, e não o contrário); vértice sozinho vai ao ponto mais
    /// próximo do pano vizinho. A lista traz o que muda (ou mudaria) e <c>Closed</c> as cópias dos panos fechadas.
    /// </summary>
    public static (int Count, IReadOnlyList<PanelGap> List, List<LoadPanel> Closed) Gaps(IReadOnlyList<LoadPanel> panels, bool close)
    {
        // Fresta só sai de borda aberta: lado do pano que nenhum outro pano cobre (o lado de cima da parede que a água não
        // alcança). O canto de um oitão em duas partes fica perto da água, mas os lados dele estão todos cobertos.
        // Caixa de cada pano, para não medir distância até panos longe (a tela refaz o aviso a cada mudança dos panos).
        var boxes = panels.ToDictionary(p => p.Id, p => (
            Min: new Vector3(p.Outline.Min(q => q.X), p.Outline.Min(q => q.Y), p.Outline.Min(q => q.Z)),
            Max: new Vector3(p.Outline.Max(q => q.X), p.Outline.Max(q => q.Y), p.Outline.Max(q => q.Z))));
        bool Near(LoadPanel o, Vector3 p, double d)
        {
            var (lo, hi) = boxes[o.Id];
            return p.X >= lo.X - d && p.X <= hi.X + d && p.Y >= lo.Y - d && p.Y <= hi.Y + d && p.Z >= lo.Z - d && p.Z <= hi.Z + d;
        }

        bool Covered(Vector3 p, int self) => panels.Any(o => o.Id != self && Near(o, p, 1e-3) && (ClosestOn(o.Outline, p) - p).Length <= 1e-3);
        bool Open(LoadPanel panel, int i)
        {
            var o = panel.Outline;
            Vector3 a = o[(i + o.Count - 1) % o.Count], v = o[i], b = o[(i + 1) % o.Count];
            return new[] { 0.25, 0.5, 0.75 }.Any(t => !Covered(v + (a - v) * t, panel.Id) || !Covered(v + (b - v) * t, panel.Id));
        }

        // Vértice de borda aberta e o pano vizinho mais próximo dele.
        var open = new List<(int K, int I, PanelGap Gap)>();
        for (var k = 0; k < panels.Count; k++)
            for (var i = 0; i < panels[k].Outline.Count; i++)
            {
                var v = panels[k].Outline[i];
                if (!Open(panels[k], i)) continue;
                var near = panels.Where(o => o.Id != panels[k].Id && Near(o, v, GapLimit))
                    .Select(o => new PanelGap(panels[k].Id, v, o.Id, ClosestOn(o.Outline, v)))
                    .Where(g => g.Distance is > 1e-3 and <= GapLimit).MinBy(g => g.Distance);
                if (near is not null) open.Add((k, i, near));
            }

        // Grupos por proximidade (ligação simples entre os vértices com fresta).
        var group = Enumerable.Range(0, open.Count).ToArray();
        int Root(int a) => group[a] == a ? a : group[a] = Root(group[a]);
        for (var a = 0; a < open.Count; a++)
            for (var b = a + 1; b < open.Count; b++)
                if ((open[a].Gap.Vertex - open[b].Gap.Vertex).Length <= GapLimit) group[Root(a)] = Root(b);

        int Meeting(Vector3 p) => panels.Count(o => o.Outline.Any(q => (q - p).Length <= 1e-3));
        var outlines = panels.Select(p => p.Outline.ToList()).ToList();
        var gaps = new List<PanelGap>();
        foreach (var members in Enumerable.Range(0, open.Count).GroupBy(Root))
        {
            var list = members.Select(m => open[m]).ToList();
            var target = list.Count == 1 ? (Vector3?)null : list.Select(m => m.Gap.Vertex).OrderByDescending(Meeting).First();
            foreach (var (k, i, gap) in list)
            {
                var to = target ?? gap.Closest;
                if ((to - gap.Vertex).Length <= 1e-3) continue;
                gaps.Add(gap with { Closest = to });
                outlines[k][i] = to;
            }
        }

        var closed = panels.Select((p, k) => close ? p with { Outline = outlines[k] } : p).ToList();
        return (gaps.Count, gaps, closed);
    }

    /// <summary>Aviso das frestas antes de rodar, com os panos e a distância.</summary>
    public static string GapText(IReadOnlyList<PanelGap> gaps) =>
        $"Frestas entre panos: {GapList(gaps, "a")}. O túnel vê a edificação aberta por elas: os panos da borda viram panos soltos, e um pano mais fino que a malha some dela. " +
        "A caixa \"Fechar frestas só no túnel\" vem marcada e fecha só na geometria do túnel; desmarque se a abertura for de propósito.";

    private static string GapList(IReadOnlyList<PanelGap> gaps, string verb) => string.Join("; ", gaps
        .GroupBy(g => (g.Panel, g.Other))
        .Select(g => $"pano {g.Key.Panel} {verb} {g.Max(x => x.Distance).ToString("0.###", PtBr)} m do pano {g.Key.Other}"));

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    // Ponto do polígono (triângulos do recorte de orelhas) mais próximo de p.
    internal static Vector3 ClosestOn(IReadOnlyList<Vector3> outline, Vector3 p)
    {
        var best = outline[0];
        foreach (var (a, b, c) in Triangles(outline))
        {
            var q = ClosestOnTriangle(p, outline[a], outline[b], outline[c]);
            if ((q - p).Length < (best - p).Length) best = q;
        }

        return best;
    }

    // Ericson, Real-Time Collision Detection (2005), 5.1.5.
    private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        double d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        double d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        double d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        var denom = 1 / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    /// <summary>
    /// Panos com ar dos dois lados. De um ponto logo à frente e de outro logo atrás do pano saem raios para o lado de
    /// cada um, na horizontal ou subindo: o lado está fora quando algum raio escapa sem cruzar outro pano (a casca não
    /// tem piso, por isso nenhum raio desce). Pano da casca fechada tem um lado preso dentro; platibanda e marquise têm
    /// os dois lados fora.
    /// </summary>
    internal static HashSet<int> FreePanels(IReadOnlyList<LoadPanel> panels)
    {
        var tris = panels.Select(p => (p.Id, Triangles: Triangles(p.Outline).Select(t => (p.Outline[t.A], p.Outline[t.B], p.Outline[t.C])).ToList())).ToList();
        var size = panels.SelectMany(p => p.Outline).Select(v => Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)))).Max() + 1;
        // Direções de 0° a 85° de elevação, a cada 15° de azimute (com um desvio para não cair em arestas).
        var rays = (from e in new[] { 0.0, 20, 40, 60, 85 }
                    from a in Enumerable.Range(0, 24)
                    let az = (15 * a + 3.7) * Math.PI / 180
                    let el = e * Math.PI / 180
                    select new Vector3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el))).ToList();
        var free = new HashSet<int>();
        foreach (var panel in panels)
        {
            var p = panel.Outline;
            var normal = Vector3.Zero;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) normal += Vector3.Cross(p[j], p[i]);
            if (normal.Length < 1e-12) continue;
            normal *= 1 / normal.Length;
            var (a, b, c) = Triangles(p) is [var t, ..] ? (p[t.A], p[t.B], p[t.C]) : (p[0], p[1], p[2]);
            var centre = (a + b + c) * (1.0 / 3);
            var others = tris.Where(o => o.Id != panel.Id).SelectMany(o => o.Triangles).ToList();
            bool Outside(Vector3 side) => rays.Where(r => Vector3.Dot(r, side) >= -1e-9)
                .Any(r => !others.Any(t => Crosses(centre + side * (1e-4 * size), r, t, 3 * size)));
            if (Outside(normal) && Outside(normal * -1)) free.Add(panel.Id);
        }

        return free;
    }

    // Möller e Trumbore (1997): o raio from + s·dir, 0 < s < reach, cruza o triângulo.
    private static bool Crosses(Vector3 from, Vector3 dir, (Vector3 A, Vector3 B, Vector3 C) t, double reach)
    {
        var (e1, e2) = (t.B - t.A, t.C - t.A);
        var pv = Vector3.Cross(dir, e2);
        var det = Vector3.Dot(e1, pv);
        if (Math.Abs(det) < 1e-12) return false;
        var tv = from - t.A;
        var uu = Vector3.Dot(tv, pv) / det;
        if (uu < 0 || uu > 1) return false;
        var qv = Vector3.Cross(tv, e1);
        var vv = Vector3.Dot(dir, qv) / det;
        if (vv < 0 || uu + vv > 1) return false;
        var s = Vector3.Dot(e2, qv) / det;
        return s > 0 && s < reach;
    }

    // Chapa do pano solto: frente (patch do pano) deslocada de e/2 ao longo da normal do contorno, verso deslocado de
    // e/2 ao contrário e com o contorno invertido, e as bordas num patch à parte, que não entra no Cp.
    private static IEnumerable<(string Name, List<Vector3> Points)> Plate(int id, List<Vector3> p, double thickness)
    {
        var normal = Vector3.Zero;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) normal += Vector3.Cross(p[j], p[i]);
        var half = normal * (thickness / 2 / normal.Length);
        var front = p.Select(v => v + half).ToList();
        var back = p.Select(v => v - half).ToList();
        yield return (OpenFoamCase.PatchName(id), front);
        yield return (OpenFoamCase.BackName(id), Enumerable.Reverse(back).ToList());
        for (var i = 0; i < p.Count; i++)
        {
            var k = (i + 1) % p.Count;
            yield return ($"pano_{id}_borda", [back[i], back[k], front[k], front[i]]);
        }
    }

    /// <summary>
    /// Domínio pelas diretrizes (Franke et al., 2007; Tominaga et al., 2008): 15H a jusante, 5H acima e nas laterais,
    /// alargadas até a obstrução ficar em 3%, e 10H a montante, o dobro do mínimo das diretrizes: com a entrada a 5H
    /// a pressão da edificação ainda chega nela (+0,155·q no galpão IBLab), a velocidade fixa da entrada põe pressão
    /// total a mais no escoamento e o Cp de barlavento sobe 0,13 a 0,15 (docs/benchmarks.md, "Entrada do túnel").
    /// Células cúbicas de H/4, H/6 ou H/8 pelo nível.
    /// </summary>
    /// <summary>Distância da entrada à face de barlavento, em alturas da edificação.</summary>
    public const double Upstream = 10;

    internal static CaseDomain Domain(double bx0, double bx1, double by0, double by1, double h, MeshLevel level)
    {
        var width = by1 - by0;
        var zTop = 6 * h;
        // W·H / ((W + 2m)·6H) ≤ 3%  →  m ≥ (W/(6·0,03) − W)/2.
        var lateral = Math.Max(5 * h, (width / (6 * MaxBlockage) - width) / 2);
        var (n, surface) = level switch { MeshLevel.Coarse => (4, 2), MeshLevel.Medium => (6, 3), _ => (8, 3) };
        var cell = h / n;
        var (x0, x1, y0, y1) = (bx0 - Upstream * h, bx1 + 15 * h, by0 - lateral, by1 + lateral);
        int Count(double length) => (int)Math.Ceiling(length / cell - 1e-9);
        return new CaseDomain(x0, x1, y0, y1, zTop, cell, Count(x1 - x0), Count(y1 - y0), Count(zTop), surface, h,
            width * h / ((y1 - y0) * zTop));
    }

    /// <summary>
    /// Edificações vizinhas do arquivo (formato 41) como blocos fechados no STL, patch <c>vizinho_N</c>, sem Cp. A base no
    /// nível do chão desce uma célula abaixo dele, para não coincidir com a face do chão; o bloco que sai do domínio fica de
    /// fora, com aviso.
    /// </summary>
    private static IEnumerable<(string Name, List<Vector3> Points)> Neighbors(
        StructuralModel model, Func<Vector3, Vector3> toCase, CaseDomain d, List<string> warnings)
    {
        var list = new List<(string, List<Vector3>)>();
        var (inside, outside) = (0, 0);
        foreach (var (nb, k) in model.NeighborBuildings.Select((nb, k) => (nb, k + 1)))
        {
            var foot = nb.Footprint.Select(toCase).ToList();
            var top = foot.Select(p => new Vector3(p.X, p.Y, p.Z + nb.Height)).ToList();
            if (foot.Any(p => p.X <= d.XMin || p.X >= d.XMax || p.Y <= d.YMin || p.Y >= d.YMax) || top[0].Z >= d.ZTop)
            {
                outside++;
                continue;
            }

            var z0 = foot[0].Z <= 1e-6 ? -d.CellSize : foot[0].Z;
            var bottom = foot.Select(p => new Vector3(p.X, p.Y, z0)).ToList();
            var name = $"vizinho_{k}";
            for (var i = 0; i < foot.Count; i++)
            {
                var j = (i + 1) % foot.Count;
                list.Add((name, [bottom[i], bottom[j], top[j], top[i]]));
            }

            list.Add((name, top));
            list.Add((name, Enumerable.Reverse(bottom).ToList()));
            inside++;
        }

        if (inside > 0) warnings.Add($"Edificações vizinhas: {inside} bloco(s) no túnel, como obstáculo, sem Cp.");
        if (outside > 0) warnings.Add($"Edificações vizinhas: {outside} bloco(s) fora do domínio do túnel ficaram de fora.");
        return list;
    }

    // Um sólido por pano, triangulado por recorte de orelhas: serve também ao pano côncavo (cobertura em L, T ou U).
    private static string Stl(IEnumerable<(string Name, List<Vector3> Points)> outlines)
    {
        var sb = new StringBuilder();
        foreach (var group in outlines.GroupBy(o => o.Name))
        {
            var name = group.Key;
            sb.Append("solid ").Append(name).Append('\n');
            foreach (var (_, p) in group)
            foreach (var (a, b, c) in Triangles(p))
            {
                var n = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
                var len = n.Length;
                if (len < 1e-12) continue;
                n *= 1 / len;
                sb.Append($"  facet normal {F(n.X)} {F(n.Y)} {F(n.Z)}\n    outer loop\n");
                foreach (var v in new[] { p[a], p[b], p[c] }) sb.Append($"      vertex {F(v.X)} {F(v.Y)} {F(v.Z)}\n");
                sb.Append("    endloop\n  endfacet\n");
            }

            sb.Append("endsolid ").Append(name).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Triângulos de um pano plano por recorte de orelhas (D. Eberly, "Triangulation by Ear Clipping", Geometric
    /// Tools, 2008), no mesmo sentido do contorno, para a normal do pano não virar.
    /// </summary>
    internal static List<(int A, int B, int C)> Triangles(IReadOnlyList<Vector3> p)
    {
        // Normal de Newell: projeta no plano do pano e dá o sentido do contorno.
        var normal = Vector3.Zero;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            normal += Vector3.Cross(p[j], p[i]);
        var ring = Enumerable.Range(0, p.Count).ToList();
        var result = new List<(int, int, int)>();
        bool Convex(int a, int b, int c) => Vector3.Dot(Vector3.Cross(p[b] - p[a], p[c] - p[b]), normal) > 1e-12;
        bool Inside(Vector3 q, int a, int b, int c) =>
            Vector3.Dot(Vector3.Cross(p[b] - p[a], q - p[a]), normal) >= 0
            && Vector3.Dot(Vector3.Cross(p[c] - p[b], q - p[b]), normal) >= 0
            && Vector3.Dot(Vector3.Cross(p[a] - p[c], q - p[c]), normal) >= 0;
        while (ring.Count > 3)
        {
            var cut = false;
            for (var k = 0; k < ring.Count && !cut; k++)
            {
                var (a, b, c) = (ring[(k + ring.Count - 1) % ring.Count], ring[k], ring[(k + 1) % ring.Count]);
                if (!Convex(a, b, c) || ring.Any(v => v != a && v != b && v != c && Inside(p[v], a, b, c)))
                    continue;
                result.Add((a, b, c));
                ring.RemoveAt(k);
                cut = true;
            }

            if (!cut) // contorno degenerado (vértices alinhados): fecha em leque o que sobrou
            {
                for (var k = 1; k + 1 < ring.Count; k++) result.Add((ring[0], ring[k], ring[k + 1]));
                return result;
            }
        }

        if (ring.Count == 3) result.Add((ring[0], ring[1], ring[2]));
        return result;
    }

    private static string BlockMesh(CaseDomain d) => Header("dictionary", "blockMeshDict", "system") + $$"""
        convertToMeters 1;

        vertices
        (
            ({{F(d.XMin)}} {{F(d.YMin)}} 0)
            ({{F(d.XMax)}} {{F(d.YMin)}} 0)
            ({{F(d.XMax)}} {{F(d.YMax)}} 0)
            ({{F(d.XMin)}} {{F(d.YMax)}} 0)
            ({{F(d.XMin)}} {{F(d.YMin)}} {{F(d.ZTop)}})
            ({{F(d.XMax)}} {{F(d.YMin)}} {{F(d.ZTop)}})
            ({{F(d.XMax)}} {{F(d.YMax)}} {{F(d.ZTop)}})
            ({{F(d.XMin)}} {{F(d.YMax)}} {{F(d.ZTop)}})
        );

        blocks
        (
            hex (0 1 2 3 4 5 6 7) ({{d.Nx}} {{d.Ny}} {{d.Nz}}) simpleGrading (1 1 1)
        );

        boundary
        (
            inlet { type patch; faces ((0 4 7 3)); }
            outlet { type patch; faces ((2 6 5 1)); }
            ground { type wall; inGroups (wall); faces ((0 3 2 1)); }
            top { type symmetryPlane; faces ((4 5 6 7)); }
            lateralMin { type symmetryPlane; faces ((1 5 4 0)); }
            lateralMax { type symmetryPlane; faces ((3 7 6 2)); }
        );

        """;

    private static string SnappyHexMesh(CaseDomain d, IEnumerable<string> patches, double bx0, double bx1, double by0, double by1, OpenFoamLine line)
    {
        var regions = string.Join("\n", patches.Distinct().Select(n => $"                {n} {{ name {n}; }}"));
        var h = d.BuildingHeight;
        // Ponto do fluido a montante, longe da edificação e fora de faces de célula.
        var inside = $"({F(d.XMin + 0.5 * (bx0 - d.XMin) + 0.0123 * d.CellSize)} {F(d.YMin + 0.0137 * d.CellSize + d.CellSize)} {F(0.5 * h + 0.0119 * d.CellSize)})";
        var insideKey = line == OpenFoamLine.OpenCfd ? "locationInMesh" : "insidePoint";
        // A Foundation 14 só aceita "level N" no modo inside (a 11 já aceitava); a OpenCFD segue com "levels".
        var wakeLevel = line == OpenFoamLine.OpenCfd ? "levels ((1e15 1));" : "level 1;";
        return Header("dictionary", "snappyHexMeshDict", "system") + $$"""
            castellatedMesh true;
            snap            true;
            addLayers       false;

            geometry
            {
                edificacao
                {
                    type triSurfaceMesh;
                    file "edificacao.stl";
                    regions
                    {
            {{regions}}
                    }
                }
                esteira
                {
                    type searchableBox;
                    min ({{F(bx0 - h)}} {{F(by0 - h)}} 0);
                    max ({{F(bx1 + 3 * h)}} {{F(by1 + h)}} {{F(2 * h)}});
                }
            }

            castellatedMeshControls
            {
                maxLocalCells 2000000;
                maxGlobalCells 20000000;
                minRefinementCells 10;
                maxLoadUnbalance 0.1;
                nCellsBetweenLevels 3;
                features ();
                refinementSurfaces
                {
                    edificacao
                    {
                        level ({{d.SurfaceLevel}} {{d.SurfaceLevel}});
                        patchInfo { type wall; inGroups (wall); }
                    }
                }
                resolveFeatureAngle 30;
                refinementRegions
                {
                    esteira { mode inside; {{wakeLevel}} }
                }
                {{insideKey}} {{inside}};
                allowFreeStandingZoneFaces true;
            }

            snapControls
            {
                nSmoothPatch 3;
                tolerance 2.0;
                nSolveIter 50;
                nRelaxIter 5;
                nFeatureSnapIter 10;
                implicitFeatureSnap true;
                explicitFeatureSnap false;
                multiRegionFeatureSnap false;
            }

            addLayersControls
            {
                relativeSizes true;
                layers {}
                expansionRatio 1.2;
                finalLayerThickness 0.5;
                minThickness 0.1;
                nGrow 0;
                featureAngle 60;
                nRelaxIter 3;
                nSmoothSurfaceNormals 1;
                nSmoothNormals 3;
                nSmoothThickness 10;
                maxFaceThicknessRatio 0.5;
                maxThicknessToMedialRatio 0.3;
                minMedialAxisAngle 90;
                nBufferCellsNoExtrude 0;
                nLayerIter 50;
            }

            meshQualityControls
            {
                maxNonOrtho 65;
                maxBoundarySkewness 20;
                maxInternalSkewness 4;
                maxConcave 80;
                minVol 1e-13;
                minTetQuality 1e-15;
                minArea -1;
                minTwist 0.02;
                minDeterminant 0.001;
                minFaceWeight 0.05;
                minVolRatio 0.01;
                minTriangleTwist -1;
                nSmoothScale 4;
                errorReduction 0.75;
                relaxed { maxNonOrtho 75; }
            }

            mergeTolerance 1e-6;

            """;
    }

    // Pressão média de cada pano a cada iteração (postProcessing/pano_<n>/0/surfaceFieldValue.dat), lida pela F.3.
    /// <summary>
    /// Iterações entre gravações dos campos (só a última fica, purgeWrite 1): se o computador desligar ou reiniciar no
    /// meio, o "Continuar cálculo" ou um <c>startFrom latestTime</c> à mão retomam dali. Na malha média do galpão de
    /// 15 × 40 m (1,4 milhão de células) uma rodada caiu na iteração 223 de 800 sem nada gravado (26/12).
    /// </summary>
    internal const int WriteEvery = 100;

    /// <summary>Maior divisor de <paramref name="iterations"/> até <see cref="WriteEvery"/>, para a última iteração também ser gravada.</summary>
    /// <remarks>Sem divisor de 10 para cima (número primo acima de 100, por exemplo), grava só no fim.</remarks>
    internal static int WriteInterval(int iterations) =>
        Enumerable.Range(1, Math.Min(iterations, WriteEvery)).Last(d => iterations % d == 0) is var d && d >= 10 ? d : iterations;

    private static string ControlDict(OpenFoamLine line, int end, IEnumerable<string> patches, double h)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(end, 10);
        var application = line == OpenFoamLine.OpenCfd ? "application simpleFoam;" : "application foamRun;\n\nsolver incompressibleFluid;";
        var select = line == OpenFoamLine.OpenCfd
            ? "libs (fieldFunctionObjects); regionType patch; name"
            : "libs (\"libfieldFunctionObjects.so\"); select patch; patch";
        var functions = string.Join("\n", patches.Distinct().Select(n =>
            $"    {n} {{ type surfaceFieldValue; {select} {n}; operation areaAverage; fields (p); writeFields false; writeControl timeStep; writeInterval 1; log false; }}"));
        // Campos para a janela do vento (OpenFoamFlowField): U num plano horizontal a meia altura e num vertical na
        // linha do vento, e p nas faces da edificação, no último passo.
        var (cut, plane) = line == OpenFoamLine.OpenCfd ? ("cuttingPlane", "") : ("cutPlane", " planeType pointAndNormal;");
        var libs = line == OpenFoamLine.OpenCfd ? "libs (sampling);" : "libs (\"libsampling.so\");";
        functions += $$"""

                visualizacao
                {
                    type surfaces; {{libs}} writeControl writeTime; surfaceFormat raw; fields (U p); interpolationScheme cellPoint;
                    surfaces
                    (
                        {{OpenFoamFlowField.HorizontalPlane}} { type {{cut}};{{plane}} point (0 0 {{F(h / 2)}}); normal (0 0 1); interpolate false; }
                        {{OpenFoamFlowField.VerticalPlane}} { type {{cut}};{{plane}} point (0 0 0); normal (0 1 0); interpolate false; }
                        {{OpenFoamFlowField.Building}} { type patch; patches ("pano_.*"); interpolate false; }
                    );
                }
            """;
        return Header("dictionary", "controlDict", "system") + $$"""
            {{application}}

            startFrom startTime;
            startTime 0;
            stopAt endTime;
            endTime {{end}};
            deltaT 1;
            writeControl timeStep;
            writeInterval {{WriteInterval(end)}};
            purgeWrite 1;
            writeFormat ascii;
            writePrecision 8;
            writeCompression off;
            timeFormat general;
            timePrecision 6;
            runTimeModifiable true;

            functions
            {
            {{functions}}
            }

            """;
    }

    private static string FvSchemes() => Header("dictionary", "fvSchemes", "system") + """
        ddtSchemes { default steadyState; }

        gradSchemes
        {
            default Gauss linear;
            grad(U) cellLimited Gauss linear 1;
        }

        divSchemes
        {
            default Gauss linear;
            div(phi,U) bounded Gauss linearUpwind grad(U);
            div(phi,k) bounded Gauss upwind;
            div(phi,omega) bounded Gauss upwind;
        }

        laplacianSchemes { default Gauss linear limited corrected 0.5; }

        interpolationSchemes { default linear; }

        snGradSchemes { default limited corrected 0.5; }

        wallDist { method meshWave; }

        """;

    private static string FvSolution() => Header("dictionary", "fvSolution", "system") + """
        solvers
        {
            p
            {
                solver GAMG;
                smoother GaussSeidel;
                tolerance 1e-7;
                relTol 0.1;
            }

            "(U|k|omega)"
            {
                solver smoothSolver;
                smoother symGaussSeidel;
                tolerance 1e-8;
                relTol 0.1;
            }
        }

        SIMPLE
        {
            nNonOrthogonalCorrectors 0;
            consistent yes;
            residualControl
            {
                p 1e-4;
                U 1e-5;
                "(k|omega)" 1e-5;
            }
        }

        relaxationFactors
        {
            equations
            {
                U 0.9;
                ".*" 0.7;
            }
        }

        """;

    // Viscosidade do ar a ~20 °C e RANS k-ω SST; os nomes dos arquivos mudam entre as linhas (ADR 0230, decisão 8).
    private static IEnumerable<(string Name, string Text)> Physics(OpenFoamLine line)
    {
        const string ras = "simulationType RAS;\n\nRAS\n{\n    model kOmegaSST;\n    turbulence on;\n    printCoeffs on;\n}\n";
        if (line == OpenFoamLine.OpenCfd)
        {
            yield return ("constant/transportProperties", Header("dictionary", "transportProperties", "constant") +
                "transportModel Newtonian;\n\nnu [0 2 -1 0 0 0 0] 1.5e-05;\n");
            yield return ("constant/turbulenceProperties", Header("dictionary", "turbulenceProperties", "constant") + ras);
        }
        else
        {
            yield return ("constant/physicalProperties", Header("dictionary", "physicalProperties", "constant") +
                "viscosityModel constant;\n\nnu [0 2 -1 0 0 0 0] 1.5e-05;\n");
            yield return ("constant/momentumTransport", Header("dictionary", "momentumTransport", "constant") + ras);
        }
    }

    // Duas colunas de pontos (laterais do domínio) em cada altura do perfil: a interpolação do OpenFOAM pede um plano.
    private static string InletPoints(CaseDomain d, InletProfile inlet)
    {
        // Sem cabeçalho FoamFile: a Foundation 11 recusa, e a OpenCFD aceita a lista pura.
        var sb = new StringBuilder();
        sb.Append(2 * inlet.Heights.Count).Append("\n(\n");
        foreach (var y in new[] { d.YMin, d.YMax })
            foreach (var z in inlet.Heights) sb.Append($"({F(d.XMin)} {F(y)} {F(z)})\n");
        return sb.Append(")\n").ToString();
    }

    private static string InletValues(InletProfile inlet, Func<int, string> value)
    {
        var sb = new StringBuilder();
        sb.Append(2 * inlet.Heights.Count).Append("\n(\n");
        for (var side = 0; side < 2; side++)
            for (var i = 0; i < inlet.Heights.Count; i++) sb.Append(value(i)).Append('\n');
        return sb.Append(")\n").ToString();
    }

    private static string Field(string cls, string name, string dimensions, string internalValue, params string[] patches)
    {
        var sb = new StringBuilder(Header(cls, name, "0"));
        sb.Append($"dimensions {dimensions};\n\ninternalField uniform {internalValue};\n\nboundaryField\n{{\n");
        for (var i = 0; i < patches.Length; i += 2)
        {
            // "wall" é o grupo do terreno e dos panos (inGroups no blockMesh e no snappyHexMesh).
            sb.Append($"    {patches[i]}\n    {{\n        {patches[i + 1]}\n    }}\n");
        }

        sb.Append("    \"(top|lateralMin|lateralMax)\"\n    {\n        type symmetryPlane;\n    }\n");
        // Fronteiras entre processadores, quando o 0/ original vai para cada processor depois da malha em paralelo.
        sb.Append("    \"proc.*\"\n    {\n        type processor;\n        value $internalField;\n    }\n}\n");
        return sb.ToString();
    }

    private static string Allrun(OpenFoamLine line)
    {
        var solver = line == OpenFoamLine.OpenCfd ? "simpleFoam" : "foamRun";
        return $"""
            #!/bin/sh
            # Caso gerado pelo Reação (ADR 0230). Rode com o ambiente do OpenFOAM carregado (source <instalação>/etc/bashrc).
            cd "${"{"}0%/*{"}"}" || exit 1
            blockMesh > log.blockMesh 2>&1 || exit 1
            snappyHexMesh -overwrite > log.snappyHexMesh 2>&1 || exit 1
            checkMesh > log.checkMesh 2>&1 || exit 1
            {solver} > log.{solver} 2>&1

            """;
    }

    private static string Header(string cls, string obj, string location) => $$"""
        /* Gerado pelo Reação (ADR 0230). OPENFOAM® é marca registrada da OpenCFD Limited, que não aprova nem endossa este programa. */
        FoamFile
        {
            version     2.0;
            format      ascii;
            class       {{cls}};
            location    "{{location}}";
            object      {{obj}};
        }

        """;

    private static string F(double v) => v.ToString("0.#########", Inv);
}
