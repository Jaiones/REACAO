using System.Runtime.Intrinsics;
using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Resultado de uma análise estática (linear ou de 2ª ordem) para um caso de carga.</summary>
public sealed class AnalysisResult : IResultState
{
    private readonly IReadOnlyDictionary<int, NodeDisplacement> _displacements;
    private readonly IReadOnlyDictionary<int, SupportReaction> _reactions;
    private IReadOnlyDictionary<int, MemberEndForces> _endForces;
    private IReadOnlyDictionary<int, LocalLoadSet> _loads;
    // Cargas das barras dadas pela soma das dos casos (combinação resolvida como caso único), no lugar de _loads.
    private (IReadOnlyDictionary<int, LocalLoadSet> Loads, double Factor)[]? _loadTerms;
    private IReadOnlySet<int>? _loadsOff;
    private readonly IReadOnlyDictionary<int, Resultant> _foundationReactions;
    private readonly StructuralModel _model;

    internal AnalysisResult(
        string loadCaseName,
        IReadOnlyDictionary<int, NodeDisplacement> displacements,
        IReadOnlyDictionary<int, SupportReaction> reactions,
        IReadOnlyDictionary<int, MemberEndForces> endForces,
        IReadOnlyDictionary<int, LocalLoadSet> loads,
        IReadOnlyDictionary<int, Resultant> foundationReactions,
        StructuralModel model,
        EquilibriumCheck equilibrium,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        LoadCaseName = loadCaseName;
        _displacements = displacements;
        _reactions = reactions;
        _endForces = endForces;
        _loads = loads;
        _foundationReactions = foundationReactions;
        _model = model;
        Equilibrium = equilibrium;
        Diagnostics = diagnostics;
        Notes = diagnostics.Select(d => d.Message).ToArray();
    }

    /// <summary>
    /// Resultado de um caso de carga calculado por outro motor (a ponte com o OpenSees, ADR 0017): deslocamentos dos
    /// nós, reações e esforços nas extremidades das barras, nos eixos, unidades e sinais do Reação
    /// (<c>docs/convencoes.md</c>). Com eles e as cargas das barras do próprio caso, o resultado dá os mesmos
    /// serviços do de uma análise do Reação: esforços e deslocamentos ao longo das barras (<see cref="InternalForcesAt"/>,
    /// <see cref="DeflectionAt"/>, diagramas e extremos), reações e conferência de equilíbrio. Nada é recalculado.
    /// <para>
    /// Só modelos de barras, sem base elástica. Para um caso resolvido em 2ª ordem por outro motor, o diagrama dentro
    /// da barra sai das cargas e dos esforços de extremidade, sem o efeito P-δ do próprio vão (é o que a
    /// transformação P-Delta do OpenSees calcula). O corte de seção com barras (<see cref="SectionCut"/>) não fica
    /// disponível.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Falta o deslocamento de um nó ou os esforços de uma barra.</exception>
    /// <exception cref="NotSupportedException">O modelo tem cascas, sólidos ou barras com base elástica.</exception>
    public static AnalysisResult FromEngine(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyDictionary<int, NodeDisplacement> displacements,
        IReadOnlyDictionary<int, SupportReaction> reactions,
        IReadOnlyDictionary<int, MemberEndForces> endForces,
        IReadOnlyList<Diagnostic>? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(loadCase);
        ArgumentNullException.ThrowIfNull(displacements);
        ArgumentNullException.ThrowIfNull(reactions);
        ArgumentNullException.ThrowIfNull(endForces);
        return LinearStaticAnalysis.FromEngine(model, loadCase, displacements, reactions, endForces, diagnostics ?? Array.Empty<Diagnostic>());
    }

    /// <summary>Cópia do resultado com outra lista de observações.</summary>
    internal AnalysisResult WithNotes(IReadOnlyList<Diagnostic> notes, ActiveState? active = null) => new(
        LoadCaseName, _displacements, _reactions, _endForces, _loads, _foundationReactions, _model, Equilibrium, notes)
    {
        Active = active ?? Active,
        ShellStrain = ShellStrain,
        SecondOrder = SecondOrder,
        NodeForces = NodeForces,
        ShellNodeForces = ShellNodeForces,
        ConnectionJumps = ConnectionJumps,
        ShellResults = ShellResults,
        SolidResults = SolidResults,
        SolidNodalResults = SolidNodalResults,
        SolidNodeForce = SolidNodeForce,
        ShellNodalResults = ShellNodalResults,
        _loadTerms = _loadTerms,
        _loadsOff = _loadsOff,
    };

    /// <summary>
    /// Troca as cargas das barras, que numa combinação resolvida como caso único são a soma das cargas dos casos com os
    /// coeficientes, pela referência aos resultados dos casos: cada combinação guardava a sua cópia majorada (no galpão
    /// com ponte rolante, 93% da memória do resultado). Só vale quando as cargas guardadas não dependem dos
    /// deslocamentos, o que a base elástica faz (a reação entra nas cargas).
    /// </summary>
    internal void ShareLoads(IEnumerable<(IReadOnlyDictionary<int, LocalLoadSet> Loads, double Factor)> terms)
    {
        _loadTerms = terms.Where(t => t.Factor != 0).ToArray();
        // As barras desligadas (tirante frouxo) não guardam carga no resultado: as que têm carga num caso e nenhuma aqui.
        _loadsOff = _loadTerms.SelectMany(t => t.Loads.Keys).Where(id => !_loads.ContainsKey(id)).ToHashSet();
        _loads = new Dictionary<int, LocalLoadSet>();
    }

    private IEnumerable<LocalLoadSet> SharedLoads(int memberId) =>
        _loadsOff?.Contains(memberId) == true
            ? []
            : _loadTerms!.Select(t => t.Loads.TryGetValue(memberId, out var l) ? l : null).OfType<LocalLoadSet>();

    private double Shared(int memberId, Func<LocalLoadSet, double> value) =>
        _loadsOff?.Contains(memberId) == true
            ? 0
            : _loadTerms!.Sum(t => t.Loads.TryGetValue(memberId, out var l) ? t.Factor * value(l) : 0);

    /// <summary>Resultante das cargas da barra antes da seção (ver <see cref="LocalLoadSet.Before(double, bool)"/>), somada em <paramref name="r"/>.</summary>
    private void LoadsBefore(int memberId, double x, Span<double> r)
    {
        if (_loadTerms is null)
        {
            if (_loads.TryGetValue(memberId, out var own))
                own.Before(x, r);
            return;
        }

        if (_loadsOff?.Contains(memberId) == true)
            return;
        Span<double> b = stackalloc double[6];
        foreach (var (loads, factor) in _loadTerms)
        {
            if (!loads.TryGetValue(memberId, out var l))
                continue;
            b.Clear();
            l.Before(x, b);
            for (var i = 0; i < 6; i++)
                r[i] += factor * b[i];
        }
    }

    private IEnumerable<double> Breakpoints(int memberId) =>
        _loadTerms is null
            ? _loads.TryGetValue(memberId, out var loads) ? loads.Breakpoints : []
            : SharedLoads(memberId).SelectMany(l => l.Breakpoints);

