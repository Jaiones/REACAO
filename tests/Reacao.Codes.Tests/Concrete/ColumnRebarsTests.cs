using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Geometria das barras do pilar para o Revit: contas à mão com a armadura gravada (formato 26), cobrimento do critério
/// (padrão 3 cm, Tabela 7.2 da ABNT NBR 6118:2023, classe II) e estribos de 9.4.6.1 (ponta máx(5φt, 5 cm)) e
/// Tabela 9.2 (pino 3φt).
/// </summary>
public class ColumnRebarsTests
{
    private sealed class Forces(double scale = 1) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, -800 * scale, 0, 0, 0, 0, 0), new SectionForces(3, -800 * scale, 0, 0, 0, 0, 0)];
    }

    private static StructuralModel Model(Section section)
    {
        var model = new StructuralModel();
        model.AddNode(1, 2, 5, 0);
        model.AddNode(2, 2, 5, 3);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), section,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        return model;
    }

    [Fact]
    public void Rectangular_column_bars_and_stirrups_in_global_coordinates()
    {
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var cover = r.Cover;

        var longitudinal = r.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        Assert.Equal(6, longitudinal.Count);
        Assert.All(longitudinal, b =>
        {
            Assert.Equal(0, b.Points[0].Z, 9);
            Assert.Equal(3, b.Points[1].Z, 9); // sem pilar acima: sem espera
            Assert.Equal(b.Points[0].X, b.Points[1].X, 9);
            // Dentro da seção a c + φt + φ/2 das faces: a soma dos afastamentos ao eixo nas duas direções.
            var off = Math.Abs(b.Points[0].X - 2) + Math.Abs(b.Points[0].Y - 5);
            Assert.True(off <= 0.10 + 0.20 - 2 * (cover + 0.005 + 0.006) + 1e-9);
        });

        var s = r.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        // 6 barras em 20 × 40: a do meio de cada face de 40 fica a (0,40 − 2(c + φt + φ/2))/2 do canto, mais que
        // 20φt = 10 cm: um grampo (18.2.4) atravessa os 20 cm, de lado a lado do estribo, em cada estribo.
        var tie = r.Bars.Single(b => b.Kind == RebarKind.Tie);
        Assert.Equal(0.20 - 2 * cover - 0.005, (tie.Points[1] - tie.Points[0]).Length, 9);
        Assert.Equal((s.Count, 135.0), (tie.Count, tie.HookAngle));
        // Polígono pelo eixo: (b − 2c − φt) × (h − 2c − φt); 20 estribos (⌊3/0,15⌋), o primeiro a s/2 do pé, subindo em z.
        Assert.Equal(4, s.Points.Count);
        var sides = Enumerable.Range(0, 4).Select(i => (s.Points[(i + 1) % 4] - s.Points[i]).Length).Order().ToList();
        Assert.Equal(0.20 - 2 * cover - 0.005, sides[0], 9);
        Assert.Equal(0.40 - 2 * cover - 0.005, sides[3], 9);
        Assert.Equal((20, 0.15, 1.0), (s.Count, s.Spacing, s.Direction.Z));
        Assert.Equal(0.075, s.Points[0].Z, 9);
        Assert.Equal((135, 0.05, 0.015, "CA-60"), (s.HookAngle, s.HookLength, Math.Round(s.BendDiameter, 9), s.Steel));
        Assert.All(longitudinal, b => Assert.Equal("CA-50", b.Steel));
    }

    [Fact]
    public void Top_stirrup_keeps_the_cover_to_the_end_of_the_column()
    {
        // 3 m com passo de 16,4 cm: 19 estribos em 2,952 m, 2,4 cm de sobra em cada ponta se centrados. O de cima ficaria com
        // 2,15 cm de cobrimento (NBR 6118:2023, 7.4.7); o conjunto desce até o cobrimento do critério.
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.164) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        Assert.All(r.Bars.Where(b => b.Kind != RebarKind.Longitudinal), b =>
        {
            Assert.Equal(19, b.Count);
            Assert.Equal(3 - r.Cover - 0.0025, b.Points[0].Z + 18 * b.Spacing, 9);
        });
    }

    [Theory]
    [InlineData(800, 0.012, 0.15, 3)]
    [InlineData(1900, 0.016, 0.19, 5)]
    [InlineData(3200, 0.020, 0.20, 6)]
    public void Lapped_bars_at_the_foot_get_closer_stirrups_in_the_outer_thirds(double load, double phi, double spacing, int parts)
    {
        // NBR 6118:2023, 9.5.2.4: ramos somando metade da força de uma barra em cada terço extremo do traspasse, a 15 cm no
        // máximo, e um estribo até 4φ além da ponta de cima. As 8 barras do lance de baixo sobem o traspasse no de cima.
        var forces = new Compression(load);
        var model = Model(new RectangleSection(0.30, 0.30).ToCoreSection());
        model.AddNode(3, 2, 5, 6);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), model.GetMember(1).Section, model.GetMember(1).Material) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Reinforcements = [.. new[] { 1, 2 }.Select(id => new MemberReinforcement(id) { Longitudinal = new BarSet(8, phi), Stirrups = new StirrupSet(0.005, spacing) })];

        var lap = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Mark == "N1").Max(b => b.Points[^1].Z) - 3;
        var detail = ConcreteMemberDesigner.DetailColumn(model, 2, forces, new Reacao.Codes.Concrete.Detailing.AdoptedBars(8, phi), new Reacao.Codes.Concrete.Detailing.AdoptedStirrups(0.005, spacing, 2))!;
        var ratio = double.IsFinite(detail.RequiredArea) ? Math.Min(1, detail.RequiredArea / detail.Bars.Area) : 1; // a barra que não atende emenda inteira
        var upper = ConcreteMemberDesigner.ColumnRebars(model, 2, forces)!;
        var hoops = upper.Bars.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        var z = hoops.SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].Z + i * b.Spacing - 3)).Order().ToList();

        // O φ 5 é CA-60 e as barras, CA-50: cada ramo vale 600/500 da área.
        double Force(double from, double to) => z.Count(v => v >= from - 1e-6 && v <= to + 1e-6) * 1.2 * Math.PI * 0.005 * 0.005 / 4;
        var half = ratio * Math.PI * phi * phi / 4 / 2;
        // Figura 9.5, barras comprimidas: o estribo a 4φ além da ponta conta no terço dela; o do pé é o do topo do lance de baixo.
        var one = 1.2 * Math.PI * 0.005 * 0.005 / 4;
        Assert.True(Force(0, lap / 3) + one >= half - 1e-9, $"{Force(0, lap / 3) + one} < {half}");
        Assert.True(Force(2 * lap / 3, lap) + one >= half - 1e-9);
        Assert.Contains(z, v => v >= lap && v <= lap + 4 * phi + 1e-6);
        // 9.5.2.4.2: e um até 4φ além da ponta de baixo, no topo do lance de baixo; entre ele e o primeiro daqui, nunca mais que o passo.
        var below = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        var tip = 3 - (below.Points[0].Z + (below.Count - 1) * below.Spacing);
        Assert.InRange(tip, upper.Cover, 4 * phi + 1e-9);
        Assert.True(tip + z[0] <= spacing + 1e-9);
        Assert.All(z.Zip(z.Skip(1)).Where(p => p.Second <= lap / 3 || p.First >= 2 * lap / 3 && p.Second <= lap), p => Assert.True(p.Second - p.First <= 0.15 + 1e-9));
        Assert.All(z.Zip(z.Skip(1)), p => Assert.True(p.Second - p.First > 0.015)); // nenhum em cima do outro
        Assert.True(z[0] >= upper.Cover && z[^1] <= 3 - upper.Cover);
        // Os do lance seguem os mesmos, primeiro na lista, e o lance de baixo, sem emenda no pé, não muda.
        Assert.Equal(spacing, hoops[0].Spacing);
        Assert.Single(ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars, b => b.Kind == RebarKind.Stirrup);
        Assert.True(hoops.Count > 1);
        Assert.Equal(z.Zip(z.Skip(1)).Min(p => p.Second - p.First), ConcreteMemberDesigner.LapSpacing(upper.Bars)!.Value, 6);
        // Partes do passo do lance; contado como CA-50, o φ 5 pediria 6 e 7 nas de φ16 e φ20.
        Assert.Equal(parts, spacing / ConcreteMemberDesigner.LapSpacing(upper.Bars)!.Value, 6);
        Assert.Null(ConcreteMemberDesigner.LapSpacing(ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars));
    }

    [Fact]
    public void Stirrups_too_thin_for_the_lap_are_reported()
    {
        // φ20 emendada inteira com φt 5: 20²·500/(2·5²·600) = 6,7, 7 estribos em cada terço (9.5.2.4; o φ 5 é CA-60), um deles além da ponta; no traspasse curto do C50 só
        // cabem com menos de 2,5 cm de passo. Com φt 8, 20²/(2·8²) = 4 estribos.
        bool Thin(double hoop)
        {
            var model = new StructuralModel();
            foreach (var i in new[] { 1, 2, 3 })
                model.AddNode(i, 0, 0, 3 * (i - 1));
            foreach (var i in new[] { 1, 2 })
                model.AddMember(new Member(i, model.GetNode(i), model.GetNode(i + 1), new RectangleSection(0.30, 0.30).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(50).ToCoreMaterial())
                    { Design = new MemberDesign { Role = MemberRole.Column } });
            model.Reinforcements = [.. new[] { 1, 2 }.Select(i => new MemberReinforcement(i) { Longitudinal = new BarSet(8, 0.020), Stirrups = new StirrupSet(hoop, 0.20) })];
            var forces = new Compression(4500);
            return ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, forces), model, forces, []).Single(r => r.MemberId == 2)
                .Notes.Any(n => n.Id == "ESTRIBO_FINO_NA_EMENDA");
        }

        Assert.False(Thin(0.008));
        Assert.True(Thin(0.005));
    }

    private sealed class Compression(double load) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, -load, 0, 0, 0, 0, 0), new SectionForces(3, -load, 0, 0, 0, 0, 0)];
    }

    [Fact]
    public void Circular_column_hoop_and_bars_on_circle()
    {
        var model = Model(new CircleSection(0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(7, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var radius = 0.20 - (r.Cover + 0.005 + 0.006);
        Assert.All(r.Bars.Where(b => b.Kind == RebarKind.Longitudinal),
            b => Assert.Equal(radius, Math.Sqrt(Math.Pow(b.Points[0].X - 2, 2) + Math.Pow(b.Points[0].Y - 5, 2)), 9));
        var hoop = r.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        Assert.Equal(0.20 - r.Cover - 0.0025, hoop.Radius, 9);
        Assert.True((hoop.Points.Single() - new Vector3(2, 5, 0.075)).Length < 1e-9); // primeiro a s/2 do pé
    }

    [Fact]
    public void Footing_bars_with_hooks_and_column_starters()
    {
        // Sapata 2,0 × 1,5 × 0,5 m sob o nó (1; 2; 0), cobrimento 5 cm (22.6.4.1.1: de face a face, gancho nas pontas).
        // "a" 8 φ12,5: trecho reto 2,0 − 2·0,05 − 0,0125 = 1,8875 m, repetidas em b a cada (1,5 − 0,10 − 0,0125)/7;
        // gancho para cima de D/2 + φ/2 + 8φ = 3,125 + 0,625 + 10 cm = 13,75 cm (pino D = 5φ, Tabela 9.1).
        // "b" 10 φ10 por cima da camada "a".
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 2.0, 1.5, 0.5, 0.05, 25_000)
        {
            SoilPressure = 300,
            Bars = [new FoundationBars("a", 0.0125, 8), new FoundationBars("b", 0.010, 10), new FoundationBars("outra", 0.008, 2)],
        }];
        var r = ConcreteMemberDesigner.FoundationRebars(model, 1)!;
        Assert.Equal(2, r.Bars.Count);
        var a = r.Bars[0];
        Assert.Equal(4, a.Points.Count);
        Assert.Equal(1.8875, (a.Points[2] - a.Points[1]).Length, 9);
        Assert.Equal(0.1375, (a.Points[0] - a.Points[1]).Length, 9);
        Assert.Equal(-0.5 + 0.05 + 0.00625, a.Points[1].Z, 9);
        Assert.Equal((8, (1.5 - 0.10 - 0.0125) / 7, 1.0), (a.Count, a.Spacing, a.Direction.Y));
        Assert.Equal(5 - (1.5 - 0.10 - 0.0125) / 2, a.Points[1].Y, 9);
        var b = r.Bars[1];
        Assert.Equal(-0.5 + 0.05 + 0.0125 + 0.005, b.Points[1].Z, 9);
        Assert.Equal(("F1.2", 10), (b.Mark, b.Count));

        // Esperas (22.6.4.1.2): as 6 barras do pilar, do fundo sobre as duas malhas até o nó + ℓ0c (9.5.2.3).
        var withStarters = ConcreteMemberDesigner.FoundationRebars(model, 1, new Forces())!;
        var starters = withStarters.Bars.Where(x => x.Mark == "F1.E").ToList();
        Assert.Equal(6, starters.Count);
        var lap = Reacao.Codes.Concrete.Detailing.Laps.Compression(0.012, new ConcreteDesignParameters(30), 1.131e-4, 1.131e-4);
        Assert.All(starters, x =>
        {
            Assert.Equal(-0.5 + 0.05 + 0.0125 + 0.010 + 0.006, x.Points[1].Z, 9);
            Assert.Equal(lap, x.Points[2].Z, 3);
            Assert.Equal(0, x.Points[0].Z - x.Points[1].Z, 9); // pé horizontal
            var foot = x.Points[0] - x.Points[1];
            Assert.True(Math.Abs(foot.X) < 1e-9 || Math.Abs(foot.Y) < 1e-9); // paralelo a a ou a b, nunca na diagonal
        });

        // Estribos do arranque: os do pilar (φ5 c/15) do topo da malha + 5 cm (−0,5 + 0,0725 + 0,05 = −0,3775) até 4φ = 4,8 cm
        // do nó, além da ponta das barras do pilar (NBR 6118:2023, 9.5.2.4.2): ⌈0,3295/0,15⌉ + 1 = 4, a 10,98 cm.
        var ties = withStarters.Bars.Single(x => x.Mark == "F1.T");
        Assert.Equal((RebarKind.Stirrup, 0.005, 4, 1.0), (ties.Kind, ties.Diameter, ties.Count, ties.Direction.Z));
        Assert.Equal(-0.048, ties.Points[0].Z + 3 * ties.Spacing, 9);
        Assert.Equal(-0.5 + 0.0725 + 0.05, ties.Points[0].Z, 9);

        // Pilar na divisa, com a borda da sapata a 2,5 cm da face dele: nenhum pé de espera sai do concreto.
        model.Foundations = [model.Foundations[0] with { OffsetX = 0.875 }];
        var edge = ConcreteMemberDesigner.FoundationRebars(model, 1, new Forces())!.Bars.Where(x => x.Mark == "F1.E").ToList();
        Assert.Equal(6, edge.Count);
        Assert.All(edge, x => Assert.InRange(x.Points[0].X, 1 + 0.875 - 1.0, 1 + 0.875 + 1.0));
    }

    // Pilar 20 × 20 com momento no pé; com a viga alavanca mais alta, o momento cai com o cubo da altura (0,35 m no modelo).
    private sealed class LeverForces(double moment) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, -160, 0, 0, 0, moment, 0), new SectionForces(1.5, -160, 0, 0, 0, 0, 0), new SectionForces(3, -160, 0, 0, 0, 0, 0)];
        public IDesignForces? WithLeverHeight(int foundation, double height) => foundation == 1 ? new LeverForces(moment * Math.Pow(0.35 / height, 3)) : null;
    }

    [Theory]
    [InlineData(0.20, "não ancoram")]
    [InlineData(2.00, "")]
    public void Least_section_says_whether_the_bars_anchor_with_it(double height, string expected)
    {
        // 20 × 20 que não passa na flexão: o texto fala da ancoragem com a seção proposta, mesmo que a de hoje não a tenha reprovado.
        var model = Model(new RectangleSection(0.20, 0.20).ToCoreSection());
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.2)], 1.0, 1.0, height, 0.05, 25_000) { SoilPressure = 300 }];
        var forces = new LeverForces(120);
        var r = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, forces), model, forces, []).Single();
        var text = r.Notes.Single(n => n.Id == "PILAR_SECAO_MINIMA").Message;
        if (expected.Length > 0)
            Assert.Contains(expected, text);
        else
            Assert.DoesNotContain("não ancoram", text);
    }

    [Fact]
    public void Column_that_does_not_anchor_gets_the_least_footing_or_lever_height_that_solves_it()
    {
        MemberCheckResult Run(double height, LeverSection? lever, double leverHeight = 0.35, Reacao.Codes.Concrete.Detailing.AdoptedBars? saved = null)
        {
            var model = Model(new RectangleSection(0.20, 0.20).ToCoreSection());
            model.Foundations = [new Foundation(1, lever is null ? FoundationKind.Footing : FoundationKind.EdgeFooting, [new FoundationColumn(1, 0.2, 0.2)], 1.0, 1.0, height, 0.05, 25_000) { SoilPressure = 300, LeverBeam = lever }];
            if (saved is { } bars)
                model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(bars.Count, bars.Diameter) }];
            var forces = new LeverForces(24).WithLeverHeight(1, leverHeight)!;
            return ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, forces), model, forces, []).Single();
        }

        static bool Anchors(MemberCheckResult r) => r.Checks.All(c => c.Id != "ANCORAGEM_FUNDACAO");
        static string? Way(MemberCheckResult r) => r.Notes.SingleOrDefault(n => n.Id == "PILAR_ANCORAGEM")?.Message;

        // A força bruta, de 5 em 5 cm, dá as alturas que a nota tem de dizer.
        var footing = Enumerable.Range(6, 20).Select(i => 0.05 * i).First(h => Anchors(Run(h, null)));
        var lever = Enumerable.Range(8, 20).Select(i => 0.05 * i).First(h => Anchors(Run(0.25, new(0.20, 0.35), h)));
        Assert.Contains($"fundação 1 com {100 * footing:0} cm de altura (hoje 25). Mude a peça", Way(Run(0.25, null)));
        var both = Way(Run(0.25, new(0.20, 0.35)))!;
        Assert.Contains($"fundação 1 com {100 * footing:0} cm de altura (hoje 25); ou viga alavanca da fundação 1 com {100 * lever:0} cm de altura (hoje 35)", both);
        Assert.Contains("o gancho do pé não conta", both);
        Assert.Null(Way(Run(footing, null)));
        // Barras gravadas grossas numa sapata em que as automáticas ancoram: a saída é apagá-las.
        Assert.Contains("apague as barras gravadas", Way(Run(footing, null, saved: new(4, 0.020))));
    }

    [Theory]
    [InlineData(0.25, false)]
    [InlineData(0.60, true)]
    public void Foundation_height_has_to_anchor_the_column_starters(double height, bool ok)
    {
        // NBR 6118:2023, 22.6.4.1.2 com 9.4.2.4 e 9.4.2.5, à mão: φ12 em C25, fctm = 0,3·25^(2/3) = 2,565 MPa, fbd = 2,25·0,7·2,565/1,4 = 2,886 MPa,
        // ℓb = (12/4)·(434,8/2,886) = 452 mm; ℓb,nec = ℓb·As,calc/As,ef ≥ máx(0,3·452; 120; 100) = 136 mm.
        // Reta disponível: h − 5 cm de cobrimento − 12,5 mm − 10 mm das malhas.
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 2.0, 1.5, height, 0.05, 25_000)
        {
            SoilPressure = 300, Bars = [new FoundationBars("a", 0.0125, 8), new FoundationBars("b", 0.010, 10)],
        }];
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new Reacao.Codes.Concrete.Detailing.AdoptedBars(6, 0.012))!;
        var check = detail.Checks.Single(x => x.Id == "ANCORAGEM_FUNDACAO");
        Assert.Equal(Math.Max(0.4519 * Math.Min(1, detail.RequiredArea / detail.Bars.Area), 0.3 * 0.4519), check.Required, 3);
        Assert.Equal(height - 0.0725, check.Provided, 9);
        Assert.Equal(ok, check.Ok);
        Assert.Equal(!ok, check.Title.Contains($"com estas barras ancora com {100 * ConcreteMemberDesigner.HeightToAnchor(model.Foundations[0], check.Required + 0.0225):0} cm", StringComparison.Ordinal));
        // O ajuste automático parte da altura que ancora: a menor de 5 em 5 cm a partir da gravada.
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012) }];
        var starters = ConcreteMemberDesigner.StarterHeight(model, model.Foundations[0], new Forces());
        Assert.Equal(check.Required + 0.0225, starters, 9);
        var resized = FoundationDesigner.Resize(model.Foundations[0] with { A = 0.6, B = 0.8 }, _ => [new("ELS", false, 10), new("ELU", true, 14)], _ => (0, 0), starters: starters).After;
        Assert.True(resized.H >= 0.05 + starters - 1e-9 && (resized.H == height || resized.H < 0.10 + starters));
        // Sem fundação no pé, nada a conferir.
        Assert.DoesNotContain(ConcreteMemberDesigner.DetailColumn(Model(new RectangleSection(0.20, 0.40).ToCoreSection()), 1, new Forces())!.Checks, x => x.Id == "ANCORAGEM_FUNDACAO");
    }

    [Fact]
    public void Pile_cap_ties_sit_in_strips_over_the_piles()
    {
        // Bloco de 3 × 1 m com duas estacas de 40 cm em y = 0 (x = ±1,0): "tirante" 6 φ16 numa faixa de 1,2·0,40 = 0,48 m
        // sobre a linha das estacas (22.7.2.1-a), espaçadas 0,48/5.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.Foundations = [new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 3.0, 1.0, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-1, 0), new FoundationPile(1, 0)], PileDiameter = 0.40, PileCapacity = 800,
            Bars = [new FoundationBars("tirante", 0.016, 6)],
        }];
        var bars = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        var t = bars.Single(b => b.Mark == "F1.1");
        Assert.Equal((6, 0.48 / 5), (t.Count, t.Spacing));
        Assert.Equal(-0.24, t.Points[1].Y, 9);
        Assert.Equal(3.0 - 0.10 - 0.016, (t.Points[2] - t.Points[1]).Length, 9);

        // Estacas numa linha (22.7.4.1.5): estribos verticais φ6,3 c/15 por fora, estribos laterais φ8 c/20 e barras
        // superiores ao longo de a, com quantidades de prática, um φ6,3 para dentro. Verticais de 0,05315 a 3 − 0,05315:
        // ⌊2,8937/0,15⌋ + 1 = 20, retângulo 0,8937 × 0,6937. Laterais de c + 0,0063 + φ16 + φ8/2 = 0,0763 a
        // 0,8 − 0,05 − 0,0063 − 0,004 = 0,7397: ⌊0,6634/0,2⌋ + 1 = 4 voltas, retângulo de 3 − 2·0,0603 = 2,8794 por
        // 1 − 0,1206 = 0,8794. Superior: 1/5 de 6 φ16 = 2,41 cm² → 4 φ10, a z = 0,737 − 0,0063 = 0,7307 acima do fundo,
        // largura livre 1 − 2·0,0643 − 0,01 = 0,8614.
        var vertical = bars.Single(b => b.Mark == "F1.V");
        Assert.Equal((RebarKind.Stirrup, 0.0063, 20, 1.0), (vertical.Kind, vertical.Diameter, vertical.Count, vertical.Direction.X));
        Assert.Equal(2.8937 / 19, vertical.Spacing, 9);
        Assert.Equal(0.8937, (vertical.Points[1] - vertical.Points[0]).Length, 9);
        Assert.Equal(0.6937, (vertical.Points[2] - vertical.Points[1]).Length, 9);
        Assert.True(t.Points[1].Z > vertical.Points[0].Z + 0.0063 / 2 + 0.016 / 2 - 1e-9); // tirante sobre o estribo
        var lateral = bars.Single(b => b.Mark == "F1.L");
        Assert.Equal((RebarKind.Stirrup, 4, 0.20), (lateral.Kind, lateral.Count, lateral.Spacing));
        Assert.Equal(0.0763, lateral.Points[0].Z + 0.8, 9);
        Assert.Equal(2.8794, (lateral.Points[1] - lateral.Points[0]).Length, 9);
        Assert.Equal(0.8794, (lateral.Points[2] - lateral.Points[1]).Length, 9);
        var top = bars.Single(b => b.Mark == "F1.S");
        Assert.Equal(4, top.Count);
        Assert.Equal(0.8614 / 3, top.Spacing, 9);
        Assert.Equal(0.7307, top.Points[1].Z + 0.8, 9);
        Assert.True(top.Points[0].Z < top.Points[1].Z);
        Assert.Equal(3.0 - 2 * 0.058 - 0.010, (top.Points[2] - top.Points[1]).Length, 9);

        // Escolhas do projeto: lateral φ10 c/10 (⌊0,6614/0,1⌋ + 1 = 7 voltas) e superior com 40 % de 12,06 cm² em φ12,5 → 4 barras.
        model.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign())
        {
            Options = new Dictionary<string, string>
            {
                [ConcreteCriteriaKeys.PileCapSideDiameter] = "0.010", [ConcreteCriteriaKeys.PileCapSideSpacing] = "0.10",
                [ConcreteCriteriaKeys.PileCapTopDiameter] = "0.0125", [ConcreteCriteriaKeys.PileCapTopRatio] = "0.4",
            },
        });
        var chosen = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        Assert.Equal((0.010, 7), (chosen.Single(b => b.Mark == "F1.L").Diameter, chosen.Single(b => b.Mark == "F1.L").Count));
        Assert.Equal((0.0125, 4), (chosen.Single(b => b.Mark == "F1.S").Diameter, chosen.Single(b => b.Mark == "F1.S").Count));
    }

    [Fact]
    public void Pile_cap_tie_that_does_not_fit_the_strip_goes_to_a_second_layer()
    {
        // 16 φ16 na faixa de 1,2·0,40 = 0,48 m: folga livre max(2 cm, φ, 1,2·19 mm) = 2,28 cm (18.3.2.2), cabem
        // ⌊(0,48 + 0,0228)/(0,016 + 0,0228)⌋ = 12 na primeira camada; as 4 restantes ficam φ + folga = 3,88 cm acima.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.Foundations = [new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 3.0, 1.0, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-1, 0), new FoundationPile(1, 0)], PileDiameter = 0.40, PileCapacity = 800,
            Bars = [new FoundationBars("tirante", 0.016, 16)],
        }];
        var ties = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars.Where(b => b.Mark == "F1.1").ToList();
        Assert.Equal([(12, 1), (4, 2)], ties.Select(b => (b.Count, b.Layer)));
        Assert.Equal(0.016 + 0.0228, ties[1].Points[1].Z - ties[0].Points[1].Z, 9);
    }

    [Theory]
    [InlineData(2.0)] // folga larga entre as faixas
    [InlineData(1.2)]
    public void Pile_cap_gets_the_distribution_mesh_between_the_strips(double pitch)
    {
        // NBR 6118:2023, 22.7.4.1.2: quatro estacas de 40 cm e 12 φ16 em cada direção (24,13 cm²): 20 % = 4,83 cm² em cada uma,
        // fora das faixas de 1,2·0,40 = 0,48 m sobre as estacas, com passo de no máximo 20 cm, na altura do tirante da direção.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        var (g, side) = (pitch / 2, pitch + 0.8);
        model.Foundations = [new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], side, side, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-g, -g), new FoundationPile(g, -g), new FoundationPile(g, g), new FoundationPile(-g, g)], PileDiameter = 0.40, PileCapacity = 800,
            Bars = [new FoundationBars("a", 0.016, 12), new FoundationBars("b", 0.016, 12)],
        }];
        var bars = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        foreach (var (mark, tie) in new[] { ("F1.Ma", "F1.1"), ("F1.Mb", "F1.2") })
        {
            var mesh = bars.Where(b => b.Mark == mark).ToList();
            Assert.True(mesh.Sum(b => b.Count * Math.PI * b.Diameter * b.Diameter / 4) >= 0.2 * 12 * Math.PI * 0.016 * 0.016 / 4 - 1e-12);
            Assert.All(mesh, b => Assert.True(b.Spacing <= 0.20 + 1e-9));
            var lowest = bars.First(b => b.Mark == tie);
            Assert.All(mesh, b => Assert.Equal(lowest.Points[1].Z - 0.008, b.Points[1].Z - b.Diameter / 2, 9));
            foreach (var b in mesh)
                for (var i = 0; i < b.Count; i++)
                {
                    var at = Math.Abs(Vector3.Dot(b.Points[1] + b.Direction * (i * b.Spacing), b.Direction));
                    Assert.True(Math.Abs(at - g) >= 0.24 + 0.008 + 0.02 && at <= side / 2 - 0.05, $"{mark} em {at}");
                }
        }

        // Bloco em linha com a faixa em toda a largura (0,60 m): os 20 % entram na faixa (6 φ16 viram 8) e, na transversal, nos
        // estribos verticais (2,41 cm² em φ6,3 pedem 8, e o passo de 15 cm já dá 20).
        model.Foundations = [new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 3.0, 0.60, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-1, 0), new FoundationPile(1, 0)], PileDiameter = 0.40, PileCapacity = 800,
            Bars = [new FoundationBars("tirante", 0.016, 6)],
        }];
        bars = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        Assert.Equal(8, bars.Where(b => b.Mark == "F1.1").Sum(b => b.Count));
        Assert.DoesNotContain(bars, b => b.Mark == "F1.Ma");
        Assert.Equal(20, bars.Single(b => b.Mark == "F1.V").Count);
    }

    [Fact]
    public void Top_storey_bars_rise_to_the_top_of_the_beam_and_bend_inward()
    {
        // Pilar 20 × 40 de 3 m (40 cm em X) sob uma viga 20 × 40 em X, centrada no nó do topo (face de baixo em 2,80 m e
        // de cima em 3,20 m): a barra sobe até a face de cima menos cobrimento, estribo da viga (5 mm), uma camada de barras
        // dela (25 mm) e meio φ, e dobra para dentro, sem sair da largura da viga (a do meio da face de 40 cm dobra ao longo
        // dela). A ancoragem conta da face de baixo da viga (9.4.2.1 e 9.4.2.5, α = 1).
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.AddNode(3, 6, 5, 3);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.20, 0.40).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new Reacao.Codes.Concrete.Detailing.AdoptedBars(6, 0.012), new Reacao.Codes.Concrete.Detailing.AdoptedStirrups(0.005, 0.15))!;
        var c = r.Cover;
        var tip = 3.20 - c - 0.005 - 0.025 - 0.006;
        var bend = 5 * 0.012 / 2 + 0.006;
        var straight = tip - 0.012 - bend - 2.80; // pela perna mais baixa: as que apontam para −X ficam um φ abaixo
        var concrete = new ConcreteDesignParameters(30);
        var asCalc = Math.Min(detail.RequiredArea, detail.Bars.Area);
        var lbNec = Reacao.Codes.Concrete.Detailing.Anchorage.Necessary(0.012, concrete, asCalc, detail.Bars.Area);
        var core = 0.20 - 2 * (c + 0.005) - 0.012;
        var leg = Math.Clamp(lbNec - straight, 8 * 0.012, Math.Max(core - bend, 8 * 0.012));
        var longitudinal = r.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        Assert.All(longitudinal, b =>
        {
            Assert.Equal(3, b.Points.Count);
            Assert.Equal(b.Points[2].X - b.Points[1].X + 1e-3 * (b.Points[2].Y - b.Points[1].Y) < 0 ? tip - 0.012 : tip, b.Points[1].Z, 9);
            Assert.Equal(b.Points[1].Z, b.Points[2].Z, 9);
            Assert.Equal(bend + leg, (b.Points[2] - b.Points[1]).Length, 9);
            // Para dentro do pilar e dentro da largura da viga.
            Assert.InRange(b.Points[2].X, 2 - 0.20 + c, 2 + 0.20 - c);
            Assert.InRange(b.Points[2].Y, 5 - 0.10 + c, 5 + 0.10 - c);
        });

        var check = detail.Checks.Single(x => x.Id == "ANCORAGEM_TOPO_PILAR");
        Assert.Equal(lbNec, check.Required, 9);
        var lbHook = Reacao.Codes.Concrete.Detailing.Anchorage.Necessary(0.012, concrete, asCalc, detail.Bars.Area, Reacao.Codes.Concrete.Detailing.AnchorageEnd.Hook);
        Assert.Equal(straight >= lbHook || straight + leg >= lbNec, check.Ok);
        // Sem viga no topo, a barra para no topo, como antes.
        Assert.DoesNotContain(ConcreteMemberDesigner.DetailColumn(Model(new RectangleSection(0.20, 0.40).ToCoreSection()), 1, new Forces())!.Checks,
            x => x.Id == "ANCORAGEM_TOPO_PILAR");
    }

    [Fact]
    public void Top_storey_bars_anchor_in_the_beam_whatever_its_alignment()
    {
        // Comparação do Beachlife com o Eberick (30/12): com a viga alinhada pela face de cima (de 2,60 a 3,00 m) as barras paravam retas
        // na face do concreto e a verificação não rodava. As mesmas barras e a mesma ancoragem da viga centrada, 20 cm abaixo.
        (IReadOnlyList<RebarPlacement> Bars, Reacao.Codes.Concrete.Detailing.DetailingCheck Check) Of(SectionPlacement? placement)
        {
            var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
            model.AddNode(3, 6, 5, 3);
            model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.20, 0.40).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam }, Placement = placement });
            model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
            return ([.. ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!.Bars.Where(b => b.Kind == RebarKind.Longitudinal)],
                ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new(6, 0.012), new(0.005, 0.15))!.Checks.Single(x => x.Id == "ANCORAGEM_TOPO_PILAR"));
        }

        var (centred, aligned) = (Of(null), Of(new() { Point = InsertionPoint.TopCenter }));
        Assert.Equal(centred.Check, aligned.Check);
        Assert.All(centred.Bars.Zip(aligned.Bars), x =>
        {
            Assert.Equal(3, x.Second.Points.Count);
            Assert.Equal(x.First.Points[1].Z - 0.20, x.Second.Points[1].Z, 9);
            Assert.True(x.Second.Points.Max(p => p.Z) < 3 - 0.025);
        });
    }

    [Fact]
    public void Column_on_a_beam_gets_starters_that_fit_in_it()
    {
        // Pilar 20 × 40 que nasce no meio de uma viga 20 × 50 em X, C30, de face de cima no nó (2,50 a 3,00 m).
        StructuralModel Of(double width, double depth, BarSet? bars = null)
        {
            var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
            model.AddNode(3, -1, 5, 0);
            model.AddNode(4, 5, 5, 0);
            model.AddSupport(Support.Fixed(model.GetNode(2))); // topo travado: só a base interessa aqui
            var section = new RectangleSection(width, depth).ToCoreSection();
            foreach (var (id, a, b) in new[] { (2, 3, 1), (3, 1, 4) })
                model.AddMember(new Member(id, model.GetNode(a), model.GetNode(b), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
                    { Design = new MemberDesign { Role = MemberRole.Beam }, Placement = new() { Point = InsertionPoint.TopCenter } });
            if (bars is not null)
                model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = bars, Stirrups = new StirrupSet(0.005, 0.15) }];
            return model;
        }

        static Reacao.Codes.Concrete.Detailing.DetailingCheck Check(ConcreteColumnDetail d) => d.Checks.Single(x => x.Id == "ANCORAGEM_PILAR_NA_VIGA");
        var model = Of(0.20, 0.50, new BarSet(6, 0.0125));
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new(6, 0.0125), new(0.005, 0.15))!;
        // Da face de cima às barras de baixo: 50 cm menos cobrimento, estribo de 5 mm e camada de 25 mm.
        var room = 0.50 - detail.Cover - 0.03;
        Assert.Equal(room, Check(detail).Provided, 9);
        Assert.True(Check(detail).Ok);
        var starters = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!.Bars.Where(b => b.Mark == "N5").ToList();
        Assert.Equal(6, starters.Count);
        Assert.All(starters, b =>
        {
            Assert.Equal(-room + 0.0125 / 2, b.Points[1].Z, 9);
            Assert.Equal(b.Points[0].Z, b.Points[1].Z, 9);
            Assert.InRange(b.Points[2].Z, 15 * 0.0125, 1.0); // traspasse
            Assert.All(b.Points, p => Assert.InRange(p.Y, 5 - 0.10 + detail.Cover, 5 + 0.10 - detail.Cover));
        });
        // E entram na lista de ferros.
        Assert.Equal(6, ConcreteMemberDesigner.ScheduleOf(ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!).Where(x => x.Mark == "N5").Sum(x => x.Quantity));

        // Viga mais funda (20 × 70) cruzando no lado de 20 cm: as barras de canto ficam 9 cm fora dela, e ancoram na de 20 × 50, que as recebe.
        var crossed = Of(0.20, 0.50, new BarSet(6, 0.0125));
        crossed.AddNode(5, 2, 9, 0);
        crossed.AddMember(new Member(4, crossed.GetNode(1), crossed.GetNode(5), new RectangleSection(0.20, 0.70).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Beam }, Placement = new() { Point = InsertionPoint.TopCenter } });
        var across = Check(ConcreteMemberDesigner.DetailColumn(crossed, 1, new Forces(), new(6, 0.0125), new(0.005, 0.15))!);
        Assert.Equal((Math.Round(room, 9), true), (Math.Round(across.Provided, 9), across.Ok));

        // Numa viga de 25 cm φ20 (ℓb,mín = 10φ) não ancora: a gravada reprova, e a automática é a que cabe.
        var shallow = ConcreteMemberDesigner.DetailColumn(Of(0.20, 0.25), 1, new Forces(), new(6, 0.020), new(0.005, 0.15))!;
        Assert.False(Check(shallow).Ok);
        Assert.True(Check(ConcreteMemberDesigner.DetailColumn(Of(0.20, 0.50), 1, new Forces())!).Ok);

        // Viga em que nenhum arranjo ancora: até 25 % mais aço que o mais leve, o que pede menos altura dela, e não as barras grossas.
        var near = ConcreteMemberDesigner.DetailColumn(Of(0.20, 0.25), 1, new Forces(1.6))!;
        Assert.Equal(new(16, 0.0125), near.Bars);
        Assert.False(Check(near).Ok);
        Assert.True(Check(near).Required < 0.75 * Check(ConcreteMemberDesigner.DetailColumn(Of(0.20, 0.25), 1, new Forces(1.6), new(4, 0.025))!).Required);

        // Sem viga embaixo, nada muda.
        Assert.DoesNotContain(ConcreteMemberDesigner.DetailColumn(Model(new RectangleSection(0.20, 0.40).ToCoreSection()), 1, new Forces())!.Checks, x => x.Id == "ANCORAGEM_PILAR_NA_VIGA");
    }

    [Theory]
    // Viga de 15 cm ao longo do lado de 40 cm (X): as barras ficam 2,5 cm fora da largura dela e desviam a 1:6.
    [InlineData(6.0, 5.0, false)]
    // Viga de 15 cm ao longo do lado de 20 cm (Y): as dos cantos ficam 12 cm fora (mais que os 7,5 cm da dobra) e sobem no pilar, ao lado dela.
    [InlineData(2.0, 9.0, true)]
    public void Top_storey_bars_outside_the_beam_width_never_leave_the_concrete(double x, double y, bool far)
    {
        // Achado da conferência por fora no prédio de Paiva (26/12): pilar 20 × 50 sob vigas de 20 cm só numa direção, com
        // as barras subindo acima do topo do pilar fora da largura da viga. Pilar 20 × 40 (40 cm em X), viga 15 × 40 com o eixo no nó.
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.AddNode(3, x, y, 3);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.15, 0.40).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var c = r.Cover;
        // Faixa da viga em planta: meia largura menos cobrimento, estribo dela (5 mm) e meio φ.
        var half = 0.075 - c - 0.005 - 0.006;
        bool InBeam(Vector3 p) => Math.Abs(x == 2.0 ? p.X - 2 : p.Y - 5) <= half + 1e-6;
        foreach (var b in r.Bars.Where(b => b.Kind == RebarKind.Longitudinal))
        {
            // Acima do topo do pilar (3,00 m) só há a viga: todo ponto ali fica na largura dela; ao lado dela, com o cobrimento.
            Assert.All(b.Points.Where(p => p.Z > 3.00 - c - 0.006 + 1e-6), p => Assert.True(InBeam(p), $"{p}"));
            if (!InBeam(b.Points[0]) && !far)
            {
                // Desvio a 1:6: seis vezes o deslocamento na vertical, terminando na face de baixo da viga.
                var (from, to) = (b.Points[1], b.Points[2]);
                Assert.Equal(2.80, to.Z, 9);
                Assert.Equal(6 * Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y)), to.Z - from.Z, 9);
            }
        }

        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new Reacao.Codes.Concrete.Detailing.AdoptedBars(6, 0.012), new Reacao.Codes.Concrete.Detailing.AdoptedStirrups(0.005, 0.15))!;
        var check = detail.Checks.Single(k => k.Id == "ANCORAGEM_TOPO_PILAR");
        // Reto da face de baixo da viga ao topo do pilar, menos cobrimento, um φ da perna oposta e a dobra: 20 cm não dão o gancho todo.
        if (far)
            Assert.InRange(check.Provided, 0.10, 0.25);
    }

    [Theory]
    [InlineData(InsertionPoint.TopCenter, 0.48)] // face de cima da viga no topo do pilar: a altura toda dela
    [InlineData(null, 0.18)] // viga centrada no nó: só até o topo do pilar, meia altura
    public void Bars_beside_a_narrow_top_beam_rise_in_the_column_itself(InsertionPoint? point, double least)
    {
        // Comparação com o Eberick (31/12): pilar 30 × 70 (70 cm em Y) sob viga 25 × 60 só na direção X, 8 φ 12,5. As barras longe da viga
        // paravam embaixo dela, só com a perna: 10 cm de 29 pedidos.
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var model = Model(new Section("30x70", 0.21, 0.30 * 0.343 / 12, 0.70 * 0.027 / 12, 0.0046) { Bounds = new SectionBounds(-0.35, 0.35, -0.15, 0.15) });
        model.AddNode(3, 8, 5, 3);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.25, 0.60).ToCoreSection(), concrete)
            { Design = new MemberDesign { Role = MemberRole.Beam }, Placement = point is { } p ? new() { Point = p } : null });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(8, 0.0125), Stirrups = new StirrupSet(0.005, 0.15) }];
        var check = ConcreteMemberDesigner.DetailColumn(model, 1, new Forces(), new(8, 0.0125), new(0.005, 0.15))!.Checks.Single(k => k.Id == "ANCORAGEM_TOPO_PILAR");
        Assert.True(point is null ? check.Provided > 0.30 : check.Ok, $"{check.Provided} de {check.Required}"); // antes, 10 cm nos dois
        var bars = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var under = point is null ? 2.70 : 2.40;
        var beside = bars.Bars.Where(b => b.Kind == RebarKind.Longitudinal && Math.Abs(b.Points[0].Y - 5) > 0.2).ToList();
        Assert.NotEmpty(beside);
        Assert.All(beside, b =>
        {
            Assert.InRange(b.Points[1].Z, under + least, 3 - bars.Cover);
            Assert.Equal((b.Points[0].X, b.Points[0].Y), (b.Points[1].X, b.Points[1].Y)); // reta, sem desvio
        });
    }

    [Fact]
    public void Two_storey_column_offsets_the_lap_and_ties_the_middle_bars()
    {
        // Pedido do Revit: pilar 30 × 30 de dois lances de 3 m, 8 φ12,5 e φ5 c/15. As barras do meio das faces ficam a
        // (0,30 − 2(c + 0,005) − 0,0125)/2 do canto; com c = 3 cm, 10,9 cm > 20φt = 10 cm: grampo nas duas direções.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddNode(3, 0, 0, 6);
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 2, 3) })
            model.AddMember(new Member(id, model.GetNode(a), model.GetNode(b), new RectangleSection(0.30, 0.30).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Reinforcements = [.. new[] { 1, 2 }.Select(i => new MemberReinforcement(i) { Longitudinal = new BarSet(8, 0.0125), Stirrups = new StirrupSet(0.005, 0.15) })];
        var lower = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var upper = ConcreteMemberDesigner.ColumnRebars(model, 2, new Forces())!;
        Assert.Equal(2, lower.Bars.Count(b => b.Kind == RebarKind.Tie));

        // Estribos: 20 por lance, de 10 cm a 2,95 m, a 4φ do nó, além da ponta das barras do lance de cima (9.5.2.4.2); o do lance de
        // cima, sem emenda no topo, começa em 3,075 m.
        var s1 = lower.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        var s2 = upper.Bars.First(b => b.Kind == RebarKind.Stirrup); // os da emenda vêm depois
        Assert.Equal(2.95, s1.Points[0].Z + (s1.Count - 1) * s1.Spacing, 9);
        Assert.Equal(3.075, s2.Points[0].Z, 9);

        // Espera: dobra 1:6 de um φ para dentro e segue ao lado da barra de cima (entre eixos = φ, por contato).
        var bar = lower.Bars.First(b => b.Kind == RebarKind.Longitudinal);
        Assert.Equal(4, bar.Points.Count);
        Assert.Equal(3 - 6 * 0.0125, bar.Points[1].Z, 9);
        var above = upper.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Select(b => b.Points[0]).ToList();
        var gap = above.Min(p => Math.Sqrt(Math.Pow(p.X - bar.Points[2].X, 2) + Math.Pow(p.Y - bar.Points[2].Y, 2)));
        Assert.Equal(0.0125, gap, 9);
    }

    private static (MemberRebars Lower, MemberRebars Upper) Narrowing(double below)
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddNode(3, 0, 0, 6);
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        foreach (var (id, a, b, w) in new[] { (1, 1, 2, below), (2, 2, 3, 0.30) })
            model.AddMember(new Member(id, model.GetNode(a), model.GetNode(b), new RectangleSection(w, w).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Reinforcements = [.. new[] { 1, 2 }.Select(i => new MemberReinforcement(i) { Longitudinal = new BarSet(8, 0.0125), Stirrups = new StirrupSet(0.005, 0.15) })];
        return (ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!, ConcreteMemberDesigner.ColumnRebars(model, 2, new Forces())!);
    }

    private static double Plan(Vector3 a, Vector3 b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void Column_bars_bend_to_the_smaller_section_above_or_stop_and_get_starter_bars()
    {
        // 40 × 40 sob 30 × 30, concêntricos, 8 φ12,5: a barra de baixo fica encostada por dentro na de cima (entre eixos = φ),
        // para caber no estribo do lance de cima. A do meio da face anda 5 cm + φ = 6,25 cm e se desvia a 1:6; a do canto
        // andaria √2·5 cm + φ = 8,3 cm, mais que 7,5: termina no topo e a de cima ganha espera própria.
        var (lower, upper) = Narrowing(0.40);
        var above = upper.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Select(b => b.Points[0]).ToList();
        var center = above.Aggregate(new Vector3(0, 0, 0), (p, q) => p + q) * (1.0 / above.Count);
        var bent = lower.Bars.Where(b => b.Mark == "N1" && b.Points.Count == 4).ToList();
        Assert.Equal(4, bent.Count);
        foreach (var bar in bent)
        {
            var shift = Plan(bar.Points[2], bar.Points[1]);
            Assert.Equal(0.0625, shift, 9);
            Assert.Equal(3 - 6 * shift, bar.Points[1].Z, 9);
        }

        var inner = lower.Bars.Where(b => b.Mark == "N4").Select(b => b.Points[0]).ToList();
        Assert.Equal(4, inner.Count);
        Assert.All(inner.Concat(bent.Select(b => b.Points[2])), p =>
        {
            var mate = above.MinBy(q => Plan(p, q));
            Assert.Equal(0.0125, Plan(p, mate), 9);
            Assert.Equal(Plan(mate, center) - 0.0125, Plan(p, center), 9);
        });

        // 60 × 60 sob 30 × 30: o canto teria de andar √2·15 cm; a barra de baixo termina no topo e cada barra de cima
        // ganha uma espera N4 ao lado dela, de ℓb abaixo do nó até o traspasse acima.
        (lower, upper) = Narrowing(0.60);
        Assert.All(lower.Bars.Where(b => b.Mark == "N1"), b => Assert.Equal((2, 3.0), (b.Points.Count, b.Points[^1].Z)));
        var starters = lower.Bars.Where(b => b.Mark == "N4").ToList();
        Assert.Equal(8, starters.Count);
        var lb = Reacao.Codes.Concrete.Detailing.Anchorage.Basic(0.0125, new ConcreteDesignParameters(30), 500_000, goodBond: true);
        Assert.All(starters, s => Assert.Equal(3 - lb, s.Points[0].Z, 9));
        above = upper.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Select(b => b.Points[0]).ToList();
        Assert.All(starters, s => Assert.Equal(0.0125, above.Min(p => Plan(p, s.Points[0])), 9));
    }

    private sealed class TwoStoreys(double axial, double moment) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId == 2
            ? [new(0, -axial, 0, 0, 0, moment, 0), new(3, -axial, 0, 0, 0, -moment, 0)]
            : [new(0, -800, 0, 0, 0, 0, 0), new(3, -800, 0, 0, 0, 0, 0)];
    }

    private static (StructuralModel Model, ConcreteColumnDetail Lower, List<RebarPlacement> Bars) Storeys(double lower, double upper, double axial, double moment, bool reduced = false)
    {
        var model = Model(new RectangleSection(0.30, 0.40).ToCoreSection());
        model.SetDesignCriterion(new DesignCriterion("Pilar", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Column })
        {
            Options = reduced ? new Dictionary<string, string> { [ConcreteCriteriaKeys.ColumnReducedLap] = "true" } : [],
        });
        model.AddNode(3, 2, 5, 6);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.30, 0.40).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column }, Criterion = new CriterionLink("Pilar") });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(8, lower) }, new MemberReinforcement(2) { Longitudinal = new BarSet(8, upper) }];
        var forces = new TwoStoreys(axial, moment);
        return (model, ConcreteMemberDesigner.DetailColumn(model, 1, forces, new(8, lower))!, [.. ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal)]);
    }

    [Fact]
    public void Starters_follow_the_storey_above_them()
    {
        var c30 = new ConcreteDesignParameters(30);
        double Lb(double phi) => Reacao.Codes.Concrete.Detailing.Anchorage.Basic(phi, c30, 500_000, goodBond: true);

        // Sem reduzir pela sobra de aço (escolha do João, 30/12/2026), o traspasse comprimido é ℓb da maior bitola.
        Assert.Equal(Lb(0.020), Storeys(0.010, 0.020, 800, 0).Lower.Lap, 9);

        // Com a opção, só compressão, bitolas diferentes: o traspasse conta pela maior (φ 20), com o mínimo de 0,6ℓb (9.5.2.3). A As,mín de
        // cima (4,8 cm²) cabe nos 8 φ 10 de baixo (6,28 cm²), que servem de espera: 4,8/6,28 = 0,76 da tensão cheia.
        var (_, light, bars) = Storeys(0.010, 0.020, 800, 0, reduced: true);
        Assert.Equal(0.004 * 0.30 * 0.40 / (8 * Math.PI * 0.010 * 0.010 / 4) * Lb(0.020), light.Lap, 3);
        Assert.DoesNotContain(bars, b => b.Mark == "N4");

        // Cobertura com muito momento e pouca normal: as barras tracionam perto de fyd e o traspasse vai a 2·ℓb (9.5.2.2, 100 %
        // na mesma seção); os 8 φ 10 de baixo não cobrem a As de cima, e cada barra de cima ganha espera própria de φ 20.
        var (model, heavy, own) = Storeys(0.010, 0.020, 100, 170);
        Assert.InRange(heavy.Lap, 1.5 * Lb(0.020), 2 * Lb(0.020) + 1e-9);
        Assert.All(own.Where(b => b.Mark == "N1"), b => Assert.Equal(3.0, b.Points[^1].Z, 9));
        var starters = own.Where(b => b.Mark == "N4").ToList();
        Assert.Equal((8, 0.020), (starters.Count, starters[0].Diameter));
        Assert.All(starters, s => { Assert.Equal(3 - heavy.Lap, s.Points[0].Z, 9); Assert.Equal(3 + heavy.Lap, s.Points[^1].Z, 9); });
        // Automático, o lance de baixo (As,mín) já sai com barras que cobrem a As de cima: nenhuma espera a mais no nó, e a
        // verificação mostra as mesmas barras do detalhamento.
        var saved = model.Reinforcements;
        model.Reinforcements = [new MemberReinforcement(2) { Longitudinal = new BarSet(8, 0.020) }];
        var tall = new TwoStoreys(100, 170);
        var auto = ConcreteMemberDesigner.DetailColumn(model, 1, tall)!;
        Assert.True(auto.Ok && auto.Bars.Area >= ConcreteMemberDesigner.DetailColumn(model, 2, tall, new(8, 0.020))!.RequiredArea && auto.Bars.Area > 2 * auto.RequiredArea);
        Assert.DoesNotContain(ConcreteMemberDesigner.ColumnRebars(model, 1, tall)!.Bars, b => b.Mark == "N4");
        Assert.Equal(auto.Bars.Diameter * 1000, new ConcreteMemberDesigner().Check(model, tall, [1]).Single().Checks[0].Trail.Symbols.Single(x => x.Name == "φ,adot").Value, 9);
        model.Reinforcements = saved;
        // A fundação só leva esperas para as barras que nascem no pé.
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.4)], 2.0, 1.5, 0.5, 0.05, 25_000)
            { SoilPressure = 300, Bars = [new FoundationBars("a", 0.0125, 8), new FoundationBars("b", 0.010, 10)] }];
        Assert.Equal(8, ConcreteMemberDesigner.FoundationRebars(model, 1, new TwoStoreys(100, 170))!.Bars.Count(b => b.Mark == "F1.E"));
    }

    [Theory]
    [InlineData(8, 0.025, 12, 0.020, false)] // 39,27 + 37,70 + 4 esperas próprias de φ 20 (12,57) = 89,5 cm² > 80
    [InlineData(12, 0.020, 12, 0.020, true)] // 37,70 + 37,70 = 75,4 cm²
    [InlineData(12, 0.020, 8, 0.025, true)] // só 8 das 12 sobem: 39,27 + 8 φ 20 (25,13) = 64,4 cm²
    public void Splice_steel_counts_the_bars_of_both_storeys_and_the_starters(int below, double phiBelow, int count, double phi, bool ok)
    {
        // NBR 6118:2023, 17.3.5.3.2: 8 % de Ac inclusive na emenda. Em 25 × 40, 80 cm²; a soma do desenho, à mão, a 3 cm do piso.
        var section = new RectangleSection(0.25, 0.40).ToCoreSection();
        var model = Model(section);
        model.AddNode(3, 2, 5, 6);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Column } });
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(below, phiBelow) }, new MemberReinforcement(2) { Longitudinal = new BarSet(count, phi) }];
        var forces = new TwoStoreys(800, 0);

        var check = ConcreteMemberDesigner.DetailColumn(model, 1, forces, new(below, phiBelow))!.Checks.Single(c => c.Id == "AS_MAXIMA_EMENDA");
        var drawn = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.ColumnRebars(model, id, forces)!.Bars)
            .Where(b => b.Kind == RebarKind.Longitudinal && b.Points.Min(p => p.Z) < 3.03 && b.Points.Max(p => p.Z) > 3.03).Sum(b => Math.PI * b.Diameter * b.Diameter / 4);
        Assert.Equal(80, check.Required, 9);
        Assert.Equal(ok, check.Ok);
        Assert.Equal(drawn * 1e4, check.Provided, 6);

        // O que não fecha reprova o lance na lista de verificações, não só na tela de detalhamento.
        var results = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(model, forces, [1]), model, forces, []);
        Assert.Equal(!ok, results.Single().Checks.Any(c => c.Id == "AS_MAXIMA_EMENDA" && c.Utilization > 1));
    }

    private sealed class Counting(IDesignForces forces) : IDesignForces
    {
        public int Reads;
        public IReadOnlyList<DesignCombination> Combinations => forces.Combinations;
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            Interlocked.Increment(ref Reads);
            return forces.Stations(memberId, combination);
        }
    }

    [Fact]
    public void Splice_over_the_limit_because_of_the_storey_above_says_so_without_trying_other_sections()
    {
        // NBR 6118:2023, 17.3.5.3.2: as barras do lance de cima, sozinhas, já passam do máximo da seção dele; mudar a de baixo não resolve.
        var section = new RectangleSection(0.25, 0.40).ToCoreSection();
        var model = Model(section);
        model.AddNode(3, 2, 5, 6);
        model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Column } });
        var forces = new Counting(new TwoStoreys(100, 400));
        Assert.Contains(ConcreteMemberDesigner.DetailColumn(model, 2, forces)!.Checks, c => c.Id == "AS_MAXIMA" && !c.Ok);
        var results = new ConcreteMemberDesigner().Check(model, forces, [1]);

        forces.Reads = 0;
        var r = ConcreteMemberDesigner.WithDetailing(results, model, forces, []).Single();
        Assert.Contains(r.Checks, c => c.Id == "AS_MAXIMA_EMENDA" && c.Utilization > 1);
        Assert.Contains("aumente o lance de cima", r.Notes.Single(n => n.Id == "PILAR_SECAO_MINIMA").Message);
        Assert.True(forces.Reads < 20, $"{forces.Reads} leituras de esforços"); // testar seções lia mais de mil vezes
    }
}
