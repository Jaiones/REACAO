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
    [InlineData(typeof(Member), "AxialLimit,Behavior,ConnectionAtEnd,ConnectionAtStart,End,EndPoint,Foundation,Id,InertiaVariation,Length,Material,Modifiers,OffsetAtEnd,OffsetAtStart,RollAngle,Section,SectionAtEnd,Start,StartPoint,WarpingRestraint")]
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
        Assert.Equal("DistributedLoads,DistributedMoments,Elongations,IncludeSelfWeight,Name,NodalLoads,PointLoads,PointMoments,SelfWeightFactor,ShellEdgeLoads,ShellPointLoads,ShellPressures,ShellTemperatures,SolidFaceLoads,SolidPressures,SolidTemperatures,SupportDisplacements,TemperatureLoads,UniformLoads",
            Shape(typeof(LoadCase)));

    [Fact]
    public void Model_has_known_collections() =>
        Assert.Equal("Combinations,Diaphragms,EqualConstraints,HasConstraints,LoadCases,Members,Nodes,RigidBodies,Shells,Solids,Space,Supports",
            Shape(typeof(StructuralModel)));
}
