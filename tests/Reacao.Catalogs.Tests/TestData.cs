using System.Reflection;
using System.Text.Json;

namespace Reacao.Catalogs.Tests;

/// <summary>Valores de catálogo usados só para conferência (massas, áreas e a tabela da Gerdau).</summary>
internal static class TestData
{
    public static Dictionary<string, double> Numbers(string file)
    {
        using var stream = Open(file);
        return JsonSerializer.Deserialize<Dictionary<string, double>>(stream)!;
    }

    public static Dictionary<string, Dictionary<string, double>> Table(string file)
    {
        using var stream = Open(file);
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(stream)!;
    }

    private static Stream Open(string file) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream($"Reacao.Catalogs.Tests.Data.{file}")
        ?? throw new InvalidOperationException($"Dado de teste não encontrado: {file}.");
}
