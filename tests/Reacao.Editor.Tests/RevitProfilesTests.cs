using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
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
        Bars = [.. sections.Select((s, i) => new RevitBar(i + 1, RevitBarKind.Beam, new(0, 2 * i, 0), new(5, 2 * i, 0), new(0, 0, 1), s.Name, Steel.Name) { Justification = RevitJustification.Center })],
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
        Assert.Contains(warnings, w => w.Contains("U190x50x2.65") && w.Contains("espessura"));
        Assert.Equal("DoubleTee", file.GetMember(3).Section.Profile!.Arrangement);
        Assert.Equal(3, RevitPlan.Compare(sent, RevitExchange.Export(file).Package, _ => true).Unchanged);

        var again = RevitEdits.Update(ModelBridge.FromModel(file), sent);
        Assert.Equal((0, 0, 3), (again.Added, again.Changed, again.Unchanged));
    }

    // Todos os tipos de barra do template do Dubairro (nomes e cotas dos parâmetros): área do que entra contra a das cotas.
    [Theory]
    [InlineData("200 MM", "CFT - Redondo - Coluna", 24.63, "tubo preenchido", "OD", 200, "t", 4)]
    [InlineData("400 x 800mm", "Concreto-Viga retangular", 1125, "250 x 450", "b", 250, "h", 450)]
    [InlineData("300 x 600mm", "Concreto-Viga retangular", 1800, null, "b", 300, "h", 600)]
    [InlineData("250 x 250 mm", "Concreto-Quadrado-Coluna", 625, null, "b", 250)]
    [InlineData("W200X35.9", "W Formas", 45.7, null)]
    [InlineData("UC305x305x97", "UC-Colunas universais-Coluna", 123, null)]
    [InlineData("3/8\"", "Barras redondas", 0.713, null)]
    [InlineData("H40x20x0.95", "Metalon Retangular", 1.08, null)]
    [InlineData("H80x40x2.00", "Metalon Retangular", 4.54, null)]
    [InlineData("└ ┘ 1 x 3/16\"", "Cantoneira - Dupla", 4.40, null, "b", 25, "d", 25, "t", 4.8)]
    [InlineData("└ ┘ 2  x 3/16\"", "Cantoneira - Dupla", 9.32, null, "b", 50.8, "d", 50.8, "t", 4.8)]
    [InlineData("L 2 x 1/8\"", "Cantoneira - Simples", 3.19, null, "b", 50.8, "d", 50.8, "t", 3.2)]
    [InlineData("C150x60x20x3.00", "Perfil Tipo C - Simples", 8.71, null, "D", 150, "B", 60, "d", 20, "t", 3)]
    [InlineData("U150x50x2.65", "Perfil Tipo U - Simples", 6.39, null, "D", 150, "B", 50, "t", 2.7)]
    [InlineData("▢127x50x3.00", "Perfil Tipo U- Duplo Caixão", 13.03, null, "D", 127, "B", 50, "t", 3.04)]
    [InlineData("▢150x50x4.75", "Perfil Tipo U- Duplo Caixão", 22.27, "B 40", "D", 150, "B", 40, "t", 4.8)]
    [InlineData("▢ C150x70x35x4.75 mm", "Perfil Tipo C - Duplo Caixão", 31.23, "espessura 3", "D", 350, "B", 70, "d", 35, "t", 3)]
    public void Type_of_the_template_gets_the_right_area_and_a_warning_when_drawn_differently(string name, string family, double area, string? warning, params object[] dimensions)
    {
        var values = dimensions.Chunk(2).ToDictionary(p => (string)p[0], p => Convert.ToDouble(p[1]) / 1000);
        double Of(string key) => values.GetValueOrDefault(key);
        var rectangle = family.StartsWith("Concreto", StringComparison.Ordinal);
        // O Revit dá ao CFT a forma redonda, só com o diâmetro: é o que o fazia entrar como círculo cheio.
        var tube = family.StartsWith("CFT", StringComparison.Ordinal);
        var type = new RevitSection(name, family, rectangle ? RevitShape.Rectangle : tube ? RevitShape.Round : RevitShape.Other,
            rectangle ? Of("b") : Of("OD"), rectangle ? (Of("h") > 0 ? Of("h") : Of("b")) : Of("OD")) { Parameters = values };
        var (model, warnings) = RevitProfiles.Import(Package(type));

        Assert.InRange(model.GetMember(1).Section.Area * 1e4 / area, 0.99, 1.01);
        var drawn = warnings.Where(w => w.StartsWith("Tipo", StringComparison.Ordinal) && !w.Contains("seção dupla")).ToList();
        if (warning is null)
            Assert.Empty(drawn);
        else
            Assert.Contains(warning, Assert.Single(drawn));
    }

    // Seção em dúvida não pode sair "atende": nem no aço nem no concreto, até o usuário escolher a seção.
    [Theory]
    [InlineData("400 x 800mm", RevitMaterialKind.Concrete, false)]
    [InlineData("250 x 450mm", RevitMaterialKind.Concrete, true)]
    [InlineData("200 MM", RevitMaterialKind.Concrete, false)]
    [InlineData("200 MM", RevitMaterialKind.Steel, false)]
    public void Doubtful_section_stays_unchecked(string name, RevitMaterialKind kind, bool checkable)
    {
        var tube = name == "200 MM";
        var type = new RevitSection(name, tube ? "CFT - Redondo - Coluna" : "Concreto-Viga retangular", tube ? RevitShape.Round : RevitShape.Rectangle, tube ? 0.2 : 0.25, tube ? 0.2 : 0.45)
        { Parameters = tube ? new Dictionary<string, double> { ["OD"] = 0.2, ["t"] = 0.004 } : new Dictionary<string, double> { ["b"] = 0.25, ["h"] = 0.45 } };
        var package = Package(type) with { Materials = [kind == RevitMaterialKind.Steel ? Steel : new RevitMaterial(Steel.Name, kind, Fck: 30)] };
        var (model, warnings) = RevitProfiles.Import(package);
        var solved = ModelFile.FromJson(ModelFile.ToJson(model));
        solved.AddCombination(new LoadCombination("ELU", [(solved.AddLoadCase(new LoadCase("G", includeSelfWeight: true)), 1.4)]) { Kind = CombinationKind.UltimateNormal });
        // Ao abrir, a seção também não pode ser religada a um perfil.
        var document = CatalogLinks.Link(ModelBridge.FromModel(solved)).Document;
        solved = ModelBridge.ToModel(document);
        var forces = new ResultDesignForces(AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken));
        var result = Assert.Single(kind == RevitMaterialKind.Steel
            ? new SteelMemberDesigner().Check(solved, forces, cancellationToken: TestContext.Current.CancellationToken)
            : new ConcreteMemberDesigner().Check(solved, forces, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(checkable, result.Status != CheckStatus.NotChecked);
        Assert.Equal(!checkable, warnings.Any(w => w.Contains("não verificadas")));
    }

    [Fact]
    public void Area_of_the_type_far_from_the_profile_is_reported()
    {
        // Metade da área: o que acontecia com o caixão lido como um U só.
        var half = RevitProfiles.Import(Package(new RevitSection("▢127x50x3.00", Area: 6.52e-4)));
        var right = RevitProfiles.Import(Package(new RevitSection("▢127x50x3.00", Area: 13.0e-4)));

        Assert.Contains(half.Warnings, w => w.Contains("área"));
        Assert.DoesNotContain(right.Warnings, w => w.Contains("área"));
    }

    [Theory]
    [InlineData("U 150 x 50 x 3,00", CompositeArrangement.DoubleBox, 0, "Perfil Tipo U- Duplo Caixão", "B, D, t")]
    [InlineData("L 50,80 x 4,76", CompositeArrangement.DoubleTee, 8, "Cantoneira - Dupla", "b, d, t")]
    public void Double_section_goes_to_the_template_family_and_comes_back(string profile, CompositeArrangement arrangement, double gap, string family, string parameters)
    {
        var composite = new CompositeSection(RevitExchange.ProfileOf(profile)!, arrangement, CompositeConnection.Welded, new CompositeData { Separation = gap });
        var section = CompositeReferences.ToSection(composite);
        var model = RevitProfiles.Import(Package(new RevitSection("U 200 x 50 x 3,00"))).Model;
        var m = model.GetMember(1);
        var sent = new StructuralModel();
        sent.AddMember(new Member(1, sent.AddNode(1, 0, 0, 0), sent.AddNode(2, 5, 0, 0), section, m.Material));
        var package = RevitPackage.FromJson(RevitExchange.Export(sent).Package.ToJson());
        var type = package.Sections[0];
        var recipe = Assert.Single(type.Recipes);

        Assert.Equal(family, recipe.Family);
        Assert.Equal(parameters, string.Join(", ", recipe.Parameters.Keys.Order(StringComparer.Ordinal)));
        if (gap > 0)
            Assert.Equal(gap / 2000, recipe.Derived["Distancia entre Perfis"], 9);

        // O tipo criado no Revit volta com o mesmo nome e dá a mesma seção dupla.
        var back = RevitProfiles.Import(package with { Sections = [new(type.Name, family) { Parameters = recipe.Parameters }] }).Model.GetMember(1).Section;
        Assert.Equal(arrangement.ToString(), back.Profile!.Arrangement);
        Assert.Equal(section.Area, back.Area, 9);
        Assert.Equal((0, 0, 1), RevitEdits.Update(ModelBridge.FromModel(sent), package) is var u ? (u.Added, u.Changed, u.Unchanged) : default);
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