    internal IReadOnlyDictionary<int, (ShellForces[] AtNodes, double[,] Axes)> ShellNodalResults { get; init; } =
        new Dictionary<int, (ShellForces[], double[,])>();

    internal IReadOnlyDictionary<int, ShellForces> ShellResults { get; init; } = new Dictionary<int, ShellForces>();

    /// <summary>Estado das partes de um só sentido no equilíbrio deste caso (nulo na análise linear comum).</summary>
    internal ActiveState? Active { get; init; }

    /// <summary>
    /// Fatoração que resolveu este caso linear, para a 2ª ordem das combinações partir dela; fraca, para o resultado
    /// guardado na tela não segurar a memória da fatoração depois do cálculo.
    /// </summary>
    internal WeakReference<Linear.Cholesky>? Factor { get; set; }

    /// <summary>Caso com deformação imposta nas cascas: o esforço delas não sai só dos deslocamentos.</summary>
    internal bool ShellStrain { get; init; }

    /// <summary>Se este resultado é do modelo dado (o mesmo objeto).</summary>
    internal bool IsOf(StructuralModel model) => ReferenceEquals(_model, model);

    internal IReadOnlyDictionary<int, SolidStress> SolidResults { get; init; } = new Dictionary<int, SolidStress>();

    /// <summary>Tensões no centro de um sólido (eixos globais).</summary>
    public SolidStress Solid(int solidId) => SolidResults[solidId];

    internal IReadOnlyDictionary<int, SolidStress[]> SolidNodalResults { get; init; } = new Dictionary<int, SolidStress[]>();

    /// <summary>Forças K·u que os nós exercem sobre um sólido (3 por nó, eixos globais), calculadas quando pedidas.</summary>
    internal Func<int, double[]>? SolidNodeForce { get; init; }

    /// <summary>Tensões de um sólido num dos seus nós (índice local), em eixos globais.</summary>
    public SolidStress SolidAtNode(int solidId, int localNode) => SolidNodalResults[solidId][localNode];

    /// <summary>
    /// Tensões num nó: média dos valores que cada sólido ligado ao nó calcula nele. Com <paramref name="solids"/>,
    /// só esses elementos entram na média. Sem eles, num nó de interface entre materiais diferentes a média não
    /// representaria nenhum dos dois: a chamada recusa e pede os sólidos de um dos lados.
    /// </summary>
    public SolidStress SolidStressAtNode(int nodeId, IEnumerable<SolidElement>? solids = null)
    {
        var attached = (solids ?? _model.Solids)
            .SelectMany(s => s.Nodes.Select((n, i) => (n, i, s)).Where(x => x.n.Id == nodeId))
            .ToList();
        if (attached.Count == 0)
        {
            throw new ArgumentException($"O nó {nodeId} não pertence a nenhum sólido.", nameof(nodeId));
        }

        if (solids is null && attached.Select(x => x.s.Material).Distinct().Count() > 1)
        {
            throw new ArgumentException(
                $"O nó {nodeId} está na interface de sólidos de materiais diferentes: informe os sólidos de um dos lados (a média misturaria os dois).",
                nameof(solids));
        }

        var values = attached.Select(x => SolidNodalResults[x.s.Id][x.i]).ToList();

        return new SolidStress(
            0, values.Average(v => v.Sx), values.Average(v => v.Sy), values.Average(v => v.Sz),
            values.Average(v => v.Sxy), values.Average(v => v.Syz), values.Average(v => v.Szx));
    }

    /// <summary>Forças que os nós exercem sobre cada casca (globais, 6 por nó).</summary>
    internal IReadOnlyDictionary<int, double[]> ShellNodeForces { get; init; } = new Dictionary<int, double[]>();

    /// <summary>
    /// Esforço resultante num corte: soma das forças que passam pelos nós <paramref name="cutNodes"/> para o grupo de
    /// elementos dado (os que ficam de um lado do corte), em eixos globais, com os momentos em torno de
    /// <paramref name="about"/> (padrão: o centro dos nós do corte). É a força que o resto da estrutura exerce sobre
    /// o grupo através do corte — num pilar-parede, com o grupo acima do corte, a normal, os cortantes e os momentos
    /// da seção. Sai do equilíbrio dos elementos (rigidez × deslocamentos menos as cargas do elemento), de modo que
    /// fecha com a estática para qualquer malha.
    /// </summary>
    public Resultant SectionCut(
        IEnumerable<Node> cutNodes, IEnumerable<ShellElement> shells, IEnumerable<Member>? members = null, Vector3? about = null)
    {
        var cut = cutNodes.ToDictionary(n => n.Id);
        if (cut.Count == 0)
        {
            throw new ArgumentException("O corte precisa de pelo menos um nó.", nameof(cutNodes));
        }

        var origin = about ?? new Vector3(cut.Values.Average(n => n.X), cut.Values.Average(n => n.Y), cut.Values.Average(n => n.Z));
        var total = new double[6];
        void Add(Node node, double[] forces, int offset)
        {
            if (!cut.ContainsKey(node.Id))
            {
                return;
            }

            var r = new Vector3(node.X, node.Y, node.Z) - origin;
            var f = new Vector3(forces[offset], forces[offset + 1], forces[offset + 2]);
            var m = Vector3.Cross(r, f);
            total[0] += f.X;
            total[1] += f.Y;
            total[2] += f.Z;
            total[3] += forces[offset + 3] + m.X;
            total[4] += forces[offset + 4] + m.Y;
            total[5] += forces[offset + 5] + m.Z;
        }

        foreach (var shell in shells)
        {
            var forces = ShellNodeForces[shell.Id];
            for (var i = 0; i < shell.Nodes.Count; i++)
            {
                Add(shell.Nodes[i], forces, 6 * i);
            }
        }

        foreach (var member in members ?? Array.Empty<Member>())
        {
            if (!NodeForces.TryGetValue(member.Id, out var forces))
            {
                throw new NotSupportedException("O corte de seção com barras não está disponível num resultado de outro motor.");
            }

            Add(member.Start, forces, 0);
            Add(member.End, forces, 6);
        }

        return new Resultant(total[0], total[1], total[2], total[3], total[4], total[5]);
    }

    /// <summary>Esforços no centro de um elemento de casca, nos eixos locais dele.</summary>
    public ShellForces Shell(int shellId) => ShellResults[shellId];

