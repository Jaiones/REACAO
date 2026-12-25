using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Ligações do modelo no pacote do Revit (ADR 0180, 10.1d).
public class RevitJointsTests
{
    [Fact]
    public void Connection_goes_with_the_revit_elements_and_the_one_without_type_says_why()
    {
        var steel = new RevitMaterial("ASTM A572 Grau 50", RevitMaterialKind.Steel);
        var model = RevitExchange.Import(new RevitPackage
        {
            Materials = [steel],
            Bars =
            [
                new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), new(1, 0, 0), "W 310 x 38,7", steel.Name),
                new(2, RevitBarKind.Beam, new(0, 0, 3), new(5, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
            ],
        }).Model;

        // O pilar foi dividido na viga: a ligação usa o trecho de cima, que no Revit é o elemento 1.
        var upper = model.PieceOf(1)!.Members.Max();
        var node = model.GetMember(2).Start.Id;
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.035, 0.040);
        model.Connections =
        [
            new ShearPlateConnection(1, node, upper, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.0095, 0.100, 0.220, "ASTM A36"), bolts, new FilletWeld(0.006, 0.220, 485e3)),
            new GenericConnection(2, node, upper, 2, SupportFace.ColumnFlange, []),
        ];
        var package = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson());

        var c = Assert.Single(package.Connections);
        Assert.Equal((1, "Shear plate", 3.0), (c.Number, c.Type, c.Point.Z));
        Assert.Equal([1, 2], c.Bars);
        Assert.Equal(new Guid("b490a703-5b6d-4b7a-8471-752133527925"), c.TypeId);
        Assert.Equal(0.0095, c.Values["plate.thickness"]);
        Assert.Contains(package.Warnings, w => w.StartsWith("Ligação 2"));
    }

    [Fact]
    public void Connection_made_in_revit_comes_back_once_as_the_same_type()
    {
        var steel = new RevitMaterial("ASTM A572 Grau 50", RevitMaterialKind.Steel);
        static RevitConnection Joint(string type, int number, RevitPoint at, params int[] bars) =>
            new(number, type, bars, at, new Dictionary<string, double>(), new Dictionary<string, string>()) { TypeId = Reacao.Connections.Model.RevitConnections.Guids[type] };
        var package = RevitPackage.FromJson(new RevitPackage
        {
            Materials = [steel],
            Bars =
            [
                new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), new(1, 0, 0), "W 310 x 38,7", steel.Name),
                new(2, RevitBarKind.Beam, new(0, 0, 3), new(5, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
                new(3, RevitBarKind.Beam, new(9, 0, 3), new(12, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
            ],
            Connections = [Joint("Clip angle", 0, new(0.1, 0, 3), 1, 2), Joint("Base plate", 7, new(0, 0, 0), 1), Joint("Through plate", 0, new(0, 0, 3), 1, 2), Joint("Shear plate", 0, new(9, 0, 3), 1, 3)],
        }.ToJson());
        var model = RevitExchange.Import(package).Model;

        var (joints, warnings) = RevitJoints.Read(package, model);
        Assert.Equal([typeof(DoubleAngleConnection), typeof(ColumnBaseConnection)], joints.Select(c => c.GetType()));
        Assert.Equal((8, 2, 3.0), (joints[0].Id, joints[0].SupportedMember, model.GetNode(joints[0].Node).Z));
        Assert.Equal((7, 0.0), (joints[1].Id, model.GetNode(joints[1].Node).Z));
        Assert.Contains(warnings, w => w.Contains("Shear plate") && w.Contains("não se encontram"));

        // De volta ao Revit é o mesmo tipo, e ler de novo não repete nenhuma.
        model.Connections = [.. joints];
        var back = RevitJoints.AddTo(RevitExchange.Export(model).Package, model);
        Assert.Equal([(8, "Clip angle"), (7, "Base plate")], back.Connections.Select(c => (c.Number, c.Type)));
        Assert.Empty(RevitJoints.Read(package, model).New);
    }
}
