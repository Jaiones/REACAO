using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Tabela das ligações do Reação para as ligações padrão do Revit (ADR 0165, integração nativa da ADR 0180).</summary>
public class RevitConnectionsTests
{
    [Fact]
    public void Chapa_de_cisalhamento_leva_tipo_barras_e_medidas()
    {
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.035, 0.040);
        var c = new ShearPlateConnection(1, 10, 3, 7, SupportFace.ColumnFlange, new ConnectionPlate(0.0095, 0.100, 0.220, "ASTM A36"), bolts, new FilletWeld(0.006, 0.220, 485e3));
        var s = RevitConnections.Map(new StructuralModel(), c);
        Assert.Equal(("Shear plate", 10, (string?)null), (s.RevitType, s.Node, s.Missing));
        Assert.Equal(new[] { 3, 7 }, s.Members);
        Assert.Equal((0.0095, 0.220, 0.019, 3.0, 0.006), (s.Values["plate.thickness"], s.Values["plate.height"], s.Values["bolt.diameter"], s.Values["bolt.rows"], s.Values["weld.leg"]));
        Assert.Equal("ASTM F3125 A325", s.Texts["bolt.grade"]);
    }

    [Fact]
    public void Base_com_dente_leva_as_medidas_e_o_filete_dele()
    {
        var model = new StructuralModel();
        var section = ProfileCatalogs.FindAll("W 200 x 26,6").First().ToCoreSection();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 5), section, new Material("Aço", 200e6, 77)));
        var s = RevitConnections.Map(model, new ColumnBaseConnection(1, 1, 1, 1, 4, 0.019, 0.04, 0.103, 0.025, "ASTM A36", "ASTM A36", 25e3) { ShearLug = new ShearLug(0.1, 0.133, 0.016) });
        Assert.Equal("Base plate", s.RevitType);
        // NBR 8800:2024, 6.2.6.2.2: na borda de 16 mm o filete vai até 14,5 mm, e aqui em milímetro inteiro.
        Assert.Equal((0.1, 0.133, 0.016, 0.014), (s.Values["lug.depth"], s.Values["lug.width"], s.Values["lug.thickness"], s.Values["lug.weld"]));
    }

    [Fact]
    public void Diagonal_gerada_vira_cartela_de_uma_diagonal_com_a_viga_primeiro()
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(ProfileShape.Angle, 60, 80, "b"));
        var c = Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference()).Connections.OfType<GenericConnection>(), x => x.SupportedMember == 3);
        var s = RevitConnections.Map(model, c);
        Assert.Equal("Gusset plate at one diagonal", s.RevitType);
        Assert.Equal(new[] { 2, 3 }, s.Members);
        Assert.True(s.Values["plate.thickness"] > 0 && s.Values["bolt.diameter"] > 0);
    }

    /// <summary>O Revit mede a chapa de topo pela face de cima da viga, e cada linha de parafusos vai com a altura dela.</summary>
    [Fact]
    public void Chapa_estendida_leva_quanto_passa_da_viga_e_a_altura_das_linhas()
    {
        var model = ClassicTemplatesTests.Top();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var v = RevitConnections.Map(model, c).Values;
        var depth = ConnectionChecks.Dimension(model.Members.Single(m => m.Id == 2), "d")!.Value;
        // A primeira linha fica a RowFromFlange da mesa, e a borda, a mais uma distância à ponta.
        Assert.Equal(v["bolt.1.z"] - depth / 2 + v["bolt.end"], v["plate.above"], 9);
        Assert.Equal(v["count.boltGroups"], v.Keys.Count(k => k.EndsWith(".z", StringComparison.Ordinal)));
    }

    /// <summary>Tubo na cartela: o tipo do Revit é o de tubo encaixado na cartela (capturas do Revit 2026 de 25/12), viga primeiro.</summary>
    [Fact]
    public void Diagonal_de_tubo_vira_tubo_na_cartela()
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(ProfileShape.CircularTube, 100, 150, "d"));
        var c = Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference()).Connections.OfType<GenericConnection>(), x => x.SupportedMember == 3);
        var s = RevitConnections.Map(model, c);
        Assert.Equal("Single tube brace gusset", s.RevitType);
        Assert.Equal(RevitConnections.BarsOf(s.RevitType!), s.Members.Count);
        Assert.True(RevitConnections.Guids.ContainsKey(s.RevitType!));
    }

    [Fact]
    public void Quatro_diagonais_vao_em_volta_do_no()
    {
        // O X com as pontas fora de ordem: 1 e 2 são opostas.
        var model = new StructuralModel();
        var steel = new Material("Aço", 200e6, 77);
        var section = new Section("S", 1e-3, 1e-6, 1e-6, 1e-8);
        var center = model.AddNode(1, 0, 0, 0);
        foreach (var (id, x, z) in new[] { (1, 1, 1), (2, -1, -1), (3, -1, 1), (4, 1, -1) })
            model.AddMember(new Member(id, center, model.AddNode(id + 1, x, 0, z), section, steel));
        var c = new GenericConnection(1, center.Id, 1, 2, SupportFace.ColumnFlange, [], otherMembers: [3, 4]) { Template = nameof(BracingTemplates.Crossing) };
        var s = RevitConnections.Map(model, c);
        Assert.Equal("Four diagonals - middle gusset plate", s.RevitType);
        var at = s.Members.ToList();
        Assert.Equal(2, Math.Abs(at.IndexOf(1) - at.IndexOf(2)));
        Assert.Equal(RevitConnections.BarsOf(s.RevitType!), s.Members.Count);
    }

    [Fact]
    public void Todo_tipo_da_tabela_tem_o_identificador_do_Revit()
    {
        Assert.All(RevitConnections.Table.Where(r => r.Revit is not null), r => Assert.True(RevitConnections.Guids.ContainsKey(r.Revit!), r.Revit));
        Assert.Equal(RevitConnections.Guids.Count, RevitConnections.Guids.Values.Distinct().Count());
    }

    [Fact]
    public void Modelos_sem_correspondente_dizem_por_que()
    {
        Assert.All(RevitConnections.Table, r => Assert.True(r.Revit is null != (r.Missing is null), r.Reacao));
        Assert.Equal(RevitConnections.Table.Count, RevitConnections.Table.Select(r => r.Reacao).Distinct().Count());
        var hand = new GenericConnection(5, 1, 2, 3, SupportFace.ColumnFlange, []);
        var s = RevitConnections.Map(new StructuralModel(), hand);
        Assert.Null(s.RevitType);
        Assert.Contains("à mão", s.Missing);
    }
}
