using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Quantitativo das ligações gravadas no modelo (5.3a).</summary>
public class ConnectionQuantitiesTests
{
    [Fact]
    public void Chapa_de_topo_soma_chapa_parafusos_e_solda()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        var ep = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var broken = new EndPlateConnection(2, ep.Node, 1, 99, ep.Face, ep.Plate, ep.Bolts, ep.FlangeWeld, ep.WebWeld); // barra fora do modelo: fica listada, sem contar
        model.Connections = [ep, broken];

        var q = ConnectionQuantities.Of(model);

        // Chapa de topo (largura × altura) e, no topo do pilar, a chapa de fechamento entre as mesas, de mesma espessura,
        // como enrijecedor dos dois lados da alma: (bf − tw) × (d − 2 tf). Massa = área × espessura × 7850 kg/m³.
        double D(string n) => ConnectionChecks.Dimension(model.Members.First(m => m.Id == 1), n)!.Value;
        var area = ep.Plate.Width * ep.Plate.Height + (D("bf") - D("tw")) * (D("d") - 2 * D("tf"));
        var plate = Assert.Single(q.Plates);
        Assert.Equal((ep.Plate.Thickness, 3), (plate.Thickness, plate.Count));
        Assert.Equal(area, plate.Area, 9);
        Assert.Equal(ep.Plate.Thickness * area * 7850, plate.Mass, 6);

        var bolts = Assert.Single(q.Bolts);
        Assert.Equal((ep.Bolts.Diameter, ep.Bolts.Grade, false, ep.Bolts.Count), (bolts.Diameter, bolts.Grade, bolts.Anchor, bolts.Count));

        // Solda: filete de pernas iguais, perna²/2 por metro de cordão.
        Assert.Equal(ep.FlangeWeld.Length + ep.WebWeld.Length, q.Welds.Sum(w => w.Length), 9);
        Assert.Equal(q.Welds.Sum(w => w.Leg * w.Leg / 2 * w.Length * 7850), q.Welds.Sum(w => w.Mass), 9);
        Assert.Equal(q.Plates.Sum(p => p.Mass) + q.Welds.Sum(w => w.Mass), q.SteelMass, 9);

        Assert.Equal(2, Assert.Single(q.Skipped).Connection);

        // Lista de fabricação por ligação: a única lida soma o mesmo que os totais.
        var line = Assert.Single(q.PerConnection!);
        Assert.Equal((1, 3, ep.Bolts.Count, 0), (line.Connection, line.Plates, line.Bolts, line.Anchors));
        Assert.Equal(q.SteelMass, line.Mass, 9);
        Assert.Equal(q.Welds.Sum(w => w.Length), line.WeldLength, 9);
    }
}
