using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Xunit;

namespace Reacao.App.Tests;

// Aba Arquivo: importar e exportar o modelo em IFC, DXF e CSV (ida e volta pelo galpão de exemplo).
public sealed class ModelExchangeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-app-exchange-").FullName;
    private readonly Shell _s = new();
    private readonly FakeDialogs _d = new();

    public ModelExchangeTests()
    {
        _s.Vm.Dialogs = _d;
        _s.Vm.Files = _d;
    }

    public void Dispose()
    {
        _s.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("ifc")]
    [InlineData("dxf")]
    [InlineData("rvtreacao")]
    public async Task Export_then_import_opens_the_same_frame_as_a_new_project(string extension)
    {
        await _s.Vm.OpenExampleAsync();
        var members = _s.Vm.Session.Document.Members.Count;
        var cases = _s.Vm.Session.Document.LoadCases.Count;
        var path = Path.Combine(_dir, "galpao." + extension);
        var command = extension == "rvtreacao" ? "Revit" : char.ToUpperInvariant(extension[0]) + extension[1..];
        Assert.True(_s.Vm.Registry.Get("file.export" + command).IsEnabled);

        await _s.Vm.ExportModelAsync(extension, path);
        Assert.StartsWith("Gravado galpao." + extension, _s.Vm.Message);

        _d.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
        await _s.Vm.ImportModelAsync(extension, path);
        Assert.Empty(_d.Errors);
        Assert.Null(_s.Vm.Session.FilePath);
        Assert.Equal(members, _s.Vm.Session.Document.Members.Count);
        Assert.StartsWith($"Importado: {_s.Vm.Session.Document.Nodes.Count} nós e {members} barras", _s.Vm.Message);
        if (extension == "csv")
            Assert.Equal(cases, _s.Vm.Session.Document.LoadCases.Count); // o CSV leva as cargas
        if (extension == "dxf")
            Assert.Contains("A572", _s.Vm.Message); // o material suposto vem no primeiro aviso, não em silêncio
    }

    [Fact]
    public async Task Physical_ifc_writes_every_member_with_its_catalog_profile()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.True(_s.Vm.Registry.Get("file.exportIfcPhysical").IsEnabled);
        var path = Path.Combine(_dir, "galpao-fisico.ifc");
        await _s.Vm.ExportModelAsync("ifc-fisico", path);
        Assert.Empty(_d.Errors);
        Assert.StartsWith("Gravado galpao-fisico.ifc", _s.Vm.Message);
        var db = new GeometryGym.Ifc.DatabaseIfc(path);
        var pieces = db.OfType<GeometryGym.Ifc.IfcBuiltElement>().ToList();
        Assert.Equal(_s.Vm.Session.Document.Members.Count, pieces.Count(e => e is GeometryGym.Ifc.IfcBeam or GeometryGym.Ifc.IfcColumn or GeometryGym.Ifc.IfcMember));
        // Perfil de catálogo: contorno real (mais de 4 vértices), não o retângulo dos limites.
        Assert.All(pieces, e => Assert.True(((GeometryGym.Ifc.IfcPolyline)((GeometryGym.Ifc.IfcArbitraryClosedProfileDef)
            ((GeometryGym.Ifc.IfcExtrudedAreaSolid)e.Representation.Representations[0].Items.First()).SweptArea).OuterCurve).Points.Count > 5));
    }

    [Fact]
    public async Task Revit_package_says_which_family_makes_the_profile_of_the_document()
    {
        var own = new ProfileDefinition("U 141 x 50 x 2,25", "U-dobrado", new Dictionary<string, double> { ["bw"] = 141, ["bf"] = 50, ["t"] = 2.25, ["ri"] = 2.25 });
        var model = new StructuralModel(ModelSpace.Space) { ProfileDefinitions = [own] };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), UserProfiles.Build(UserProfiles.FromDefinition(own), [], _ => []).Profile!.ToCoreSection() with { Profile = new CatalogReference("Perfis do usuário", own.Designation) }, SteelGrades.Find("ASTM A36")!.ToCoreMaterial()));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));

        var path = Path.Combine(_dir, "perfil.rvtreacao");
        await _s.Vm.ExportModelAsync("rvtreacao", path);
        var package = Reacao.Interop.Revit.RevitPackage.FromJson(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Contains(package.Sections.Single(s => s.Name == own.Designation).Recipes, r => r.Family == "Perfil Tipo U - Simples");
    }

    [Fact]
    public void Physical_ifc_carries_the_generated_connections()
    {
        var model = Reacao.Core.IO.ModelFile.FromJson(Reacao.App.Examples.Read("galpao-mezanino.reacao"));
        model.Connections = [.. model.Connections,
            .. Reacao.Connections.Design.ConnectionGenerator.GeneratePreferred(model, new Reacao.Connections.Design.ConnectionPreference()).Connections];
        var (connections, skipped) = Reacao.App.Services.PhysicalConnections.Of(model);
        Assert.Equal(0, skipped);
        Assert.Equal(model.Connections.Count, connections.Count);
        var text = Reacao.Interop.Ifc.IfcPhysicalExporter.Export(model, _ => null, "galpão", connections).Text;
        var db = new GeometryGym.Ifc.DatabaseIfc(new StringReader(text));
        // Ligação só de solda entre barras desenhadas no eixo (terça de tubo soldada na mesa) não tem peça para desenhar.
        Assert.Equal(connections.Count(c => c.Pieces.Count > 0), db.OfType<GeometryGym.Ifc.IfcElementAssembly>().Count());
        Assert.NotEmpty(db.OfType<GeometryGym.Ifc.IfcPlate>());
        Assert.Contains(db.OfType<GeometryGym.Ifc.IfcMechanicalFastener>(), f => f.PredefinedType == GeometryGym.Ifc.IfcMechanicalFastenerTypeEnum.BOLT);
        Assert.Contains(db.OfType<GeometryGym.Ifc.IfcMechanicalFastener>(), f => f.PredefinedType == GeometryGym.Ifc.IfcMechanicalFastenerTypeEnum.ANCHORBOLT);
        Assert.NotEmpty(db.OfType<GeometryGym.Ifc.IfcFastener>());
        // Medido em 22/12: 60 ligações, 1,7 MB; o arquivo continua leve.
        Assert.True(text.Length < 5_000_000, $"{text.Length} bytes");
    }

    [Fact]
    public async Task Update_from_revit_keeps_the_loads_and_is_one_undo_step()
    {
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document;
        var path = Path.Combine(_dir, "galpao.rvtreacao");
        await _s.Vm.ExportModelAsync("rvtreacao", path);
        var package = Reacao.Interop.Revit.RevitPackage.FromJson(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        var bar = package.Bars[0];
        package = package with { Bars = [bar with { Id = before.Members.Keys.Max() + 1000, Start = new(0, 90, 0), End = new(5, 90, 0), Up = new(0, 0, 1) }, .. package.Bars] };
        await File.WriteAllTextAsync(path, package.ToJson(), TestContext.Current.CancellationToken);

        await _s.Vm.UpdateFromRevitAsync(path);
        Assert.Empty(_d.Errors);
        Assert.StartsWith("Atualizado pelo Revit: 1 barra(s) nova(s), 0 mudada(s)", _s.Vm.Message);
        Assert.Equal(before.Members.Count + 1, _s.Vm.Session.Document.Members.Count);
        Assert.Equal(before.LoadCases.Select(c => c.Loads.Count), _s.Vm.Session.Document.LoadCases.Select(c => c.Loads.Count));
        _s.Vm.Undo();
        Assert.Same(before, _s.Vm.Session.Document);
    }

    [Fact]
    public async Task Broken_csv_shows_the_lines_and_keeps_the_project()
    {
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document;
        var path = Path.Combine(_dir, "ruim.csv");
        await File.WriteAllTextAsync(path, "isto não é o CSV do Reação", TestContext.Current.CancellationToken);
        await _s.Vm.ImportModelAsync("csv", path); // projeto não mudou: não pergunta se salva
        Assert.Single(_d.Errors);
        Assert.Contains("Linha 1", _d.Errors[0].Message);
        Assert.Same(before, _s.Vm.Session.Document);
    }
}
