using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Catalogs.Sections;
using Reacao.Catalogs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Preferências do escritório na escolha das barras (espaçamento, camadas e taxa), em conta fechada sobre as regras da
/// ABNT NBR 6118:2023 (17.4.2.2, 18.3.2.2, 18.3.3.2, 18.4.3 e 20.1): nenhuma deixa a armadura abaixo da calculada.
/// </summary>
public sealed class BarPreferenceTests
{
    [Fact]
    public void Spacing_goes_down_to_the_multiple_and_never_above_what_the_calculation_allows()
    {
        var rule = new SpacingRule(0.025, 0.10, 0.20);
        Assert.Equal(0.175, rule.Round(0.199), 9);
        Assert.Equal(0.20, rule.Round(0.33), 9);
        Assert.Equal(0.09, rule.Round(0.097), 9); // múltiplo daria 7,5 cm, abaixo do mínimo: fica o cm inteiro que a conta permite
        Assert.Equal(0.05, rule.Round(0.03), 9);
        Assert.Equal(0.19, new SpacingRule().Round(0.199), 9); // padrão: cm inteiro, como antes
    }

    [Fact]
    public void Slab_takes_a_thicker_bar_to_keep_the_minimum_spacing()
    {
        // 4 cm²/m na laje de 12 cm: φ8 (0,503 cm²) daria 12,5 cm; com mínimo de 15 cm, φ10 (0,785 cm²) a 19,6 → 17,5 cm.
        Assert.Equal(new SlabLayer(0.008, 0.125), SlabDetailing.Choose(4e-4, 0.12, true, [0.008, 0.010], new(0.025, 0.10)));
        Assert.Equal(new SlabLayer(0.010, 0.175), SlabDetailing.Choose(4e-4, 0.12, true, [0.008, 0.010], new(0.025, 0.15)));
    }

