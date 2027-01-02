using Reacao.Core.IO;
using Reacao.Core.Model;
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
        var numbered = SafetyFixes.All.Where(f => f.Level > 0).ToList();
        Assert.Equal(Enumerable.Range(1, numbered.Count), numbered.Select(f => f.Level));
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

// Arquivo sem nível gravado: não dá para saber se foi gravado antes das correções do mesmo formato; o aviso é mais brando.
public sealed class SafetyFixesUncertainTests
{
    [Fact]
    public void File_without_level_gets_the_same_format_fixes_as_uncertain()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao");
        var session = new DocumentSession();
        session.Open(path);
        Assert.Empty(session.SafetyRedo);
        Assert.NotEmpty(session.SafetyMaybe);
        // O exemplo é gravado no formato atual sem nível: as correções que se aplicam a ele ficam em dúvida, as de antes do
        // nível (formato 49), a da deformação por cortante (formato 54, vale para todo perfil de catálogo) e a da flambagem
        // do modelo inteiro (formato 61, vale para todo modelo com barras).
        Assert.All(session.SafetyMaybe, f => Assert.Contains(f.Format, new[] { 49, 54, 61 }));
    }
}

// Formato 50 (ADR 0274): o arquivo grava o nível das correções. Abrir e salvar não o sobe; "Já refiz" sobe.
public sealed class SafetyFixLevelTests
{
    private static readonly string Old = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-mezanino.reacao");

    [Fact]
    public void Numbered_list_is_closed_and_the_core_knows_every_file()
    {
        // Falhou aqui? Correção nova não entra na lista numerada: crie um arquivo em src/Reacao.Editor/Session/Correcoes.
        Assert.Equal(SafetyFixLevel.Numbered, SafetyFixes.All.Count(f => f.Level > 0));
        // Falhou aqui? A propriedade do arquivo tem de ter o nome do arquivo.
        Assert.Equal(SafetyFixLevel.Current.Later, SafetyFixLevel.Join(SafetyFixes.All.Where(f => f.Level == 0).Select(f => f.Name)));
        Assert.All(SafetyFixes.All.Where(f => f.Level == 0), f => Assert.Matches($"^{f.Pr}[a-z]?$", f.Name));
    }

    [Fact]
    public void Fix_with_its_own_file_is_pending_until_the_project_has_its_name()
    {
        // Duas correções de PRs que entraram fora de ordem: cada projeto deve só a que não tem, sem depender da outra.
        var (a, b) = (new SafetyFixes.Fix(1810, 68, _ => [], "") { Name = "1810" }, new SafetyFixes.Fix(1807, 68, _ => [], "") { Name = "1807" });
        var saved = new SafetyFixLevel(SafetyFixLevel.Numbered, "1810");
        Assert.True(a.In(saved));
        Assert.False(b.In(saved));
        Assert.False(a.In(new SafetyFixLevel(SafetyFixLevel.Numbered))); // gravado só com o nível
    }

    [Fact]
    public void Saving_an_old_file_keeps_the_warning_and_marking_done_clears_it()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nivel-{Guid.NewGuid():N}.reacao");
        File.Copy(Old, path);
        try
        {
            var session = new DocumentSession();
            session.Open(path);
            var before = session.SafetyRedo.Count + session.SafetyMaybe.Count;
            Assert.True(before > 0);

            session.Save();
            session.Open(path);
            Assert.True(session.SafetyRedo.Count + session.SafetyMaybe.Count >= before); // salvar não esconde o aviso

            session.MarkSafetyFixesDone();
            Assert.Empty(session.SafetyRedo);
            session.Save();
            session.Open(path);
            Assert.Empty(session.SafetyRedo);
            Assert.Empty(session.SafetyMaybe);
        }
        finally
        {
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(path) + "*"))
                File.Delete(f);
        }
    }

    [Fact]
    public void Saved_level_lists_exactly_the_fixes_above_it()
    {
        var model = ModelFile.Load(Old);
        model.SavedFixLevel = SafetyFixLevel.Current with { Level = SafetyFixLevel.Numbered - 2 };
        var missing = SafetyFixes.Missing(ModelFile.FormatVersion, model);
        Assert.All(missing, f => Assert.True(f.Level > SafetyFixLevel.Numbered - 2));
        Assert.Empty(SafetyFixes.Uncertain(ModelFile.FormatVersion, model));
    }
}

// Laje malhada com triângulos antes do #1814 (cortante estabilizado do triângulo): abertura ou contorno de mais de quatro lados
// fora das duas direções avisa; o retângulo e o L ortogonal, malhados com quadriláteros, não.
public sealed class TriangleSlabFixTests
{
    private static StructuralModel Slab(IReadOnlyList<Vector3> outline, IReadOnlyList<IReadOnlyList<Vector3>>? openings = null)
    {
        var m = new StructuralModel { SavedFixLevel = null }; // gravado no formato 67, sem nível
        m.SetPlate(new Plate(1, outline, 0.12, new Material("C30", 30e6, 25, 30e6 / 2.4), 0.5) { Openings = openings });
        return m;
    }

    private static bool Warns(StructuralModel m) => SafetyFixes.Missing(67, m).Any(f => f.Pr == 1814);

    [Fact]
    public void Only_slabs_that_mesh_with_triangles_are_warned()
    {
        Assert.False(Warns(Slab([new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(0, 4, 0)])));
        Assert.False(Warns(Slab([new(0, 0, 0), new(6, 0, 0), new(6, 2, 0), new(3, 2, 0), new(3, 4, 0), new(0, 4, 0)])));
        Assert.True(Warns(Slab([new(0, 0, 0), new(6, 0, 0), new(6, 2, 0), new(4, 4, 0), new(0, 4, 0)])));
        Assert.True(Warns(Slab([new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(0, 4, 0)], [[new(2, 1, 0), new(3, 1, 0), new(3, 2, 0), new(2, 2, 0)]])));
    }

    // #1870: flexão composta do formado a frio com o C_b de outra combinação; o aviso vai às barras de perfil formado a frio.
    [Theory]
    [InlineData("Ue 200 x 75 x 20 x 2,00", true)]
    [InlineData("W 200 x 15,0", false)]
    public void Correcao_1870_marca_so_formado_a_frio(string profile, bool expected)
    {
        var model = new StructuralModel();
        var section = Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll(profile).First(p => p.Designation == profile);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), Reacao.Catalogs.CoreAdapters.ToCoreSection(section),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.SteelGrades.MR250)));
        Assert.Equal(expected, SafetyFixes.All.Single(f => f.Name == "1870").Applies(model));
    }
}
