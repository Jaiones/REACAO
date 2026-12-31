using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>Grandeza do mapa de cores das cascas (7.1c).</summary>
public enum ShellMapQuantity
{
    None,
    Displacement,
    Nx,
    Ny,
    Nxy,
    Mx,
    My,
    Mxy,
    Qx,
    Qy,

    /// <summary>Tensão normal elástica σx na face +z local da casca: Nx/t − 6·Mx/t² (Mx positivo traciona a face −z).</summary>
    SxTop,

    /// <summary>σx na face −z local: Nx/t + 6·Mx/t².</summary>
    SxBottom,

    /// <summary>σy na face +z local: Ny/t − 6·My/t².</summary>
    SyTop,

    /// <summary>σy na face −z local: Ny/t + 6·My/t².</summary>
    SyBottom,

    /// <summary>Maior salto de tensão entre a casca e as vizinhas, em % da maior tensão do modelo: diz onde refinar a malha.</summary>
    StressJump,

    /// <summary>Tensão de von Mises dos sólidos (no centro do elemento).</summary>
    VonMises,

    /// <summary>Coeficiente de pressão do túnel virtual sobre os panos (OpenFOAM, sem unidade); fora da lista de resultados.</summary>
    Cp,
}

/// <summary>Uma casca (ou face externa de sólido) do modelo de análise com o valor do mapa.</summary>
public sealed record MapFace(int ShellId, Vec3[] Corners, double Value);

/// <summary>Mapa de cores das cascas de um estado: as faces e a faixa de valores da escala.</summary>
public sealed record ShellMap(ShellMapQuantity Quantity, IReadOnlyList<MapFace> Faces, double Min, double Max)
{
    /// <summary>Posição do valor na escala (0 a 1); com a faixa nula, o meio.</summary>
    public double Fraction(double value) => Max > Min ? Math.Clamp((value - Min) / (Max - Min), 0, 1) : 0.5;

    /// <summary>Cor do valor: escala divergente (azul compressão, vermelho tração) nas tensões das faces, senão a contínua.</summary>
    public uint Color(double value) => ShellMaps.Signed(Quantity)
        ? Scene.ColorScale.Diverging(2 * Fraction(value) - 1)
        : Scene.ColorScale.Of(Fraction(value));
}

/// <summary>
/// Mapas de cores das cascas e sólidos do modelo de análise (as lajes já divididas na malha): o deslocamento |u| é a
/// média dos nós da face; os esforços das cascas (por unidade de comprimento, nos eixos locais) e a tensão de von Mises
/// dos sólidos são os do centro do elemento. Dos sólidos entram só as faces externas (as que nenhum outro sólido divide).
/// </summary>
public static class ShellMaps
{
    /// <summary>Mapa do estado; nulo sem cascas, na envoltória ou sem a grandeza escolhida.</summary>
    public static ShellMap? Build(StructuralModel? model, ResultState state, ShellMapQuantity quantity)
    {
        if (quantity == ShellMapQuantity.None || model is null || model.Shells.Count + model.Solids.Count == 0 || state.State is not { } s)
            return null;
        var faces = new List<MapFace>(model.Shells.Count);
        var jumps = quantity == ShellMapQuantity.StressJump ? StressJumps(model, s) : null;
        // Capa sem flexão: entre as vigotas vale o deslocamento delas, e não o do nó solto da malha.
        var loose = quantity == ShellMapQuantity.Displacement ? LooseToppingNodes.Fill(model, Own) : [];
        double U(Node n) => loose.TryGetValue(n.Id, out var u) ? u : Own(n);
        double Own(Node n)
        {
            var u = s.Displacement(n.Id);
            return Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz);
        }

