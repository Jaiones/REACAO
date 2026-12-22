using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// IFC diante do que entrou no modelo depois dele (lajes, paredes, fundações, ligações, tipo e resistência do material) e
/// de arquivos que não são do Reação: o que não vai é avisado, e arquivo de arquitetura ou cortado é recusado com motivo.
/// </summary>
public sealed class IfcLaterFeaturesTests
{
    [Fact]
    public void Material_kind_and_strength_go_and_come_back()
    {
        var timber = new Material("Eucalipto", 1.95e7, 10) { Kind = MaterialKind.Timber };
        var steel = new Material("Aço da obra", 2e8, 78.5) { Kind = MaterialKind.Steel, Fy = 300e3, Fu = 420e3 };
        var section = new Section("Barra", 1e-2, 1e-5, 1e-5, 1e-6);
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 4, 0, 0);
        var n3 = model.AddNode(3, 8, 0, 0);
        model.AddMember(new Member(1, n1, n2, section, timber));
        model.AddMember(new Member(2, n2, n3, section, steel));

        var back = IfcImporter.Import(IfcExporter.Export(model).Text).Model;
        var materials = back.Members.Select(m => m.Material).ToList();
        Assert.Contains(materials, m => m.Name == "Eucalipto" && m.Kind == MaterialKind.Timber && m.Fy is null);
        var s = materials.First(m => m.Name == "Aço da obra");
        Assert.Equal(MaterialKind.Steel, s.Kind);
        Assert.Equal(300e3, s.Fy!.Value, 6);
        Assert.Equal(420e3, s.Fu!.Value, 6);
    }

    [Fact]
    public void What_the_ifc_does_not_carry_is_warned()
    {
        var (model, _) = IfcRoundTripTests.SpaceFrame();
        var concrete = new Material("C30", 2.6e7, 25);
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)], 0.12, concrete, 0.5));
        model.SetPlate(new Plate(2, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.15, concrete, 0.5) { Kind = PlateKind.Wall });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(model.Nodes.First().Id, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3) { SoilPressure = 200 }];

        var warning = Assert.Single(IfcExporter.Export(model).Warnings, w => w.StartsWith("Não exportados", StringComparison.Ordinal));
        Assert.Contains("1 laje(s)", warning);
        Assert.Contains("1 parede(s)", warning);
        Assert.Contains("1 fundação(ões)", warning);
    }

    [Fact]
    public void Architecture_ifc_is_refused_with_the_reason()
    {
        const string text = """
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');
            FILE_NAME('arquitetura.ifc','2026-12-22T00:00:00',(''),(''),'','','');
            FILE_SCHEMA(('IFC4'));
            ENDSEC;
            DATA;
            #1=IFCWALL('2O2Fr$t4X7Zf8NOew3FLOH',$,'Parede',$,$,$,$,$,$);
            #2=IFCCOLUMN('1hOSvn6df7F8_7GcBWlRGQ',$,'Pilar',$,$,$,$,$,$);
            ENDSEC;
            END-ISO-10303-21;
            """;
        var e = Assert.Throws<InvalidDataException>(() => IfcImporter.Import(text));
        Assert.Contains("2 elemento(s) físico(s)", e.Message);
        Assert.Contains("modelo analítico", e.Message);
    }

    [Fact]
    public async Task Cut_file_is_refused_instead_of_hanging()
    {
        var (model, _) = IfcRoundTripTests.SpaceFrame();
        var text = IfcExporter.Export(model).Text;
        foreach (var cut in new[] { 0, text.Length / 3, text.Length / 2, text.Length - 40 })
        {
            var read = Task.Run(() => Assert.Throws<InvalidDataException>(() => IfcImporter.Import(text[..cut])), TestContext.Current.CancellationToken);
            var e = await read.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); // estoura se a leitura travar
            Assert.Contains("incompleto", e.Message);
        }
    }
}
