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
}

/// <summary>Uma casca do modelo de análise com o valor do mapa.</summary>
public sealed record MapFace(int ShellId, Vec3[] Corners, double Value);

/// <summary>Mapa de cores das cascas de um estado: as faces e a faixa de valores da escala.</summary>
public sealed record ShellMap(ShellMapQuantity Quantity, IReadOnlyList<MapFace> Faces, double Min, double Max)
{
    /// <summary>Posição do valor na escala (0 a 1); com a faixa nula, o meio.</summary>
    public double Fraction(double value) => Max > Min ? Math.Clamp((value - Min) / (Max - Min), 0, 1) : 0.5;
}

/// <summary>
/// Mapas de cores das cascas do modelo de análise (as lajes já divididas na malha): o deslocamento |u| é a média dos
/// nós da casca; os esforços (por unidade de comprimento, nos eixos locais da casca) são os do centro do elemento.
/// </summary>
public static class ShellMaps
{
    /// <summary>Mapa do estado; nulo sem cascas, na envoltória ou sem a grandeza escolhida.</summary>
    public static ShellMap? Build(StructuralModel? model, ResultState state, ShellMapQuantity quantity)
    {
        if (quantity == ShellMapQuantity.None || model is null || model.Shells.Count == 0 || state.State is not { } s)
            return null;
        var faces = new List<MapFace>(model.Shells.Count);
        foreach (var sh in model.Shells)
        {
            double value;
            try
            {
                value = quantity == ShellMapQuantity.Displacement
                    ? sh.Nodes.Average(n => { var u = s.Displacement(n.Id); return Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz); })
                    : Value(s.Shell(sh.Id), quantity);
            }
            catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
            {
                continue; // casca sem resultado neste motor
            }

            faces.Add(new MapFace(sh.Id, sh.Nodes.Select(n => new Vec3(n.X, n.Y, n.Z)).ToArray(), value));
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

    /// <summary>Unidade do núcleo da grandeza.</summary>
    public static string Unit(ShellMapQuantity q) => q switch
    {
        ShellMapQuantity.Displacement => "m",
        ShellMapQuantity.Mx or ShellMapQuantity.My or ShellMapQuantity.Mxy => "kN·m/m",
        _ => "kN/m",
    };
}