        foreach (var sh in quantity == ShellMapQuantity.VonMises ? [] : model.Shells)
        {
            double value;
            try
            {
                value = jumps is not null ? jumps[sh.Id] : quantity == ShellMapQuantity.Displacement ? sh.Nodes.Average(U)
                    : Signed(quantity) ? FaceStress(s.Shell(sh.Id), sh.Thickness, quantity)
                    : Value(s.Shell(sh.Id), quantity);
            }
            catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
            {
                continue; // casca sem resultado neste motor
            }

            faces.Add(new MapFace(sh.Id, sh.Nodes.Select(n => new Vec3(n.X, n.Y, n.Z)).ToArray(), value));
        }

        // Sólidos: só com |u| ou von Mises; a tensão só existe nos resultados de um cálculo direto (caso, ou combinação
        // resolvida como caso único), não na combinação por superposição.
        if (quantity is ShellMapQuantity.Displacement or ShellMapQuantity.VonMises && model.Solids.Count > 0)
        {
            var shared = model.Solids.SelectMany(e => e.Faces.Select(f => Key(e, f))).GroupBy(k => k).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToHashSet();
            foreach (var e in model.Solids)
            {
                double? stress = quantity == ShellMapQuantity.VonMises
                    ? (s as Reacao.Solver.AnalysisResult)?.Solid(e.Id).VonMises
                    : 0;
                if (stress is null)
                    continue;
                foreach (var f in e.Faces.Where(f => !shared.Contains(Key(e, f))))
                {
                    var nodes = f.Select(i => e.Nodes[i]).ToList();
                    faces.Add(new MapFace(e.Id, nodes.Select(n => new Vec3(n.X, n.Y, n.Z)).ToArray(),
                        quantity == ShellMapQuantity.Displacement ? nodes.Average(U) : stress.Value));
                }
            }
        }

