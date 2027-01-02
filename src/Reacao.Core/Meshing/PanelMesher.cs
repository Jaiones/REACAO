using Reacao.Core.Model;

namespace Reacao.Core.Meshing;

/// <summary>Propriedades comuns aos elementos de casca gerados para um painel (laje, parede, radier).</summary>
public sealed record PanelProperties(double Thickness, Material Material)
{
    public bool ThinPlate { get; init; }
    public double? BendingThickness { get; init; }
    public ShellModifiers? Modifiers { get; init; }
    public double FoundationModulus { get; init; }
    public FoundationContact FoundationContact { get; init; } = FoundationContact.Both;
    public OrthotropicMaterial? Orthotropy { get; init; }
    public Vector3? MaterialDirection { get; init; }
}

/// <summary>
/// Malha de um painel: <see cref="Grid"/> traz os nós por linha e coluna (i ao longo do lado 1–2, j ao longo do
/// lado 1–4; nulo onde uma abertura retirou todos os elementos vizinhos) e <see cref="Shells"/> os elementos criados.
/// </summary>
public sealed record PanelMesh(Node?[,] Grid, IReadOnlyList<ShellElement> Shells)
{
    /// <summary>Nós da malha, sem os vazios das aberturas.</summary>
    public IEnumerable<Node> Nodes => Grid.Cast<Node?>().Where(n => n is not null).Select(n => n!);

    /// <summary>Nós de um dos quatro lados do painel: 0 = lado 1–2, 1 = lado 2–3, 2 = lado 4–3, 3 = lado 1–4.</summary>
    public IReadOnlyList<Node> Edge(int edge)
    {
        var ni = Grid.GetLength(0);
        var nj = Grid.GetLength(1);
        var nodes = edge switch
        {
            0 => Enumerable.Range(0, ni).Select(i => Grid[i, 0]),
            1 => Enumerable.Range(0, nj).Select(j => Grid[ni - 1, j]),
            2 => Enumerable.Range(0, ni).Select(i => Grid[i, nj - 1]),
            3 => Enumerable.Range(0, nj).Select(j => Grid[0, j]),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), "O lado vai de 0 a 3."),
        };
        return nodes.Where(n => n is not null).Select(n => n!).ToList();
    }
}

/// <summary>Malha de triângulos de um painel de contorno qualquer.</summary>
/// <param name="Nodes">Todos os nós da malha.</param>
/// <param name="Shells">Elementos criados.</param>
/// <param name="BoundaryNodes">Nós sobre o contorno e sobre as aberturas, na ordem em que foram percorridos.</param>
public sealed record PolygonMesh(IReadOnlyList<Node> Nodes, IReadOnlyList<ShellElement> Shells, IReadOnlyList<Node> BoundaryNodes);

/// <summary>
/// Geração automática de malha de cascas para painéis de quatro lados retos e divisão das barras nos nós da malha,
/// para que lajes, paredes e vigas fiquem ligadas nó a nó.
/// </summary>
public static class PanelMesher
{
    /// <summary>
    /// Malha regular (mapeada) de um painel de quatro cantos, dados em sequência ao redor do painel. Os nós que
    /// coincidem com nós já existentes no modelo (dentro de <paramref name="tolerance"/>) são reaproveitados: é assim
    /// que painéis vizinhos, pilares e vigas ficam ligados.
    /// </summary>
    /// <param name="divisions12">Número de elementos ao longo dos lados 1–2 e 4–3.</param>
    /// <param name="divisions14">Número de elementos ao longo dos lados 1–4 e 2–3.</param>
    /// <param name="isOpening">Devolve verdadeiro para o centro de um elemento que cai numa abertura (não é criado).</param>
    public static PanelMesh Quadrilateral(
        StructuralModel model,
        Vector3 corner1,
        Vector3 corner2,
        Vector3 corner3,
        Vector3 corner4,
        int divisions12,
        int divisions14,
        PanelProperties properties,
        Func<Vector3, bool>? isOpening = null,
        double tolerance = 1e-6)
    {
        if (divisions12 < 1 || divisions14 < 1)
        {
            throw new ArgumentException("O painel precisa de pelo menos um elemento em cada direção.");
        }

        Vector3 Point(double r, double s) =>
            corner1 * ((1 - r) * (1 - s)) + corner2 * (r * (1 - s)) + corner3 * (r * s) + corner4 * ((1 - r) * s);

        var keep = new bool[divisions12, divisions14];
        for (var i = 0; i < divisions12; i++)
        {
            for (var j = 0; j < divisions14; j++)
            {
                keep[i, j] = isOpening is null || !isOpening(Point((i + 0.5) / divisions12, (j + 0.5) / divisions14));
            }
        }

        return Build(
            model, divisions12, divisions14, (i, j) => Point((double)i / divisions12, (double)j / divisions14), keep, properties, tolerance);
    }

    /// <summary>Cria os nós (reaproveitando os existentes) e os elementos de uma grade, sem as células retiradas.</summary>
    private static PanelMesh Build(
        StructuralModel model, int ni, int nj, Func<int, int, Vector3> point, bool[,] keep, PanelProperties properties, double tolerance)
    {
        var locator = new NodeLocator(model, tolerance);
        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        var grid = new Node?[ni + 1, nj + 1];
        for (var i = 0; i <= ni; i++)
        {
            for (var j = 0; j <= nj; j++)
            {
                var used = false;
                for (var a = Math.Max(0, i - 1); a <= Math.Min(ni - 1, i) && !used; a++)
                {
                    for (var b = Math.Max(0, j - 1); b <= Math.Min(nj - 1, j) && !used; b++)
                    {
                        used = keep[a, b];
                    }
                }

                if (!used)
                {
                    continue;
                }

                var p = point(i, j);
                var node = locator.Find(p);
                if (node is null)
                {
                    node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                    locator.Add(node);
                }

                grid[i, j] = node;
            }
        }

        var nextShell = model.Shells.Count == 0 ? 1 : model.Shells.Max(s => s.Id) + 1;
        var shells = new List<ShellElement>();
        for (var j = 0; j < nj; j++)
        {
            for (var i = 0; i < ni; i++)
            {
                if (!keep[i, j])
                {
                    continue;
                }

                var shell = new ShellElement(
                    nextShell++, grid[i, j]!, grid[i + 1, j]!, grid[i + 1, j + 1]!, grid[i, j + 1]!, properties.Thickness, properties.Material)
                {
                    ThinPlate = properties.ThinPlate,
                    BendingThickness = properties.BendingThickness,
                    Modifiers = properties.Modifiers,
                    FoundationModulus = properties.FoundationModulus,
                    FoundationContact = properties.FoundationContact,
                    Orthotropy = properties.Orthotropy,
                    MaterialDirection = properties.MaterialDirection,
                };
                shells.Add(model.AddShell(shell));
            }
        }

        return new PanelMesh(grid, shells);
    }

