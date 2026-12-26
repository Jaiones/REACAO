using Reacao.Core.IO;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// Aviso ao abrir projeto gravado antes de correções contra a segurança (coordenador, 26/12). A lista segue o CHANGELOG.
public sealed class SafetyFixesTests
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-mezanino.reacao");

    [Fact]
    public void Older_file_lists_only_fixes_after_its_format_that_touch_what_it_has()
    {
        var model = ModelFile.Load(Example, out var migration);
        Assert.NotNull(migration);

        var missing = SafetyFixes.Missing(migration.FromVersion, model);

        Assert.Contains(missing, f => f.Pr == 1105); // tubos à flexão (aço), formato 47 > 38
        Assert.DoesNotContain(missing, f => f.Pr == 1178); // madeira colada: o galpão não tem madeira
        Assert.All(missing, f => Assert.True(f.Format > migration.FromVersion));
    }

    [Fact]
    public void File_in_the_current_format_gets_no_warning_and_the_list_is_in_merge_order()
    {
        var model = ModelFile.Load(Example);
        Assert.Empty(SafetyFixes.Missing(ModelFile.FormatVersion, model));
        Assert.All(SafetyFixes.All, f => Assert.InRange(f.Format, 1, ModelFile.FormatVersion));
        Assert.Equal(Enumerable.Range(1, SafetyFixes.All.Count), SafetyFixes.All.Select(f => f.Level));
        Assert.True(SafetyFixes.All.Zip(SafetyFixes.All.Skip(1)).All(p => p.First.Format <= p.Second.Format));
    }

    [Fact]
    public void Session_open_sets_the_list_and_a_new_project_clears_it()
    {
        var session = new DocumentSession();
        session.Open(Example);
        Assert.NotEmpty(session.SafetyRedo);
        session.OpenJson(File.ReadAllText(Example));
        Assert.Empty(session.SafetyRedo);
    }
}