        if (faces.Count == 0)
            return null;
        if (!Signed(quantity))
            return new ShellMap(quantity, faces, faces.Min(f => f.Value), faces.Max(f => f.Value));
        var m = faces.Max(f => Math.Abs(f.Value)); // escala simétrica em torno de zero
        return new ShellMap(quantity, faces, -m, m);
    }

    public static double Value(Reacao.Solver.ShellForces f, ShellMapQuantity q) => q switch
    {
        ShellMapQuantity.Nx => f.Nx,
        ShellMapQuantity.Ny => f.Ny,
        ShellMapQuantity.Nxy => f.Nxy,
        ShellMapQuantity.Mx => f.Mx,
        ShellMapQuantity.My => f.My,
        ShellMapQuantity.Mxy => f.Mxy,
        ShellMapQuantity.Qx => f.Qx,
        ShellMapQuantity.Qy => f.Qy,
        _ => 0,
    };

    /// <summary>A grandeza é uma tensão com sinal nas faces (tração positiva), desenhada na escala simétrica.</summary>
    public static bool Signed(ShellMapQuantity q) => q is ShellMapQuantity.SxTop or ShellMapQuantity.SxBottom
        or ShellMapQuantity.SyTop or ShellMapQuantity.SyBottom;

    /// <summary>
    /// Tensão normal elástica numa face da casca de espessura <paramref name="t"/> (kN/m²): n/t ± 6·m/t², com o momento
    /// positivo tracionando a face −z (Timoshenko &amp; Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959, §1).
    /// </summary>
    public static double FaceStress(Reacao.Solver.ShellForces f, double t, ShellMapQuantity q) => q switch
    {
        ShellMapQuantity.SxTop => f.Nx / t - 6 * f.Mx / (t * t),
        ShellMapQuantity.SxBottom => f.Nx / t + 6 * f.Mx / (t * t),
        ShellMapQuantity.SyTop => f.Ny / t - 6 * f.My / (t * t),
        ShellMapQuantity.SyBottom => f.Ny / t + 6 * f.My / (t * t),
        _ => 0,
    };

    /// <summary>
    /// Salto de tensão de cada casca: a maior diferença entre o centro dela e o de cada vizinha de aresta, nas duas faces,
    /// em % da maior tensão do modelo. A tensão exata é contínua, e o salto mostra o erro da malha (Cook, Malkus e
    /// Plesha, 3ª ed., cap. 18; Logan, 4ª ed., cap. 7). Vizinha de outra espessura ou dobrada em mais de 35° não conta: ali
    /// o salto é da estrutura.
    /// </summary>
    private static Dictionary<int, double> StressJumps(StructuralModel model, Reacao.Solver.IResultState s)
    {
        var faces = new Dictionary<int, (double[] Top, double[] Bottom)>();
        var jumps = new Dictionary<int, double>();
        var byEdge = new Dictionary<(int, int), List<ShellElement>>();
        var folded = Math.Cos(35 * Math.PI / 180);
        double largest = 0;
        foreach (var sh in model.Shells)
        {
            Reacao.Solver.ShellForces f;
            try
            {
                f = s.Shell(sh.Id);
            }
            catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
            {
                continue; // casca sem resultado neste motor
            }

            // Tensor nos eixos globais: vizinhas podem ter eixos locais girados. A face é a do lado +z de cada uma.
            var (x, y, _, _) = sh.LocalAxes();
            double[] Tensor(double sx, double sy, double sxy)
            {
                double[] a = [x.X, x.Y, x.Z], b = [y.X, y.Y, y.Z];
                var t = new double[9];
                for (var i = 0; i < 3; i++)
                    for (var j = 0; j < 3; j++)
                        t[3 * i + j] = sx * a[i] * a[j] + sy * b[i] * b[j] + sxy * (a[i] * b[j] + b[i] * a[j]);
                return t;
            }

            double h = sh.Thickness, w = 6 / (h * h);
            var top = Tensor(f.Nx / h - w * f.Mx, f.Ny / h - w * f.My, f.Nxy / h - w * f.Mxy);
            var bottom = Tensor(f.Nx / h + w * f.Mx, f.Ny / h + w * f.My, f.Nxy / h + w * f.Mxy);
            faces[sh.Id] = (top, bottom);
            jumps[sh.Id] = 0;
            largest = Math.Max(largest, Math.Max(Norm(top), Norm(bottom)));
            for (var i = 0; i < sh.Nodes.Count; i++)
            {
                int a = sh.Nodes[i].Id, b = sh.Nodes[(i + 1) % sh.Nodes.Count].Id;
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (!byEdge.TryGetValue(key, out var sharing))
                    byEdge[key] = sharing = [];
                foreach (var other in sharing)
                {
                    var cos = Vector3.Dot(sh.LocalAxes().Z, other.LocalAxes().Z);
                    if (Math.Abs(cos) < folded || Math.Abs(other.Thickness - h) > 1e-9 * h)
                        continue;
                    var (p, q) = cos > 0 ? faces[other.Id] : (faces[other.Id].Bottom, faces[other.Id].Top);
                    var jump = Math.Max(Norm(top.Zip(p, (m, n) => m - n)), Norm(bottom.Zip(q, (m, n) => m - n)));
                    jumps[sh.Id] = Math.Max(jumps[sh.Id], jump);
                    jumps[other.Id] = Math.Max(jumps[other.Id], jump);
                }

                sharing.Add(sh);
            }
        }

        return jumps.ToDictionary(j => j.Key, j => largest > 0 ? 100 * j.Value / largest : 0);

        static double Norm(IEnumerable<double> t) => Math.Sqrt(t.Sum(v => v * v));
    }

    private static string Key(SolidElement e, int[] face) => string.Join(",", face.Select(i => e.Nodes[i].Id).Order());

    /// <summary>Unidade do núcleo da grandeza.</summary>
    public static string Unit(ShellMapQuantity q) => q switch
    {
        ShellMapQuantity.Displacement => "m",
        ShellMapQuantity.Mx or ShellMapQuantity.My or ShellMapQuantity.Mxy => "kN·m/m",
        ShellMapQuantity.VonMises or ShellMapQuantity.SxTop or ShellMapQuantity.SxBottom or ShellMapQuantity.SyTop
            or ShellMapQuantity.SyBottom => "kPa",
        ShellMapQuantity.Cp => "",
        ShellMapQuantity.StressJump => "%",
        _ => "kN/m",
    };
}
