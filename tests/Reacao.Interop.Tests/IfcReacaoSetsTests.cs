using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// O que o IFC não tem campo próprio vai em conjuntos do Reação (Reacao_Profile, Reacao_Member,
/// Reacao_Plate) e volta igual; e propriedades de seção calculadas pela forma, para arquivos de outros programas
/// que gravam só o perfil paramétrico.
/// </summary>
public sealed class IfcReacaoSetsTests
{
    private static readonly Material Concrete = new("C25", 2.4e7, 25, 1e7);

    private static Vector3 P(Node n) => new(n.X, n.Y, n.Z);

    [Fact]
    public void Catalog_role_and_slab_system_come_back()
    {
        var model = new StructuralModel();
        var (a, b, c, d) = (model.AddNode(1, 0, 0, 3), model.AddNode(2, 6, 0, 3), model.AddNode(3, 6, 4, 3), model.AddNode(4, 0, 4, 3));
        var section = new Section("W200x26,6", 3.4e-3, 2.6e-5, 3.3e-6, 6.5e-8) { Profile = new CatalogReference("gerdau", "W 200 x 26,6") };
        var design = MemberDesign.Default with { Role = MemberRole.Beam };
        model.AddMember(new Member(1, a, b, section, Concrete) { Design = design });
        model.AddMember(new Member(2, b, c, section, Concrete));
        var system = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.6, RibWidth = 0.1, TotalHeight = 0.3, Topping = 0.05 };
        model.SetPlate(new Plate(1, [P(a), P(b), P(c), P(d)], 0.05, Concrete, 1) { System = system, StiffnessFactor = 0.5, TwistFactor = 0.6, Hinged = true });

        var export = IfcExporter.Export(model);
        Assert.Contains(export.Warnings, w => w.Contains("Reacao_Plate", StringComparison.Ordinal));
        var back = IfcImporter.Import(export.Text).Model;

        Assert.Equal(section.Profile, back.FindMember(1)!.Section.Profile);
        Assert.Equal(MemberRole.Beam, back.FindMember(1)!.Design?.Role);
        Assert.Null(back.FindMember(2)!.Design);
        var plate = Assert.Single(back.Plates);
        Assert.Equal(system, plate.System);
        Assert.Equal((0.5, 0.6, true), (plate.StiffnessFactor, plate.TwistFactor, plate.Hinged));

