using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

/// <summary>Materiais e seções de referência. Unidades: kN e m.</summary>
internal static class TestModels
{
    public const double E = 200e6;   // kN/m² (aço, 200 GPa)
    public const double A = 1e-2;    // m²
    public const double I = 1e-4;    // m⁴
    public const double EI = E * I;
    public const double EA = E * A;

    public static readonly Material Steel = new("Aço de referência", E);
    public static readonly Section Section = new("Seção de referência", A, I);

    public static Member Frame(int id, Node i, Node j, bool releaseI = false, bool releaseJ = false) =>
        new(id, i, j, Section, Steel, MemberBehavior.Frame, releaseI, releaseJ);

    public static Member Truss(int id, Node i, Node j) =>
        new(id, i, j, Section, Steel, MemberBehavior.Truss);

    /// <summary>Compara com tolerância relativa (e um piso absoluto para valores próximos de zero).</summary>
    public static void Near(double expected, double actual, double relative = 1e-9, double absolute = 1e-9)
    {
        var tol = Math.Max(absolute, Math.Abs(expected) * relative);
        Xunit.Assert.True(Math.Abs(expected - actual) <= tol, $"Esperado {expected}, obtido {actual} (tolerância {tol}).");
    }
}
