using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Tipos do Revit fora do catálogo viram perfis do usuário no arquivo (ADR 0180).
public class RevitProfilesTests
{
    private const double Inch = 0.0254;
    private static readonly RevitMaterial Steel = new("ASTM A572 Grau 50", RevitMaterialKind.Steel);

    private static RevitPackage Package(params RevitSection[] sections) => new()
    {
        Materials = [Steel],
        Sections = sections,
        Bars = [.. sections.Select((s, i) => new RevitBar(i + 1, RevitBarKind.Beam, new(0, 2 * i, 0), new(5, 2 * i, 0), new(0, 0, 1), s.Name, Steel.Name))],
        Supports = [new(new(0, 0, 0), [true, true, true, true, true, true])],
    };

    private static Section SectionOf(RevitSection s) => RevitProfiles.Import(Package(s)).Model.GetMember(1).Section;

    /// <summary>Área de perfil dobrado com ri = t: a chapa reta mais os cantos pela linha média, de raio 1,5t.</summary>
    private static double Folded(double t, int corners, params double[] walls) =>
        t * (walls.Sum() - corners * 2 * 2 * t + corners * Math.PI / 2 * 1.5 * t) / 1e6;

    // Tipos do template do Dubairro sem perfil na NBR 6355 nem nas séries cadastradas.
    [Theory]
    [InlineData("U190x50x2.65", 2.65, 2, 1, new[] { 190.0, 50, 50 })]
    [InlineData("Z250x85x25x4.75", 4.75, 4, 1, new[] { 250.0, 85, 85, 25, 25 })]
    [InlineData("▢ C150x70x30x3.00 mm", 3.0, 4, 2, new[] { 150.0, 70, 70, 30, 30 })]
    [InlineData("▢ C150x70x35x4.75 mm", 4.75, 4, 2, new[] { 150.0, 70, 70, 35, 35 })]
    [InlineData("▢127x50x3.00", 3.0, 2, 2, new[] { 127.0, 50, 50 })]
    public void Cold_formed_type_of_the_template_gets_its_section(string name, double t, int corners, int pieces, double[] walls)
    {
        var section = SectionOf(new RevitSection(name));

        Assert.Equal(1, section.Area / (pieces * Folded(t, corners, walls)), 3);
        Assert.NotNull(section.Profile);
        Assert.Equal(pieces == 2 ? "DoubleBox" : null, section.Profile.Arrangement);
    }

    // AISC Steel Construction Manual, 15ª ed., tabelas 1-1, 1-5 e 1-12 (polegadas): A, Ix e Iy publicados.
    [Theory]
    [InlineData("W14x109", 14.3, 14.6, 0.860, 0.525, 32.0, 1240, 447)]
    [InlineData("C8x11.5", 8.00, 2.26, 0.390, 0.220, 3.37, 32.5, 1.31)]
    [InlineData("HSS6x6x5/8", 6, 6, 0, 0, 11.7, 55.2, 55.2)]
    public void American_type_gets_the_table_properties(string name, double d, double bf, double tf, double tw, double area, double ix, double iy)
    {
        // A inércia do Revit vem errada de propósito, como no modelo de exemplo do Revit 2026.
        var section = SectionOf(new RevitSection(name, Width: bf * Inch, Height: d * Inch, Area: area * Inch * Inch, StrongInertia: 1e-9, WeakInertia: 1e-9, Torsion: 1e-9)
        { FlangeThickness = tf * Inch, WebThickness = tw * Inch });

        Assert.Equal(UserProfiles.CatalogName, section.Profile!.Catalog);
        Assert.InRange(section.Area / (area * Math.Pow(Inch, 2)), 0.97, 1.03);
        Assert.InRange(section.InertiaY / (ix * Math.Pow(Inch, 4)), 0.97, 1.03);
        Assert.InRange(section.InertiaZ / (iy * Math.Pow(Inch, 4)), 0.93, 1.07);
    }

    [Fact]
    public void Type_whose_area_does_not_match_its_dimensions_is_not_created()
    {
        var (created, _) = RevitProfiles.Missing(Package(new RevitSection("W14x109", Width: 0.37, Height: 0.36, Area: 0.03) { FlangeThickness = 0.02, WebThickness = 0.013 }), []);
        Assert.Empty(created);
    }

    [Fact]
    public void Created_profile_goes_in_the_file_and_nothing_changes_in_revit()
    {
        var sent = Package(new("U190x50x2.65", "Perfil Tipo U - Simples") { Parameters = new Dictionary<string, double> { ["D"] = 0.190, ["B"] = 0.050, ["t"] = 0.00304 } },
            new("▢ C150x70x30x3.00 mm"), new("└ ┘ 2  x 3/16\""));
        var (model, warnings) = RevitProfiles.Import(sent);
        var file = ModelFile.FromJson(ModelFile.ToJson(model));

        Assert.Equal(["U190x50x2.65", "C150x70x30x3.00"], file.ProfileDefinitions.Select(p => p.Designation));
        Assert.Contains(warnings, w => w.Contains("U190x50x2.65") && w.Contains("3.04"));
        Assert.Equal("DoubleTee", file.GetMember(3).Section.Profile!.Arrangement);
        Assert.Equal(3, RevitPlan.Compare(sent, RevitExchange.Export(file).Package, _ => true).Unchanged);

        var again = RevitEdits.Update(ModelBridge.FromModel(file), sent);
        Assert.Equal((0, 0, 3), (again.Added, again.Changed, again.Unchanged));
    }

    [Fact]
    public void Update_brings_the_new_type_with_its_profile()
    {
        var d = ModelBridge.FromModel(RevitProfiles.Import(Package(new RevitSection("U 200 x 50 x 3,00"))).Model);
        var u = RevitEdits.Update(d, Package(new RevitSection("U190x50x2.65")));

        Assert.Equal(1, u.Changed);
        Assert.Equal("U190x50x2.65", Assert.Single(u.Document.ProfileDefinitions).Designation);
        Assert.Equal("U190x50x2.65", u.Document.Members[1].Section.Profile!.Designation);
    }
}
