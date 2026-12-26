using System.Runtime.CompilerServices;
using Reacao.Connections.Design;
using Reacao.Core.IO;
using Xunit;

namespace Reacao.Connections.Tests;

// As ligações gravadas nos exemplos que vêm com o programa montam: a do galpão com mezanino tinha chapa de 450 mm numa
// W 410 × 46,1 (381 mm entre as mesas) desde o redimensionamento do exemplo, e saía não verificada (Interface B, 26/12).
public sealed class ExampleConnectionsTests
{
    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public void Ligacoes_dos_exemplos_cabem(string name)
    {
        var model = ModelFile.FromJson(File.ReadAllText(Path.Combine(Here(), "..", "..", "src", "Reacao.App", "Examples", name)));
        Assert.All(model.Connections, c => Assert.Null(ConnectionChecks.Check(model, c, 10).Problem));
    }

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
