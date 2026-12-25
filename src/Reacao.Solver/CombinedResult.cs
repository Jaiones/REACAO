using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Estado acumulado de uma análise por incrementos (construção em etapas, rótulas plásticas): soma de resultados
/// lineares, cada um com um fator. Uma barra só soma os incrementos em que esteve ativa desde a última vez que
/// entrou na estrutura; barra fora da estrutura tem esforço nulo.
/// </summary>
public sealed class CombinedResult : IResultState
{
    private readonly IReadOnlyList<(AnalysisResult Result, double Factor, IReadOnlySet<int> Inactive)> _parts;
    private readonly IReadOnlySet<int> _inactive;

    // Grupo de cada incremento (nulo = um grupo só): numa combinação de casos montados em etapas, cada caso é uma
    // sequência própria, e a regra "desde a última vez que entrou" vale dentro de cada uma.
    private readonly IReadOnlyList<int>? _groups;

    internal CombinedResult(
        string name,
        IReadOnlyList<(AnalysisResult Result, double Factor, IReadOnlySet<int> Inactive)> parts,
        IReadOnlySet<int> inactive,
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyList<int>? groups = null)
    {
        Name = name;
        _parts = parts;
        _inactive = inactive;
        _groups = groups;
        Diagnostics = diagnostics;
        Notes = diagnostics.Select(d => d.Message).ToArray();
    }

    public string Name { get; }

    /// <summary>Observações do cálculo (o texto de cada item de <see cref="Diagnostics"/>).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Observações do cálculo, com código, argumentos e elementos.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Barras fora da estrutura neste estado.</summary>
    public IReadOnlySet<int> InactiveMembers => _inactive;

    /// <summary>Deslocamento de um ponto do eixo da barra (ver <see cref="AnalysisResult.DeflectionAt"/>).</summary>
    public MemberPointDisplacement DeflectionAt(int memberId, double x) => DeflectionsAlong(memberId, [x])[0];

    /// <summary>Deslocamentos em vários pontos da barra de uma vez (ver <see cref="AnalysisResult.DeflectionsAlong"/>).</summary>
    public IReadOnlyList<MemberPointDisplacement> DeflectionsAlong(int memberId, IReadOnlyList<double> xs)
    {
        var m = _parts[0].Result.Model.GetMember(memberId);
        double xy = 0, xz = 0, strain = 0;
        foreach (var (result, factor, _) in Since(memberId))
        {
            var k = result.FreeCurvature(memberId);
            xy += factor * k.XY;
            xz += factor * k.XZ;
            strain += factor * result.FreeStrainVariation(memberId);
        }

        return MemberDeflection.Along(m, xs, Displacement(m.Start.Id), Displacement(m.End.Id), t => InternalForcesAt(memberId, t),
            freeCurvatureXY: xy, freeCurvatureXZ: xz, breaks: LoadBreakpoints(memberId), freeStrainVariation: strain,
            polynomialForces: _parts.All(p => p.Result.SecondOrder?.ContainsKey(memberId) != true));
    }

