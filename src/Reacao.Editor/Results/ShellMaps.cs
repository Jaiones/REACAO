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
        double U(Node n)
        {
            var u = s.Displacement(n.Id);
            return Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz);
        }

        foreach (var sh in quantity == ShellMapQuantity.VonMises ? [] : model.Shells)
        {
            double value;
            try
            {
                value = quantity == ShellMapQuantity.Displacement ? sh.Nodes.Average(U) : Value(s.Shell(sh.Id), quantity);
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

        return faces.Count == 0 ? null : new ShellMap(quantity, faces, faces.Min(f => f.Value), faces.Max(f => f.Value));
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

    private static string Key(SolidElement e, int[] face) => string.Join(",", face.Select(i => e.Nodes[i].Id).Order());

    /// <summary>Unidade do núcleo da grandeza.</summary>
    public static string Unit(ShellMapQuantity q) => q switch
    {
        ShellMapQuantity.Displacement => "m",
        ShellMapQuantity.Mx or ShellMapQuantity.My or ShellMapQuantity.Mxy => "kN·m/m",
        ShellMapQuantity.VonMises => "kPa",
        ShellMapQuantity.Cp => "",
        _ => "kN/m",
    };
}
