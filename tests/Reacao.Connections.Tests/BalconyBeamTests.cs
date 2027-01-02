using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;
using SteelGrades = Reacao.Catalogs.Materials.SteelGrades;

namespace Reacao.Connections.Tests;

/// <summary>Sacada: viga de borda na ponta do balanço e secundária contínua que segue em balanço através da principal. Geometria conferida à mão.</summary>
public class BalconyBeamTests
{
    private static Section P(string name) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == name).ToCoreSection();

    [Theory]
    [InlineData("W 250 x 25,3", false)] // b_f = 102 mm: os dois parafusos do assento ficariam a 42 mm
    [InlineData("W 360 x 44,6", true)]
    public void Viga_de_borda_de_mesa_estreita_liga_pela_alma_na_ponta_do_balanco(string edge, bool seated)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var tip = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, -1.5, 0, 3), tip, P("W 410 x 46,1"), steel));
        model.AddMember(new Member(2, tip, model.AddNode(3, 0, 5, 3), P(edge), steel) { ConnectionAtStart = EndConnection.Pinned });
        var c = Assert.Single(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections);
        Assert.Equal((1, 2, SupportFace.GirderWeb), (c.SupportingMember, c.SupportedMember, c.Face));
        if (seated)
        {
            Assert.Equal(nameof(ClassicTemplates.RunwaySeat), Assert.IsType<GenericConnection>(c).Template);
            return;
        }

        // A alma do balanço passa do nó meia mesa da viga de borda e mais 10 mm: a chapa e a mesa ficam cobertas.
        Assert.IsType<ShearPlateConnection>(c);
        Assert.Equal(0.102 / 2 + 0.010, ConnectionTemplates.ToGeneric(model, c).Operations.OfType<ExtendOperation>().Single(e => e.Member == 1).Distance, 1e-9);
    }

    [Fact]
    public void Secundaria_que_segue_em_balanco_ganha_uma_ligacao_rigida_so_para_os_dois_lados()
    {
        StructuralModel Model(EndConnection end)
        {
            var model = new StructuralModel();
            var steel = SteelGrades.MR250.ToCoreMaterial();
            var node = model.AddNode(1, 0, 0, 3);
            model.AddMember(new Member(1, model.AddNode(2, -3, 0, 3), node, P("W 410 x 46,1"), steel));
            model.AddMember(new Member(2, node, model.AddNode(3, 3, 0, 3), P("W 410 x 46,1"), steel));
            model.AddMember(new Member(3, model.AddNode(4, 0, -6, 3), node, P("W 250 x 25,3"), steel) { ConnectionAtEnd = end });
            model.AddMember(new Member(4, node, model.AddNode(5, 0, 1.5, 3), P("W 250 x 25,3"), steel) { ConnectionAtStart = end });
            return model;
        }

        var rigid = Model(EndConnection.Rigid);
        var c = Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(rigid, new ConnectionPreference()).Connections));
        Assert.Equal(nameof(ClassicTemplates.MomentBeamToBeam), c.Template);
        Assert.Equal(new[] { 3, 4 }, c.OtherMembers!.Append(c.SupportedMember).Order());
        // Parafusos da mesa de 102 mm: 22 mm a cada borda (Tabela 16) e 58 mm entre eles, acima de 2,7·16 = 43 mm.
        Assert.Equal(4, c.Operations.OfType<BoltOperation>().Count(b => b.Layout is { Rows: 2, Columns: 3 } && Math.Abs(b.Layout.Pitch - 0.058) < 1e-9));
        // Já gravada, não volta a ser proposta para a viga do outro lado.
        Assert.Empty(ConnectionGenerator.GeneratePreferred(rigid.WithConnections([c]), new ConnectionPreference()).Connections);
        Assert.Single(ConnectionChoices.CopyTo(rigid, nameof(ClassicTemplates.MomentBeamToBeam), [new(1, 1, 3, SupportFace.GirderWeb), new(1, 1, 4, SupportFace.GirderWeb)]));
        // Articuladas: uma chapa de cada lado, como antes.
        Assert.Equal(2, ConnectionGenerator.GeneratePreferred(Model(EndConnection.Pinned), new ConnectionPreference()).Connections.OfType<ShearPlateConnection>().Count());
    }

    [Theory]
    [InlineData("W 310 x 32,7", "W 310 x 32,7", 2)] // mesma altura da principal: chapas por fora em cima e embaixo
    [InlineData("W 410 x 46,1", "W 250 x 25,3", 1)] // mais baixa, com o topo no nível: por fora só em cima, e a de baixo atravessa a alma
    public void Secundaria_em_balanco_com_o_topo_no_nivel_da_principal(string girder, string secondary, int over)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        // Vigas lançadas pelo topo, como vêm do Revit.
        var top = new SectionPlacement { Point = InsertionPoint.TopCenter };
        model.AddMember(new Member(1, model.AddNode(2, -3, 0, 3), node, P(girder), steel) { Placement = top });
        model.AddMember(new Member(2, node, model.AddNode(3, 3, 0, 3), P(girder), steel) { Placement = top });
        model.AddMember(new Member(3, model.AddNode(4, 0, -6, 3), node, P(secondary), steel) { Placement = top });
        model.AddMember(new Member(4, node, model.AddNode(5, 0, 1.5, 3), P(secondary), steel) { Placement = top });
        var c = ClassicTemplates.MomentBeamToBeam(model, 1, 1, 1, 3, 4, 0.0095, 0.016);
        model.Connections = [c];
        Assert.Empty(ConnectionInterference.Find(model));
        // A de cima encosta por fora, no nível 3,00 m: meia mesa da principal, 10 mm e 40 + 2·70 + 40 mm de cada lado.
        var plates = c.Operations.OfType<PlateOperation>().Where(o => o.At.Plane == PartPlane.XY)
            .Select(o => ConnectionGeometry.Plates(model, c).Single(x => x.Part == o.Id).Faces.SelectMany(f => f).ToList()).ToList();
        Assert.Equal(over == 2 ? 2 : 3, plates.Count);
        var upper = plates.MaxBy(f => f.Max(v => v.Z))!;
        Assert.Equal(3, upper.Min(v => v.Z), 1e-9);
        Assert.Equal((over == 2 ? 0.102 : 0.140) / 2 + 0.010 + 0.220, upper.Max(v => v.Y), 1e-9);
        // Embaixo, na face de fora da mesa da secundária (d = 313 ou 257 mm).
        Assert.Equal(3 - (over == 2 ? 0.313 : 0.257), plates.MinBy(f => f.Min(v => v.Z))!.Max(v => v.Z), 1e-9);
        Assert.Equal(2 * over, c.Operations.OfType<CopeOperation>().Count());

        // Negativo de 25 kN·m do balanço, em equilíbrio através da principal: a proposta escolhe esta ligação e ela atende.
        var forces = new Balance(25, 20);
        model.Connections = [];
        var chosen = Assert.IsType<GenericConnection>(Assert.Single(ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken).Connections, x => x.Node == 1));
        Assert.Equal((nameof(ClassicTemplates.MomentBeamToBeam), 2 * over), (chosen.Template, chosen.Operations.OfType<CopeOperation>().Count()));
        model.Connections = [chosen];
        var check = ConnectionChecks.Run(model, forces).Single();
        Assert.True(check.Trail!.Verdict!.Ok, $"{check.Problem} {check.Trail.Verdict.Utilization}");
    }

    /// <summary>As secundárias 3 (do apoio ao nó) e 4 (balanço) com o mesmo negativo no nó 1, e a principal sem esforços.</summary>
    private sealed class Balance(double m, double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int id, string combination) => id switch
        {
            3 => [new(0, 0, 0, v, 0, 0, 0), new(6, 0, 0, -v, 0, -m, 0)],
            4 => [new(0, 0, 0, v, 0, -m, 0), new(1.5, 0, 0, 0, 0, 0, 0)],
            _ => [new(0, 0, 0, 0, 0, 0, 0), new(3, 0, 0, 0, 0, 0, 0)],
        };
    }

    [Fact]
    public void Viga_do_outro_lado_entra_na_verificacao_da_ligacao_de_duas_vigas()
    {
        // Chapa passante com 60 kN na viga 3 e 90 kN na 4: antes a malha só recebia a 3, e a 4 "atendia" sem conta.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, -3, 0, 3), node, P("W 410 x 46,1"), steel));
        model.AddMember(new Member(2, node, model.AddNode(3, 3, 0, 3), P("W 410 x 46,1"), steel));
        model.AddMember(new Member(3, node, model.AddNode(4, 0, -6, 3), P("W 250 x 25,3"), steel) { ConnectionAtStart = EndConnection.Pinned });
        model.AddMember(new Member(4, node, model.AddNode(5, 0, 6, 3), P("W 250 x 25,3"), steel) { ConnectionAtStart = EndConnection.Pinned });
        var c = ClassicTemplates.ThroughPlate(model, 1, 1, 1, 3, 4);
        model.Connections = [c];
        var forces = new Shears(60, 90);
        Assert.Equal(new[] { 1, 3, 4 }, ConnectionForces.At(model, forces, c, ForceFilter.All).Select(e => e.Member).Distinct().Order());
        var sets = ConnectionSizing.GoverningLoadSets(model, forces, c);
        Assert.Equal(90, sets.SelectMany(s => s.Loads).Where(l => l.Member == 4).Max(l => l.Force.Length), 1e-9);
        double Use(double other)
        {
            var f = new Shears(60, other);
            return ConnectionChecks.Run(model, f).Single().Trail!.Verdict!.Utilization;
        }

        Assert.True(Use(90) > 1.3 * Use(60), $"{Use(90)} {Use(60)}");
    }

    /// <summary>Cortante nas pontas das vigas 3 e 4 no nó 1.</summary>
    private sealed class Shears(double a, double b) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int id, string combination)
        {
            var v = id switch { 3 => a, 4 => b, _ => 0 };
            return [new(0, 0, 0, v, 0, 0, 0), new(6, 0, 0, -v, 0, 0, 0)];
        }
    }

    [Fact]
    public void Pilar_que_nasce_em_viga_continua_ganha_a_chapa_na_mesa_dela()
    {
        StructuralModel Model(EndConnection foot)
        {
            var model = new StructuralModel();
            var steel = SteelGrades.MR250.ToCoreMaterial();
            var node = model.AddNode(1, 0, 0, 3);
            model.AddMember(new Member(1, model.AddNode(2, -3, 0, 3), node, P("W 530 x 66,0"), steel));
            model.AddMember(new Member(2, node, model.AddNode(3, 3, 0, 3), P("W 530 x 66,0"), steel));
            model.AddMember(new Member(3, node, model.AddNode(4, 0, 0, 6), P("W 200 x 35,9"), steel) { ConnectionAtStart = foot });
            model.AddMember(new Member(4, node, model.AddNode(5, 0, 6, 3), P("W 310 x 38,7"), steel) { ConnectionAtStart = EndConnection.Pinned });
            return model;
        }

        var made = ConnectionGenerator.GeneratePreferred(Model(EndConnection.Rigid), new ConnectionPreference()).Connections;
        Assert.Equal(2, made.Count);
        var rigid = Assert.IsType<GenericConnection>(Assert.Single(made, c => c.SupportedMember == 3));
        Assert.Equal((nameof(ClassicTemplates.ExtendedEndPlate), 1, SupportFace.ColumnFlange), (rigid.Template, rigid.SupportingMember, rigid.Face));
        // A chapa encosta na mesa de cima da viga (d = 525 mm) e a secundária chega na alma.
        var model = Model(EndConnection.Rigid);
        Assert.Equal(3 + 0.525 / 2, ConnectionGeometry.Plates(model, rigid).Where(p => p.Part == rigid.Operations.OfType<PlateOperation>().First().Id).SelectMany(p => p.Faces).SelectMany(f => f).Min(v => v.Z), 1e-3);
        Assert.Equal((1, SupportFace.GirderWeb), made.Where(c => c.SupportedMember == 4).Select(c => (c.SupportingMember, c.Face)).Single());

        Assert.IsNotType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(Model(EndConnection.Pinned), new ConnectionPreference()).Connections, c => c.SupportedMember == 3));
    }
}
