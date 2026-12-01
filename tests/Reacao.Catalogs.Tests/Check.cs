namespace Reacao.Catalogs.Tests;

internal static class Check
{
    /// <summary>Compara com tolerância relativa (e um piso absoluto para valores próximos de zero).</summary>
    public static void Near(double expected, double actual, double relative = 1e-9, double absolute = 1e-12)
    {
        var tol = Math.Max(absolute, Math.Abs(expected) * relative);
        Assert.True(Math.Abs(expected - actual) <= tol, $"Esperado {expected}, obtido {actual} (tolerância {tol}).");
    }
}
