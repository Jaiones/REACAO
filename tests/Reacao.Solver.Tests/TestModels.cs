using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

/// <summary>Materiais e seções de referência. Unidades: kN e m.</summary>
internal static class TestModels
{
    public const double E = 200e6;   // kN/m² (aço, 200 GPa)
    public const double G = 77e6;    // kN/m²
    public const double A = 1e-2;    // m²
    public const double I = 1e-4;    // m⁴ (inércia da flexão no plano, nos modelos planos)
    public const double EI = E * I;
    public const double EA = E * A;

    // Seção espacial: inércias diferentes de propósito, para uma troca entre Iy e Iz aparecer nos testes.
    public const double Iy = 2e-4;
    public const double Iz = 5e-5;
    public const double J = 3e-5;

    /// <summary>Aço sem G: basta para modelos planos sem deformação por cortante.</summary>
    public static readonly Material Steel = new("Aço de referência", E);

    public static readonly Material Steel3D = new("Aço de referência", E, 0, G);
    public static readonly Section PlaneSection = Section.Plane("Seção plana de referência", A, I);
    public static readonly Section SpaceSection = new("Seção espacial de referência", A, Iy, Iz, J);

    /// <summary>Barra de pórtico de modelo plano, com rótulas de flexão opcionais nas extremidades.</summary>
    public static Member Frame(int id, Node i, Node j, bool releaseI = false, bool releaseJ = false) =>
        new(id, i, j, PlaneSection, Steel)
        {
            ConnectionAtStart = releaseI ? EndConnection.Pinned : EndConnection.Rigid,
            ConnectionAtEnd = releaseJ ? EndConnection.Pinned : EndConnection.Rigid,
        };

    public static Member Truss(int id, Node i, Node j) =>
        new(id, i, j, PlaneSection, Steel, MemberBehavior.Truss);

    /// <summary>Barra de pórtico espacial com a seção e o aço de referência.</summary>
    public static Member Frame3(int id, Node i, Node j) => new(id, i, j, SpaceSection, Steel3D);

    /// <summary>Compara com tolerância relativa (e um piso absoluto para valores próximos de zero).</summary>
    public static void Near(double expected, double actual, double relative = 1e-9, double absolute = 1e-9)
    {
        var tol = Math.Max(absolute, Math.Abs(expected) * relative);
        Xunit.Assert.True(Math.Abs(expected - actual) <= tol, $"Esperado {expected}, obtido {actual} (tolerância {tol}).");
    }
}
