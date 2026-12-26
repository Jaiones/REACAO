using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Quantities;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Planilha do aço por perfil conferida com o modelo (pedido do coordenador, 25/12): a massa por seção é A·L·γ/g somada
/// à mão, a lista de peças soma a mesma massa e a linha "total" da planilha é a soma das linhas.
/// </summary>
public sealed class QuantityTotalsTests
{
    [Fact]
    public void Steel_by_profile_totals_match_the_model()
    {
        var steel = new Material("ASTM A572 Gr.50", 200e6, 77, 77e6) { Kind = MaterialKind.Steel };
        var concrete = new Material("C30", 27e6, 25) { Kind = MaterialKind.CastInPlaceConcrete };
        var w = new Section("W 310 x 32,7", 42.1e-4, 6570e-8, 192e-8, 4.65e-8);
        var u = new Section("U 152 x 12,2", 15.5e-4, 546e-8, 28.8e-8, 1.9e-8);
        var r = new Section("20x50", 0.1, 2.08e-3, 3.33e-4, 1e-3);
        var m = new StructuralModel();
        for (var i = 0; i < 6; i++)
            m.AddNode(i + 1, i * 3.0, 0, 0);
        m.AddNode(10, 0, 0, 4.5);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), w, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), w, steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), u, steel));
        m.AddMember(new Member(4, m.GetNode(4), m.GetNode(6), u, steel));
        m.AddMember(new Member(5, m.GetNode(1), m.GetNode(10), r, concrete));

        var lines = Quantities.Of(m.Members);
        var g = Quantities.Gravity;
        // À mão: W 2 × 3 m, U 3 m + 6 m, concreto 4,5 m.
        Assert.Equal(42.1e-4 * 6 * 77 / g * 1000, lines.Single(l => l.Section == w.Name).Mass, 9);
        Assert.Equal(15.5e-4 * 9 * 77 / g * 1000, lines.Single(l => l.Section == u.Name).Mass, 9);
        Assert.Equal(0.1 * 4.5, lines.Single(l => l.Section == r.Name).ConcreteVolume, 12);
        Assert.Equal((42.1e-4 * 6 + 15.5e-4 * 9) * 77 / g * 1000, Quantities.SteelMass(m.Members), 9);

        // A lista de peças (corte e compra) soma a mesma massa que a tabela por perfil.
        var pieces = Quantities.Pieces(m.Members);
        Assert.Equal(lines.Sum(l => l.Mass), pieces.Sum(p => p.Mass), 9);
        Assert.Equal(2, pieces.Single(p => p.Section == w.Name).Count);

        // A linha "total" da planilha é a soma das linhas da tabela por perfil.
        var csv = QuantitiesCsv.Write(lines, ConnectionQuantities.Of(m), pieces);
        var table = csv.Split('#', StringSplitOptions.RemoveEmptyEntries)[0].Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(x => x.Split(';')).ToList();
        var br = CultureInfo.GetCultureInfo("pt-BR");
        double N(string c) => c.Length == 0 ? 0 : double.Parse(c, br);
        var total = table.Single(x => x[0] == "total");
        foreach (var col in new[] { 3, 4, 5, 6 })
            Assert.Equal(table.Where(x => x[0] != "total").Sum(x => N(x[col])), N(total[col]), 4); // a planilha grava 10 algarismos
        Assert.Equal(lines.Sum(l => l.Mass), N(total[6]), 4);
    }

    [Fact]
    public void Planilha_traz_a_lista_de_fabricacao_por_ligacao_com_total()
    {
        var csv = QuantitiesCsv.Write([], new ConnectionTakeoff([], [], [], [], [new ConnectionLine(1, 2, 10, 4, 0, 1, 0.5), new ConnectionLine(2, 1, 5, 0, 4, 0.5, 0.25)]));
        var table = csv.Split('#')[^1].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith(" Ligações: lista de fabricação por ligação", table[0], StringComparison.Ordinal);
        Assert.Equal("total_ligacoes;3;15;4;4;1,5;0,75;15,75", table[^1]);
    }

    [Fact]
    public void Memorial_traz_a_lista_de_fabricacao_das_ligacoes()
    {
        var model = new StructuralModel();
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(Reacao.Catalogs.Profiles.ProfileCatalogs.Nbr5884.Name, d) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.Connections = [Reacao.Connections.Design.ConnectionDefaults.EndPlate(model, 1, 1, 1, 2)];

        var table = ProjectMemorial.Rates(model, null)!.Tables.Single(t => t.Title.StartsWith("Ligações: lista de fabricação", StringComparison.Ordinal));

        var line = ConnectionQuantities.Of(model).PerConnection!.Single();
        Assert.Equal(["1", "3", line.Bolts.ToString(CultureInfo.InvariantCulture), "0"], table.Rows[0].Take(4));
        Assert.Equal("Total", table.Rows[^1][0]);
    }
}