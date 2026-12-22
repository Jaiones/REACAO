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
}
