using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;
using SteelGrades = Reacao.Catalogs.Materials.SteelGrades;

namespace Reacao.Connections.Tests;

/// <summary>
/// Viga secundária recortada na alma da principal. Limites de estabilidade do SCI P358 (os mesmos da publicação europeia "Steel
/// Buildings in Europe", parte 5, 2.2.3): d_n ≤ h/2 com um recorte e h/5 com dois; ℓ_n ≤ h com h/t_w até 54,3 (f_y 275) ou 48,0 (355).
/// </summary>
public class BeamNotchTests
{
    private static StructuralModel Model(string girder, string secondary, InsertionPoint at = InsertionPoint.Centroid)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        Section P(string name) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == name).ToCoreSection();
        var place = at == InsertionPoint.Centroid ? null : new SectionPlacement { Point = at };
        model.AddMember(new Member(1, model.AddNode(2, -6, 0, 3), node, P(girder), steel) { Placement = place });
        model.AddMember(new Member(2, node, model.AddNode(3, 6, 0, 3), P(girder), steel) { Placement = place });
        model.AddMember(new Member(3, node, model.AddNode(4, 0, 6, 3), P(secondary), steel) { ConnectionAtStart = EndConnection.Pinned, Placement = place });
        return model;
    }

    private static ShearPlateConnection Plate(StructuralModel model) => ConnectionDefaults.ShearPlate(model, 1, 1, 1, 3, SupportFace.GirderWeb);

    [Fact]
    public void Viga_da_mesma_altura_e_recortada_em_cima_e_embaixo()
    {
        // VS 450 x 51 nas duas: d = 450, b_f = 200, t_f = 9,5, t_w = 6,3 mm.
        var model = Model("VS 450 x 51", "VS 450 x 51");
        var c = Plate(model);
        var notch = BeamNotch.Of(model, c)!;
        Assert.Equal((0.0195, 0.0195), (Math.Round(notch.Top, 6), Math.Round(notch.Bottom, 6)));
        Assert.Equal(0.09685, notch.Length, 1e-9);

        var trail = ConnectionChecks.Check(model, c, 80).Trail!;
        CalcStep Step(string id) => trail.All().Single(s => s.Id == id);
        // Conta à mão: h_n = 411 mm, W = 6,3·411²/6 = 177 367 mm³, M_Rd = W·250/1,1 = 40,31 kN·m; M = 80·(0,010 + 0,09685) = 8,548 kN·m.
        Assert.Equal(40.31, Step("ligacao.recorte.flexao").Value, 0.01);
        Assert.Equal(8.548 / 40.31, Step("ligacao.recorte.flexao").Verdict!.Utilization, 1e-3);
        // d/t_w = 71,4 > 54,3·√(275/250): ℓ_máx = 160000·(275/250)^1,5·450/71,43³ = 228 mm.
        Assert.Equal(0.228, Step("ligacao.recorte.estabilidade").Symbols.Single(s => s.Name == "ℓ_máx").Value, 1e-3);
        Assert.True(Step("ligacao.recorte.estabilidade").Verdict!.Ok);
        Assert.Contains(trail.All(), s => s.Title == "Viga recortada: colapso por rasgamento da alma");
        // A alma cortada vale na altura que sobra.
        var high = ConnectionChecks.Check(Model("VS 600 x 95", "VS 450 x 51"), c, 80).Trail!;
        CalcStep Web(CalcStep t) => t.All().Single(s => s.Title == "Cisalhamento da alma da viga");
        Assert.Equal(411.0 / 450, Web(trail).Value / Web(high).Value, 0.01);
        Assert.DoesNotContain(high.All(), s => s.Id.StartsWith("ligacao.recorte", StringComparison.Ordinal));

        // As cantoneiras levam as mesmas contas.
        Assert.Contains(ConnectionChecks.Check(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 3, SupportFace.GirderWeb), 80).Trail!.All(), s => s.Id == "ligacao.recorte.flexao");
    }

    [Fact]
    public void Topo_no_mesmo_nivel_recorta_so_em_cima()
    {
        Assert.Null(BeamNotch.Of(Model("VS 600 x 95", "VS 450 x 51"), Plate(Model("VS 600 x 95", "VS 450 x 51"))));
        var model = Model("VS 600 x 95", "VS 450 x 51", InsertionPoint.TopCenter);
        var notch = BeamNotch.Of(model, Plate(model))!;
        Assert.True(notch.Top > 0);
        Assert.Equal(0, notch.Bottom);
        var flexure = ConnectionChecks.Check(model, Plate(model), 80).Trail!.All().Single(s => s.Id == "ligacao.recorte.flexao");
        // O tê que sobra, conta à mão: mesa 200 × 9,5 e alma 6,3 até o recorte.
        double tf = 9.5, h = 450 - notch.Top * 1000, stem = h - tf, af = 200 * tf, aw = 6.3 * stem;
        var y = (af * tf / 2 + aw * (tf + stem / 2)) / (af + aw);
        var i = 200 * Math.Pow(tf, 3) / 12 + af * Math.Pow(y - tf / 2, 2) + 6.3 * Math.Pow(stem, 3) / 12 + aw * Math.Pow(tf + stem / 2 - y, 2);
        Assert.Equal(i / (h - y) * 250 / 1.1 / 1e6, flexure.Value, 1e-3);
    }

    [Fact]
    public void O_desenho_recorta_as_mesas_e_elas_nao_cruzam_a_principal()
    {
        var model = Model("VS 450 x 51", "VS 450 x 51");
        var g = ConnectionTemplates.ToGeneric(model, Plate(model));
        Assert.Equal(2, g.Operations.OfType<CopeOperation>().Count());
        var beam = ConnectionGeometry.Members(model, g).Single(s => s.Part == -3).Faces.SelectMany(f => f).ToList();
        // Viga ao longo de +y: até a ponta da mesa da principal (100 mm), nada além de ±205,5 mm do eixo.
        Assert.All(beam.Where(p => p.Y < 0.100), p => Assert.InRange(Math.Abs(p.Z - 3), 0, 0.2056));
        Assert.Contains(beam, p => Math.Abs(p.Z - 3) > 0.224);
    }

    [Fact]
    public void Recorte_fundo_demais_reprova()
    {
        // Mesa grossa na principal e viga baixa: o recorte passa de d/5.
        var deep = new BeamNotch(0.10, 0.10, 0.10);
        var root = new CalcStep { Id = "x", Title = "x" };
        deep.Add(root, 0.450, 0.200, 0.0095, 0.0063, new(250e3, 400e3, 200e6), Plate(Model("VS 450 x 51", "VS 450 x 51")).Bolts, 50, 0.010);
        Assert.False(root.Steps.Single(s => s.Id == "ligacao.recorte.estabilidade").Verdict!.Ok);
    }
}