    /// <summary>
    /// Malha de um painel plano de contorno ortogonal (em L, T, U, com reentrâncias) e aberturas retangulares: todos
    /// os lados do contorno e das aberturas precisam ser paralelos ou perpendiculares ao primeiro lado. As linhas da
    /// malha passam por todos os vértices e nenhum elemento passa de <paramref name="maxSize"/>, de modo que o
    /// contorno é representado exatamente. Contornos com lados inclinados ou curvos ainda não são malhados aqui:
    /// divida-os em painéis de quatro lados (<see cref="Quadrilateral"/>), que se ligam pelos nós comuns.
    /// </summary>
    /// <param name="outline">Vértices do contorno, em sequência (o sentido define a normal dos elementos).</param>
    /// <param name="openings">Vértices de cada abertura, em sequência.</param>
    /// <param name="through">Pontos por onde a malha precisa passar (pilares, pontas de paredes e de vigas, cargas):
    /// viram nós, e as linhas da malha por eles servem de lados para cargas em linha e para dividir as barras.</param>
    public static PanelMesh Rectilinear(
        StructuralModel model,
        IReadOnlyList<Vector3> outline,
        double maxSize,
        PanelProperties properties,
        IReadOnlyList<IReadOnlyList<Vector3>>? openings = null,
        IReadOnlyList<Vector3>? through = null,
        double tolerance = 1e-6,
        IReadOnlyList<Vector3>? refine = null)
    {
        if (outline.Count < 4)
        {
            throw new ArgumentException("O contorno ortogonal precisa de pelo menos quatro vértices.", nameof(outline));
        }

        if (maxSize <= 0)
        {
            throw new ArgumentException("O tamanho máximo do elemento precisa ser positivo.", nameof(maxSize));
        }

        // Normal pelo método de Newell (vale para contorno não convexo) e eixos do painel.
        var normal = Vector3.Zero;
        for (var i = 0; i < outline.Count; i++)
        {
            normal += Vector3.Cross(outline[i], outline[(i + 1) % outline.Count]);
        }

        normal = normal.Normalized();
        var origin = outline[0];
        var u = (outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);

        List<(double U, double V)> Project(IReadOnlyList<Vector3> polygon, string what)
        {
            var result = new List<(double, double)>();
            foreach (var p in polygon)
            {
                var d = p - origin;
                if (Math.Abs(Vector3.Dot(d, normal)) > tolerance)
                {
                    throw new ArgumentException($"{what}: os vértices precisam estar no mesmo plano.");
                }

                result.Add((Vector3.Dot(d, u), Vector3.Dot(d, v)));
            }

            for (var i = 0; i < result.Count; i++)
            {
                var (u0, v0) = result[i];
                var (u1, v1) = result[(i + 1) % result.Count];
                if (Math.Abs(u1 - u0) > tolerance && Math.Abs(v1 - v0) > tolerance)
                {
                    throw new NotSupportedException(
                        $"{what}: há um lado inclinado. Esta malha só aceita contornos ortogonais; divida o painel em quadriláteros.");
                }
            }

            return result;
        }

        var boundary = Project(outline, "Contorno");
        var holes = (openings ?? Array.Empty<IReadOnlyList<Vector3>>()).Select(h => Project(h, "Abertura")).ToList();
        var extra = (through ?? Array.Empty<Vector3>())
            .Select(p => (U: Vector3.Dot(p - origin, u), V: Vector3.Dot(p - origin, v)))
            .ToList();

        // Nós do modelo no plano do painel, também os de fora dele: a divisão em partes iguais ou o refino que cairia quase em cima da
        // linha de um nó vai para ela. Senão a placa vizinha, que passa pelos dois, ganhava uma tira de milésimos de milímetro e o
        // cálculo dizia "mecanismo".
        var inPlane = model.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z) - origin).Where(d => Math.Abs(Vector3.Dot(d, normal)) <= tolerance)
            .Select(d => (U: Vector3.Dot(d, u), V: Vector3.Dot(d, v))).ToList();

        // Duas filas de pilares a 1 cm uma da outra punham na laje inteira uma tira de 1 cm, e a viga que chega ao pilar ganhava uma
        // cortante que não existe (caso de obra: 412 kN viravam 715 com 1 cm e 624 com 5 cm). Até 1/16 do passo a grade tem uma linha só, e cada nó fica no lugar dele.
        var near = maxSize / 16 + tolerance;
        var loops = holes.Prepend(boundary).ToList();
        (double U, double V) Flat(Vector3 p) => (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
        bool InPlane(Vector3 p) => Math.Abs(Vector3.Dot(p - origin, normal)) <= tolerance;
        // O que a linha da malha precisa seguir: eixos das barras e bordas das outras placas no plano.
        var followed = model.Members.Select(m => (A: m.StartPoint, B: m.EndPoint))
            .Concat(model.Plates.SelectMany(p => p.Outline.Select((a, i) => (A: a, B: p.Outline[(i + 1) % p.Outline.Count]))))
            .Where(s => InPlane(s.A) && InPlane(s.B)).Select(s => (A: Flat(s.A), B: Flat(s.B)))
            .Concat(loops.SelectMany(l => l.Select((a, i) => (A: a, B: l[(i + 1) % l.Count])))).ToList();
        bool Passes(((double U, double V) A, (double U, double V) B) s, (double U, double V) p)
        {
            var (du, dv) = (s.B.U - s.A.U, s.B.V - s.A.V);
            var t = Math.Clamp(((p.U - s.A.U) * du + (p.V - s.A.V) * dv) / Math.Max(du * du + dv * dv, 1e-12), 0, 1);
            return Math.Abs(s.A.U + du * t - p.U) + Math.Abs(s.A.V + dv * t - p.V) <= tolerance;
        }

        // Da linha dispensada à que fica. "at" monta o ponto com a coordenada da linha e a da outra direção.
        Dictionary<double, double> Merged(Func<(double U, double V), double> pick, Func<(double U, double V), double> other, Func<double, double, (double U, double V)> at)
        {
            var fixedLines = loops.SelectMany(l => l).Select(pick).ToList();
            bool Fixed(double x) => fixedLines.Any(f => Math.Abs(f - x) <= tolerance);
            var lines = new List<double>();
            foreach (var x in fixedLines.Concat(extra.Select(pick)).Order())
            {
                if (lines.Count == 0 || x - lines[^1] > tolerance)
                {
                    lines.Add(x);
                }
            }

            var merged = new Dictionary<double, double>();
            foreach (var x in lines.Where(x => !Fixed(x) && !merged.ContainsValue(x)))
            {
                var moved = extra.Where(p => Math.Abs(pick(p) - x) <= tolerance).ToList();
                // Não junta se uma barra ou borda corre pela linha dispensada, ou passa pelo ponto de onde o nó sai sem passar por ele.
                bool Free(double to) => !followed.Any(s => Math.Abs(pick(s.A) - x) <= near && Math.Abs(pick(s.B) - x) <= near && Math.Abs(other(s.A) - other(s.B)) > near
                        && (Math.Abs(pick(s.A) - x) <= tolerance || Math.Abs(pick(s.B) - x) <= tolerance))
                    && moved.All(p => !followed.Any(s => Passes(s, at(to, other(p))) && !Passes(s, p)) && !extra.Any(q => Math.Abs(pick(q) - x) > tolerance && Math.Abs(pick(q) - to) <= near && Math.Abs(other(q) - other(p)) <= near));
                foreach (var to in lines.Where(l => l != x && Math.Abs(l - x) <= near && !merged.ContainsKey(l)).OrderBy(l => Math.Abs(l - x)).Where(Free).Take(1))
                {
                    merged[x] = to;
                }
            }

            return merged;
        }

        var mergedU = Merged(p => p.U, p => p.V, (x, y) => (x, y));
        var mergedV = Merged(p => p.V, p => p.U, (x, y) => (y, x));
        double Line(Dictionary<double, double> merged, double x) => merged.Where(m => Math.Abs(m.Key - x) <= tolerance).Select(m => m.Value).DefaultIfEmpty(x).First();

        List<double> Stations(Func<(double U, double V), double> pick, Dictionary<double, double> merged)
        {
            var lines = inPlane.Select(pick).Order().ToList();
            double Snapped(double x) => Line(merged, Snap(lines, x, maxSize / 20));

            var breaks = boundary.Concat(holes.SelectMany(h => h)).Concat(extra).Select(pick).Select(x => Line(merged, x)).OrderBy(x => x).ToList();
            var unique = new List<double>();
            foreach (var x in breaks)
            {
                if (unique.Count == 0 || x - unique[^1] > tolerance)
                {
                    unique.Add(x);
                }
            }

            var stations = new List<double> { unique[0] };
            for (var i = 0; i + 1 < unique.Count; i++)
            {
                var parts = Math.Max(1, (int)Math.Ceiling((unique[i + 1] - unique[i]) / maxSize - 1e-9));
                for (var k = 1; k <= parts; k++)
                {
                    var x = unique[i] + (unique[i + 1] - unique[i]) * k / parts;
                    stations.Add(k < parts ? Snapped(x) : x);
                }
            }

            // Linhas de refino entram depois da divisão, sem mexer na grade regular (faixas, linhas de cabos);
            // a que cair a menos de 1/20 do passo de uma linha que já existe, ou do lugar de um nó que saiu da linha, é dispensada.
            var (first, last) = (stations[0], stations[^1]);
            foreach (var x in (refine ?? Array.Empty<Vector3>()).Select(p => Snapped(pick((Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v))))))
            {
                if (x > first + tolerance && x < last - tolerance && stations.Concat(merged.Keys).All(s => Math.Abs(s - x) > (merged.Count > 0 ? near : maxSize / 20)))
                {
                    stations.Add(x);
                }
            }

            stations.Sort();
            return stations;
        }

        var us = Stations(p => p.U, mergedU);
        var vs = Stations(p => p.V, mergedV);
        var moves = new Dictionary<(int I, int J), (double U, double V)>();
        foreach (var p in extra.Where(_ => mergedU.Count + mergedV.Count > 0))
        {
            var (lu, lv) = (Line(mergedU, p.U), Line(mergedV, p.V));
            if (lu != p.U || lv != p.V)
            {
                moves[(us.FindIndex(x => Math.Abs(x - lu) <= tolerance), vs.FindIndex(x => Math.Abs(x - lv) <= tolerance))] = p;
            }
        }

        static bool Inside(List<(double U, double V)> polygon, double pu, double pv)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var (ui, vi) = polygon[i];
                var (uj, vj) = polygon[j];
                if ((vi > pv) != (vj > pv) && pu < (uj - ui) * (pv - vi) / (vj - vi) + ui)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        var keep = new bool[us.Count - 1, vs.Count - 1];
        for (var i = 0; i + 1 < us.Count; i++)
        {
            for (var j = 0; j + 1 < vs.Count; j++)
            {
                var cu = (us[i] + us[i + 1]) / 2;
                var cv = (vs[j] + vs[j + 1]) / 2;
                keep[i, j] = Inside(boundary, cu, cv) && !holes.Any(h => Inside(h, cu, cv));
            }
        }

        return Build(model, us.Count - 1, vs.Count - 1, (i, j) => moves.TryGetValue((i, j), out var p) ? origin + u * p.U + v * p.V : origin + u * us[i] + v * vs[j], keep, properties, tolerance);
    }

    /// <summary>
    /// Malha regular com o número de divisões escolhido para que nenhum lado de elemento passe de
    /// <paramref name="maxSize"/>.
    /// </summary>
    public static PanelMesh QuadrilateralBySize(
        StructuralModel model,
        Vector3 corner1,
        Vector3 corner2,
        Vector3 corner3,
        Vector3 corner4,
        double maxSize,
        PanelProperties properties,
        Func<Vector3, bool>? isOpening = null,
        double tolerance = 1e-6)
    {
        if (maxSize <= 0)
        {
            throw new ArgumentException("O tamanho máximo do elemento precisa ser positivo.", nameof(maxSize));
        }

        var side12 = Math.Max((corner2 - corner1).Length, (corner3 - corner4).Length);
        var side14 = Math.Max((corner4 - corner1).Length, (corner3 - corner2).Length);
        var n12 = Math.Max(1, (int)Math.Ceiling(side12 / maxSize - 1e-9));
        var n14 = Math.Max(1, (int)Math.Ceiling(side14 / maxSize - 1e-9));
        return Quadrilateral(model, corner1, corner2, corner3, corner4, n12, n14, properties, isOpening, tolerance);
    }

    /// <summary>
    /// Malha de triângulos de um painel plano de contorno qualquer (lados inclinados, polígono que aproxima uma
    /// curva), com aberturas e pontos de passagem obrigatória. Os lados do contorno e das aberturas são divididos em
    /// trechos de até <paramref name="maxSize"/>, o interior recebe pontos em arranjo triangular e o conjunto é
    /// triangulado por Delaunay (algoritmo de Bowyer e Watson, 1981). O contorno é conferido no fim: todo trecho de
    /// lado precisa ser lado de um triângulo. Os nós do modelo que já estão sobre o contorno ou sobre as aberturas
    /// (nós intermediários das barras de borda, nós de um painel vizinho já malhado) e os pontos de
    /// <paramref name="through"/> sobre o contorno entram na divisão dos lados e são reaproveitados; para painéis
    /// vizinhos ficarem ligados nó a nó, malhe-os com o mesmo tamanho ou o mais fino primeiro. Onde o painel tem quatro lados ou contorno ortogonal, prefira
    /// <see cref="Quadrilateral"/> ou <see cref="Rectilinear"/>: o quadrilátero é mais preciso que o triângulo.
    /// </summary>
    /// <remarks>
    /// Para a interface (contorno clicado): os vértices precisam estar no mesmo plano, a menos de
    /// <paramref name="tolerance"/> (distância absoluta, na unidade do modelo), senão sai <see cref="ArgumentException"/>;
    /// a mesma tolerância decide quando um ponto da malha reaproveita um nó existente e quando um nó está sobre o
    /// contorno. Encoste os cliques nos nós existentes antes de chamar. O contorno não pode cruzar a si mesmo; as
    /// aberturas ficam dentro dele, sem tocá-lo, e fora umas das outras. O sentido dos vértices dá a normal dos
    /// elementos (eixo local z): anti-horário visto de cima aponta para +Z. Nós internos já existentes (pilares) só
    /// entram se vierem em <paramref name="through"/>. O método acrescenta nós e cascas ao <paramref name="model"/>
    /// (números a partir do maior existente); depois, <see cref="SplitMembersAtNodes"/> liga as barras à malha.
    /// Detalhes em docs/malha-e-panos.md.
    /// </remarks>
    public static PolygonMesh Polygon(
        StructuralModel model,
        IReadOnlyList<Vector3> outline,
        double maxSize,
        PanelProperties properties,
        IReadOnlyList<IReadOnlyList<Vector3>>? openings = null,
        IReadOnlyList<Vector3>? through = null,
        double tolerance = 1e-6,
        IReadOnlyList<Vector3>? refine = null)
    {
        if (outline.Count < 3)
        {
            throw new ArgumentException("O contorno precisa de pelo menos três vértices.", nameof(outline));
        }

        if (maxSize <= 0)
        {
            throw new ArgumentException("O tamanho máximo do elemento precisa ser positivo.", nameof(maxSize));
        }

        var normal = Vector3.Zero;
        for (var i = 0; i < outline.Count; i++)
        {
            normal += Vector3.Cross(outline[i], outline[(i + 1) % outline.Count]);
        }

        normal = normal.Normalized();
        var origin = outline[0];
        var u = (outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);
        (double U, double V) Flat(Vector3 p)
        {
            var d = p - origin;
            if (Math.Abs(Vector3.Dot(d, normal)) > tolerance)
            {
                throw new ArgumentException("Os vértices do painel precisam estar no mesmo plano.");
            }

            return (Vector3.Dot(d, u), Vector3.Dot(d, v));
        }

        var loops = new List<List<(double U, double V)>> { outline.Select(Flat).ToList() };
        loops.AddRange((openings ?? Array.Empty<IReadOnlyList<Vector3>>()).Select(h => h.Select(Flat).ToList()));

        static bool Inside(List<(double U, double V)> polygon, double pu, double pv)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var (ui, vi) = polygon[i];
                var (uj, vj) = polygon[j];
                if ((vi > pv) != (vj > pv) && pu < (uj - ui) * (pv - vi) / (vj - vi) + ui)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        bool InDomain(double pu, double pv) => Inside(loops[0], pu, pv) && !loops.Skip(1).Any(h => Inside(h, pu, pv));

        for (var h = 1; h < loops.Count; h++)
        {
            if (loops[h].Count < 3)
            {
                throw new ArgumentException($"A abertura {h - 1} precisa de pelo menos três vértices.", nameof(openings));
            }

            if (loops[h].Any(p => !Inside(loops[0], p.U, p.V)) || loops.Skip(1).Where((_, k) => k + 1 != h).Any(o => loops[h].Any(p => Inside(o, p.U, p.V))))
            {
                throw new ArgumentException($"A abertura {h - 1} precisa ficar dentro do contorno, sem tocá-lo, e fora das outras aberturas.", nameof(openings));
            }
        }

        // Pontos que os lados precisam conter: nós do modelo já sobre o contorno (pontas e nós intermediários das
        // barras de borda, nós de painéis vizinhos) e pontos de passagem sobre o contorno.
        var anchors = new List<(double U, double V)>();
        foreach (var node in model.Nodes)
        {
            var d = new Vector3(node.X, node.Y, node.Z) - origin;
            if (Math.Abs(Vector3.Dot(d, normal)) <= tolerance)
            {
                anchors.Add((Vector3.Dot(d, u), Vector3.Dot(d, v)));
            }
        }

        anchors.AddRange((through ?? Array.Empty<Vector3>()).Select(Flat));

        // Pontos do contorno (lados divididos) e os trechos que a malha precisa respeitar.
        var points = new List<(double U, double V)>();
        var segments = new List<(int A, int B)>();

        // As coordenadas do modelo são arredondadas a 0,1 mm, e num lado inclinado o nó da viga fica até algumas vezes isso fora da reta:
        // o contorno passa por ele. Sem isso o nó ficava solto da laje, ou colado por dentro do lado, e não havia malha.
        var near = Math.Max(tolerance, Math.Min(5e-4, maxSize / 500));
        for (var l = 0; l < loops.Count; l++)
        {
            var loop = loops[l];
            var first = points.Count;
            for (var i = 0; i < loop.Count; i++)
            {
                var (u0, v0) = loop[i];
                var (u1, v1) = loop[(i + 1) % loop.Count];
                double du = u1 - u0, dv = v1 - v0;
                var length = Math.Sqrt(du * du + dv * dv);
                var stops = new SortedList<double, (double U, double V)> { [0] = (u0, v0), [1] = (u1, v1) };
                var lines = new List<double>(); // linhas dos nós, perpendiculares ao lado (ver Rectilinear)
                foreach (var (au, av) in anchors)
                {
                    var t = ((au - u0) * du + (av - v0) * dv) / (length * length);
                    var off = Math.Abs((au - u0) * dv - (av - v0) * du) / length;
                    lines.Add(t);
                    if (off <= near && t * length > near && (1 - t) * length > near)
                    {
                        stops[t] = off <= tolerance ? (u0 + du * t, v0 + dv * t) : (au, av);
                    }
                }

                lines.Sort();
                for (var j = 0; j + 1 < stops.Count; j++)
                {
                    var (from, to) = (stops.Values[j], stops.Values[j + 1]);
                    var (t0, t1) = (stops.Keys[j], stops.Keys[j + 1]);
                    var parts = Math.Max(1, (int)Math.Ceiling((t1 - t0) * length / maxSize - 1e-9));
                    points.Add(from);
                    for (var k = 1; k < parts; k++)
                    {
                        var s = (Snap(lines, t0 + (t1 - t0) * k / parts, maxSize / 20 / length) - t0) / (t1 - t0);
                        points.Add((from.U + (to.U - from.U) * s, from.V + (to.V - from.V) * s));
                    }
                }
            }

            loops[l] = points.GetRange(first, points.Count - first);

            for (var i = first; i < points.Count; i++)
            {
                segments.Add((i, i + 1 < points.Count ? i + 1 : first));
            }
        }

        var boundaryCount = points.Count;
        double DistanceToBoundary(double pu, double pv)
        {
            var best = double.PositiveInfinity;
            foreach (var (a, b) in segments)
            {
                var (au, av) = points[a];
                var (bu, bv) = points[b];
                double du = bu - au, dv = bv - av;
                var t = Math.Clamp(((pu - au) * du + (pv - av) * dv) / (du * du + dv * dv), 0, 1);
                var d = Math.Sqrt(Math.Pow(pu - au - t * du, 2) + Math.Pow(pv - av - t * dv, 2));
                best = Math.Min(best, d);
            }

            return best;
        }

        // Pontos de passagem obrigatória.
        foreach (var p in through ?? Array.Empty<Vector3>())
        {
            var (pu, pv) = Flat(p);
            if (!points.Any(q => Math.Abs(q.U - pu) + Math.Abs(q.V - pv) < tolerance))
            {
                points.Add((pu, pv));
            }
        }

        var fixedCount = points.Count;

        // Anéis de nós em volta de cada ponto de refino (pilar): a meia malha, um quarto, ... até 12,5 cm, oito nós por anel.
        // A grade regular fica longe deles, e o nó que cairia fora da placa ou colado ao contorno é dispensado.
        var centers = (refine ?? Array.Empty<Vector3>()).Select(Flat).Where(c => InDomain(c.U, c.V) || DistanceToBoundary(c.U, c.V) <= tolerance).ToList();
        var radii = new List<double> { maxSize / 2 };
        while (radii[^1] / 2 >= 0.125 - 1e-9)
        {
            radii.Add(radii[^1] / 2);
        }

        foreach (var (cu, cv) in centers)
        {
            for (var ring = 0; ring < radii.Count; ring++)
            {
                var r = radii[ring];
                for (var k = 0; k < 8; k++)
                {
                    // Anéis alternados meio passo girados: os triângulos entre eles ficam mais perto do equilátero.
                    // Raio alternado 6 % para fora e para dentro: oito pontos num círculo deixavam o Delaunay escolher a diagonal
                    // pelo arredondamento, e a cópia girada da laje saía com outra malha.
                    var angle = (k + (ring % 2) * 0.5) * Math.PI / 4;
                    var radius = r * (k % 2 == 0 ? 1.06 : 0.94);
                    var (pu, pv) = (cu + radius * Math.Cos(angle), cv + radius * Math.Sin(angle));
                    if (InDomain(pu, pv) && DistanceToBoundary(pu, pv) > 0.35 * r
                        && points.All(q => Math.Abs(q.U - pu) + Math.Abs(q.V - pv) > 0.35 * r))
                    {
                        points.Add((pu, pv));
                    }
                }
            }
        }

        // Interior: arranjo triangular (linhas alternadas deslocadas de meio passo).
        double minU = loops[0].Min(q => q.U), maxU = loops[0].Max(q => q.U), minV = loops[0].Min(q => q.V), maxV = loops[0].Max(q => q.V);
        var rowHeight = maxSize * Math.Sqrt(3) / 2;
        var rows = Math.Max(1, (int)Math.Ceiling((maxV - minV) / rowHeight));
        var columns = Math.Max(1, (int)Math.Ceiling((maxU - minU) / maxSize));
        double stepV = (maxV - minV) / rows, stepU = (maxU - minU) / columns;
        for (var r = 1; r < rows; r++)
        {
            for (var c = 0; c <= columns; c++)
            {
                var pu = minU + (c + (r % 2 == 0 ? 0.0 : 0.5)) * stepU;
                var pv = minV + r * stepV;
                if (pu >= maxU || !InDomain(pu, pv) || DistanceToBoundary(pu, pv) < 0.6 * maxSize)
                {
                    continue;
                }

                var close = false;
                for (var i = boundaryCount; i < fixedCount && !close; i++)
                {
                    close = Math.Sqrt(Math.Pow(points[i].U - pu, 2) + Math.Pow(points[i].V - pv, 2)) < 0.5 * maxSize;
                }

                foreach (var (cu, cv) in centers)
                {
                    close |= Math.Sqrt(Math.Pow(cu - pu, 2) + Math.Pow(cv - pv, 2)) < 0.75 * maxSize;
                }

                if (!close)
                {
                    points.Add((pu, pv));
                }
            }
        }

        List<(int A, int B, int C)> Triangulate() => Delaunay(points).Where(t =>
        {
            var cu = (points[t.A].U + points[t.B].U + points[t.C].U) / 3;
            var cv = (points[t.A].V + points[t.B].V + points[t.C].V) / 3;
            var twice = Math.Abs((points[t.B].U - points[t.A].U) * (points[t.C].V - points[t.A].V)
                - (points[t.C].U - points[t.A].U) * (points[t.B].V - points[t.A].V));
            return twice > 1e-9 * maxSize * maxSize && InDomain(cu, cv);
        }).ToList();

        // Trecho de contorno que o Delaunay não fez lado de triângulo (canto reentrante, nó de viga perto do canto):
        // ganha um ponto no meio e a triangulação é refeita, até todos aparecerem (Delaunay conforme, Ruppert 1995).
        var triangles = Triangulate();
        for (var round = 0; ; round++)
        {
            var edges = new HashSet<(int, int)>();
            foreach (var (a, b, c) in triangles)
            {
                edges.Add((Math.Min(a, b), Math.Max(a, b)));
                edges.Add((Math.Min(b, c), Math.Max(b, c)));
                edges.Add((Math.Min(a, c), Math.Max(a, c)));
            }

            var missing = segments.Where(sg => !edges.Contains((Math.Min(sg.A, sg.B), Math.Max(sg.A, sg.B)))).ToList();
            if (missing.Count == 0)
            {
                break;
            }

            if (round == 12)
            {
                throw new InvalidOperationException(
                    "A malha não conseguiu respeitar o contorno do painel com este tamanho de elemento. Reduza o tamanho ou divida o painel.");
            }

            foreach (var sg in missing)
            {
                var middle = points.Count;
                points.Add(((points[sg.A].U + points[sg.B].U) / 2, (points[sg.A].V + points[sg.B].V) / 2));
                var at = segments.IndexOf(sg);
                segments[at] = (sg.A, middle);
                segments.Insert(at + 1, (middle, sg.B));
            }

            triangles = Triangulate();
        }

        var locator = new NodeLocator(model, tolerance);
        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        var used = triangles.SelectMany(t => new[] { t.A, t.B, t.C }).ToHashSet();
        var nodes = new Node?[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            if (!used.Contains(i))
            {
                continue;
            }

            var p = origin + u * points[i].U + v * points[i].V;
            var node = locator.Find(p);
            if (node is null)
            {
                node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                locator.Add(node);
            }

            nodes[i] = node;
        }

        var nextShell = model.Shells.Count == 0 ? 1 : model.Shells.Max(sh => sh.Id) + 1;
        var shells = new List<ShellElement>();
        foreach (var (a, b, c) in triangles)
        {
            // Sentido anti-horário no plano (u, v): a normal dos elementos é a do contorno.
            var area = (points[b].U - points[a].U) * (points[c].V - points[a].V) - (points[c].U - points[a].U) * (points[b].V - points[a].V);
            var (second, third) = area > 0 ? (b, c) : (c, b);
            shells.Add(model.AddShell(new ShellElement(nextShell++, nodes[a]!, nodes[second]!, nodes[third]!, properties.Thickness, properties.Material)
            {
                ThinPlate = properties.ThinPlate,
                BendingThickness = properties.BendingThickness,
                    Modifiers = properties.Modifiers,
                FoundationModulus = properties.FoundationModulus,
                FoundationContact = properties.FoundationContact,
                Orthotropy = properties.Orthotropy,
                MaterialDirection = properties.MaterialDirection,
            }));
        }

        return new PolygonMesh(
            nodes.Where(n => n is not null).Select(n => n!).ToList(),
            shells,
            segments.Select(sg => sg.A).Where(i => nodes[i] is not null).Select(i => nodes[i]!).ToList());
    }

    /// <summary>O valor da lista em ordem mais perto de <paramref name="x"/>, se a menos de <paramref name="gap"/>; senão ele mesmo.</summary>
    private static double Snap(List<double> sorted, double x, double gap)
    {
        var k = sorted.BinarySearch(x);
        k = k < 0 ? ~k : k;
        var near = new[] { k - 1, k }.Where(i => i >= 0 && i < sorted.Count).Select(i => sorted[i]).DefaultIfEmpty(x).MinBy(l => Math.Abs(l - x));
        return Math.Abs(near - x) < gap ? near : x;
    }

    /// <summary>Triangulação de Delaunay por inserção de pontos (Bowyer e Watson).</summary>
    private static List<(int A, int B, int C)> Delaunay(List<(double U, double V)> points)
    {
        var n = points.Count;
        double minU = points.Min(p => p.U), maxU = points.Max(p => p.U), minV = points.Min(p => p.V), maxV = points.Max(p => p.V);
        var span = Math.Max(maxU - minU, maxV - minV);
        double midU = (minU + maxU) / 2, midV = (minV + maxV) / 2;
        var all = new List<(double U, double V)>(points)
        {
            (midU - 20 * span, midV - span), (midU + 20 * span, midV - span), (midU, midV + 20 * span),
        };
        var triangles = new List<(int A, int B, int C)> { (n, n + 1, n + 2) };

        bool InCircle((int A, int B, int C) t, (double U, double V) p)
        {
            double ax = all[t.A].U - p.U, ay = all[t.A].V - p.V;
            double bx = all[t.B].U - p.U, by = all[t.B].V - p.V;
            double cx = all[t.C].U - p.U, cy = all[t.C].V - p.V;
            var det = (ax * ax + ay * ay) * (bx * cy - cx * by)
                - (bx * bx + by * by) * (ax * cy - cx * ay)
                + (cx * cx + cy * cy) * (ax * by - bx * ay);
            var orientation = (all[t.B].U - all[t.A].U) * (all[t.C].V - all[t.A].V) - (all[t.C].U - all[t.A].U) * (all[t.B].V - all[t.A].V);
            return orientation > 0 ? det > 0 : det < 0;
        }

        double Side((double U, double V) a, (double U, double V) b, (double U, double V) p) =>
            (b.U - a.U) * (p.V - a.V) - (b.V - a.V) * (p.U - a.U);

        bool Contains((int A, int B, int C) t, (double U, double V) p)
        {
            double d1 = Side(all[t.A], all[t.B], p), d2 = Side(all[t.B], all[t.C], p), d3 = Side(all[t.C], all[t.A], p);
            var eps = 1e-12 * span * span;
            return (d1 >= -eps && d2 >= -eps && d3 >= -eps) || (d1 <= eps && d2 <= eps && d3 <= eps);
        }

        static (int, int) Edge(int a, int b) => (Math.Min(a, b), Math.Max(a, b));

        // Triângulos de cada lado, atualizados a cada ponto: refazer a tabela inteira por ponto levava dezenas de segundos em
        // laje de alguns milhares de elementos. Os retirados ficam marcados e a lista é compactada de tempos em tempos.
        var alive = new List<bool> { true };
        var byEdge = new Dictionary<(int, int), List<int>>();
        void Link(int t)
        {
            var (a, b, c) = triangles[t];
            foreach (var key in new[] { Edge(a, b), Edge(b, c), Edge(c, a) })
            {
                if (!byEdge.TryGetValue(key, out var list))
                {
                    byEdge[key] = list = new List<int>(2);
                }

                list.Add(t);
            }
        }

        Link(0);
        var removed = 0;
        for (var i = 0; i < n; i++)
        {
            if (removed > triangles.Count / 2)
            {
                triangles = triangles.Where((_, t) => alive[t]).ToList();
                alive = Enumerable.Repeat(true, triangles.Count).ToList();
                byEdge.Clear();
                removed = 0;
                for (var t = 0; t < triangles.Count; t++)
                {
                    Link(t);
                }
            }

            // Cavidade: triângulos cujo círculo circunscrito contém o ponto, tomados por vizinhança a partir do
            // triângulo que contém o ponto. A busca por vizinhança mantém a cavidade conexa mesmo com pontos sobre
            // um mesmo círculo (contorno circular, arranjos regulares), em que o teste do círculo fica indeciso.
            var bad = new SortedSet<int>();
            var stack = new Stack<int>();
            for (var t = 0; t < triangles.Count; t++)
            {
                if (alive[t] && Contains(triangles[t], points[i]))
                {
                    bad.Add(t);
                    stack.Push(t);
                    break;
                }
            }

            while (stack.Count > 0)
            {
                var (a, b, c) = triangles[stack.Pop()];
                foreach (var key in new[] { Edge(a, b), Edge(b, c), Edge(c, a) })
                {
                    foreach (var neighbour in byEdge[key])
                    {
                        if (!bad.Contains(neighbour) && InCircle(triangles[neighbour], points[i]))
                        {
                            bad.Add(neighbour);
                            stack.Push(neighbour);
                        }
                    }
                }
            }

            // Contorno da cavidade: lados que aparecem uma só vez entre os triângulos retirados.
            var count = new Dictionary<(int, int), int>();
            foreach (var t in bad)
            {
                var (a, b, c) = triangles[t];
                foreach (var key in new[] { Edge(a, b), Edge(b, c), Edge(c, a) })
                {
                    count[key] = count.GetValueOrDefault(key) + 1;
                    byEdge[key].Remove(t);
                }

                alive[t] = false;
                removed++;
            }

            foreach (var (edge, times) in count)
            {
                if (times == 1)
                {
                    triangles.Add((edge.Item1, edge.Item2, i));
                    alive.Add(true);
                    Link(triangles.Count - 1);
                }
            }
        }

        return triangles.Where((t, k) => alive[k] && t.A < n && t.B < n && t.C < n).ToList();
    }

    /// <summary>
    /// Divide as barras de pórtico nos nós do modelo que caem sobre o eixo entre os seus nós (por exemplo, os nós da
    /// malha de uma laje sobre uma viga). O primeiro trecho mantém o número da barra; as ligações de extremidade ficam
    /// só nas pontas originais; trechos rígidos e base elástica são interpolados. As cargas da barra, nos casos de
    /// carga do modelo, vão para os trechos: uniforme e temperatura em todos, trapezoidal e momento distribuído
    /// recortados com os valores interpolados, força e momento concentrados no trecho onde caem e alongamento imposto
    /// repartido pelo comprimento. Barras de treliça, de seção variável ou com empenamento restringido não são
    /// divididas. Devolve, para cada barra dividida, a lista dos trechos na ordem do início para o fim.
    /// </summary>
    /// <remarks>
    /// Vale para o modelo inteiro, não só para o painel recém-malhado: toda barra de pórtico com nó sobre o eixo é
    /// dividida. O nó conta quando fica a menos de <paramref name="tolerance"/> da reta entre os nós da barra (os
    /// trechos rígidos não mudam essa reta). Os trechos novos recebem números a partir do maior existente; a
    /// interface precisa levar a divisão e as cargas repartidas para o seu documento. Só os casos de carga que estão
    /// no modelo (<see cref="StructuralModel.LoadCases"/>) são atualizados: um caso solto continua apontando para a
    /// barra antiga. As barras que ficam inteiras mantêm o nó solto no meio.
    /// </remarks>
    public static IReadOnlyDictionary<int, IReadOnlyList<Member>> SplitMembersAtNodes(StructuralModel model, double tolerance = 1e-6)
    {
        var result = new Dictionary<int, IReadOnlyList<Member>>();
        var nextId = model.Members.Count == 0 ? 1 : model.Members.Max(m => m.Id) + 1;
        foreach (var m in model.Members.ToList())
        {
            if (m.Behavior != MemberBehavior.Frame || !m.IsPrismatic || m.WarpingRestraint != WarpingRestraint.None)
            {
                continue;
            }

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
                if (t <= tolerance / length || t >= 1 - tolerance / length)
                {
                    continue;
                }

                if ((p - axis * t).Length <= tolerance)
                {
                    cuts.Add((t, n));
                }
            }

            if (cuts.Count == 0)
            {
                continue;
            }

            result[m.Id] = Split(model, m, cuts, ref nextId);
        }

        return result;
    }

    /// <summary>
    /// Divide as barras de pórtico em <paramref name="divisions"/> trechos iguais, criando os nós intermediários:
    /// é a discretização para a 2ª ordem (P-Delta), a flambagem e a análise modal, em que a resposta dentro da barra
    /// depende do número de elementos. Altera o modelo: use numa cópia (o modelo de análise) quando o do usuário
    /// precisa ficar como está. As cargas vão para os trechos como em <see cref="SplitMembersAtNodes"/>, e as mesmas
    /// barras ficam inteiras (treliça, seção variável, empenamento restringido), e também a que só trabalha num sentido:
    /// desligada, os nós do meio ficariam soltos e a estrutura viraria mecanismo. Onde já existe um nó na posição de
    /// um corte, esse corte é pulado, para não ligar à barra um nó que não estava ligado. Devolve, para cada barra
    /// dividida, os trechos do início para o fim; o primeiro mantém o número da barra.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<Member>> SubdivideMembers(StructuralModel model, int divisions, double tolerance = 1e-6, Func<int, bool>? skip = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(divisions, 1);
        var result = new Dictionary<int, IReadOnlyList<Member>>();
        if (divisions == 1)
        {
            return result;
        }

        var locator = new NodeLocator(model, tolerance);
        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        var nextId = model.Members.Count == 0 ? 1 : model.Members.Max(m => m.Id) + 1;
        foreach (var m in model.Members.ToList())
        {
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
            if (m.Behavior != MemberBehavior.Frame || m.AxialLimit != AxialLimit.None || !m.IsPrismatic || m.WarpingRestraint != WarpingRestraint.None
                || axis.Length <= divisions * tolerance || skip?.Invoke(m.Id) == true)
            {
                continue;
            }

            var cuts = new List<(double T, Node Node)>();
            for (var k = 1; k < divisions; k++)
            {
                var t = (double)k / divisions;
                var p = a + axis * t;
                if (locator.Find(p) is null)
                {
                    var node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                    locator.Add(node);
                    cuts.Add((t, node));
                }
            }

            if (cuts.Count > 0)
            {
                result[m.Id] = Split(model, m, cuts, ref nextId);
            }
        }

        return result;
    }

    /// <summary>
    /// Divide em <paramref name="parts"/> trechos iguais as barras que ligam os mesmos dois nós (seção composta por trechos
    /// rígidos), com os mesmos nós intermediários para todas: em <see cref="SubdivideMembers"/> a segunda barra pulava os
    /// cortes onde a primeira já tinha posto nó, e ficava inteira. Nenhuma é dividida se alguma não puder ser (treliça, seção
    /// variável, empenamento restringido, só tração ou compressão) ou se já houver nó na posição de um corte. Altera o modelo.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<Member>> SubdivideTogether(StructuralModel model, IReadOnlyList<Member> members, int parts, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(members);
        var result = new Dictionary<int, IReadOnlyList<Member>>();
        if (parts <= 1 || members.Count == 0)
        {
            return result;
        }

        var (first, last) = (members[0].Start, members[0].End);
        var a = new Vector3(first.X, first.Y, first.Z);
        var axis = new Vector3(last.X, last.Y, last.Z) - a;
        if (axis.Length <= parts * tolerance || members.Any(m => m.Behavior != MemberBehavior.Frame || m.AxialLimit != AxialLimit.None || !m.IsPrismatic
            || m.WarpingRestraint != WarpingRestraint.None || !(m.Start == first && m.End == last || m.Start == last && m.End == first)))
        {
            return result;
        }

        var locator = new NodeLocator(model, tolerance);
        var points = Enumerable.Range(1, parts - 1).Select(k => (T: (double)k / parts, P: a + axis * ((double)k / parts))).ToList();
        if (points.Any(x => locator.Find(x.P) is not null))
        {
            return result;
        }

        var nextNode = model.Nodes.Max(n => n.Id) + 1;
        var nextId = model.Members.Max(m => m.Id) + 1;
        var nodes = points.Select(x => (x.T, Node: model.AddNode(nextNode++, x.P.X, x.P.Y, x.P.Z))).ToList();
        foreach (var m in members)
        {
            var reversed = m.Start != first;
            result[m.Id] = Split(model, m, [.. nodes.Select(x => (reversed ? 1 - x.T : x.T, x.Node))], ref nextId);
        }

        return result;
    }

    /// <summary>Troca a barra pelos trechos entre os cortes (fração do eixo e nó), levando ligações, trechos rígidos, base e cargas.</summary>
    private static List<Member> Split(StructuralModel model, Member m, List<(double T, Node Node)> cuts, ref int nextId)
    {
        cuts.Sort((x, y) => x.T.CompareTo(y.T));
        var stations = new List<(double T, Node Node)> { (0.0, m.Start) };
        stations.AddRange(cuts);
        stations.Add((1.0, m.End));

        Vector3 Offset(double t) => m.OffsetAtStart * (1 - t) + m.OffsetAtEnd * t;
        model.RemoveMember(m.Id);
        var pieces = new List<Member>();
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

            var piece = new Member(i == 0 ? m.Id : nextId++, n0, n1, m.Section, m.Material, m.Behavior)
            {
                RollAngle = m.RollAngle,
                ConnectionAtStart = i == 0 ? m.ConnectionAtStart : EndConnection.Rigid,
                ConnectionAtEnd = i + 2 == stations.Count ? m.ConnectionAtEnd : EndConnection.Rigid,
                OffsetAtStart = Offset(t0),
                OffsetAtEnd = Offset(t1),
                AxialLimit = m.AxialLimit,
                Modifiers = m.Modifiers,
                Foundation = foundation,
                Design = m.Design,
                Criterion = m.Criterion,
                Placement = m.Placement,
                WindExtraWidth = m.WindExtraWidth,
                WebOpenings = m.WebOpeningsBetween(t0 * m.Length, t1 * m.Length, i + 2 == stations.Count),
            };
            pieces.Add(model.AddMember(piece));
            parts.Add((piece, t0, t1));
        }

        foreach (var lc in model.LoadCases)
        {
            lc.ReplaceMember(m, parts);
        }

        return pieces;
    }

    /// <summary>Busca de nó por posição, com tolerância (malha de células).</summary>
    private sealed class NodeLocator
    {
        private readonly Dictionary<(long, long, long), List<Node>> _cells = new();
        private readonly double _tolerance;
        private readonly double _cell;

        public NodeLocator(StructuralModel model, double tolerance)
        {
            _tolerance = tolerance;
            _cell = Math.Max(4 * tolerance, 1e-12);
            foreach (var n in model.Nodes)
            {
                Add(n);
            }
        }

        private (long, long, long) Key(double x, double y, double z) =>
            ((long)Math.Floor(x / _cell), (long)Math.Floor(y / _cell), (long)Math.Floor(z / _cell));

        public void Add(Node n)
        {
            var key = Key(n.X, n.Y, n.Z);
            if (!_cells.TryGetValue(key, out var list))
            {
                _cells[key] = list = new List<Node>();
            }

            list.Add(n);
        }

        public Node? Find(Vector3 p)
        {
            var (cx, cy, cz) = Key(p.X, p.Y, p.Z);
            for (var dx = -1L; dx <= 1; dx++)
            {
                for (var dy = -1L; dy <= 1; dy++)
                {
                    for (var dz = -1L; dz <= 1; dz++)
                    {
                        if (!_cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var list))
                        {
                            continue;
                        }

                        foreach (var n in list)
                        {
                            if ((new Vector3(n.X, n.Y, n.Z) - p).Length <= _tolerance)
                            {
                                return n;
                            }
                        }
                    }
                }
            }

            return null;
        }
    }
}