    [Fact]
    public void Layer_preference_beats_the_smallest_area_only_when_some_bar_fits()
    {
        // 25 cm² em 20 cm de largura (livre 13 cm): sem preferência fica a menor área, em mais camadas que com ela.
        var free = BarChoice.ForArea(25e-4, 0.20, 0.03);
        var two = BarChoice.ForArea(25e-4, 0.20, 0.03, maxLayers: 2);
        Assert.True(two.Layers <= 2 && two.Area >= 25e-4);
        Assert.True(free.Layers > 2 && free.Area < two.Area);
        Assert.Equal(BarChoice.ForArea(40e-4, 0.12, 0.03).Area, BarChoice.ForArea(40e-4, 0.12, 0.03, maxLayers: 1).Area); // nenhuma cabe
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static (StructuralModel Model, Forces Forces) Beam(params (string Key, string Value)[] options)
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto, viga", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam }) { Options = options.ToDictionary(o => o.Key, o => o.Value) });
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0), new RectangleSection(0.20, 0.50).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("Concreto, viga"),
        });
        return (m, new Forces([new(0, 0, 0, 220, 0, 0, 0), new(3, 0, 0, 0, 0, 180, 0), new(6, 0, 0, -220, 0, 0, 0)]));
    }

    [Fact]
    public void Beam_stirrup_gets_thicker_to_respect_the_minimum_spacing_and_still_covers_the_shear()
    {
        var (plain, forces) = Beam();
        var (wide, _) = Beam((ConcreteCriteriaKeys.StirrupMinSpacing, "0.12"), (ConcreteCriteriaKeys.StirrupSpacingStep, "0.02"));
        var before = ConcreteMemberDesigner.DetailBeam(plain, 1, forces)!;
        var after = ConcreteMemberDesigner.DetailBeam(wide, 1, forces)!;
        Assert.True(before.Stirrups.Spacing < 0.12);
        Assert.True(after.Stirrups.Spacing >= 0.12 && after.Stirrups.Diameter > before.Stirrups.Diameter);
        Assert.Equal(0, Math.IEEERemainder(after.Stirrups.Spacing, 0.02), 9);
        var d = 0.50 - after.Cover - after.Stirrups.Diameter - 0.01;
        var need = Reacao.Codes.Concrete.Beams.BeamShear.ModelI(0.20, d, 220, new ConcreteDesignParameters(30)).AswPerS;
        Assert.True(2 * Math.PI * Math.Pow(after.Stirrups.Diameter, 2) / 4 / after.Stirrups.Spacing >= need);
        // As faixas do meio também seguem o múltiplo.
        Assert.All(ConcreteMemberDesigner.StirrupBands(after, 6, new ConcreteDesignParameters(30)), b => Assert.Equal(0, Math.IEEERemainder(b.Spacing, 0.02), 9));
    }

    [Fact]
    public void Strut_angle_takes_the_beam_to_shear_model_ii_in_the_check_the_stirrups_and_the_bar_cutoff()
    {
        // NBR 6118:2023, 17.4.2.3 (conferido com o exemplo de Bastos em BastosExamplesTests) e 17.5.1.5: mesmo θ nos dois.
        var (one, forces) = Beam();
        var (two, _) = Beam((ConcreteCriteriaKeys.StrutAngle, "30"));
        MemberCheck Shear(StructuralModel m) => Assert.Single(new ConcreteMemberDesigner().Check(m, forces)).Checks.Single(c => c.Id == "CORTANTE");
        double S(MemberCheck c, string name) => c.Trail.Symbols.Single(x => x.Name == name).Value;
        var (i, ii) = (Shear(one), Shear(two));
        Assert.Equal(("17.4.2.2", "17.4.2.3"), (i.Reference.Item, ii.Reference.Item));
        Assert.Equal(Math.Sin(Math.PI / 3), S(ii, "VRd2") / S(i, "VRd2"), 9); // sen 2θ
        Assert.True(S(ii, "Vc") < S(i, "Vc") && S(ii, "Asw/s") < 0.85 * S(i, "Asw/s"));

        var (d1, d2) = (ConcreteMemberDesigner.DetailBeam(one, 1, forces)!, ConcreteMemberDesigner.DetailBeam(two, 1, forces)!);
        Assert.True(d2.Stirrups.AreaPerLength < d1.Stirrups.AreaPerLength && d2.Result.Shift > d1.Result.Shift);
        Assert.True(d1.Result.Ok && d2.Result.Ok);
        var bands = ConcreteMemberDesigner.StirrupBands(d2, 6, new ConcreteDesignParameters(30));
        Assert.Equal(d2.Stirrups.Spacing, bands[0].Spacing, 9);
        // 45° no modelo II ainda reduz Vc com a cortante: não é o modelo I.
        Assert.True(S(Shear(Beam((ConcreteCriteriaKeys.StrutAngle, "45")).Model), "Asw/s") > S(i, "Asw/s"));
    }

    [Fact]
    public void Project_steel_ratio_fails_the_beam_before_the_code_limit()
    {
        var (model, forces) = Beam((ConcreteCriteriaKeys.MaxSteelRatio, "1"));
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, forces));
        var (flexure, ratio) = (r.Checks.Single(c => c.Id == "FLEXAO"), r.Checks.Single(c => c.Id == "TAXA_PROJETO"));
        Assert.Equal(4 * flexure.Utilization, ratio.Utilization, 6); // 1 % contra os 4 % da norma
        Assert.True(flexure.Utilization < 1 && ratio.Utilization > 1);
        Assert.DoesNotContain(Assert.Single(new ConcreteMemberDesigner().Check(Beam().Model, forces)).Checks, c => c.Id == "TAXA_PROJETO");
    }

    [Theory]
    [InlineData(ConcreteCriteriaKeys.StirrupSpacingStep, "0")]
    [InlineData(ConcreteCriteriaKeys.SlabMinSpacing, "0.5")]
    [InlineData(ConcreteCriteriaKeys.SlabMaxSpacing, "0.08")] // menor que o mínimo de 10 cm
    [InlineData(ConcreteCriteriaKeys.MaxLayers, "1.5")]
    [InlineData(ConcreteCriteriaKeys.SlabDeflection, "0")]
    [InlineData(ConcreteCriteriaKeys.LongTermLoadingMonths, "90")]
    [InlineData(ConcreteCriteriaKeys.FixedCreep, "-1")]
    [InlineData(ConcreteCriteriaKeys.SlabCrackingMoment, "0.3")]
    [InlineData(ConcreteCriteriaKeys.StockLength, "4")]
    [InlineData(ConcreteCriteriaKeys.BarLengthStep, "0.6")]
    [InlineData(ConcreteCriteriaKeys.SplitNegatives, "0.05")]
    [InlineData(ConcreteCriteriaKeys.SlabNegativeReach, "0.05")]
    [InlineData(ConcreteCriteriaKeys.SlabEdgeReach, "0.6")]
    [InlineData(ConcreteCriteriaKeys.StrutAngle, "25")]
    [InlineData(ConcreteCriteriaKeys.Redistribution, "0.7")]
    [InlineData(ConcreteCriteriaKeys.MaxSteelRatio, "5")]
    public void Invalid_value_is_refused(string key, string value) =>
        Assert.Contains(key, Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [key] = value })).Message);
}
