using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Avisos de montagem: folga para a chave em volta do parafuso e parafusos de ligações vizinhas.</summary>
public class ConnectionAssemblyTests
{
    private sealed class Forces(double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, v, 0, 0, 0), new SectionForces(6, 0, 0, v, 0, 0, 0) };
    }

    private static Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };

    /// <summary>Tamboli, 3. ed., item 1.2.7, Tab. 1.6 (folga usual mínima A): 1" para 5/8", 1 1/4" para 3/4", 1 7/16" para 1".</summary>
    [Theory]
    [InlineData(0.015875, 0.0254)]
    [InlineData(0.016, 0.03175)] // M16 vai à classe de cima (3/4")
    [InlineData(0.01905, 0.03175)]
    [InlineData(0.020, 0.034925)] // M20 vai à de 7/8"
    [InlineData(0.0254, 0.0365125)]
    [InlineData(0.036, 0.0486)] // acima de 1 1/4": 1,35·d
    public void Folga_da_chave_segue_a_tabela(double d, double a) => Assert.Equal(a, ConnectionAssembly.Required(d), 6);

    /// <summary>
    /// Duas cantoneiras L 76 × 8 com parafusos de 3/4": a 38 mm do canto, do eixo à face de dentro da outra aba ficam
    /// 38 − 8 = 30 mm, abaixo dos 31,75 mm da chave, dos dois lados (é a mesma conta na aba da viga e na do apoio); a
    /// 45 mm do canto ficam 37 mm. O aviso entra na trilha sem mudar o veredito.
    /// </summary>
    [Fact]
    public void Cantoneira_com_parafuso_perto_do_canto_avisa_a_chave()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, P("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 6, 0, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = EndConnection.Pinned });
        DoubleAngleConnection Angles(double fromToe)
        {
            var bolts = new BoltGroup(0.01905, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.040, fromToe);
            return new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.008, 0.230, "ASTM A36"), bolts, bolts);
        }

        var tight = Angles(0.038);
        var found = ConnectionAssembly.Wrench(model, tight);
        Assert.NotEmpty(found);
        Assert.All(found, w => Assert.Equal(0.030, w.Free, 0.0015));
        Assert.All(found, w => Assert.Equal(0.03175, w.Required, 6));
        Assert.Empty(ConnectionAssembly.Wrench(model, Angles(0.031)));
        Assert.Empty(ConnectionAssembly.Wrench(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2)));

        model.Connections = [tight];
        var trail = Assert.Single(ConnectionChecks.Run(model, new Forces(40))).Trail!;
        var warning = Assert.Single(trail.Steps, s => s.Id.StartsWith("montagem.chave.", StringComparison.Ordinal));
        Assert.Null(warning.Verdict);
        model.Connections = [Angles(0.031)];
        var clean = Assert.Single(ConnectionChecks.Run(model, new Forces(40))).Trail!;
        Assert.DoesNotContain(clean.Steps, s => s.Id.StartsWith("montagem.", StringComparison.Ordinal));
        Assert.Equal(clean.Verdict!.Ok, trail.Verdict!.Ok);
    }

    /// <summary>
    /// Viga mestra com duas vigas de alturas diferentes chegando dos dois lados da alma, cada uma com cantoneiras: os
    /// parafusos das duas no apoio atravessam a mesma alma em alturas diferentes, a menos de 3·d um do outro. Com duas
    /// vigas iguais os furos coincidem (o mesmo parafuso serve às duas) e não há aviso.
    /// </summary>
    [Theory]
    [InlineData("VS 300 x 23", true)]
    [InlineData("VS 450 x 51", false)]
    public void Parafusos_das_duas_ligacoes_na_mesma_alma_perto_demais_avisam(string other, bool crowded)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, -6, 0, 3), node, P("VS 600 x 95"), steel));
        model.AddMember(new Member(2, node, model.AddNode(3, 6, 0, 3), P("VS 600 x 95"), steel));
        model.AddMember(new Member(3, node, model.AddNode(4, 0, 6, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = EndConnection.Pinned });
        model.AddMember(new Member(4, node, model.AddNode(5, 0, -6, 3), P(other), steel) { ConnectionAtStart = EndConnection.Pinned });
        model.Connections = [ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 3, SupportFace.GirderWeb), ConnectionDefaults.DoubleAngle(model, 2, 1, 1, 4, SupportFace.GirderWeb)];

        var found = ConnectionAssembly.Crowding(model);
        if (!crowded)
        {
            Assert.Empty(found);
            return;
        }

        var x = Assert.Single(found);
        Assert.Equal((1, 2), (x.ConnectionA, x.ConnectionB));
        Assert.True(x.Distance < x.Required);
        var trails = ConnectionChecks.Run(model, new Forces(40));
        Assert.All(trails, r => Assert.Contains(r.Trail!.Steps, s => s.Id.StartsWith("montagem.vizinha.", StringComparison.Ordinal)));
    }
}