    /// <summary>
    /// Cortante transversal das cascas atravessando um contorno fechado no plano da laje (perímetro de controle da
    /// punção, ABNT NBR 6118:2023, item 19.5). O contorno é amostrado em trechos de comprimento até
    /// <paramref name="step"/>; em cada ponto, o cortante é interpolado dentro do elemento que contém o ponto a partir
    /// dos valores recuperados nos nós (<see cref="ShellAtNode(int, IEnumerable{ShellElement}?)"/>) e projetado na normal do contorno. Devolve a
    /// força total que atravessa o contorno, com sinal (numa laje sobre pilar, em módulo, é a reação do pilar menos as
    /// cargas dentro do contorno), o maior valor por unidade de comprimento e o comprimento do contorno. Longe do pilar
    /// o campo é suave e o resultado depende pouco da malha, ao contrário do cortante junto ao apoio. Os vértices são
    /// dados em sequência; o último liga ao primeiro. Só quadriláteros entram na busca do elemento.
    /// </summary>
    public (double Total, double MaxPerLength, double Length) ShearAcrossPerimeter(
        IReadOnlyList<Vector3> polygon, double step, IEnumerable<ShellElement>? shells = null)
    {
        if (polygon.Count < 3 || step <= 0)
        {
            throw new ArgumentException("O contorno precisa de três vértices ou mais e passo positivo.");
        }

        // Valor nodal recuperado só com as cascas do mesmo grupo de propriedades do elemento onde está o ponto (num
        // capitel ou numa laje com espessuras diferentes o ajuste não atravessa a interface).
        var pool = (shells ?? _model.Shells).ToList();
        var recovered = new Dictionary<(int, ShellElement), ShellForces>();
        (double, double) Nodal(ShellElement element, Node n)
        {
            var group = ShellGroup(element);
            var key = (n.Id, pool.First(s => ShellGroup(s).Equals(group)));
            if (!recovered.TryGetValue(key, out var f))
            {
                recovered[key] = f = ShellAtNode(n.Id, pool.Where(s => ShellGroup(s).Equals(group)));
            }

            return (f.Qx, f.Qy);
        }

        return PerimeterShear(polygon, step, pool, Nodal);
    }

    /// <summary>
    /// Integração do cortante através do contorno (ver <see cref="ShearAcrossPerimeter"/>) com os cortantes nodais
    /// dados nos eixos comuns (z normal ao elemento, x = projeção do X global, ou do Y, no plano).
    /// </summary>
    internal static (double Total, double MaxPerLength, double Length) PerimeterShear(
        IReadOnlyList<Vector3> polygon, double step, IEnumerable<ShellElement> shells, Func<ShellElement, Node, (double Qx, double Qy)> nodal)
    {
        var candidates = shells.Where(e => !e.IsTriangle).Select(e => (Element: e, Axes: e.LocalAxes())).ToList();
        var centroid = new Vector3(polygon.Average(p => p.X), polygon.Average(p => p.Y), polygon.Average(p => p.Z));
        double total = 0, max = 0, length = 0;
        for (var k = 0; k < polygon.Count; k++)
        {
            var a = polygon[k];
            var b = polygon[(k + 1) % polygon.Count];
            var side = b - a;
            var sideLength = side.Length;
            var pieces = Math.Max(1, (int)Math.Ceiling(sideLength / step));
            for (var i = 0; i < pieces; i++)
            {
                var t = (i + 0.5) / pieces;
                var point = new Vector3(a.X + side.X * t, a.Y + side.Y * t, a.Z + side.Z * t);
                var found = candidates
                    .Select(c => (c.Element, c.Axes, Natural: Natural(c.Element, c.Axes, point)))
                    .OrderBy(c => Math.Max(Math.Abs(c.Natural.Xi), Math.Abs(c.Natural.Eta)))
                    .First();
                var axes = found.Axes;
                var (ex, ey) = CommonAxes(axes.Z);
                double xi = found.Natural.Xi, eta = found.Natural.Eta, qx = 0, qy = 0;
                double[] sx = { -1, 1, 1, -1 }, sy = { -1, -1, 1, 1 };
                for (var j = 0; j < 4; j++)
                {
                    var weight = (1 + sx[j] * xi) * (1 + sy[j] * eta) / 4;
                    var f = nodal(found.Element, found.Element.Nodes[j]);
                    qx += weight * f.Qx;
                    qy += weight * f.Qy;
                }

                var normal = Vector3.Cross(side, axes.Z).Normalized();
                if (Vector3.Dot(normal, point - centroid) < 0)
                {
                    normal = new Vector3(-normal.X, -normal.Y, -normal.Z);
                }

                var flow = qx * Vector3.Dot(ex, normal) + qy * Vector3.Dot(ey, normal);
                var piece = sideLength / pieces;
                total += flow * piece;
                max = Math.Max(max, Math.Abs(flow));
                length += piece;
            }
        }

        return (total, max, length);
    }

    /// <summary>Eixos comuns dos valores nodais de casca: z normal, x = projeção do X global (ou do Y) no plano.</summary>
    internal static (Vector3 X, Vector3 Y) CommonAxes(Vector3 z)
    {
        var gx = Math.Abs(z.X) < 0.9 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var ex = (gx - z * Vector3.Dot(gx, z)).Normalized();
        return (ex, Vector3.Cross(z, ex));
    }

    /// <summary>Coordenadas naturais (ξ, η) do ponto projetado no plano do quadrilátero (Newton na interpolação bilinear).</summary>
    private static (double Xi, double Eta) Natural(ShellElement e, (Vector3 X, Vector3 Y, Vector3 Z, Vector3 Center) axes, Vector3 point)
    {
        var px = new double[4];
        var py = new double[4];
        for (var j = 0; j < 4; j++)
        {
            var d = new Vector3(e.Nodes[j].X, e.Nodes[j].Y, e.Nodes[j].Z) - axes.Center;
            px[j] = Vector3.Dot(d, axes.X);
            py[j] = Vector3.Dot(d, axes.Y);
        }

        var r = point - axes.Center;
        double tx = Vector3.Dot(r, axes.X), ty = Vector3.Dot(r, axes.Y), xi = 0, eta = 0;
        double[] sx = { -1, 1, 1, -1 }, sy = { -1, -1, 1, 1 };
        for (var it = 0; it < 20; it++)
        {
            double fx = -tx, fy = -ty, a11 = 0, a12 = 0, a21 = 0, a22 = 0;
            for (var j = 0; j < 4; j++)
            {
                var n = (1 + sx[j] * xi) * (1 + sy[j] * eta) / 4;
                fx += n * px[j];
                fy += n * py[j];
                a11 += sx[j] * (1 + sy[j] * eta) / 4 * px[j];
                a12 += sy[j] * (1 + sx[j] * xi) / 4 * px[j];
                a21 += sx[j] * (1 + sy[j] * eta) / 4 * py[j];
                a22 += sy[j] * (1 + sx[j] * xi) / 4 * py[j];
            }

            var det = a11 * a22 - a12 * a21;
            var dxi = (a22 * fx - a12 * fy) / det;
            var deta = (a11 * fy - a21 * fx) / det;
            xi -= dxi;
            eta -= deta;
            if (Math.Abs(dxi) + Math.Abs(deta) < 1e-12)
            {
                break;
            }
        }

        return (xi, eta);
    }

    /// <summary>Tensões no centro de um elemento de casca (faces de cima e de baixo e plano médio), nos eixos locais dele.</summary>
    public ShellStresses ShellStress(int shellId) => ShellStresses.From(ShellResults[shellId], _model.GetShell(shellId).Thickness);

