using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Geração automática: vigas no pilar (mesa e alma) e viga secundária na viga principal.</summary>
public class ConnectionGeneratorTests
{
    internal static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var column = Profile("CS 300 x 62");
        var beam = Profile("VS 450 x 51");
        // Vigas semirrígidas no apoio: o modelo não decide e vale a escolha articulada/rígida do usuário.
        var spring = new EndConnection(My: 1e4, Mz: 1e4);
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), n1, column, steel));
        model.AddMember(new Member(7, n1, model.AddNode(11, 0, 0, 6), column, steel)); // o pilar passa pelo nó
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), beam, steel) { ConnectionAtStart = spring });
        model.AddMember(new Member(3, n1, model.AddNode(3, 0, 6, 3), beam, steel) { ConnectionAtStart = spring });

        // Viga principal 4–5 ao longo de X, contínua no nó 4; viga secundária 6 ao longo de Y.
        var n4 = model.AddNode(4, 3, 10, 3);
        model.AddMember(new Member(4, model.AddNode(5, 0, 10, 3), n4, beam, steel));
        model.AddMember(new Member(5, n4, model.AddNode(6, 6, 10, 3), beam, steel));
        model.AddMember(new Member(6, n4, model.AddNode(7, 3, 16, 3), beam, steel) { ConnectionAtStart = spring });
        return model;
    }

    [Fact]
    public void Gera_no_pilar_e_na_viga_principal_e_agrupa_as_iguais()
    {
        var model = Model();
        var g = ConnectionGenerator.Generate(model);
        Assert.Equal(3, g.Connections.Count);
        Assert.All(g.Connections, c => Assert.IsType<ShearPlateConnection>(c));
        Assert.Equal(new[] { 1, 2, 3 }, g.Connections.Select(c => c.Id));

        var onColumn = g.Connections.Where(c => c.Node == 1).ToList();
        Assert.Equal(new[] { 2, 3 }, onColumn.Select(c => c.SupportedMember));
        Assert.All(onColumn, c => Assert.Equal(1, c.SupportingMember));
        Assert.Equal(2, onColumn.Select(c => c.Face).Distinct().Count()); // uma na mesa, outra na alma

        var secondary = Assert.Single(g.Connections, c => c.Node == 4);
        Assert.Equal(6, secondary.SupportedMember);
        Assert.Equal(SupportFace.GirderWeb, secondary.Face);
        Assert.Equal(4, secondary.SupportingMember);

        // Mesmos perfis, mas faces diferentes: três grupos.
        Assert.Equal(3, g.Groups.Count);

        // O modelo com as ligações não gera de novo; os números continuam depois dos existentes.
        model.Connections = g.Connections;
        Assert.Empty(ConnectionGenerator.Generate(model).Connections);
    }

    [Fact]
    public void Tipo_escolhido_vale_para_todos()
    {
        var g = ConnectionGenerator.Generate(Model(), ConnectionKind.EndPlate);
        Assert.All(g.Connections.Where(c => c.Face != SupportFace.GirderWeb), c => Assert.IsType<EndPlateConnection>(c));
        Assert.IsType<ShearPlateConnection>(Assert.Single(g.Connections, c => c.Face == SupportFace.GirderWeb));
    }

    [Fact]
    public void So_nos_nos_escolhidos()
    {
        var g = ConnectionGenerator.Generate(Model(), nodes: new HashSet<int> { 1 });
        Assert.Equal(2, g.Connections.Count);
        Assert.All(g.Connections, c => Assert.Equal(1, c.Node));
        Assert.Equal(new[] { 1, 2 }, g.Connections.Select(c => c.Id));
    }
}

