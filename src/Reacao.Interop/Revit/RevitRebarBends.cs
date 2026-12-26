namespace Reacao.Interop.Revit;

/// <summary>Pino de dobramento dos tipos de vergalhão que o add-in cria.</summary>
public static class RevitRebarBends
{
    /// <summary>Diâmetro do pino em múltiplos da bitola: NBR 6118:2023, 9.4.2.3, Tabela 9.1. A tabela não traz CA-60 a partir de 20 mm, que não se fabrica.</summary>
    /// <param name="diameter">Bitola em metros.</param>
    public static double PinOf(double diameter, string steel)
    {
        ArgumentNullException.ThrowIfNull(steel);
        var thin = diameter < 0.020 - 1e-6;
        return steel.Contains("25", StringComparison.Ordinal) ? thin ? 4 : 5 : steel.Contains("60", StringComparison.Ordinal) ? 6 : thin ? 5 : 8;
    }
}
