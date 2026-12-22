using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Barras giradas em torno do eixo (pilarete de oitão, longarina) formam grupo próprio na troca por grupo.</summary>
public sealed class GroupOptimizerRolledTests
{
    private static string Example(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    [Fact]
    public void Barra_girada_fica_fora_do_grupo_das_em_pe()
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example("galpao-20x18.reacao")));
        // Uma barra cuja seção de catálogo se repete em outras: girada, ela sai do grupo das demais.
        var column = doc.Members.Values.First(m => ProfileFamilies.Of(m.Section) is not null
            && doc.Members.Values.Count(o => o.Section.Name == m.Section.Name) > 1);
        doc = doc with { Members = doc.Members.SetItem(column.Id, column.With(rollAngle: Math.PI / 2)) };

        var groups = GroupOptimizer.ByRole(doc);

        var rolled = Assert.Single(groups, g => g.Name.EndsWith(" · girado", StringComparison.Ordinal));
        Assert.Equal([column.Id], rolled.Members);
        Assert.DoesNotContain(groups, g => g != rolled && g.Members.Contains(column.Id));
    }
}