/// <summary>Bases nos apoios e emendas entre barras alinhadas do mesmo perfil.</summary>
public class ConnectionGeneratorBaseAndSpliceTests
{
    [Fact]
    public void Gera_base_no_apoio_e_emenda_quando_pedida()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var column = new Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, n1, n2, column, steel));
        model.AddMember(new Member(2, n2, model.AddNode(3, 0, 0, 6), column, steel));
        model.AddSupport(Support.Fixed(n1));

        var plain = ConnectionGenerator.Generate(model);
        var b = Assert.IsType<ColumnBaseConnection>(Assert.Single(plain.Connections));
        Assert.Equal((1, 1, 0), (b.Node, b.Column, b.SupportingMember));
        Assert.Equal(0.3 + 0.05 - 0.08, b.A2, 1e-12); // b_f = 300 mm

        var all = ConnectionGenerator.Generate(model, splices: true);
        Assert.Equal(2, all.Connections.Count);
        var s = Assert.IsType<SpliceConnection>(all.Connections[1]);
        Assert.Equal((2, 1, 2), (s.Node, s.MemberA, s.MemberB));
        Assert.Equal(0.0095, s.FlangePlate.Thickness, 1e-12); // t_f do CS 300 × 62
        Assert.Null(SpliceDesign.Check(model, s, 0, 50, 50).Problem);

        // As duas barras na mesma peça: o perfil passa contínuo pelo nó e não leva emenda.
        model.SetPiece(new MemberPiece("Pilar", [1, 2]));
        Assert.IsType<ColumnBaseConnection>(Assert.Single(ConnectionGenerator.Generate(model, splices: true).Connections));
    }

    /// <summary>
    /// Apoio que só trava o deslocamento lateral (travamento fora do plano, como nos nós da tesoura do galpão de Pinheiro,
    /// Estruturas metálicas, 2ª ed., 2005, cap. 11) não leva base; com o vertical preso ou em mola, leva.
    /// </summary>
    [Fact]
    public void Apoio_so_lateral_nao_vira_base()
    {
        static IReadOnlyList<SteelConnection> Generate(Func<Node, Support> of)
        {
            var model = new StructuralModel();
            var steel = SteelGrades.MR250.ToCoreMaterial();
            var column = new Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
            var n1 = model.AddNode(1, 0, 0, 0);
            model.AddMember(new Member(1, n1, model.AddNode(2, 0, 0, 3), column, steel));
            model.AddSupport(of(n1));
            return ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections;
        }

        Assert.DoesNotContain(Generate(n => new Support(n, [false, true, false, false, false, false])), c => c is ColumnBaseConnection);
        Assert.Contains(Generate(n => new Support(n, [false, true, false, false, false, false], [0, 0, 5e4, 0, 0, 0])), c => c is ColumnBaseConnection);
    }

    [Fact]
    public void So_gera_ligacoes_classicas()
    {
        // No nó 1 do pilar: diagonal articulada, terça e viga sem perfil de catálogo; nenhuma ganha ligação.
        var model = ConnectionGeneratorTests.Model();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var beam = model.Members.First(m => m.Id == 2).Section;
        var n1 = model.Nodes.First(n => n.Id == 1);
        model.AddMember(new Member(20, n1, model.AddNode(20, -6, 0, 3), beam, steel, MemberBehavior.Truss));
        model.AddMember(new Member(21, n1, model.AddNode(21, -6, -6, 3), beam, steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        model.AddMember(new Member(22, n1, model.AddNode(22, 0, -6, 3), new Section("tubo", 0.002, 1e-6, 1e-6, 1e-6), steel));
        var g = ConnectionGenerator.Generate(model);
        Assert.Equal(new[] { 2, 3, 6 }, g.Connections.Select(c => c.SupportedMember).Order());

        // Viga mais larga (CS 450 × 144, b_f 450) que o vão entre as mesas do pilar CS 300 × 62 só entra pela mesa.
        var wide = new StructuralModel();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var top = wide.AddNode(1, 0, 0, 3);
        wide.AddMember(new Member(1, wide.AddNode(10, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        wide.AddMember(new Member(4, top, wide.AddNode(11, 0, 0, 6), Profile("CS 300 x 62"), steel));
        wide.AddMember(new Member(2, top, wide.AddNode(2, 6, 0, 3), Profile("CS 450 x 144"), steel));
        wide.AddMember(new Member(3, top, wide.AddNode(3, 0, 6, 3), Profile("CS 450 x 144"), steel));
        Assert.Equal(SupportFace.ColumnFlange, Assert.Single(ConnectionGenerator.Generate(wide).Connections).Face);
    }

    [Fact]
    public void No_topo_do_pilar_so_gera_chapa_de_extremidade_com_o_pilar_prolongado()
    {
        // Pilar que termina no nó (nó de pórtico na cobertura): com a viga no nível do eixo, a chapa ficaria metade acima
        // do pilar. Só a chapa de extremidade na mesa, com o pilar subindo até a borda de cima da chapa e chapa de topo.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var top = model.AddNode(1, 0, 0, 6);
        model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(2, 10, 0, 6), Profile("VS 450 x 51"), steel));
        var c = Assert.IsType<EndPlateConnection>(Assert.Single(ConnectionGenerator.Generate(model, ConnectionKind.ShearPlate).Connections, x => x.Node == 1));
        Assert.Equal(SupportFace.ColumnFlange, c.Face);

        var g = ConnectionTemplates.ToGeneric(model, c);
        Assert.Equal(c.Plate.Height / 2, Assert.Single(g.Operations.OfType<ExtendOperation>()).Distance);
        Assert.Single(g.Operations.OfType<StiffenerOperation>());
        // Nada acima do topo do pilar: a chapa de extremidade e a chapa de topo ficam até a ponta prolongada.
        var columnTop = ConnectionGeometry.Members(model, g).Single(p => p.Part == -1).Faces.SelectMany(f => f).Max(p => p.Z);
        Assert.Equal(6 + c.Plate.Height / 2, columnTop, 1e-9);
        Assert.All(ConnectionGeometry.Plates(model, g), p => Assert.True(p.Faces.SelectMany(f => f).Max(q => q.Z) <= columnTop + 1e-9));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("VS 400 x 49", true)]
    [InlineData("VS 250 x 27", false)]
    public void No_topo_do_pilar_a_viga_na_alma_ganha_ligacao_e_o_pilar_sobe_ate_cobri_la(string? onFlange, bool connects)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var top = model.AddNode(1, 0, 0, 6);
        model.AddMember(new Member(1, model.AddNode(10, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(2, 0, 10, 6), Profile("VS 450 x 51"), steel));
        if (onFlange is not null)
        {
            model.AddMember(new Member(3, top, model.AddNode(3, 10, 0, 6), Profile(onFlange), steel));
        }

        var skipped = new List<string>();
        var web = ConnectionGenerator.Generate(model, ConnectionKind.ShearPlate, false, null, s => skipped.Add(s.Reason)).Connections
            .SingleOrDefault(c => c.Node == 1 && c.SupportedMember == 2);
        Assert.Equal(connects, web is not null);
        if (web is null)
        {
            Assert.Contains(skipped, r => r.Contains("chapa de topo do pilar cortaria"));
            return;
        }

        Assert.Equal(SupportFace.ColumnWeb, web.Face);
        var g = ConnectionTemplates.ToGeneric(model, web);
        var columnTop = ConnectionGeometry.Members(model, g).Single(p => p.Part == -1).Faces.SelectMany(f => f).Max(p => p.Z);
        Assert.True(columnTop > 6);
        Assert.All(ConnectionGeometry.Plates(model, g).Concat(ConnectionGeometry.Bolts(model, g)),
            p => Assert.True(p.Faces.SelectMany(f => f).Max(q => q.Z) <= columnTop + 1e-9));
    }

    [Fact]
    public void No_pe_do_pilar_nao_gera_ligacao()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddMember(new Member(1, foot, model.AddNode(10, 0, 0, 6), Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, foot, model.AddNode(2, 10, 0, 0), Profile("VS 450 x 51"), steel));
        Assert.DoesNotContain(ConnectionGenerator.Generate(model, ConnectionKind.EndPlate).Connections, c => c.Node == 1);
    }
}
