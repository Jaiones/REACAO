using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// Pilarete sob pilar de aço com aterro (galpão da v1.0: sapata 1,35 × 1,25 × 0,40, pilar 55 × 43 cm, aterro 0,60 m,
// perfil de 13,3 × 20,7 cm). Contas fechadas de estática e as mínimas da NBR 6118:2023 (17.3.5.3.1 e 18.4).
public sealed class PedestalTests
{
    private static readonly Material Steel = new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };

    private static StructuralModel Model(double ap, double bp, double? fill = 0.6)
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 5);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.133, 0.207)), Steel)
        { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, ap, bp)], 1.35, 1.25, 0.4, 0.05, 25_000)
            { SoilPressure = 150, FillHeight = fill, Bars = [new("a", 0.010, 9, 0.15), new("b", 0.010, 9, 0.15)] }];
        return model;
    }

    [Fact]
    public void A_steel_column_wider_than_the_profile_over_fill_stands_on_a_pedestal()
    {
        Assert.Equal((0.6, false), Model(0.55, 0.43).Foundations[0].Pedestal(Model(0.55, 0.43)));
        // ap × bp do tamanho do perfil: sem pilarete, a placa fica enterrada.
        var buried = Model(0.207, 0.133);
        Assert.Equal((0.0, true), buried.Foundations[0].Pedestal(buried));
        // Sem aterro, nada.
        var bare = Model(0.55, 0.43, fill: null);
        Assert.Equal((0.0, false), bare.Foundations[0].Pedestal(bare));
    }

    [Fact]
    public void Loads_reach_the_footing_with_the_horizontal_lever_and_the_pedestal_weight()
    {
        var f = Model(0.55, 0.43).Foundations[0];
        IReadOnlyList<FoundationLoad> top = [new("S", false, 50, Ha: 10), new("U", true, 70, Ha: 14)];
        // Na mão: peso 25·0,55·0,43·0,60 = 3,5475 kN; Ma = 10·0,60 = 6 kN·m em serviço (o peso soma ao do solo, como N);
        // nas bielas do ELU 70 + 1,4·3,5475 e Ma = 14·0,60.
        IReadOnlyList<FoundationLoad> byHand = [new("S", false, 53.5475, 6, Ha: 10), new("U", true, 70 + 1.4 * 3.5475, 8.4, Ha: 14)];
        var withPedestal = FoundationDesigner.Check(f, _ => top, _ => (0, 0), pedestal: (0.6, false));
        var plain = FoundationDesigner.Check(f, _ => byHand, _ => (0, 0));
        foreach (var check in plain.Checks.Where(c => c.Id is "SOLO" or "BIELA_PILAR" or "TIRANTE"))
            Assert.Equal(check.Utilization, withPedestal.Checks.Single(c => c.Id == check.Id && c.Title == check.Title).Utilization, 9);
        Assert.Contains(withPedestal.Checks, c => c.Id == "PILARETE" && c.Ok);
    }

    [Fact]
    public void The_pedestal_weight_holds_the_footing_divided_by_1_2_against_overturning()
    {
        // N pequeno e H grande (NBR 6122:2019, 6.2.1.1.2: peso favorável ÷ 1,2). Sapata 25·1,35·1,25·0,40 = 16,875 kN;
        // aterro 18·0,60·(1,6875 − 0,2365) = 15,6708 kN; pilarete 3,5475 kN. Ma na base = 14·(0,60 + 0,40) = 14 kN·m.
        // u = ea/(a/2) = 2·14/1,35/(10 + 36,0933/1,2) = 0,51752 (com o pilarete a 1,4 em N daria 0,4928).
        var f = Model(0.55, 0.43).Foundations[0];
        var r = FoundationDesigner.Check(f, _ => [new("S", false, 10, Ha: 5), new("U", true, 10, Ha: 14)], _ => (0, 0), pedestal: (0.6, false));
        var u = 2 * 14 / 1.35 / (10 + (16.875 + 15.6708 + 3.5475) / 1.2);
        Assert.Equal(u, r.Checks.Single(c => c.Id == "TOMBAMENTO").Utilization, 4);
    }

    [Fact]
    public void Pedestal_bars_take_the_column_minimum_and_the_anchor_tension()
    {
        // 0,4 % de 55 × 43 cm = 9,46 cm²: 8 φ 12,5 (9,82 cm²) é o arranjo de menor área (12 φ 10 = 9,42 não chega).
        var (bars, minimum, ta, tb, _) = FoundationDesigner.PedestalBars(0.55, 0.43, 0.05, [new("U", true, -41)]);
        Assert.Equal(9.46e-4, minimum, 6);
        Assert.Equal((0.0125, 8), (bars.Diameter, bars.Count));
        // Só tração (chumbadores): metade em cada face, 20,5 kN.
        Assert.Equal(20.5, ta, 6);
        Assert.Equal(20.5, tb, 6);
        // φt 5 mm, s = min(20 cm, 43 cm, 12·1,25 = 15 cm).
        Assert.Equal((0.005, 0.15), (bars.StirrupDiameter, bars.StirrupSpacing));
        // Momento grande: a face pede mais que a mínima (T = 60/z com z = 0,55 − 2·(0,05 + 0,005) − φ).
        var (big, _, tBig, _, _) = FoundationDesigner.PedestalBars(0.55, 0.43, 0.05, [new("U", true, 0, Ma: 60)]);
        var one = Math.PI * big.Diameter * big.Diameter / 4;
        Assert.True((2 + big.AlongB) * one * 500e3 / 1.15 >= tBig);
        Assert.Equal(60 / (0.55 - 0.11 - big.Diameter), tBig, 6);
    }

    [Fact]
    public void Pedestal_bars_anchor_in_the_footing_with_the_hook()
    {
        // Conta da Testes para o galpão: φ12,5 em C25 com 60 kN numa face. fbd = 2,25·0,7·0,3·25^(2/3)/1,4 = 2,886 MPa,
        // ℓb = (0,0125/4)·434,8/2,886 = 0,471 m; com gancho (α = 0,7) e As,calc/As,ef = (60/43,48)/(3·1,227) = 0,375:
        // 0,124 m, abaixo do mínimo 0,3·ℓb = 0,141 m (9.4.2.5). Altura na sapata: 0,40 − 0,05 − 2·0,010 = 0,33 m.
        // Ma no topo para T = 60 kN: z = 0,55 − 2·(0,05 + 0,005) − 0,0125 = 0,4275 e N favorável = 3,5475/1,2.
        var f = Model(0.55, 0.43).Foundations[0];
        var ma = (60 + 3.5475 / 1.2 / 2) * 0.4275;
        var r = FoundationDesigner.Check(f, _ => [new("S", false, 0), new("U", true, 0, ma)], _ => (0, 0), pedestal: (0.6, false));
        var check = r.Checks.Single(c => c.Id == "ANCORAGEM_PILARETE");
        Assert.Equal(60, check.Trail.Symbols.Single(x => x.Name == "Tmáx").Value, 6);
        var lb = 0.0125 / 4 * 500e3 / 1.15 / (2.25 * 0.7 * 0.3 * Math.Pow(25, 2.0 / 3) / 1.4 * 1000);
        Assert.Equal(0.3 * lb, check.Trail.Symbols.Single(x => x.Name == "ℓb,nec").Value, 6);
        Assert.Equal(0.3 * lb / 0.33, check.Utilization, 6);
        Assert.True(check.Ok);
    }

    [Fact]
    public void Foundation_rebars_sit_below_the_pedestal_and_draw_its_bars()
    {
        var model = Model(0.55, 0.43);
        var r = ConcreteMemberDesigner.FoundationRebars(model, 1)!;
        // Malha na sapata, 0,60 + 0,40 abaixo do nó.
        Assert.All(r.Bars.Where(b => b.Mark is "F1.1" or "F1.2"), b => Assert.InRange(b.Points[1].Z, -1.0, -0.6 - 0.05));
        var verticals = r.Bars.Where(b => b.Mark == "F1.P").ToList();
        Assert.Equal(8, verticals.Count);
        Assert.All(verticals, b => Assert.Equal(-0.05, b.Points[^1].Z, 9));
        Assert.Single(r.Bars, b => b.Mark == "F1.PE" && b.Kind == RebarKind.Stirrup);
    }

    [Fact]
    public void Opening_warns_about_steel_columns_on_fill()
    {
        var fix = SafetyFixes.All.Single(f => f.Redo.StartsWith("fundações de pilar de aço com aterro", StringComparison.Ordinal));
        Assert.Single(fix.Targets(Model(0.55, 0.43)));
        Assert.Single(fix.Targets(Model(0.207, 0.133)));
        Assert.Empty(fix.Targets(Model(0.55, 0.43, fill: null)));
    }
}
