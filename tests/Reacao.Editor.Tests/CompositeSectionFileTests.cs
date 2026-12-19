using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Formato 11 (ADR 0038, revisão de 08/12): as quatro partes da seção composta (perfil-base, disposição, ligação e
/// dados) gravadas no perfil da seção, para reabrir a escolha e desenhar o contorno montado.
/// </summary>
public sealed class CompositeSectionFileTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static CompositeSection Box() =>
        new(ProfileCatalogs.FindAll("U 152 x 12,2").First(), CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 20, BattenWidth = 100, BattenHeight = 150, BattenThickness = 8, BattenSpacing = 600 });

    private static ModelDocument WithBox(out int member)
    {
        var d = ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(Example())));
        member = d.Members.Keys.First();
        return PropertyEdits.SetMembers([member], new MemberChanges { Section = CompositeReferences.ToSection(Box()) }).Apply(d);
    }

    [Fact]
    public void Four_parts_go_to_the_file_and_come_back()
    {
        var d = WithBox(out var id);
        var json = ModelFile.ToJson(ModelBridge.ToModel(d));
        foreach (var key in new[] { "\"arrangement\": \"DoubleBox\"", "\"connection\": \"BattenPlates\"", "\"BattenSpacing\": 600", "\"Separation\": 20" })
            Assert.Contains(key, json);

        var back = ModelBridge.FromModel(ModelFile.FromJson(json));
        var section = back.Members[id].Section;
        var r = section.Profile!;
        Assert.Equal(("U 152 x 12,2", "DoubleBox", "BattenPlates"), (r.Designation, r.Arrangement, r.Connection));
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(back)));

        // Reaberta pelas quatro partes, a composta dá a mesma seção (nome e propriedades).
        var rebuilt = CompositeReferences.Build(r)!;
        Assert.Equal(section.Name, rebuilt.Name);
        Assert.Equal(section.Area, rebuilt.Properties.Area, 12);
        Assert.Equal(600, rebuilt.Data.BattenSpacing);

        // O 3D desenha o contorno montado (mais largo que um U sozinho).
        var outline = new CatalogOutlineSource().Find(section)!;
        var single = ProfileOutline.FromCatalog(ProfileCatalogs.FindAll("U 152 x 12,2").First())!;
        Assert.True(outline.Width > single.Width * 1.5);
    }

    [Fact]
    public void Format_10_files_open_with_simple_profiles_and_bad_parts_are_refused()
    {
        var d = WithBox(out _);
        var json = ModelFile.ToJson(ModelBridge.ToModel(d));

        // Migração: um arquivo do formato 10 (sem as partes) abre e é lido como perfil simples.
        var old = JsonNode.Parse(ModelFile.ToJson(ModelFile.FromJson(File.ReadAllText(Example()))))!.AsObject();
        old["format"] = 10;
        var model = ModelFile.FromJson(old.ToJsonString(), out var migration);
        Assert.Equal((10, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.All(model.Members, m => Assert.Null(m.Section.Profile?.Arrangement));

        // Disposição sem ligação, ou dado negativo: arquivo recusado com o nome da seção.
        var noConnection = json.Replace("\"connection\": \"BattenPlates\",", "", StringComparison.Ordinal);
        Assert.Contains("vão juntas", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(noConnection)).Message);
        var negative = json.Replace("\"Separation\": 20", "\"Separation\": -1", StringComparison.Ordinal);
        Assert.Contains("dados da disposição", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(negative)).Message);
    }

    [Fact]
    public void Choosing_the_composite_is_one_undo_step()
    {
        var d0 = ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(Example())));
        var h = new DocumentHistory(d0);
        var id = d0.Members.Keys.First();
        Assert.True(h.Execute(PropertyEdits.SetMembers([id], new MemberChanges { Section = CompositeReferences.ToSection(Box()) })));
        Assert.Equal("DoubleBox", h.Current.Members[id].Section.Profile!.Arrangement);
        h.Undo();
        Assert.Equal(d0.Members[id].Section, h.Current.Members[id].Section);
    }

    [Fact]
    public void Second_profile_goes_to_the_file_and_rebuilds_the_section()
    {
        // Formato 13 (ADR 0057): caixão de dois U diferentes; o segundo perfil volta pela designação.
        var u12 = ProfileCatalogs.FindAll("U 152 x 12,2").First();
        var u15 = ProfileCatalogs.FindAll("U 152 x 15,6").First();
        var data = new CompositeData { Separation = 20, BattenWidth = 100, BattenHeight = 150, BattenThickness = 8, BattenSpacing = 600 };
        var mixed = new CompositeSection(u12, CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates, data, u15);
        var d = ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(Example())));
        var id = d.Members.Keys.First();
        d = PropertyEdits.SetMembers([id], new MemberChanges { Section = CompositeReferences.ToSection(mixed) }).Apply(d);

        var json = ModelFile.ToJson(ModelBridge.ToModel(d));
        Assert.Contains("\"second\": \"U 152 x 15,6\"", json);
        var back = ModelBridge.FromModel(ModelFile.FromJson(json));
        var section = back.Members[id].Section;
        Assert.Equal("U 152 x 15,6", section.Profile!.Second);
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(back)));

        var rebuilt = CompositeReferences.Build(section.Profile)!;
        Assert.Equal(u15, rebuilt.Second);
        Assert.Equal(section.Area, rebuilt.Properties.Area, 12);
        Assert.True(section.Area > CompositeReferences.ToSection(Box()).Area); // a 2ª peça é mais pesada

        // Segundo perfil que sumiu dos catálogos: não reabre a composta (seria outra seção).
        Assert.Null(CompositeReferences.Build(section.Profile with { Second = "U inexistente" }));
        // Segundo perfil sem disposição composta: arquivo recusado.
        var simple = JsonNode.Parse(json)!.AsObject();
        var profile = simple["sections"]!.AsArray().Select(x => x!["profile"]).First(x => x?["second"] is not null)!.AsObject();
        profile.Remove("arrangement");
        profile.Remove("connection");
        Assert.Contains("segundo perfil", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(simple.ToJsonString())).Message);
    }
}