    public NodeDisplacement Displacement(int nodeId)
    {
        var v = new double[6];
        foreach (var (result, factor, _) in _parts)
        {
            var d = result.Displacement(nodeId);
            Add(v, factor, d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz);
        }

        return new NodeDisplacement(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public SupportReaction Reaction(int nodeId)
    {
        var v = new double[6];
        foreach (var (result, factor, _) in _parts)
        {
            var d = result.Reaction(nodeId);
            Add(v, factor, d.Fx, d.Fy, d.Fz, d.Mx, d.My, d.Mz);
        }

        return new SupportReaction(nodeId, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    /// <summary>Esforços internos da barra na seção x (convenção de <see cref="InternalForces"/>).</summary>
    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var v = new double[6];
        foreach (var (result, factor, _) in Since(memberId))
        {
            var d = result.InternalForcesAt(memberId, x);
            Add(v, factor, d.N, d.Vy, d.Vz, d.T, d.My, d.Mz);
        }

        return new InternalForces(x, v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    /// <inheritdoc/>
    /// <inheritdoc/>
    public double? MemberLength(int memberId) => _parts.Count == 0 ? null : _parts[0].Result.MemberLength(memberId);

    public IEnumerable<double> LoadBreakpoints(int memberId) => _parts.SelectMany(p => p.Result.LoadBreakpoints(memberId));

    /// <summary>Esforços no centro de um elemento de casca (eixos locais dele).</summary>
    public ShellForces Shell(int shellId)
    {
        var v = new double[8];
        foreach (var (result, factor, _) in _parts)
        {
            var d = result.Shell(shellId);
            var values = new[] { d.Nx, d.Ny, d.Nxy, d.Mx, d.My, d.Mxy, d.Qx, d.Qy };
            for (var i = 0; i < 8; i++)
            {
                v[i] += factor * values[i];
            }
        }

        return new ShellForces(shellId, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
    }

    /// <summary>Tensões no centro de um elemento de casca.</summary>
    public ShellStresses ShellStress(ShellElement shell) => ShellStresses.From(Shell(shell.Id), shell.Thickness);

    /// <summary>Esforço resultante num corte (ver <see cref="AnalysisResult.SectionCut"/>).</summary>
    public Resultant SectionCut(
        IEnumerable<Node> cutNodes, IEnumerable<ShellElement> shells, IEnumerable<Member>? members = null, Vector3? about = null)
    {
        var nodes = cutNodes.ToList();
        var shellList = shells.ToList();
        var memberList = members?.ToList();
        var origin = about ?? new Vector3(nodes.Average(n => n.X), nodes.Average(n => n.Y), nodes.Average(n => n.Z));
        var v = new double[6];
        foreach (var (result, factor, _) in _parts)
        {
            var r = result.SectionCut(nodes, shellList, memberList, origin);
            Add(v, factor, r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz);
        }

        return new Resultant(v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    /// <summary>Forças que os nós exercem sobre a barra (eixos globais, 6 por nó).</summary>
    internal double[] NodeForces(int memberId)
    {
        var v = new double[12];
        foreach (var (result, factor, _) in Since(memberId))
        {
            var f = result.NodeForces[memberId];
            for (var i = 0; i < 12; i++)
            {
                v[i] += factor * f[i];
            }
        }

        return v;
    }

    /// <summary>O mesmo estado com outro nome e outras observações.</summary>
    internal CombinedResult With(string name, IReadOnlyList<Diagnostic> diagnostics) => new(name, _parts, _inactive, diagnostics, _groups);

    /// <summary>Incrementos (com os fatores) e o grupo de cada um, para montar combinações destes estados.</summary>
    internal IEnumerable<(AnalysisResult Result, double Factor, IReadOnlySet<int> Inactive, int Group)> Parts =>
        _parts.Select((p, i) => (p.Result, p.Factor, p.Inactive, _groups?[i] ?? 0));

    /// <summary>Incrementos em que a barra esteve ativa sem interrupção até o estado atual (em cada grupo).</summary>
    private IEnumerable<(AnalysisResult Result, double Factor, IReadOnlySet<int> Inactive)> Since(int memberId)
    {
        if (_inactive.Contains(memberId))
        {
            return Array.Empty<(AnalysisResult, double, IReadOnlySet<int>)>();
        }

        var keep = new bool[_parts.Count];
        var active = true;
        for (var i = _parts.Count - 1; i >= 0; i--)
        {
            if (i < _parts.Count - 1 && _groups is not null && _groups[i] != _groups[i + 1])
            {
                active = true;
            }

            active &= !_parts[i].Inactive.Contains(memberId);
            keep[i] = active;
        }

        return _parts.Where((_, i) => keep[i]);
    }

    private static void Add(double[] v, double factor, params double[] values)
    {
        for (var i = 0; i < 6; i++)
        {
            v[i] += factor * values[i];
        }
    }
}
