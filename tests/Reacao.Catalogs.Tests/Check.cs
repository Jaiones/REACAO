namespace Reacao.Catalogs.Tests;

internal static class Check
{
    /// <summary>Compara com tolerância relativa (o piso absoluto é só para esperado zero: Cw e J em m⁶ e m⁴ são da ordem de 1e-9).</summary>
    public static void Near(double expected, double actual, double relative = 1e-9, double absolute = 0)
    {
        var tol = Math.Max(absolute, Math.Abs(expected) * relative);
        Assert.True(Math.Abs(expected - actual) <= tol, $"Esperado {expected}, obtido {actual} (tolerância {tol}).");
    }
}