    /// <summary>
    /// Tensões de casca num nó, a partir dos esforços recuperados por <see cref="ShellAtNode(int, IEnumerable{ShellElement}?)"/>
    /// (mesmo sistema de eixos), com a espessura desses elementos. Num nó de transição de espessura, material ou
    /// propriedades, informe as cascas de um dos lados.
    /// </summary>
    public ShellStresses ShellStressAtNode(int nodeId, IEnumerable<ShellElement>? shells = null)
    {
        var ring = ShellRing(nodeId, shells);
        return ShellStresses.From(ShellAtNode(nodeId, ring), ring[0].Thickness);
    }

    /// <summary>
    /// Cascas que chegam ao nó, dentro de <paramref name="shells"/> quando informado. Sem seleção, recusa o nó em que
    /// se encontram cascas de espessura, material, ortotropia ou fatores de rigidez diferentes: suavizar através da
    /// interface daria um valor que não é de nenhum dos lados e esconderia o salto.
    /// </summary>
    private List<ShellElement> ShellRing(int nodeId, IEnumerable<ShellElement>? shells)
    {
        var ring = (shells ?? _model.Shells).Where(s => s.Nodes.Any(n => n.Id == nodeId)).ToList();
        if (ring.Count == 0)
        {
            throw new ArgumentException($"O nó {nodeId} não pertence a nenhuma casca{(shells is null ? "" : " da seleção")}.", nameof(nodeId));
        }

        if (ring.Select(ShellGroup).Distinct().Count() > 1)
        {
            throw new ArgumentException(
                $"O nó {nodeId} está na interface de cascas com propriedades diferentes (espessura, material, ortotropia ou fatores de rigidez): informe as cascas de um dos lados.",
                nameof(shells));
        }

        return ring;
    }

    /// <summary>Propriedades que separam grupos de recuperação nodal das cascas.</summary>
    private static (double, double?, Material, OrthotropicMaterial?, ShellModifiers?) ShellGroup(ShellElement s) =>
        (s.Thickness, s.BendingThickness, s.Material, s.Orthotropy, s.Modifiers);

    /// <summary>
    /// Esforços de casca num nó pela média dos valores que cada elemento ligado a ele calcula no próprio nó (a
    /// "tensão média na junta" dos programas comerciais), no mesmo sistema de eixos de <see cref="ShellAtNode(int, IEnumerable{ShellElement}?)"/>.
    /// Não suaviza: é a opção indicada em bordas livres, furos, cantos reentrantes e sob cargas concentradas, onde a
    /// recuperação por trechos alisa o pico. Com <paramref name="shells"/>, só esses elementos entram na média.
    /// </summary>
    public ShellForces ShellAverageAtNode(int nodeId, IEnumerable<ShellElement>? shells = null)
    {
        var ring = ShellRing(nodeId, shells);

        var normal = Vector3.Zero;
        foreach (var shell in ring)
        {
            normal += shell.LocalAxes().Z;
        }

        var z = normal.Normalized();
        var reference = Math.Abs(z.X) < 0.99 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var x = (reference - z * Vector3.Dot(reference, z)).Normalized();
        var basis = new[] { x, Vector3.Cross(z, x) };
        var sum = new double[8];
        foreach (var shell in ring)
        {
            var (ex, ey, _, _) = shell.LocalAxes();
            var local = new[] { ex, ey };
            var f = ShellNodalResults[shell.Id].AtNodes[shell.Nodes.ToList().FindIndex(n => n.Id == nodeId)];
            double[,] n2 = { { f.Nx, f.Nxy }, { f.Nxy, f.Ny } };
            double[,] m2 = { { f.Mx, f.Mxy }, { f.Mxy, f.My } };
            double Rotate(double[,] tensor, int a, int b)
            {
                var value = 0.0;
                for (var i = 0; i < 2; i++)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        value += Vector3.Dot(basis[a], local[i]) * tensor[i, j] * Vector3.Dot(basis[b], local[j]);
                    }
                }

                return value;
            }

