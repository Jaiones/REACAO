using System.Globalization;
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
}
