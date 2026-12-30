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
        // 25 cm² em 20 cm de largura (livre 13 cm): livre de camadas fica a menor área, em mais de duas; sem preferência, até duas.
        var free = BarChoice.ForArea(25e-4, 0.20, 0.03, maxLayers: 4);
        Assert.Equal(BarChoice.ForArea(25e-4, 0.20, 0.03, maxLayers: 2), BarChoice.ForArea(25e-4, 0.20, 0.03));
        var two = BarChoice.ForArea(25e-4, 0.20, 0.03, maxLayers: 2);
        Assert.True(two.Layers <= 2 && two.Area >= 25e-4);
        Assert.True(free.Layers > 2 && free.Area < two.Area);
        Assert.Equal(BarChoice.ForArea(40e-4, 0.12, 0.03).Area, BarChoice.ForArea(40e-4, 0.12, 0.03, maxLayers: 1).Area); // nenhuma cabe
    }

    [Fact]
    public void Beam_takes_the_least_steel_or_the_fewest_bars()
    {
        // 6,5 cm² em 25 cm (livre 18 cm), por contagem das bitolas de CA-50 numa camada: a menor área é 6 φ 12,5 (7,36 cm²)
        // contra 4 φ 16 (8,04), 3 φ 20 (9,42) e 2 φ 25 (9,82); mas 6 φ 12,5 pedem duas camadas, e fica 4 φ 16. Com menos barras, 2 φ 25.
        Assert.Equal(new ChosenBars(4, 0.016, 1), BarChoice.ForArea(6.5e-4, 0.25, 0.03));
        Assert.Equal(new ChosenBars(2, 0.025, 1), BarChoice.ForArea(6.5e-4, 0.25, 0.03, fewest: true));
    }

    [Fact]
    public void Beam_bars_in_two_layers_cover_the_moment_at_their_own_centre()
    {
        // 4 φ 20 em 20 cm, cobrimento 3 e estribo φ5: livre 13 cm, vão 1,2·19 = 22,8 mm, 3 por camada. Centro a
        // 3 + 0,5 + 1 + 4,28·1/4 = 5,57 cm da face, e não a 4,5.
        Assert.Equal(0.0557, BeamDetailing.FaceEdge(new(4, 0.020), 0.20, 0.03, 0.005), 6);
        Assert.Equal(0.045, BeamDetailing.FaceEdge(new(3, 0.020), 0.20, 0.03, 0.005), 6);

        // Equilíbrio da seção 20 × 50 de C30 (17.2.2): MRd = As·fyd·(d − y/2), y = As·fyd/(0,85·fcd·b), d até o centro das barras.
        var (fyd, fc) = (500_000 / 1.15, 0.85 * 30_000 / 1.4 * 0.20);
        double Resists(AdoptedBars bars) => bars.Area * fyd is var t ? t * (0.50 - BeamDetailing.FaceEdge(bars, 0.20, 0.03, 0.005) - t / fc / 2) : 0;
        foreach (var moment in new[] { 60.0, 100, 140, 160, 175, 185, 190 })
        {
            var (m, _) = Beam();
            var forces = new Forces([new(0, 0, 0, 40, 0, 0, 0), new(3, 0, 0, 0, 0, moment, 0), new(6, 0, 0, -40, 0, 0, 0)]);
            var detail = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
            Assert.True(Resists(detail.Bottom) >= moment - 1e-6, $"{moment}: {detail.Bottom}");
            Assert.Contains(detail.Result.Checks, k => k.Id == "AS_INFERIOR" && k.Ok);
        }

        // As mesmas 4 φ 20 gravadas para um momento entre a resistência com o d real e a do d de uma camada: reprova na verificação.
        var saved = new AdoptedBars(4, 0.020);
        var between = Resists(saved) + 1;
        var (model, _) = Beam();
        model.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(4, 0.020) }];
        var at = new Forces([new(0, 0, 0, 40, 0, 0, 0), new(3, 0, 0, 0, 0, between, 0), new(6, 0, 0, -40, 0, 0, 0)]);
        var result = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, at), model, at, []).Single();
        Assert.DoesNotContain(result.Checks, k => k.Id == "ARMADURA_ADOTADA" && k.Utilization > 1);
        Assert.InRange(result.Checks.Single(k => k.Id == "AS_INFERIOR").Utilization, 1.0001, 1.03);
        Assert.Equal(CheckStatus.Fails, result.Status);
    }

    [Fact]
    public void Beam_bars_count_the_tension_and_the_flange_like_the_check()
    {
        // T 20x60 mesa 80x12 com N = 100 kN de tração e momento positivo: as barras do detalhamento cobrem a As da verificação
        // (17.2.2: flexão com Ms = Md − N·ys mais N/fyd); antes ele olhava só o momento, na alma retangular.
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("T 20x60 mesa 80x12", out var tee));
        var m = new StructuralModel();
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0), tee!.ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        { Design = new MemberDesign { Role = MemberRole.Beam } });
        var forces = new Forces([new(0, 100, 0, 60, 0, 0, 0), new(3, 100, 0, 0, 0, 90, 0), new(6, 100, 0, -60, 0, 0, 0)]);
        var needed = new ConcreteMemberDesigner().Check(m, forces).Single().Checks.Single(c => c.Id == "FLEXAO").Trail.Symbols.Single(x => x.Name == "As").Value;
        var detail = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        Assert.True(detail.Bottom.Area * 1e4 >= needed - 0.1, $"{detail.Bottom} para {needed:0.00} cm²");
        Assert.All(detail.Result.Checks.Where(k => k.Id is "AS_INFERIOR" or "AS_SUPERIOR"), k => Assert.True(k.Ok, k.Id));
    }

    [Fact]
    public void Minimum_beam_steel_is_not_added_to_the_axial_tension()
    {
        // 20 × 50, C30, My = 20 kN·m e N = 10 kN de tração: As pela flexão mais N/fyd fica em 1,2 cm², abaixo da mínima de
        // 17.3.5.2.1 (0,15 % de 20 × 50 = 1,5 cm²). Vale a mínima, sem somar a ela os 0,23 cm² de N/fyd.
        var (m, _) = Beam();
        var forces = new Forces([new(0, 10, 0, 10, 0, 0, 0), new(3, 10, 0, 0, 0, 20, 0), new(6, 10, 0, -10, 0, 0, 0)]);
        var flexure = new ConcreteMemberDesigner().Check(m, forces).Single().Checks.Single(c => c.Id == "FLEXAO").Trail.Symbols;
        Assert.Equal(1.5, flexure.Single(x => x.Name == "As").Value, 2);
        Assert.Equal(flexure.Single(x => x.Name == "As,mín").Value, flexure.Single(x => x.Name == "As").Value, 6);
    }

    [Fact]
    public void Beam_office_choices_reach_the_skin_the_hangers_and_the_stirrup_bands()
    {
        // Viga 20 × 50 sem momento negativo. Pele com 0,10 % da alma por face (NBR 6118:2023, 17.3.5.2.3): 1,0 cm²; com φ 10
        // (0,785 cm²), 2 por face.
        var (plain, forces) = Beam();
        var (asked, _) = Beam((ConcreteCriteriaKeys.SkinHeight, "0.45"), (ConcreteCriteriaKeys.SkinDiameter, "0.01"),
            (ConcreteCriteriaKeys.HangerDiameter, "0.0063"), (ConcreteCriteriaKeys.StirrupSingleBand, "true"));
        int Skin(StructuralModel m) => ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars
            .Where(b => b.Kind == RebarKind.Longitudinal && Math.Abs(b.Points[b.Points.Count / 2].Z) < 0.12 && Math.Abs(b.Diameter - 0.010) < 1e-9).Sum(b => b.Count);
        Assert.Equal((0, 4), (Skin(plain), Skin(asked)));

        var (before, after) = (ConcreteMemberDesigner.DetailBeam(plain, 1, forces)!, ConcreteMemberDesigner.DetailBeam(asked, 1, forces)!);
        Assert.Null(before.Top);
        Assert.Equal(new AdoptedBars(2, 0.0063), after.Top);
        Assert.True(after.Result.Ok, string.Join(", ", after.Result.Checks.Where(c => !c.Ok).Select(c => c.Id)));

        var concrete = new ConcreteDesignParameters(30);
        Assert.True(ConcreteMemberDesigner.StirrupBands(before, 6, concrete).Count > 1);
        Assert.Equal([(0.0, 6.0, after.Stirrups.Spacing)], ConcreteMemberDesigner.StirrupBands(after, 6, concrete));
    }

    [Fact]
    public void Stirrup_zones_have_the_shortest_length_asked_for()
    {
        // Faixas de estribo da viga de 6 m: nas pontas pelo menos 1,20 m; com 2,50 m pedidos, o meio teria menos que isso e some.
        var (plain, forces) = Beam();
        var concrete = new ConcreteDesignParameters(30);
        IReadOnlyList<(double From, double To, double Spacing)> Bands(string? least) =>
            ConcreteMemberDesigner.StirrupBands(ConcreteMemberDesigner.DetailBeam(least is null ? plain : Beam((ConcreteCriteriaKeys.StirrupMinBand, least)).Item1, 1, forces)!, 6, concrete);
        Assert.Contains(Bands(null), b => b.To - b.From < 1.2 - 1e-9);
        Assert.Equal(3, Bands("1.2").Count);
        Assert.All(Bands("1.2"), b => Assert.True(b.To - b.From >= 1.2 - 1e-9));
        Assert.Single(Bands("2.5"));
    }

    [Fact]
    public void Stirrup_takes_the_next_diameter_to_reach_the_fraction_of_the_height()
    {
        // Mesma cortante: com 0,3·h = 15 cm pedidos, o φ sobe até o espaçamento chegar lá, com a área por metro que a conta pede (17.4.2.2).
        var forces = new Forces([new(0, 0, 0, 200, 0, 0, 0), new(3, 0, 0, 0, 0, 100, 0), new(6, 0, 0, -200, 0, 0, 0)]);
        AdoptedStirrups Of(params (string, string)[] options) => ConcreteMemberDesigner.DetailBeam(Beam(options).Item1, 1, forces)!.Stirrups;
        var (plain, asked) = (Of(), Of((ConcreteCriteriaKeys.StirrupHeightRatio, "0.3")));
        Assert.True(plain.Spacing < 0.14, plain.ToString());
        Assert.True(asked.Spacing >= 0.14 - 1e-9 && asked.Diameter > plain.Diameter && asked.Legs == plain.Legs, asked.ToString());
    }

    [Fact]
    public void Compression_steel_starts_at_the_diameter_asked_for()
    {
        // Balanço 14 × 50 com momento que pede armadura de compressão embaixo (17.2.2): as de baixo começam na bitola do critério.
        var forces = new Forces([new(0, 0, 0, 60, 0, -150, 0), new(3, 0, 0, 20, 0, -37, 0), new(6, 0, 0, 0, 0, 0, 0)]);
        ConcreteBeamDetail Of(params (string, string)[] options) => ConcreteMemberDesigner.DetailBeam(Beam(0.14, options).Item1, 1, forces)!;
        var (plain, asked) = (Of(), Of((ConcreteCriteriaKeys.CompressionDiameter, "0.016")));
        Assert.True(plain.Bottom.Diameter < 0.016, plain.Bottom.ToString());
        Assert.True(asked.Bottom.Diameter >= 0.016 - 1e-9 && asked.Bottom.Area >= plain.Bottom.Area * 0.8, asked.Bottom.ToString());
        // Sem compressão a pedir, nada muda.
        var light = new Forces([new(0, 0, 0, 30, 0, 0, 0), new(3, 0, 0, 0, 0, 40, 0), new(6, 0, 0, -30, 0, 0, 0)]);
        Assert.Equal(ConcreteMemberDesigner.DetailBeam(Beam(0.14).Item1, 1, light)!.Bottom,
            ConcreteMemberDesigner.DetailBeam(Beam(0.14, (ConcreteCriteriaKeys.CompressionDiameter, "0.016")).Item1, 1, light)!.Bottom);
    }

    [Fact]
    public void Top_bars_leave_the_gap_for_the_vibrator()
    {
        // 30 cm, cobrimento 3 e estribo φ5: livre 23 cm. φ16 com vão de 1,2·19 = 2,28 cm: 6 por camada (6·1,6 + 5·2,28 = 21,0). Com 6 cm
        // para o vibrador, 5 (5·1,6 + 3·2,28 + 6 = 20,8; com 6 daria 24,7).
        Assert.Equal((6, 5), (BarChoice.PerLayer(0.23, 0.016, 0.019), BarChoice.PerLayer(0.23, 0.016, 0.019, 0.06)));
        Assert.Equal(2, BarChoice.PerLayer(0.06, 0.016, 0.019, 0.06)); // estreita: ficam as dos cantos
        // Eixos dos cantos a 21,4 cm: três de um lado e duas do outro, a (21,4 − 7,6)/3 = 4,6 cm.
        Assert.Equal([0, 0.046, 0.092, 0.168, 0.214], Enumerable.Range(0, 5).Select(i => Math.Round(BarChoice.Place(i, 5, 0.214, 0.016, 0.06), 9)));
        Assert.Equal(0.107, BarChoice.Place(1, 3, 0.214, 0.016, 0.06), 9); // por igual já sobra 9,1 cm

        // As de cima no lugar, com a altura útil da segunda camada; as de baixo não mudam.
        var (plain, asked) = (Bars(), Bars((ConcreteCriteriaKeys.VibratorGap, "0.06")));
        Assert.True(Widest(plain) < 0.06 - 1e-6);
        Assert.True(Widest(asked) >= 0.06 - 1e-6);

        List<(double Y, double Z)> Bars(params (string Key, string Value)[] options)
        {
            var (model, _) = Beam(0.30, options);
            model.Reinforcements = [new MemberReinforcement(1) { Top = new BarSet(6, 0.016), Bottom = new BarSet(4, 0.016) }];
            var forces = new Forces([new(0, 0, 0, 5, 0, -120, 0), new(3, 0, 0, 0, 0, -110, 0), new(6, 0, 0, -5, 0, -120, 0)]);
            var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces, new AdoptedBars(4, 0.016), new AdoptedBars(6, 0.016))!;
            Assert.Equal(options.Length > 0 ? 0.06 : 0, detail.VibratorGap);
            Assert.Contains(detail.Result.Checks, k => k.Id == "AS_SUPERIOR" && k.Ok);
            return [.. ConcreteMemberDesigner.BeamRebars(model, 1, forces)!.Bars.Where(x => x.Kind == RebarKind.Longitudinal && x.Points.Max(p => p.Z) > 0.10)
                .Select(x => x.Points.MaxBy(p => p.Z)).Select(p => (p.Y, p.Z))];
        }

        static double Widest(List<(double Y, double Z)> bars)
        {
            Assert.Equal(6, bars.Count);
            var first = bars.Where(p => p.Z > bars.Max(q => q.Z) - 0.01).Select(p => p.Y).Order().ToList();
            return first.Zip(first.Skip(1), (a, b) => b - a - 0.016).Max();
        }
    }

    [Fact]
    public void Narrow_beam_covers_the_compression_steel_that_its_own_layers_ask_for()
    {
        // 14 cm, cobrimento 3 e estribo φ5: livre 7 cm, duas barras por camada até φ 12,5. 8 cm²: 7 φ 12,5 em 4 camadas, e não
        // 16 φ 8 (8,04 cm², a menor área) em 8.
        Assert.Equal(new ChosenBars(7, 0.0125, 4), BarChoice.ForArea(8e-4, 0.14, 0.03, diameters: [0.008, 0.010, 0.0125]));

        // Apoio de balanço 14 × 50: as camadas de cima baixam o d, a seção passa a pedir compressão embaixo (17.2.2) e mais
        // estribo (17.4.2.2). A escolha automática cobre as três com os centros reais das barras que ela pôs.
        for (var moment = 60; moment <= 180; moment += 10)
        {
            var (m, _) = Beam(0.14, (ConcreteCriteriaKeys.BarDiameters, "8;10;12.5"));
            var forces = new Forces([new(0, 0, 0, 150, 0, -moment, 0), new(3, 0, 0, 20, 0, -moment / 4.0, 0), new(6, 0, 0, 0, 0, 0, 0)]);
            var detail = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
            Assert.All(detail.Result.Checks.Where(k => k.Id is "AS_INFERIOR" or "AS_SUPERIOR" or "ESTRIBOS" or "ESPACAMENTO"),
                k => Assert.True(k.Ok, $"{moment}: {k.Id} {k.Provided:0.00} de {k.Required:0.00}, {detail.Bottom} e {detail.Top}"));
        }
    }

    // Tabela 13.4: 0,4 mm na classe I, 0,3 nas II e III, 0,2 na IV; o do projeto só vale para baixo.
    [Theory]
    [InlineData("1", null, 0.4)]
    [InlineData("1", "0.2", 0.2)]
    [InlineData("2", "0.4", 0.3)]
    [InlineData("4", "0.1", 0.1)]
    public void Crack_limit_is_the_smaller_of_the_code_and_the_project(string exposure, string? typed, double millimetres)
    {
        var options = new Dictionary<string, string> { [ConcreteCriteriaKeys.Exposure] = exposure };
        if (typed is not null)
            options[ConcreteCriteriaKeys.CrackLimit] = typed;
        Assert.Equal(millimetres / 1000, ConcreteCriteria.FromOptions(options).CrackWidthLimit, 9);
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static (StructuralModel Model, Forces Forces) Beam(params (string Key, string Value)[] options) => Beam(0.20, options);

    private static (StructuralModel Model, Forces Forces) Beam(double width, params (string Key, string Value)[] options)
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto, viga", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam }) { Options = options.ToDictionary(o => o.Key, o => o.Value) });
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0), new RectangleSection(width, 0.50).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            Criterion = new CriterionLink("Concreto, viga"),
        });
        return (m, new Forces([new(0, 0, 0, 220, 0, 0, 0), new(3, 0, 0, 0, 0, 180, 0), new(6, 0, 0, -220, 0, 0, 0)]));
    }

    [Theory]
    [InlineData(0.20, 0.40, 500, null, 4, 0.0125)]
    [InlineData(0.20, 0.40, 500, "true", 6, 0.010)]
    [InlineData(0.40, 1.00, 1000, null, 14, 0.0125)]
    public void Column_takes_the_fewest_bars_near_the_least_steel_and_the_sheet_shows_them(double b, double h, double nd, string? least, int count, double phi)
    {
        // NBR 6118:2023, As,mín = 0,4 % de Ac (17.3.5.3.1). 20 × 40: 3,2 cm²; 6 φ 10 = 4,71 é a menor área que atende e
        // 4 φ 12,5 = 4,91 passa 4 %, com duas barras a menos. 40 × 100: 16 cm²; o espaçamento pede 10 barras (18.4.2.2), e
        // 10 φ 16 = 20,1 passa 17 % de 14 φ 12,5 = 17,2: fica a mais leve.
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto, pilar", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Column })
        {
            Options = least is null ? [] : new Dictionary<string, string> { [ConcreteCriteriaKeys.ColumnLeastSteel] = least },
        });
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), new RectangleSection(b, h).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Column }, Criterion = new CriterionLink("Concreto, pilar"),
        });
        var forces = new Forces([new(0, -nd, 0, 0, 0, 0, 0), new(3, -nd, 0, 0, 0, 0, 0)]);
        var detail = ConcreteMemberDesigner.DetailColumn(m, 1, forces)!;
        Assert.Equal((count, phi), (detail.Bars.Count, detail.Bars.Diameter));
        Assert.True(detail.Ok, string.Join(", ", detail.Checks.Where(c => !c.Ok).Select(c => c.Id)));
        // A tabela e a folha mostravam sempre 8 barras, também onde o detalhamento punha mais.
        var result = new ConcreteMemberDesigner().Check(m, forces).Single();
        Assert.Equal(detail.Bars.ToString(), ConcreteMemberDesigner.Sheet(m, result).Header.Details.Single(d => d.Symbol == "A_s,adot").Text);
    }

    // Nd = 500 kN: governa As,mín = 0,4 % de Ac (17.3.5.3.1). 20 × 40: 3,2 cm² (4 φ 10 = 3,14 não chega). D = 40: 5,03 cm²,
    // com 6 barras no mínimo (18.4.2.2; 6 φ 10 = 4,71 não chega, e 8 φ 10 = 6,28 pesa menos que 6 φ 12,5 = 7,36).
    [Theory]
    [InlineData(false, null, 4, 0.0125)]
    [InlineData(false, "4", 4, 0.0125)]
    [InlineData(false, "5", 6, 0.010)]
    [InlineData(true, null, 8, 0.010)]
    [InlineData(true, "4", 8, 0.010)]
    public void Column_starts_from_the_minimum_number_of_bars(bool circle, string? least, int count, double phi)
    {
        var detail = ColumnDetail(circle ? new CircleSection(0.40).ToCoreSection() : new RectangleSection(0.20, 0.40).ToCoreSection(),
            least is null ? [] : [(ConcreteCriteriaKeys.ColumnMinBars, least)]);
        Assert.Equal((count, phi), (detail.Bars.Count, detail.Bars.Diameter));
        Assert.True(detail.Ok, string.Join(", ", detail.Checks.Where(c => !c.Ok).Select(c => c.Id)));
    }

    [Fact]
    public void Automatic_column_is_near_the_lightest_set_that_resists_in_place()
    {
        // Pilar 20 × 20 de 3 m, Nd = 300 kN e My de 6 a 24 kN·m. As barras no lugar delas decidem (NBR 6118:2023, 17.2.2), não a As do
        // cálculo com 8 barras no contorno, que descartava 4 φ 16 nos cantos (caso visto numa casa: 8,38 cm² pedidos, 4 φ 16 = 8,04
        // a 90 % e saía 8 φ 12,5). Nenhum outro arranjo que atenda pode pesar menos de 1/1,10 do escolhido.
        foreach (var my in new[] { 6.0, 12, 18, 24 })
        {
            var m = new StructuralModel();
            m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), new RectangleSection(0.20, 0.20).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
            var forces = new Forces([new(0, -300, 0, 0, 0, my, 0), new(3, -300, 0, 0, 0, my, 0)]);
            var auto = ConcreteMemberDesigner.DetailColumn(m, 1, forces)!;
            Assert.True(auto.Ok, $"My = {my}: {auto.Bars}, {auto.Check.Utilization:0.000}");
            foreach (var count in new[] { 4, 6, 8 })
            foreach (var phi in new[] { 0.010, 0.0125, 0.016, 0.020 })
            {
                var other = new AdoptedBars(count, phi);
                if (other.Area >= auto.Bars.Area / 1.10 - 1e-9)
                    continue;
                m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(count, phi) }];
                var lighter = ConcreteMemberDesigner.DetailColumn(m, 1, forces, other);
                m.Reinforcements = [];
                Assert.False(lighter is { Ok: true }, $"My = {my}: saiu {auto.Bars}, e {other} atende");
            }
        }
    }

    [Fact]
    public void Column_bars_go_only_to_the_longer_faces()
    {
        Assert.Equal((2, 4), ColumnDetailing.Layout(0.20, 0.60, 8, longFaces: true));
        Assert.Equal((4, 2), ColumnDetailing.Layout(0.60, 0.20, 8, longFaces: true));
        // Quadrado, e menor face acima de 40 cm (18.4.2.2 pede barra no meio dela): divisão pelos lados.
        Assert.Equal((3, 3), ColumnDetailing.Layout(0.40, 0.40, 8, longFaces: true));
        Assert.Equal(ColumnDetailing.Layout(0.50, 0.80, 10), ColumnDetailing.Layout(0.50, 0.80, 10, longFaces: true));

        // 20 × 60 com 8 barras: 4 por face de 60, nenhuma no meio da de 20. As do meio pedem um grampo cada par (18.2.4).
        Assert.Contains(Bars(false), p => Math.Abs(p.Y - 0.10) < 1e-6);
        var bars = Bars(true);
        Assert.Equal((8, 2, 4), (bars.Count, bars.Select(p => Math.Round(p.Y, 6)).Distinct().Count(), bars.Select(p => Math.Round(p.Z, 6)).Distinct().Count()));

        List<(double Y, double Z)> Bars(bool longFaces)
        {
            var (model, forces) = Column(new RectangleSection(0.20, 0.60).ToCoreSection(), longFaces ? [(ConcreteCriteriaKeys.ColumnLongFaces, "true")] : []);
            var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
            Assert.True(detail.Ok && detail.LongFaces == longFaces);
            var axes = model.GetMember(1).LocalAxes();
            var placed = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars;
            Assert.Equal(longFaces ? 2 : 1, placed.Count(x => x.Kind == RebarKind.Tie));
            return [.. placed.Where(x => x.Kind == RebarKind.Longitudinal).Select(x => x.Points[0])
                .Select(p => (p.X * axes[1, 0] + p.Y * axes[1, 1] + 0.10, p.X * axes[2, 0] + p.Y * axes[2, 1] + 0.30))];
        }
    }

    private static ConcreteColumnDetail ColumnDetail(Section section, params (string Key, string Value)[] options)
    {
        var (model, forces) = Column(section, options);
        return ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
    }

    private static (StructuralModel Model, Forces Forces) Column(Section section, params (string Key, string Value)[] options)
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto, pilar", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Column })
        {
            Options = options.ToDictionary(o => o.Key, o => o.Value),
        });
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Column }, Criterion = new CriterionLink("Concreto, pilar"),
        });
        return (m, new Forces([new(0, -500, 0, 0, 0, 0, 0), new(3, -500, 0, 0, 0, 0, 0)]));
    }

    // NBR 6118:2023, 18.3.3.2, em conta fechada: d ≤ 80 cm até 20 % de VRd2; 0,6d ≤ 35 cm acima.
    [Fact]
    public void Wide_beam_gets_four_legs_where_the_distance_between_them_asks_for_it()
    {
        Assert.Equal(0.45, BeamDetailing.MaxLegSpacing(0.45, 100, 500), 9);
        Assert.Equal(0.80, BeamDetailing.MaxLegSpacing(1.20, 100, 500), 9);
        Assert.Equal(0.27, BeamDetailing.MaxLegSpacing(0.45, 101, 500), 9);
        Assert.Equal(0.35, BeamDetailing.MaxLegSpacing(1.20, 101, 500), 9);

        ConcreteBeamDetail Detail(double width, AdoptedStirrups? stirrups = null, params (string Key, string Value)[] options)
        {
            var (model, forces) = Beam(width, options);
            return ConcreteMemberDesigner.DetailBeam(model, 1, forces, stirrups: stirrups)!;
        }

        // 80 × 50 com d perto de 0,45: 2 ramos ficariam a mais de 70 cm um do outro, e 4 ficam a uns 24 cm.
        var wide = Detail(0.80);
        Assert.Equal(4, wide.Stirrups.Legs);
        Assert.True(wide.Result.Checks.Single(c => c.Id == "RAMOS_ESTRIBO").Ok && wide.Result.Checks.Single(c => c.Id == "ESTRIBOS").Ok);
        Assert.False(Detail(0.80, new(0.008, 0.10)).Result.Checks.Single(c => c.Id == "RAMOS_ESTRIBO").Ok);
        Assert.Equal(2, Detail(0.20).Stirrups.Legs);
        Assert.Equal(4, Detail(0.35, null, (ConcreteCriteriaKeys.StirrupTwoLegWidth, "0.30")).Stirrups.Legs);
        Assert.Equal(2, Detail(0.30, null, (ConcreteCriteriaKeys.StirrupTwoLegWidth, "0.30")).Stirrups.Legs);
    }

    [Fact]
    public void Inner_stirrups_go_to_the_bar_list_as_closed_hoops()
    {
        var (model, forces) = Beam(0.80);
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        var hoops = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        var inner = hoops.Where(b => b.Mark == $"N{detail.Result.Bars.Count + 3}").ToList();
        var outer = hoops.Except(inner).ToList();
        Assert.Equal(outer.Sum(b => b.Count), inner.Sum(b => b.Count));
        // Terço do meio: a largura do estribo de dentro é um terço da do de fora.
        Assert.Equal((outer[0].Points[1] - outer[0].Points[0]).Length / 3, (inner[0].Points[1] - inner[0].Points[0]).Length, 6);
        var mark = detail.Result.Schedule(detail.Stirrups).Single(x => x.Mark == inner[0].Mark);
        Assert.Equal(ConcreteMemberDesigner.BarLength(inner[0]), mark.Length, 3);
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
    [InlineData(ConcreteCriteriaKeys.GroupAreaRatio, "0.5")]
    [InlineData(ConcreteCriteriaKeys.EqualBars, "1.5")]
    [InlineData(ConcreteCriteriaKeys.SlabNegativeReach, "0.05")]
    [InlineData(ConcreteCriteriaKeys.SlabEdgeReach, "0.6")]
    [InlineData(ConcreteCriteriaKeys.StrutAngle, "25")]
    [InlineData(ConcreteCriteriaKeys.Redistribution, "0.7")]
    [InlineData(ConcreteCriteriaKeys.MaxSteelRatio, "5")]
    public void Invalid_value_is_refused(string key, string value) =>
        Assert.Contains(key, Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [key] = value })).Message);
}
