using System.Reflection;

namespace Reacao.App;

/// <summary>Modelos de exemplo embutidos no programa (pasta <c>Examples</c>).</summary>
public static class Examples
{
    /// <summary>Texto JSON do exemplo pelo nome do arquivo, por exemplo <c>galpao-20x18.reacao</c>.</summary>
    public static string Read(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
        using var reader = new StreamReader(asm.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}
