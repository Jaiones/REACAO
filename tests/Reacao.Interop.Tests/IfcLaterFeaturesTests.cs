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
        var timber = new Material("Eucalipto", 1.95e7, 10) { Kind = MaterialKind.Timber, Fck = 40e3, Grade = "D40" };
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
        Assert.Contains(materials, m => m.Name == "Eucalipto" && m.Kind == MaterialKind.Timber && m.Fy is null && m.Grade == "D40" && Math.Abs(m.Fck!.Value - 40e3) < 1e-6);
        var s = materials.First(m => m.Name == "Aço da obra");
        Assert.Equal(MaterialKind.Steel, s.Kind);
        Assert.Equal(300e3, s.Fy!.Value, 6);
        Assert.Equal(420e3, s.Fu!.Value, 6);
    }

    [Fact]
    public void Slabs_and_walls_go_and_come_back_as_surfaces()
    {
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        var slab = new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], 0.12, concrete, 0.5)
        {
            Name = "Laje L1",
            Openings = [[new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)]],
            LocalAxisX = new Vector3(0, 1, 0),
        };
        var wall = new Plate(2, [new(0, 0, 0), new(6, 0, 0), new(6, 0, 3), new(0, 0, 3)], 0.15, concrete, 0.5) { Kind = PlateKind.Wall };
        model.SetPlate(slab);
        model.SetPlate(wall);
        var load = new LoadCase("q") { Nature = LoadNature.Variable };
        load.Add(new PlatePressure(1, -3));
        load.Add(new PlatePressure(2, 0.8, ShellLoadDirection.GlobalY));
        model.AddLoadCase(load);

        var export = IfcExporter.Export(model);
        Assert.DoesNotContain(export.Warnings, w => w.Contains("placa", StringComparison.OrdinalIgnoreCase) || w.Contains("laje", StringComparison.Ordinal));
        var import = IfcImporter.Import(export.Text);
        Assert.Empty(import.Warnings);
        var back = import.Model;

        var s = back.FindPlate(1)!;
        Assert.Equal("Laje L1", s.Name);
        Assert.Equal(PlateKind.Slab, s.Kind);
        Assert.Equal(0.12, s.Thickness, 12);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, s.Material.Kind);
        Assert.Equal(25, s.Material.UnitWeight, 9);
        Assert.Equal(slab.Outline, s.Outline);
        Assert.Equal(slab.Openings![0], s.Openings!.Single());
        Assert.Equal(0, (s.LocalAxisX!.Value - new Vector3(0, 1, 0)).Length, 12);
        var w = back.FindPlate(2)!;
        Assert.Equal(PlateKind.Wall, w.Kind);
        Assert.Null(w.LocalAxisX);
        Assert.Null(w.Openings);

        var pressures = back.LoadCases.Single().PlatePressures;
        Assert.Contains(new PlatePressure(1, -3), pressures.Select(p => p with { Value = Math.Round(p.Value, 9) }));
        Assert.Contains(new PlatePressure(2, 0.8, ShellLoadDirection.GlobalY), pressures.Select(p => p with { Value = Math.Round(p.Value, 9) }));
    }

    [Fact]
    public void What_the_ifc_does_not_carry_is_warned()
    {
        var (model, _) = IfcRoundTripTests.SpaceFrame();
        var concrete = new Material("C30", 2.6e7, 25);
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)], 0.2, concrete, 0.5)
        {
            Regions = [new SlabRegion(SlabRegionKind.Recess, [new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)]) { Offset = -0.05 }],
        });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(model.Nodes.First().Id, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3) { SoilPressure = 200 }];

        var warnings = IfcExporter.Export(model).Warnings;
        Assert.Contains(warnings, w => w.StartsWith("Placa 1: exportada como superfície maciça", StringComparison.Ordinal) && w.Contains("rebaixo"));
        var own = Assert.Single(warnings, w => w.StartsWith("Só o Reação lê de volta", StringComparison.Ordinal));
        Assert.Contains("1 fundação(ões)", own);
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
        foreach (var cut in new[] { 0, text.Length / 3, text.Length / 2, text.LastIndexOf("ENDSEC", StringComparison.Ordinal), text.Length - 40 }) // a penúltima, entre duas instruções
        {
            var read = Task.Run(() => Assert.Throws<InvalidDataException>(() => IfcImporter.Import(text[..cut])), TestContext.Current.CancellationToken);
            var e = await read.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); // estoura se a leitura travar
            Assert.Contains("incompleto", e.Message);
        }
    }

    [Fact]
    public void Step_comments_and_spaced_header_keywords_are_read()
    {
        // A ISO 10303-21 aceita /* comentários */ e "FILE_SCHEMA ((...))"; os exemplos da buildingSMART vêm assim.
        var (model, _) = IfcRoundTripTests.SpaceFrame();
        var text = IfcExporter.Export(model).Text;
        var commented = text.Replace("FILE_SCHEMA(", "FILE_SCHEMA (", StringComparison.Ordinal)
            .Replace("DATA;", "DATA;\n/* entidades */", StringComparison.Ordinal)
            .Replace("HEADER;", "HEADER;\n/* cabeçalho com ' apóstrofo */", StringComparison.Ordinal);
        var back = IfcImporter.Import(commented).Model;
        Assert.Equal(model.Nodes.Count, back.Nodes.Count);
        Assert.Equal(model.Members.Count, back.Members.Count);

        // Dentro de texto, /* não é comentário; '' é o apóstrofo escapado.
        Assert.Equal("#1=X('a /* b */ c','d''e');", IfcImporter.WithoutComments("#1=X('a /* b */ c','d''e');/* fora */"));
    }
}