            double RotateVector(int a) => Vector3.Dot(basis[a], local[0]) * f.Qx + Vector3.Dot(basis[a], local[1]) * f.Qy;
            var values = new[]
            {
                Rotate(n2, 0, 0), Rotate(n2, 1, 1), Rotate(n2, 0, 1), Rotate(m2, 0, 0), Rotate(m2, 1, 1), Rotate(m2, 0, 1),
                RotateVector(0), RotateVector(1),
            };
            for (var c = 0; c < 8; c++)
            {
                sum[c] += values[c] / ring.Count;
            }
        }

        return new ShellForces(0, sum[0], sum[1], sum[2], sum[3], sum[4], sum[5], sum[6], sum[7]);
    }

    /// <summary>Esforços de um elemento de casca num dos seus nós (índice local 0 a 3), nos eixos locais do elemento.</summary>
    public ShellForces ShellAtNode(int shellId, int localNode) => ShellNodalResults[shellId].AtNodes[localNode];

    /// <summary>
    /// Esforços de casca num nó, recuperados dos valores nos centros dos elementos vizinhos (onde o elemento bilinear
    /// é mais preciso): ajuste linear por mínimos quadrados sobre os elementos que chegam ao nó e os vizinhos deles,
    /// avaliado no nó (recuperação por trechos de Zienkiewicz e Zhu, 1992). Os tensores são levados a um sistema
    /// comum: z é a média das normais dos elementos do nó e x é a projeção do eixo X global no plano tangente (ou
    /// do eixo Y global, quando a normal é paralela a X). Elementos em outro plano (dobras) ficam fora do ajuste.
    /// </summary>
    public ShellForces ShellAtNode(int nodeId, IEnumerable<ShellElement>? shells = null)
    {
        var node = _model.GetNode(nodeId);
        var ring = ShellRing(nodeId, shells);
        var group = ShellGroup(ring[0]);

        var normal = Vector3.Zero;
        foreach (var shell in ring)
        {
            normal += shell.LocalAxes().Z;
        }

        var z = normal.Normalized();
        var reference = Math.Abs(z.X) < 0.99 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var x = (reference - z * Vector3.Dot(reference, z)).Normalized();
        var y = Vector3.Cross(z, x);
        var basis = new[] { x, y };

        // Conjunto de elementos por anéis em volta do nó (1 = os que chegam ao nó), sem os de outro plano.
        List<ShellElement> Patch(int rings)
        {
            var current = ring;
            for (var level = 1; level < rings; level++)
            {
                var ids = current.SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
                // Só elementos do mesmo grupo de propriedades: o ajuste não atravessa interfaces.
                current = _model.Shells
                    .Where(s => s.Nodes.Any(n => ids.Contains(n.Id)) && Vector3.Dot(s.LocalAxes().Z, z) > 0.9 && ShellGroup(s).Equals(group))
                    .ToList();
            }

            return current;
        }

        List<(double S, double T, double[] Values, bool Own)> Sample(List<ShellElement> patch)
        {
        // Valores no centro de cada elemento do conjunto, no sistema do nó, e posição do centro no plano tangente.
            var samples = new List<(double S, double T, double[] Values, bool Own)>();
        foreach (var shell in patch)
        {
            var (ex, ey, _, center) = shell.LocalAxes();
            var f = ShellResults[shell.Id];
            var local = new[] { ex, ey };
            double[,] n2 = { { f.Nx, f.Nxy }, { f.Nxy, f.Ny } };
            double[,] m2 = { { f.Mx, f.Mxy }, { f.Mxy, f.My } };
            double[] q2 = { f.Qx, f.Qy };
            double Rotate(double[,] tensor, int a, int b)
            {
                var sum = 0.0;
                for (var i = 0; i < 2; i++)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        sum += Vector3.Dot(basis[a], local[i]) * tensor[i, j] * Vector3.Dot(basis[b], local[j]);
                    }
                }

                return sum;
            }

            double RotateVector(int a) => Vector3.Dot(basis[a], local[0]) * q2[0] + Vector3.Dot(basis[a], local[1]) * q2[1];
            var offset = center - new Vector3(node.X, node.Y, node.Z);
            samples.Add((
                Vector3.Dot(offset, x),
                Vector3.Dot(offset, y),
                new[]
                {
                    Rotate(n2, 0, 0), Rotate(n2, 1, 1), Rotate(n2, 0, 1),
                    Rotate(m2, 0, 0), Rotate(m2, 1, 1), Rotate(m2, 0, 1), RotateVector(0), RotateVector(1),
                },
                ring.Contains(shell)));
        }

            return samples;
        }

        // Ajuste por mínimos quadrados, do 2º grau quando há pelo menos seis centros (v = a + b·s + c·t + d·s² +
        // e·s·t + f·t²) e linear quando há pelo menos três; no nó (s = t = 0) o valor é a.
        // Tentativas: 2º grau com dois anéis (nó interno), 2º grau com três anéis (nó de borda) e linear com dois.
        var result = new double[8];
        var fitted = false;
        var samples = Sample(Patch(2));
        foreach (var (terms, rings) in new[] { (6, 2), (6, 3), (3, 2) })
        {
            if (fitted)
            {
                break;
            }

            samples = Sample(Patch(rings));
            if (samples.Count < terms)
            {
                continue;
            }

            double[] Row(double sCoord, double tCoord) =>
                new[] { 1, sCoord, tCoord, sCoord * sCoord, sCoord * tCoord, tCoord * tCoord }.Take(terms).ToArray();
            var normalMatrix = new double[terms, terms];
            foreach (var (sCoord, tCoord, _, _) in samples)
            {
                var row = Row(sCoord, tCoord);
                for (var i = 0; i < terms; i++)
                {
                    for (var j = 0; j < terms; j++)
                    {
                        normalMatrix[i, j] += row[i] * row[j];
                    }
                }
            }

            try
            {
                for (var c = 0; c < 8; c++)
                {
                    var rhs = new double[terms];
                    foreach (var (sCoord, tCoord, values, _) in samples)
                    {
                        var row = Row(sCoord, tCoord);
                        for (var i = 0; i < terms; i++)
                        {
                            rhs[i] += row[i] * values[c];
                        }
                    }

                    result[c] = Linear.DenseLu.Solve(normalMatrix, rhs)[0];
                }

                fitted = true;
            }
            catch (InvalidOperationException)
            {
                // Centros alinhados ou insuficientes para este grau: tenta o seguinte.
            }
        }

        if (!fitted)
        {
            var own = samples.Where(sample => sample.Own).ToList();
            for (var c = 0; c < 8; c++)
            {
                result[c] = own.Average(sample => sample.Values[c]);
            }
        }

        return new ShellForces(0, result[0], result[1], result[2], result[3], result[4], result[5], result[6], result[7]);
    }

    /// <summary>Forças que os nós exercem sobre cada barra (12 valores, eixos globais, aplicadas nos nós).</summary>
    internal IReadOnlyDictionary<int, double[]> NodeForces { get; set; } = new Dictionary<int, double[]>();

    /// <summary>Deslocamento relativo nas ligações (lado da barra menos lado do nó), em eixos locais, por barra.</summary>
    internal IReadOnlyDictionary<int, double[]> ConnectionJumps { get; init; } = new Dictionary<int, double[]>();

    /// <summary>
    /// Análise de 2ª ordem: esforço normal usado na rigidez geométrica e deslocamentos locais das extremidades de
    /// cada barra, para incluir o momento N·δ nos esforços ao longo da barra.
    /// </summary>
    internal IReadOnlyDictionary<int, (double Axial, double[] Ends)>? SecondOrder { get; set; }

    /// <summary>
    /// Guarda os esforços de extremidade, as forças nos nós e a 2ª ordem das barras em vetores únicos
    /// (<see cref="PackedRows{T}"/>): para o resultado que fica guardado (combinações), cerca de um terço a menos de memória.
    /// </summary>
    internal void Pack()
    {
        _endForces = PackedRows.EndForces(_endForces);
        NodeForces = PackedRows.Arrays(NodeForces, 12);
        SecondOrder = PackedRows.SecondOrder(SecondOrder);
    }

    public string LoadCaseName { get; }

    /// <summary>Conferência Σ cargas + Σ reações = 0 (forças e momentos em torno da origem).</summary>
    public EquilibriumCheck Equilibrium { get; }

    /// <summary>Avisos do modelo e observações do cálculo (o texto de cada item de <see cref="Diagnostics"/>).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Avisos do modelo e observações do cálculo, com código, argumentos e elementos.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public IEnumerable<NodeDisplacement> Displacements => _displacements.Values;
    public IEnumerable<SupportReaction> Reactions => _reactions.Values;
    public IEnumerable<MemberEndForces> EndForces => _endForces.Values;

    public NodeDisplacement Displacement(int nodeId) => _displacements[nodeId];

    internal StructuralModel Model => _model;

    /// <summary>
    /// Deslocamento (eixos globais) do ponto do eixo da barra a uma distância <paramref name="x"/> da extremidade
    /// inicial: os deslocamentos dos nós mais a integração das curvaturas, do alongamento e das distorções ao longo
    /// da barra (linha elástica, com as cargas aplicadas no vão).
    /// </summary>
    public MemberPointDisplacement DeflectionAt(int memberId, double x) => DeflectionsAlong(memberId, [x])[0];

    /// <summary>
    /// <see cref="DeflectionAt"/> em vários pontos da barra de uma vez (mais rápido que ponto a ponto: a integral até a ponta
    /// é feita uma vez).
    /// </summary>
    public IReadOnlyList<MemberPointDisplacement> DeflectionsAlong(int memberId, IReadOnlyList<double> xs)
    {
        var m = _model.GetMember(memberId);
        var (xy, xz) = FreeCurvature(memberId);
        return MemberDeflection.Along(m, xs, Displacement(m.Start.Id), Displacement(m.End.Id), t => InternalForcesAt(memberId, t),
            freeCurvatureXY: xy, freeCurvatureXZ: xz, breaks: LoadBreakpoints(memberId), freeStrainVariation: FreeStrainVariation(memberId),
            polynomialForces: SecondOrder?.ContainsKey(memberId) != true);
    }

    /// <summary>Curvaturas livres da barra (gradiente de temperatura) nos planos x–y e x–z.</summary>
    internal (double XY, double XZ) FreeCurvature(int memberId) =>
        _loadTerms is not null
            ? (Shared(memberId, l => l.FreeCurvatureXY), Shared(memberId, l => l.FreeCurvatureXZ))
            : _loads.TryGetValue(memberId, out var loads) ? (loads.FreeCurvatureXY, loads.FreeCurvatureXZ) : (0, 0);

    /// <summary>Variação da deformação livre ao longo da barra (temperatura que varia no eixo).</summary>
    internal double FreeStrainVariation(int memberId) =>
        _loadTerms is not null
            ? Shared(memberId, l => l.FreeStrainVariation)
            : _loads.TryGetValue(memberId, out var loads) ? loads.FreeStrainVariation : 0;

    public SupportReaction Reaction(int nodeId) => _reactions[nodeId];

    /// <inheritdoc/>
    public double? MemberLength(int memberId) => _model.GetMember(memberId).Length;

    /// <summary>
    /// Reação por unidade de comprimento ao longo de uma linha de nós apoiados (borda de laje sobre parede ou viga
    /// rígida): a reação de cada nó dividida pelo seu comprimento de influência, que é a metade da distância a cada
    /// vizinho da linha. Os nós são dados em sequência; todos precisam ter apoio.
    /// </summary>
    public IReadOnlyList<(int NodeId, double Fx, double Fy, double Fz)> LineReactions(IReadOnlyList<Node> line)
    {
        if (line.Count < 2)
        {
            throw new ArgumentException("A linha de apoio precisa de pelo menos dois nós.", nameof(line));
        }

        static double Distance(Node a, Node b) =>
            Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

        var result = new List<(int, double, double, double)>();
        for (var i = 0; i < line.Count; i++)
        {
            var tributary = (i > 0 ? Distance(line[i - 1], line[i]) / 2 : 0.0) + (i + 1 < line.Count ? Distance(line[i], line[i + 1]) / 2 : 0.0);
            if (!_reactions.TryGetValue(line[i].Id, out var r))
            {
                throw new ArgumentException($"O nó {line[i].Id} da linha não tem apoio.", nameof(line));
            }

            result.Add((line[i].Id, r.Fx / tributary, r.Fy / tributary, r.Fz / tributary));
        }

        return result;
    }

    public MemberEndForces MemberEnd(int memberId) => _endForces[memberId];

    /// <inheritdoc/>
    public IEnumerable<double> LoadBreakpoints(int memberId) => Breakpoints(memberId);

    /// <summary>
    /// Resultante da reação da base elástica sobre a barra (eixos globais, momentos em torno da origem).
    /// Nula para barras sem base elástica. Já está incluída nas reações da conferência de equilíbrio.
    /// </summary>
    public Resultant FoundationReaction(int memberId) =>
        _foundationReactions.TryGetValue(memberId, out var r) ? r : new Resultant(0, 0, 0, 0, 0, 0);

    /// <summary>
    /// Esforços internos a uma distância <paramref name="x"/> da extremidade inicial da barra
    /// (convenção em <see cref="InternalForces"/>), pelo equilíbrio do trecho entre a extremidade inicial e a seção.
    /// Numa seção com carga ou momento concentrado, devolve o valor imediatamente antes da carga.
    /// Em barra sobre base elástica, a reação da base entra como carga distribuída, linear entre 33 pontos da barra.
    /// </summary>
    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var m = _model.GetMember(memberId);
        if (x < 0 || x > m.Length * (1 + 1e-12))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "A seção precisa estar dentro da barra.");
        }

        var (fx, fy, fz, mx, my, mz) = FirstOrder(memberId, x);
        if (SecondOrder is not null && SecondOrder.TryGetValue(memberId, out var second))
        {
            // 2ª ordem: o esforço normal ganha braço com o deslocamento transversal da seção em relação à
            // extremidade inicial: a linha elástica da barra com o próprio P-δ, ou a cúbica das funções de forma.
            var (dv, dw) = SpanDeflection(memberId, m, second)?.At(x) ?? Deflection(second.Ends, m.Length, x);
            my += second.Axial * dw;
            mz -= second.Axial * dv;
        }

        return new InternalForces(x, -fx, fy, fz, -mx, my, -mz);
    }

    /// <summary>Só o esforço normal de <see cref="InternalForcesAt"/>: não depende da linha elástica do vão, que custa caro.</summary>
    internal double AxialForceAt(int memberId, double x) => -FirstOrder(memberId, x).Fx;

    /// <summary>Esforços de 1ª ordem na seção (eixos locais, convenção interna antes da troca de sinais).</summary>
    private (double Fx, double Fy, double Fz, double Mx, double My, double Mz) FirstOrder(int memberId, double x)
    {
        Span<double> b = stackalloc double[6];
        LoadsBefore(memberId, x, b);
        if (_endForces is PackedRows<MemberEndForces> packed && packed.TryGetSpan(memberId, out var p))
        {
            return (p[0] + b[0], p[1] + b[1], p[2] + b[2], p[3] + b[3], p[4] + x * p[2] + b[4], p[5] - x * p[1] + b[5]);
        }

        var e = _endForces[memberId];

        // Resultante de tudo que atua à esquerda da seção, com momentos em relação à seção:
        // (−x, 0, 0) × F_I = (0, x·Fz, −x·Fy).
        return (e.FxI + b[0], e.FyI + b[1], e.FzI + b[2], e.MxI + b[3], e.MyI + x * e.FzI + b[4], e.MzI - x * e.FyI + b[5]);
    }

    /// <summary>
    /// Momentos de 1ª ordem (convenção de <see cref="FirstOrder"/>) em seções igualmente espaçadas. Entre duas mudanças do
    /// carregamento a carga é linear e o momento, um polinômio de 3º grau: bastam quatro seções, e não todas.
    /// </summary>
    internal void FirstOrderMoments(int memberId, double length, double[] my, double[] mz)
    {
        var n = my.Length - 1;
        void Direct(int k)
        {
            var f = FirstOrder(memberId, length * k / n);
            (my[k], mz[k]) = (f.My, f.Mz);
        }

        Direct(0);
        double[] cuts = [.. Breakpoints(memberId).Where(b => b > 0 && b < length).Distinct().Order(), length];
        Span<double> t = stackalloc double[4], y = stackalloc double[4], z = stackalloc double[4];
        var (next, from) = (1, 0.0);
        foreach (var to in cuts)
        {
            // A seção sobre uma carga concentrada fica com o valor de antes dela: é do trecho da esquerda.
            var last = to == length ? n : next - 1;
            while (last < n && length * (last + 1) / n <= to)
                last++;
            if (last - next < 4)
            {
                for (; next <= last; next++)
                    Direct(next);
            }
            else
            {
                for (var i = 0; i < 4; i++)
                {
                    t[i] = 0.05 + 0.3 * i;
                    var f = FirstOrder(memberId, from + t[i] * (to - from));
                    (y[i], z[i]) = (f.My, f.Mz);
                }

                // Diferenças divididas de Newton.
                for (var order = 1; order < 4; order++)
                    for (var i = 3; i >= order; i--)
                        (y[i], z[i]) = ((y[i] - y[i - 1]) / (t[i] - t[i - order]), (z[i] - z[i - 1]) / (t[i] - t[i - order]));
                for (; next <= last; next++)
                {
                    var s = (length * next / n - from) / (to - from);
                    my[next] = y[0] + (s - t[0]) * (y[1] + (s - t[1]) * (y[2] + (s - t[2]) * y[3]));
                    mz[next] = z[0] + (s - t[0]) * (z[1] + (s - t[1]) * (z[2] + (s - t[2]) * z[3]));
                }
            }

            from = to;
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, SpanShape?> _spanShapes = new();

    /// <summary>
    /// Linhas elásticas guardadas nos resultados, somadas em todos (~4,3 kB cada). Galpão com ponte rolante em 2ª ordem:
    /// 12 mil combinações × 1 500 barras guardavam 77 GB e a verificação estourava a memória.
    /// </summary>
    internal const int MaxStoredShapes = 100_000;
    private static int _storedShapes;

    // Linhas elásticas calculadas nesta thread depois do teto (a verificação pede várias seções da mesma barra na mesma
    // combinação): chave pelo número do resultado, e não pela referência, para não segurar resultados descartados.
    [ThreadStatic]
    private static Dictionary<(long Result, int Member), SpanShape?>? _recentShapes;
    private const int RecentShapes = 16384;
    private static long _nextShapeKey;
    private long _shapeKey;

    private ShapeLease? _shapeLease;

    private sealed class ShapeLease
    {
        public int Count;

        ~ShapeLease() => Interlocked.Add(ref _storedShapes, -Count);
    }

    private SpanShape? SpanDeflection(int memberId, Member m, (double Axial, double[] Ends) second)
    {
        if (_spanShapes.TryGetValue(memberId, out var known))
        {
            return known;
        }

        if (_shapeKey == 0)
        {
            Interlocked.CompareExchange(ref _shapeKey, Interlocked.Increment(ref _nextShapeKey), 0);
        }

        var recent = _recentShapes ??= new Dictionary<(long, int), SpanShape?>();
        if (recent.TryGetValue((_shapeKey, memberId), out var cached))
        {
            return cached;
        }

        var solved = SpanShape.Solve(m, second, (my, mz) => FirstOrderMoments(memberId, m.Length, my, mz));
        // Depois do teto, só o recente da thread; resultado descartado devolve as vagas (finalizador do ShapeLease).
        if (Interlocked.Increment(ref _storedShapes) <= MaxStoredShapes)
        {
            Interlocked.Increment(ref (_shapeLease ??= new ShapeLease()).Count);
            return _spanShapes.GetOrAdd(memberId, solved);
        }

        Interlocked.Decrement(ref _storedShapes);

        if (recent.Count >= RecentShapes)
        {
            recent.Clear();
        }

        recent[(_shapeKey, memberId)] = solved;
        return solved;
    }

    /// <summary>
    /// P-δ dentro do vão: linha elástica da barra com o momento de 1ª ordem mais N·δ, δ medido a partir da
    /// extremidade inicial e preso aos deslocamentos das duas extremidades. Resolve EI·w″ − N·w = M₁ por
    /// diferenças finitas numa grade de 256 trechos (é a equação da viga-coluna, Timoshenko e Gere, Theory of Elastic
    /// Stability, cap. 1), e por isso amplifica a flecha das cargas no vão, que a cúbica das pontas não vê.
    /// Nulo (fica a cúbica) para treliça, rigidez nula ou sistema singular (N na carga crítica da própria barra).
    /// Sem a deformação por cortante.
    /// </summary>
    private sealed class SpanShape
    {
        private const int Intervals = 256;

        /// <summary>Fração da carga de Euler da barra abaixo da qual o P-δ do vão é desprezado.</summary>
        internal const double NegligibleAxial = 1e-3;
        private readonly double[] _v;
        private readonly double[] _w;
        private readonly double _h;

        private SpanShape(double[] v, double[] w, double h) => (_v, _w, _h) = (v, w, h);

        public (double V, double W) At(double x)
        {
            var s = Math.Clamp(x / _h, 0, Intervals);
            var i = Math.Min((int)s, Intervals - 1);
            var t = s - i;
            return (_v[i] + t * (_v[i + 1] - _v[i]), _w[i] + t * (_w[i + 1] - _w[i]));
        }

        public static SpanShape? Solve(
            Member m, (double Axial, double[] Ends) second,
            Action<double[], double[]> firstOrder)
        {
            if (m.Behavior != MemberBehavior.Frame || second.Axial == 0)
            {
                return null;
            }

            var length = m.Length;
            var h = length / Intervals;
            var stiffness = MemberMatrices.Stiffness(m);
            // N abaixo de 1/1000 da carga de Euler da barra: o P-δ do vão muda os esforços em menos de 0,1% (amplificação
            // 1/(1 − N/N_e), Timoshenko e Gere, art. 1.11), e a cúbica basta. Com milhares de combinações, a maior parte
            // das barras (terças, longarinas, tirantes) cai aqui, e a verificação não refaz a grade de 256 trechos.
            var ends = stiffness.At(0);
            // Cantoneira e Z (flexão acoplada nos eixos locais): fica a cúbica das pontas, coerente com a matriz da barra.
            if (stiffness.EIyz != 0)
            {
                return null;
            }

            if (stiffness.IsPrismatic && Math.Abs(second.Axial) * length * length < NegligibleAxial * Math.PI * Math.PI * Math.Min(ends[1], ends[2]))
            {
                return null;
            }

            var eiy = new double[Intervals + 1];
            var eiz = new double[Intervals + 1];
            var my1 = new double[Intervals + 1];
            var mz1 = new double[Intervals + 1];
            for (var k = 0; k <= Intervals; k++)
            {
                var r = stiffness.IsPrismatic ? ends : stiffness.At(k * h);
                (eiy[k], eiz[k]) = (r[1], r[2]);
                if (!(eiy[k] > 0) || !(eiz[k] > 0))
                {
                    return null;
                }
            }

            firstOrder(my1, mz1);

            // Extremidades: δ(0) = 0 e δ(L) = deslocamento relativo da extremidade final (o mesmo da cúbica).
            var (vEnd, wEnd) = Deflection(second.Ends, length, length);
            var n = second.Axial;
            // Convenção de InternalForces: w″ = My/EIy e v″ = Mz/EIz, com My = my₁ + N·w e Mz = −(mz₁ − N·v).
            for (var k = 0; k <= Intervals; k++)
                mz1[k] = -mz1[k];
            return BeamColumn(eiy, eiz, n, my1, mz1, wEnd, vEnd, h) is var (w, v) ? new SpanShape(v, w, h) : null;
        }

        /// <summary>
        /// EI·δ″ − N·δ = M₁ com δ(0) = 0 e δ(L) dado, nos dois planos, por diferenças centrais (sistema tridiagonal,
        /// algoritmo de Thomas). Nulo se um dos sistemas for singular (N na carga crítica da barra).
        /// </summary>
        // Os dois planos na mesma conta, um em cada metade do vetor: cada passo espera a divisão do anterior, e fazer um plano
        // depois do outro levava o dobro. A verificação passa aqui uma vez por barra e combinação.
        private static (double[] W, double[] V)? BeamColumn(double[] eiy, double[] eiz, double n, double[] my, double[] mz, double wEnd, double vEnd, double h)
        {
            const int size = Intervals - 1;
            Span<Vector128<double>> diagonal = stackalloc Vector128<double>[size], upper = stackalloc Vector128<double>[size], rhs = stackalloc Vector128<double>[size];
            var end = Vector128.Create(wEnd, vEnd);
            for (var i = 0; i < size; i++)
            {
                var k = i + 1;
                var c = Vector128.Create(eiy[k], eiz[k]) / (h * h);
                diagonal[i] = -2 * c - Vector128.Create(n);
                upper[i] = c;
                rhs[i] = Vector128.Create(my[k], mz[k]) - (k == Intervals - 1 ? c * end : Vector128<double>.Zero);
            }

            for (var i = 1; i < size; i++)
            {
                var factor = upper[i] / diagonal[i - 1];
                diagonal[i] -= factor * upper[i - 1];
                rhs[i] -= factor * rhs[i - 1];
            }

            var (w, v) = (new double[Intervals + 1], new double[Intervals + 1]);
            (w[Intervals], v[Intervals]) = (wEnd, vEnd);
            var d = end;
            for (var i = size - 1; i >= 0; i--)
            {
                d = (rhs[i] - (i + 1 < size ? upper[i] * d : Vector128<double>.Zero)) / diagonal[i];
                (w[i + 1], v[i + 1]) = (d[0], d[1]);
                if (!double.IsFinite(d[0]) || !double.IsFinite(d[1]))
                {
                    return null;
                }
            }

            return (w, v);
        }
    }

    /// <summary>
    /// Maior e menor valor de cada esforço ao longo da barra, com a seção onde ocorrem. Procura nas seções de carga
    /// concentrada (antes e depois), nas extremidades e, entre elas, numa malha fina refinada por interpolação
    /// parabólica (o momento sob carga distribuída linear é um polinômio de 3º grau em cada trecho).
    /// </summary>
    public (InternalForces Max, InternalForces Min, IReadOnlyDictionary<string, (double X, double Value)> MaxAt,
        IReadOnlyDictionary<string, (double X, double Value)> MinAt) Extremes(int memberId, int divisions = 200)
    {
        var length = _model.GetMember(memberId).Length;
        var stations = new SortedSet<double>();
        for (var i = 0; i <= divisions; i++)
        {
            stations.Add(length * i / divisions);
        }

        {
            foreach (var b in Breakpoints(memberId))
            {
                if (b > 0 && b < length)
                {
                    stations.Add(b);
                    stations.Add(Math.Min(length, b + 1e-9 * length));
                }
            }
        }

        var xs = stations.ToArray();
        var samples = xs.Select(x => InternalForcesAt(memberId, x)).ToArray();
        string[] names = { "N", "Vy", "Vz", "T", "My", "Mz" };
        Func<InternalForces, double>[] pick = { f => f.N, f => f.Vy, f => f.Vz, f => f.T, f => f.My, f => f.Mz };
        var maxAt = new Dictionary<string, (double, double)>();
        var minAt = new Dictionary<string, (double, double)>();
        for (var c = 0; c < 6; c++)
        {
            var best = (X: xs[0], Value: pick[c](samples[0]));
            var worst = best;
            for (var i = 0; i < xs.Length; i++)
            {
                var v = pick[c](samples[i]);
                if (v > best.Value) best = (xs[i], v);
                if (v < worst.Value) worst = (xs[i], v);
                if (i == 0 || i == xs.Length - 1)
                {
                    continue;
                }

                // Vértice da parábola pelos três pontos vizinhos.
                double x0 = xs[i - 1], x1 = xs[i], x2 = xs[i + 1];
                double y0 = pick[c](samples[i - 1]), y2 = pick[c](samples[i + 1]);
                var denominator = (x0 - x1) * (x0 - x2) * (x1 - x2);
                if (denominator == 0)
                {
                    continue;
                }

                var a = (x2 * (v - y0) + x1 * (y0 - y2) + x0 * (y2 - v)) / denominator;
                var b = (x2 * x2 * (y0 - v) + x1 * x1 * (y2 - y0) + x0 * x0 * (v - y2)) / denominator;
                if (a == 0)
                {
                    continue;
                }

                var vertex = -b / (2 * a);
                if (vertex > x0 && vertex < x2)
                {
                    var value = pick[c](InternalForcesAt(memberId, vertex));
                    if (value > best.Value) best = (vertex, value);
                    if (value < worst.Value) worst = (vertex, value);
                }
            }

            maxAt[names[c]] = best;
            minAt[names[c]] = worst;
        }

        InternalForces Pack(Dictionary<string, (double X, double Value)> d) => new(
            double.NaN, d["N"].Value, d["Vy"].Value, d["Vz"].Value, d["T"].Value, d["My"].Value, d["Mz"].Value);
        return (Pack(maxAt), Pack(minAt), maxAt, minAt);
    }

    /// <summary>
    /// Deslocamentos transversais locais da seção em relação à extremidade inicial (interpolação cúbica de Hermite
    /// com v′ = θz e w′ = −θy).
    /// </summary>
    private static (double V, double W) Deflection(double[] d, double length, double x)
    {
        var t = x / length;
        var h2 = length * (t - 2 * t * t + t * t * t);
        var h3 = 3 * t * t - 2 * t * t * t;
        var h4 = length * (t * t * t - t * t);
        var v = h2 * d[5] + h3 * (d[7] - d[1]) + h4 * d[11];
        var w = -h2 * d[4] + h3 * (d[8] - d[2]) - h4 * d[10];
        return (v, w);
    }

    /// <summary>Diagrama com <paramref name="divisions"/> + 1 seções igualmente espaçadas.</summary>
    public IReadOnlyList<InternalForces> Diagram(int memberId, int divisions = 20)
    {
        var length = _model.GetMember(memberId).Length;
        return Enumerable.Range(0, divisions + 1)
            .Select(i => InternalForcesAt(memberId, length * i / divisions))
            .ToList();
    }
}

/// <summary>
/// Estado das partes de um só sentido num caso equilibrado: barras desligadas (só tração ou só compressão), trechos
/// de barra em contato com a base e cascas descoladas da base. Serve para as análises que linearizam em torno desse
/// estado (2ª ordem, vibração, flambagem).
/// </summary>
internal sealed record ActiveState(
    IReadOnlySet<int> Inactive, IReadOnlyDictionary<int, bool[]>? FoundationContact, IReadOnlySet<int> LiftedShells, int Solves = 0)
{
    /// <summary>Fatoração da última matriz, para a próxima análise do mesmo modelo.</summary>
    public LinearStaticAnalysis.FactorCache? Factors { get; init; }
}