        // Arquivo gravado antes de 25/12/2026, com os conjuntos no nome antigo "Pset_Reacao...", volta igual.
        var old = IfcImporter.Import(export.Text.Replace("'Reacao_", "'Pset_Reacao", StringComparison.Ordinal)).Model;
        Assert.Equal(section.Profile, old.FindMember(1)!.Section.Profile);
        Assert.Equal(MemberRole.Beam, old.FindMember(1)!.Design?.Role);
        Assert.Equal(system, Assert.Single(old.Plates).System);
    }

    /// <summary>
    /// Ida e volta de modelos reais (Beachlife e galpão da v1.0, 01/01/2027) perdia o que o IFC não tem campo:
    /// modificadores de rigidez, critério e inserção da barra, dimensões da seção, alinhamento e malha da laje, dados
    /// dos casos (descrição, vento gerado, imperfeição, cor) e os do projeto (P-Delta, nível das correções, critérios,
    /// níveis). Agora vão nos conjuntos do Reação e voltam iguais; giro de −π volta como π.
    /// </summary>
    [Fact]
    public void Real_model_details_come_back()
    {
        var model = new StructuralModel { SavedFixLevel = new(7, "1810 1812b") };
        model.Analysis = model.Analysis with { PDelta = new PDeltaSettings { Enabled = true, MaxIterations = 30 } };
        var criterion = new DesignCriterion("Pilar enterrado", MaterialKind.CastInPlaceConcrete, MemberDesign.Default with { Role = MemberRole.Column });
        model.SetDesignCriterion(criterion);
        model.AddLevel(new Level("Térreo", 0));
        var (a, b, c, d) = (model.AddNode(1, 0, 0, 3), model.AddNode(2, 6, 0, 3), model.AddNode(3, 6, 4, 3), model.AddNode(4, 0, 4, 3));
        var section = new Section("V 20x40", 0.08, 1.07e-3, 2.7e-4, 7e-4) { Bounds = new SectionBounds(-0.1, 0.1, -0.2, 0.2) };
        var modifiers = StiffnessModifiers.Bending(0.8);
        var placement = new SectionPlacement { Point = InsertionPoint.TopCenter, GlobalOffsetAtStart = new Vector3(0, 0.075, 0), AffectsAnalysis = true };
        model.AddMember(new Member(1, a, b, section, Concrete) { Modifiers = modifiers, Criterion = new CriterionLink(criterion.Name), Placement = placement });
        model.AddMember(new Member(2, b, c, section, Concrete) { RollAngle = Math.PI });
        model.SetPlate(new Plate(1, [P(a), P(b), P(c), P(d)], 0.12, Concrete, 0.5) { Alignment = PlateAlignment.Top });
        var dead = new LoadCase("G", true) { Description = "Peso próprio e revestimento", Color = "#804020" };
        var wind = new LoadCase("V0") { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(0, 0.2) };
        var sway = new LoadCase("Imp G") { Imperfection = new ImperfectionLink(dead, LoadDirection.GlobalX, 1 / 333.0) };
        foreach (var lc in new[] { dead, wind, sway })
            model.AddLoadCase(lc);

        var export = IfcExporter.Export(model);
        Assert.DoesNotContain(export.Warnings, w => w.Contains("modificadores", StringComparison.Ordinal) || w.Contains("critério", StringComparison.Ordinal));
        var back = IfcImporter.Import(export.Text).Model;

        var m1 = back.FindMember(1)!;
        Assert.Equal((modifiers, criterion.Name, placement), (m1.Modifiers, m1.Criterion?.Name, m1.Placement));
        Assert.Equal(section.Bounds, m1.Section.Bounds);
        Assert.Equal(Math.PI, back.FindMember(2)!.RollAngle);
        var plate = Assert.Single(back.Plates);
        Assert.Equal((PlateAlignment.Top, 0.5), (plate.Alignment, plate.MeshSize));
        var cases = back.LoadCases.ToDictionary(x => x.Name);
        Assert.Equal(("Peso próprio e revestimento", "#804020"), (cases["G"].Description, cases["G"].Color));
        Assert.Equal(wind.WindOrigin, cases["V0"].WindOrigin);
        Assert.Same(cases["G"], cases["Imp G"].Imperfection?.Source);
        Assert.Equal((LoadDirection.GlobalX, 1 / 333.0), (cases["Imp G"].Imperfection!.Direction, cases["Imp G"].Imperfection!.Angle));
        Assert.Equal(model.Analysis.PDelta, back.Analysis.PDelta);
        Assert.Equal(new SafetyFixLevel(7, "1810 1812b"), back.SavedFixLevel);
        Assert.Equal(criterion, Assert.Single(back.DesignCriteria));
        Assert.Equal("Térreo", Assert.Single(back.Levels).Name);

        // Arquivo editado sem as dimensões da seção: a inserção fica no centroide, com os deslocamentos e um aviso.
        var noBounds = IfcImporter.Import(export.Text.Replace("'Bounds'", "'BoundsX'", StringComparison.Ordinal));
        var kept = noBounds.Model.FindMember(1)!.Placement;
        Assert.Equal(placement with { Point = InsertionPoint.Centroid }, kept);
        Assert.Contains(noBounds.Warnings, w => w.StartsWith("Barra 1: ponto de inserção 8", StringComparison.Ordinal));
    }

    /// <summary>
    /// Trecho rígido e base elástica mudam o cálculo: vão em Reacao_Member e voltam iguais, com um aviso só por tipo
    /// (antes um "não exportado" por barra).
    /// </summary>
    [Fact]
    public void Rigid_offsets_and_elastic_foundation_come_back()
    {
        var model = new StructuralModel();
        var (a, b, c) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), model.AddNode(3, 12, 0, 0));
        var section = new Section("V 20x50", 0.1, 2.08e-3, 3.3e-4, 1.1e-3);
        var bed = new ElasticFoundation(Kz: 3000, KzEnd: 4500);
        model.AddMember(new Member(1, a, b, section, Concrete) { OffsetAtStart = new Vector3(0.15, 0, 0), OffsetAtEnd = new Vector3(-0.1, 0, 0.05) });
        model.AddMember(new Member(2, b, c, section, Concrete) { Foundation = bed, OffsetAtEnd = new Vector3(-0.2, 0, 0) });

        var export = IfcExporter.Export(model);
        Assert.Single(export.Warnings, w => w.StartsWith("Barras 1, 2: trecho rígido", StringComparison.Ordinal));
        Assert.Single(export.Warnings, w => w.StartsWith("Barra 2: base elástica", StringComparison.Ordinal));
        var back = IfcImporter.Import(export.Text).Model;

        Assert.Equal((new Vector3(0.15, 0, 0), new Vector3(-0.1, 0, 0.05)), (back.FindMember(1)!.OffsetAtStart, back.FindMember(1)!.OffsetAtEnd));
        Assert.Equal((Vector3.Zero, new Vector3(-0.2, 0, 0)), (back.FindMember(2)!.OffsetAtStart, back.FindMember(2)!.OffsetAtEnd));
        Assert.Equal(bed, back.FindMember(2)!.Foundation);
        Assert.Null(back.FindMember(1)!.Foundation);
    }

    /// <summary>
    /// Furos na alma (formato 47): o IFC analítico leva em Reacao_Member e volta igual; o físico corta a alma com
    /// IfcOpeningElement (redondo e retangular de canto arredondado).
    /// </summary>
    [Fact]
    public void Web_openings_come_back_and_cut_the_physical_beam()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 3), model.AddNode(2, 6, 0, 3));
        var section = new Section("V 20x40", 0.08, 1.07e-3, 2.7e-4, 7e-4) { Bounds = new SectionBounds(-0.1, 0.1, -0.2, 0.2) };
        MemberWebOpening[] holes = [new(1.5, 0, 0.1, 0.1, WebOpeningShape.Circle),
            new(4, -0.02, 0.3, 0.12, WebOpeningShape.Rectangle, 0.016, new WebOpeningReinforcement(0.05, 0.008, 0.075, false))];
        model.AddMember(new Member(1, a, b, section, Concrete) { WebOpenings = holes });

        Assert.Equal(holes, IfcImporter.Import(IfcExporter.Export(model).Text).Model.FindMember(1)!.WebOpenings);

        var physical = IfcPhysicalExporter.Export(model, _ => null).Text;
        Assert.Equal(2, physical.Split("IFCOPENINGELEMENT(").Length - 1);
        Assert.Equal(2, physical.Split("IFCRELVOIDSELEMENT(").Length - 1);
        Assert.Contains("IFCCIRCLEPROFILEDEF(", physical);
        Assert.Contains("IFCROUNDEDRECTANGLEPROFILEDEF(", physical);
    }

    /// <summary>
    /// Pano sem barra embaixo (parede de vento sobre placa): a carga vai como pressão na placa que fica dentro dele, como
    /// no cálculo, e não se perde no arquivo.
    /// </summary>
    [Fact]
    public void Panel_without_bars_goes_to_the_plate_under_it()
    {
        var model = new StructuralModel();
        Node[] n = [model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), model.AddNode(3, 4, 0, 3), model.AddNode(4, 0, 0, 3)];
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[1]));
        model.SetPlate(new Plate(1, n.Select(P).ToList(), 0.2, Concrete, 0.5) { Kind = PlateKind.Wall });
        model.SetLoadPanel(new LoadPanel(1, n.Select(P).ToList()));
        var wind = new LoadCase("Vento") { Nature = LoadNature.Wind };
        wind.Add(new PanelLoad(1, 0.9, LoadDirection.GlobalY));
        model.AddLoadCase(wind);

        var export = IfcExporter.Export(model);
        Assert.DoesNotContain(export.Warnings, w => w.Contains("fora do arquivo", StringComparison.Ordinal));
        var own = IfcImporter.Import(export.Text).Model.LoadCases.Single();
        Assert.Equal((1, 0), (own.PanelLoads.Count, own.PlatePressures.Count));
        var pressure = Assert.Single(IfcImporter.Import(WithoutReacaoElements(export.Text)).Model.LoadCases.Single().PlatePressures);
        Assert.Equal((0.9, ShellLoadDirection.GlobalY), (pressure.Value, pressure.Direction));
    }

    /// <summary>
    /// Fundação e pano voltam pelo conjunto Reacao_Model; se outro programa apagar a barra que um grupo usa, o grupo fica
    /// de fora com aviso e o resto volta.
    /// </summary>
    [Fact]
    public void Foundation_panel_and_group_come_back_and_a_dangling_one_is_dropped()
    {
        var model = new StructuralModel();
        Node[] n = [model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), model.AddNode(3, 4, 0, 3), model.AddNode(4, 4, 0, 0)];
        var section = new Section("Pilar", 0.08, 1e-3, 1e-3, 1e-4);
        for (var i = 0; i < 3; i++)
            model.AddMember(new Member(i + 1, n[i], n[i + 1], section, Concrete));
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[3]));
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3) { SoilPressure = 200 }];
        model.SetMemberGroup(new MemberGroup("Viga", [2]));
        var load = new LoadCase("Sobrecarga");
        model.AddLoadCase(load);

        var export = IfcExporter.Export(model);
        Assert.Contains(export.Warnings, w => w.StartsWith("Só o Reação lê de volta", StringComparison.Ordinal) && w.Contains("1 fundação(ões)"));
        var back = IfcImporter.Import(export.Text);
        Assert.Equal(200, Assert.Single(back.Model.Foundations).SoilPressure);
        Assert.Equal([2], Assert.Single(back.Model.MemberGroups).Members);

        // Grupo apontando para barra que não está no arquivo (outro programa a apagou): sai com aviso, a fundação volta.
        var text = export.Text.Replace("\"members\":[2]", "\"members\":[9]", StringComparison.Ordinal);
        Assert.NotEqual(export.Text, text);
        var dangling = IfcImporter.Import(text);
        Assert.Single(dangling.Model.Foundations);
        Assert.Empty(dangling.Model.MemberGroups);
        Assert.Contains(dangling.Warnings, w => w.Contains("\"memberGroups\" aponta para nó ou barra", StringComparison.Ordinal));
    }

    /// <summary>O arquivo como outro programa o vê: sem os elementos que só o Reação lê (Reacao_Model.Elements).</summary>
    internal static string WithoutReacaoElements(string ifc) => ifc.Replace("'Elements.", "'Outro.", StringComparison.Ordinal);

    [Fact]
    public void Section_from_the_profile_shape()
    {
        // Retângulo: J = k·a·b³ com k exato 0,1406 (quadrado) e 0,229 (lados 2:1), Timoshenko e Goodier, Theory of
        // Elasticity, 3ª ed., §109, tabela 6; a aproximação de Roark fica a 0,3%.
        var square = ProfileGeometry.Rectangle(0.3, 0.3).ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(0.1406 * Math.Pow(0.3, 4), square["TorsionalConstantX"], 0.003 * 0.1406 * Math.Pow(0.3, 4));
        var tall = ProfileGeometry.Rectangle(0.2, 0.4).ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(0.229 * 0.4 * Math.Pow(0.2, 3), tall["TorsionalConstantX"], 0.003 * 0.229 * 0.4 * Math.Pow(0.2, 3));
        Assert.Equal(0.2 * Math.Pow(0.4, 3) / 12, tall["MomentOfInertiaY"], 1e-15);

        // Círculo cheio: I = π r⁴/4 e J = π r⁴/2 (exatos).
        var circle = ProfileGeometry.Tube(0.1, 0.1).ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(Math.PI * 1e-4 / 4, circle["MomentOfInertiaY"], 1e-15);
        Assert.Equal(Math.PI * 1e-4 / 2, circle["TorsionalConstantX"], 1e-15);

        // I em pé (bf 100, d 200, tw 6, tf 10 mm): A = 2·100·10 + 180·6 = 3080 mm²; Iy = (100·200³ − 94·180³)/12.
        var i = ProfileGeometry.IShape(0.1, 0.2, 0.006, 0.01).ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(3.08e-3, i["CrossSectionArea"], 1e-12);
        Assert.Equal((0.1 * 0.008 - 0.094 * Math.Pow(0.18, 3)) / 12, i["MomentOfInertiaY"], 1e-15);
        Assert.True(i["MomentOfInertiaY"] > i["MomentOfInertiaZ"]);
    }
}
