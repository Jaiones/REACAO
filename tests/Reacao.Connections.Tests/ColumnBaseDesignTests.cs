using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Base de pilar montada: CS 250 × 52 (d = 250, b_f = 250, t_w = 8 mm, ABNT NBR 5884) com a base do teste de 6.7 do
/// Codes (4 chumbadores de 19 mm, a_1 = 40 mm, a_2 = 200 mm, placa de 25 mm, f_ck 25 MPa). O resultado tem de ser o
/// da chamada direta de <see cref="Nbr8800ColumnBase"/> na combinação que governa.
/// </summary>
public class ColumnBaseDesignTests
{
    private static (StructuralModel Model, ColumnBaseConnection Base) Model(int type = 1)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("CS 250 x 52", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 250 x 52") };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), section, steel));
        return (model, new ColumnBaseConnection(1, 1, 1, type, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3));
    }

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } =
            new[] { new DesignCombination("C1", true), new DesignCombination("C2", true) };

        // C1: compressão de 800 kN e cortante de 100 kN; C2: 300 kN com M_y = 90 kN·m (caso C3, chumbadores tracionados).
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "C1"
            ? new[] { new SectionForces(0, -800, 60, 80, 0, 0, 0), new SectionForces(3, -800, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, -300, 0, 0, 0, 90, 0), new SectionForces(3, -300, 0, 0, 0, 0, 0) };
    }

    [Fact]
    public void Governa_a_combinacao_de_maior_aproveitamento()
    {
        var (model, c) = Model();
        var (check, problem) = ColumnBaseDesign.Governing(model, new Forces(), c);
        Assert.Null(problem);

        // a = d/2 + a_1 = 165 mm.
        var b = new ColumnBase(0.25, 0.25, 0.008, 1, 4, 0.019, 0.04, 0.2, 0.165, 0.025, ConnectionMaterials.Steel("MR250"), ConnectionMaterials.Steel("ASTM A36"), 25e3);
        var c1 = Nbr8800ColumnBase.Check(b, 800, 0, 100);
        var c2 = Nbr8800ColumnBase.Check(b, 300, 90, 0);
        var expected = c1.Trail.Verdict!.Utilization >= c2.Trail.Verdict!.Utilization ? ("C1", c1) : ("C2", c2);
        Assert.Equal(expected.Item1, check!.Combination);
        Assert.Equal(expected.Item2.Case, check.Result.Case);
        Assert.Equal(expected.Item2.MinPlateThickness, check.Result.MinPlateThickness, 1e-12);
        Assert.Equal(check.Combination == "C1" ? 100 : 0, check.Shear, 1e-9); // √(60² + 80²)
    }

    [Fact]
    public void Tipo_2_sem_braco_diz_por_que()
    {
        var (model, _) = Model();
        var c = new ColumnBaseConnection(1, 1, 1, 2, 4, 0.019, 0.04, 0.2, 0.025, "MR250", "ASTM A36", 25e3);
        Assert.Contains("braço", ColumnBaseDesign.Build(model, c).Problem);
        Assert.NotNull(ColumnBaseDesign.Build(model, c with { AnchorArm = 0.08 }).Base);
    }
}
