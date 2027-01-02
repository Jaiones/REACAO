using System.Reflection;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// ADR 0020, decisão 5, proteção (b): a ponte e as cópias conhecem todas as propriedades das entidades do núcleo.
/// Se este teste falhar, uma entidade ganhou ou perdeu propriedade (por exemplo, a natureza dos casos de carga
/// da frente de Normas): atualize <c>CoreCopy</c> e <c>ModelBridge</c> e depois a lista abaixo.
/// </summary>
public class CoreShapeGuardTests
{
    private static string Shape(Type t) => string.Join(",", t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => p.Name).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(typeof(Node), "Id,X,Y,Z")]
    [InlineData(typeof(Member), "AxialLimit,Behavior,ConnectionAtEnd,ConnectionAtStart,Criterion,Design,End,EndPoint,Foundation,Id,InertiaVariation,IsPrismatic,Length,Material,Modifiers,OffsetAtEnd,OffsetAtStart,Placement,RollAngle,Section,SectionAtEnd,SectionStations,Start,StartPoint,WarpingRestraint,WebOpenings,WindExtraWidth")]
    [InlineData(typeof(Support), "Axes,Fixes,Node,Springs")]
    [InlineData(typeof(SolidElement), "Faces,Id,IsHexahedron,Material,Nodes,PoissonRatio,Volume")]
    public void Copied_entities_have_known_properties(Type type, string expected) =>
        Assert.Equal(expected, Shape(type));

    [Fact]
    public void Shell_has_known_properties() =>
        Assert.Equal("Area,BendingThickness,FoundationContact,FoundationModulus,Id,IsTriangle,Material,MaterialDirection,Modifiers,Nodes,Orthotropy,PoissonRatio,Thickness,ThinPlate",
            Shape(typeof(ShellElement)));

    [Fact]
    public void Load_case_has_known_properties_and_load_lists() =>
        Assert.Equal("Color,Description,DistributedLoads,DistributedMoments,Elongations,GammaClass,HasAppliedLoads,Imperfection,IncludeSelfWeight,Name,Nature,NodalLoads,Occurrence,PanelLoads,PlateLineLoads,PlatePressures,PointLoads,PointMoments,PsiClass,SelfWeightFactor,ShellEdgeLoads,ShellPointLoads,ShellPressures,ShellTemperatures,SolidFaceLoads,SolidPressures,SolidTemperatures,StairLoads,SupportDisplacements,TemperatureLoads,UniformLoads,WindOrigin",
            Shape(typeof(LoadCase)));

    [Fact]
    public void Model_has_known_collections() =>
        // BracingPairs (pares de contraventamento, issue #101): ainda NÃO passam pela ponte nem pelo arquivo; entram
        // com o formato (Normas) e a tela (Interface). Views (formato 9, ADR 0039) passam inteiras.
        Assert.Equal("Analysis,AssistantLog,BracingPairs,Combinations,Connections,Criteria,DeflectionGroups,DesignCriteria,Diaphragms,EqualConstraints,Foundations,GridAxes,HasConstraints,LayerAssignments,Layers,Levels,LoadCases,LoadGroups,LoadPanels,LoadReductionFloors,MemberGroups,Members,NeighborBuildings,Nodes,Pieces,PileGroups,Plates,ProfileDefinitions,Project,Reinforcements,RigidBodies,SavedFixLevel,SeismicCases,Shells,SlabReinforcements,Solids,Space,Stairs,StripFootings,Supports,TimberBuiltUps,TimberJoints,Underlays,Views,Wind,WindTunnel",
            Shape(typeof(StructuralModel)));

    [Fact]
    public void Format_3_entities_have_known_properties()
    {
        // Formato 3 (ADR 0046): a seção passa inteira com a barra (registro); eixos e níveis passam pela ponte.
        // ProductOfInertia vai ao arquivo só quando não é zero; arquivo antigo o tira do catálogo (AnalysisRunner.WithShearAreas).
        Assert.Equal("Area,AxisOnLocalY,Bounds,InertiaY,InertiaZ,Name,ProductOfInertia,Profile,ShearAreaY,ShearAreaZ,TorsionConstant,WarpingConstant", Shape(typeof(Section)));
        Assert.Equal("Arrangement,Catalog,Connection,Data,Designation,Second", Shape(typeof(CatalogReference)));
        Assert.Equal("EndX,EndY,Length,MaxZ,MinZ,Name,StartX,StartY", Shape(typeof(GridAxis)));
        Assert.Equal("Elevation,Name", Shape(typeof(Level)));
    }

    [Fact]
    public void Format_6_entities_have_known_properties()
    {
        // Formato 6 (ADR 0049): material e camada são registros e passam inteiros; a descrição do caso e as camadas
        // passam pela ponte campo a campo.
        Assert.Equal("ElasticModulus,Fck,Fu,Fy,Grade,Kind,MassDensity,Name,ShearModulus,ThermalExpansion,UnitWeight", Shape(typeof(Material)));
        Assert.Equal("Color,Name,Visible", Shape(typeof(Layer)));
    }

    [Fact]
    public void Format_9_views_have_known_properties()
    {
        // Formato 9 (ADR 0039): a vista e as partes dela são registros imutáveis e passam inteiros pela ponte.
        Assert.Equal("Camera,CutLine,Depth,Elements,Kind,Name,Plane,Points", Shape(typeof(ModelView)));
        Assert.Equal("Depth,X1,X2,Y1,Y2", Shape(typeof(CutLine)));
        Assert.Equal("Azimuth,Elevation,Height,Perspective,Target", Shape(typeof(ViewCamera)));
        Assert.Equal("LoadPanels,Members,Nodes,Plates", Shape(typeof(ViewElements)));
    }

    [Fact]
    public void Format_10_underlays_have_known_properties() =>
        // Formato 10 (ADR 0038): a máscara é um registro imutável e passa inteira pela ponte.
        Assert.Equal("Base,HiddenLayers,Origin,Path,Scale,Visible", Shape(typeof(ModelUnderlay)));

    [Fact]
    public void Format_5_analysis_settings_have_known_properties() =>
        // Formato 5 (ADR 0048): motor oficial; registro imutável, passa inteiro pela ponte. ConstructionSequence no formato 39, nó viga–pilar no 58, mola da telha sem número.
        Assert.Equal("Buckling,ConstructionSequence,Engine,FlexibleWideColumns,Imperfection,IsDefault,LoadReduction,MemberDivisions,Modal,PDelta,RigidJoints,SheetingLateralStiffness", Shape(typeof(AnalysisSettings)));

    [Fact]
    public void Format_8_assistant_log_has_known_properties()
    {
        // Formato 8 (ADR 0092): registros que passam inteiros pela ponte.
        Assert.Equal("Changes,Client,Date,Justification,Proposal", Shape(typeof(AssistantEntry)));
        Assert.Equal("After,Before,Target", Shape(typeof(AssistantChange)));
    }

    [Fact]
    public void Format_7_entities_have_known_properties()
    {
        // Formato 7 (ADR 0050): registros que passam inteiros pela ponte. Campo novo aqui precisa de teste de ida e
        // volta; as referências a casos das configurações de análise vão pela chave (AnalysisCaseKeys).
        Assert.Equal("BucklingY,BucklingZ,CheckOnly,Deflection,ExcludeFromDesign,IsDefault,LateralBuckling,Pretensioned,Role,SkipBuckling", Shape(typeof(MemberDesign)));
        Assert.Equal("AffectsAnalysis,GlobalOffsetAtEnd,GlobalOffsetAtStart,IsNeutral,LocalOffsetAtEnd,LocalOffsetAtStart,Point", Shape(typeof(SectionPlacement)));
        // PlankThickness e PlanksAlongX são calculados da laje (pré-laje): não vão para o arquivo.
        Assert.Equal("Alignment,FoundationModulus,Hinged,Id,Kind,LocalAxisX,Material,MeshSize,MidPlaneOffset,Name,Openings,Outline,PlankThickness,PlanksAlongX,Regions,SoilPressure,StiffnessFactor,System,Tendons,Thickness,TwistFactor", Shape(typeof(Plate)));
        Assert.Equal("Distribution,Id,Members,Name,Outline,SpanDirection", Shape(typeof(LoadPanel)));
        Assert.Equal("Limits,Members,Name", Shape(typeof(DeflectionGroup)));
        Assert.Equal("Gravity,Mass,MassFromLoads,MaterialMass,Modes,RotaryInertia,StiffnessCase", Shape(typeof(ModalSettings)));
        Assert.Equal("Case,Combination,Modes", Shape(typeof(BucklingSettings)));
        Assert.Equal("Enabled,MaxIterations,SingleGeometricStiffness,Tolerance", Shape(typeof(PDeltaSettings)));
    }

    [Fact]
    public void Format_4_project_info_has_known_properties() =>
        // Formato 4 (ADR 0047): dados gerais do projeto; registro imutável, passa inteiro pela ponte.
        Assert.Equal("Client,Date,Description,Engineer,IsEmpty,Location,Registration,Revision,Work", Shape(typeof(ProjectInfo)));

    [Fact]
    public void Normas_entities_have_known_properties()
    {
        // Frente de normas (PR #24): critérios, grupos, imperfeição e combinação gerada passam pela ponte campo a campo.
        Assert.Equal("Code,Level,Options,Overrides", Shape(typeof(ProjectCriteria)));
        // IsArrangement é calculado do nome: não vai para o arquivo.
        Assert.Equal("Cases,IsArrangement,Name,Relation", Shape(typeof(LoadGroup)));
        Assert.Equal("Angle,Direction,Source", Shape(typeof(ImperfectionLink)));
        Assert.Equal("Description,IsGenerated,Kind,Name,Terms", Shape(typeof(LoadCombination)));
    }
}
