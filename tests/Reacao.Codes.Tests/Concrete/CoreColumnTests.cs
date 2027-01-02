using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Catalogs.Sections;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilar-parede composto (L, T e U) pela ABNT NBR 6118:2023, 15.9: esbeltez das lâminas contra o exemplo de Araújo, Curso de Concreto
/// Armado, vol. 3, 3ª ed., Dunas, 2010, seção 6.8, Figura 6.8.2, p. 122 a 124; seção composta contra a retangular e contra o equilíbrio
/// feito à mão; cortante, torção e ligação por estática.
/// </summary>
public class CoreColumnTests
{
    private sealed class Forces(params SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private sealed class TwoStoreys(SectionForces[] lower, SectionForces[] upper) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId == 1 ? lower : upper;
    }

    private static StructuralModel Model(string section, double length, double fck = 40, BendingAxis axis = BendingAxis.X, int storeys = 1)
    {
        Assert.True(ConcreteSections.TryParse(section, out var profile));
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        for (var i = 1; i <= storeys; i++)
        {
            model.AddNode(i + 1, 0, 0, i * length);
            model.AddMember(new Member(i, model.GetNode(i), model.GetNode(i + 1), profile!.ToCoreSection(axis), Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial())
                { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = new BucklingAxis { Length = length }, BucklingZ = new BucklingAxis { Length = length } } });
        }

        return model;
    }

    private static MemberCheckResult Check(StructuralModel model, IDesignForces forces) => new ConcreteMemberDesigner().Check(model, forces, [1]).Single();
    private static double Get(MemberCheckResult r, string id, string name) => r.Checks.Single(c => c.Id == id).Trail.Symbols.Single(s => s.Name == name).Value;
    private static SectionForces[] Constant(double length, double n, double vy = 0, double vz = 0, double t = 0, double my = 0, double mz = 0) =>
        [new(0, n, vy, vz, t, my, mz), new(length, n, vy, vz, t, my, mz)];

    [Fact]
    public void Araujo_u_shaped_wall_column_plates()
    {
        // Araújo, Figura 6.8.2: lâmina 1 (alma) com b = 2,00 m entre eixos, lâminas 2 (bordas) com 2,10 m, t = 20 cm, ℓ = 4,00 m.
        // ℓe = b/2 = 1,00 m e λ = 17 na alma; ℓe = ℓ/(1 + (ℓ/3b)²) = 2,85 m e λ = 49 nas bordas, acima de 35.
        Assert.Equal(17, WallColumn.Slenderness(WallEdges.BothSupported, 4, 2.00, 0.20), 0);
        var r = Check(Model("U 20x220 mesa 220x20", 4), new Forces(Constant(4, -15000)));
        Assert.Equal(2.10, Get(r, "LAMINA_PILAR_PAREDE", "b"), 9);
        Assert.Equal(2.85, Get(r, "LAMINA_PILAR_PAREDE", "ℓe"), 2);
        Assert.Equal(49, Get(r, "LAMINA_PILAR_PAREDE", "λi"), 0);
        Assert.Equal(CheckStatus.Ok, r.Status);
        // 15.9.3: 2,20 m em faixas de até 60 cm = 4 de 55 cm. Sem momento da análise, a mais comprimida sai do momento mínimo.
        Assert.Equal(0.55, Get(r, "LAMINA_PILAR_PAREDE", "a"), 9);
        Assert.True(Get(r, "LAMINA_PILAR_PAREDE", "Nd,i") > 15000 / 1.24 * 0.55 * 0.20);
        // Com o pé-direito de 2,20 m as bordas ficam em λ = 34 e o efeito localizado se dispensa (15.9.2).
        var low = Check(Model("U 20x220 mesa 220x20", 2.2), new Forces(Constant(2.2, -15000)));
        Assert.Equal(3.46 * 2.2 / (1 + Math.Pow(2.2 / 6.3, 2)) / 0.20, Get(low, "LAMINA_PILAR_PAREDE", "λi"), 9);
        Assert.Contains(low.Checks, c => c.Id == "LAMINA_PILAR_PAREDE" && c.Reference.Item == "15.9.2");
    }

    [Fact]
    public void Saved_bars_of_a_composite_column_are_the_ones_checked_and_drawn()
    {
        // U 20x220, mesas de 220x20: Ac = 3·2,20·0,20 − 2·0,20² = 1,24 m², As,máx = 496 cm².
        var forces = new Forces(Constant(4, -15000));
        (MemberCheckResult, StructuralModel) With(BarSet? bars, StirrupSet? stirrups = null)
        {
            var model = Model("U 20x220 mesa 220x20", 4);
            model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = bars, Stirrups = stirrups }];
            return (Check(model, forces), model);
        }

        var auto = Check(Model("U 20x220 mesa 220x20", 4), forces);
        var (r, model) = With(new(100, 0.016), new(0.008, 0.10));
        var n = Get(r, "PILAR_COMPOSTO", "n,adot");
        Assert.True(n >= 100 && Get(auto, "PILAR_COMPOSTO", "As") < Get(r, "PILAR_COMPOSTO", "As"));
        Assert.Equal(n * Math.PI * 0.8 * 0.8, Get(r, "PILAR_COMPOSTO", "As"), 9);
        Assert.Equal(n != 100, r.Notes.Any(x => x.Id == "BARRAS_GRAVADAS_DISTRIBUICAO"));
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Equal(n * Math.PI * 0.8 * 0.8 / 496, r.Checks.Single(c => c.Id == "AS_MAXIMA").Utilization, 9);
        // 18.5: 25 % da vertical da face mais armada, em cm²/m; φ 8 c/ 10 tem 5,03.
        Assert.Equal(Math.PI * 0.4 * 0.4 / 0.10, Get(r, "ESTRIBOS_GRAVADOS", "Ash"), 9);
        Assert.Equal((int)n, ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Sum(b => b.Count));

        // Barras de menos: reprovam (As,mín = 0,15·Nd/fyd = 15000·0,15/43,48 = 51,75 cm²), e seguem no desenho.
        var (few, fewModel) = With(new(20, 0.010));
        Assert.Equal(0.15 * 15000 / (500 / 1.15) * 10, Get(few, "AS_MINIMA", "As,mín"), 6);
        Assert.True(few.Checks.Single(c => c.Id == "AS_MINIMA").Utilization > 1);
        Assert.NotNull(ConcreteMemberDesigner.CompositeBars(fewModel, 1, forces));
        // Estribo aberto demais reprova: com φ 10, 12φ = 12 cm (18.4.3).
        Assert.Equal(0.25 / 0.12, With(null, new(0.008, 0.25)).Item1.Checks.Single(c => c.Id == "ESTRIBOS_GRAVADOS").Utilization, 9);
        // Bitola acima de 1/8 da lâmina: fica a automática, com aviso.
        var (thick, _) = With(new(40, 0.032));
        Assert.Contains(thick.Notes, x => x.Id == "BARRAS_GRAVADAS_SEM_USO");
        Assert.Equal(Get(auto, "PILAR_COMPOSTO", "As"), Get(thick, "PILAR_COMPOSTO", "As"));
    }

    [Fact]
    public void Composite_section_made_of_two_halves_is_the_rectangle()
    {
        var c = new ConcreteDesignParameters(30);
        ReinforcingBar[] bars = [new(-0.11, -0.26, 5e-4), new(0.11, -0.26, 5e-4), new(0.11, 0.26, 5e-4), new(-0.11, 0.26, 5e-4)];
        var whole = new RectangularColumnSection(0.30, 0.60, bars, c, fibers: 30);
        var halves = RectangularColumnSection.Composite([(-0.15, 0.15, -0.30, -0.10), (-0.15, 0.15, -0.10, 0.30)], bars, c);
        Assert.Equal(whole.MaxCompression, halves.MaxCompression, 6);
        foreach (var (n, mx, my) in new[] { (1500.0, 200.0, 0.0), (1500.0, -120.0, 60.0), (300.0, 0.0, -80.0), (-200.0, 40.0, 30.0) })
            Assert.Equal(whole.Utilization(n, mx, my), halves.Utilization(n, mx, my), 2);
    }

    [Fact]
    public void Asymmetric_section_resists_differently_in_each_sense()
    {
        // T 20×60 com mesa 100×20, C30, 4 barras de 5 cm² a 5 cm de cada face. Área 0,28 m²; centroide a
        // (0,12·0,30 + 0,16·0,50)/0,28 = 0,41429 m do pé da alma. N = 0, só as barras do lado tracionado (2 × 5 cm² em fyd, 434,8 kN),
        // com as outras fora: mesa comprimida, bloco parábola-retângulo de largura 1,00 m, e alma comprimida, 0,20 m.
        var c = new ConcreteDesignParameters(30);
        const double cg = 0.16 * 0.5 / 0.28 + 0.12 * 0.3 / 0.28;
        (double, double, double, double)[] parts = [(-0.10, 0.10, -cg, 0.60 - cg), (0.10, 0.50, 0.40 - cg, 0.60 - cg), (-0.50, -0.10, 0.40 - cg, 0.60 - cg)];
        double Moment(double barY, double width, double theta)
        {
            var section = RectangularColumnSection.Composite(parts, [new(-0.05, barY, 5e-4), new(0.05, barY, 5e-4)], c);
            var m = Math.Abs(section.Resistance(0, theta)!.Value.Mx);
            // Equilíbrio à mão: x pela parábola-retângulo cheia (0,80952·x de área, 0,41597·x de braço) quando a borda chega a 3,5 ‰; com o aço em
            // 10 ‰ a borda não chega, e o braço muda menos de 2 %.
            var tension = 1e-3 * 500_000 / 1.15;
            var x = tension / (0.80952 * 0.85 * c.Fcd * width);
            Assert.Equal(tension * (0.55 - 0.41597 * x), m, 0.02 * m);
            return m;
        }

        var flange = Moment(0.05 - cg, 1.00, Math.PI / 2);
        var web = Moment(0.55 - cg, 0.20, -Math.PI / 2);
        Assert.True(flange > web);
    }

    [Theory]
    [InlineData("L 20x100 mesa 80x20", BendingAxis.X)]
    [InlineData("L 20x100 mesa 80x20", BendingAxis.Y)]
    [InlineData("U 20x220 mesa 180x25", BendingAxis.X)]
    [InlineData("U 20x220 mesa 180x25", BendingAxis.Y)]
    [InlineData("T 20x90 mesa 120x20", BendingAxis.Y)]
    public void Bars_stay_inside_the_section_and_match_its_position(string name, BendingAxis axis)
    {
        var model = Model(name, 3, 30, axis);
        var forces = new Forces(Constant(3, -2000));
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!;
        var section = model.GetMember(1).Section;
        var (axes, box) = (model.GetMember(1).LocalAxes(), section.Bounds!);
        (double Y, double Z) Local(Vector3 p) => (axes[1, 0] * p.X + axes[1, 1] * p.Y + axes[1, 2] * p.Z, axes[2, 0] * p.X + axes[2, 1] * p.Y + axes[2, 2] * p.Z);
        var bars = r.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        var phi = bars[0].Diameter;
        // As da verificação = a das barras, e o centroide delas do mesmo lado do da caixa que o concreto: nas pontas da caixa há barras.
        Assert.Equal(Get(Check(model, forces), "PILAR_COMPOSTO", "As"), bars.Count * Math.PI * phi * phi / 4 * 1e4, 6);
        Assert.Equal(3, bars[0].Points[^1].Z, 9);
        var at = bars.Select(b => Local(b.Points[0])).ToList();
        var inset = r.Cover + r.Bars.First(b => b.Kind == RebarKind.Stirrup).Diameter + phi / 2;
        Assert.Equal(box.YMin + inset, at.Min(p => p.Y), 9);
        Assert.Equal(box.YMax - inset, at.Max(p => p.Y), 9);
        Assert.Equal(box.ZMin + inset, at.Min(p => p.Z), 9);
        Assert.Equal(box.ZMax - inset, at.Max(p => p.Z), 9);
        // Um estribo fechado por lâmina, com o cobrimento; a caixa deles é a da seção menos o cobrimento.
        var hoops = r.Bars.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        Assert.Equal(name[0] == 'U' ? 3 : 2, hoops.Count);
        Assert.Equal(box.YMin + r.Cover, hoops.SelectMany(h => h.Points).Min(p => Local(p).Y) - hoops[0].Diameter / 2, 9);
        // 18.2.4: toda barra fica a até 20φt da quina de um estribo ou de um grampo.
        var held = hoops.SelectMany(h => h.Points).Concat(r.Bars.Where(b => b.Kind == RebarKind.Tie).SelectMany(b => b.Points)).Select(Local).ToList();
        Assert.All(at, p => Assert.True(held.Min(q => Math.Abs(q.Y - p.Y) + Math.Abs(q.Z - p.Z)) <= 20 * hoops[0].Diameter + 2 * inset, $"{p}"));
        // Quantitativo: volume da seção inteira, e não só o da alma.
        Assert.Equal(section.Area * 3, ConcreteMemberDesigner.Quantities(model, forces).Members.Single().Volume, 6);
    }

    [Fact]
    public void Elastic_stresses_and_shear_flow_follow_statics()
    {
        // U 20×220 mesa 220×20: alma em pé (y pequeno), mesas em y. Área 1,24 m²; centroide a (0,44·0,10 + 0,80·1,20)/1,24 = 0,80968 m
        // da face de fora da alma; a alma fica a 0,70968 m do centroide, e as mesas a 2,00 m uma da outra.
        // Vy = 400 kN: 200 em cada mesa. Vz = 300 kN: 300 na alma e, pela distância ao centroide, 300·0,70968/2,00 = 106,45 em cada mesa.
        var web = Check(Model("U 20x220 mesa 220x20", 3), new Forces(Constant(3, -5000, vz: 300)));
        Assert.Equal(300, Get(web, "CORTANTE", "VSd"), 6);
        var both = Check(Model("U 20x220 mesa 220x20", 3), new Forces(Constant(3, -5000, vy: 400, vz: 300, t: 20)));
        Assert.Equal(200 + (300 * 0.70968 + 20) / 2, Get(both, "CORTANTE", "VSd"), 1);
        Assert.Contains(both.Notes, n => n.Id == "EMPENAMENTO_NAO_VERIFICADO");
        // Ligação com Vz: V·S/I, S = 0,20·2,00·1,00 = 0,40 m³ e Iy = 0,20·2,20³/12 + 2·(2,00·0,20³/12 + 0,40·1,00²) = 0,98013 m⁴.
        Assert.Equal(300 * 0.40 / 0.98013, Get(web, "LIGACAO_LAMINAS", "vSd"), 1);

        // L 20×100 mesa 100×20: a cortante no eixo da mesa passa a 1,00 − 0,10 − cz do centroide e torce; reparte-se por a³b.
        var l = Check(Model("L 20x100 mesa 100x20", 3, 30), new Forces(Constant(3, -1500, vy: 200)));
        // Centroide: (0,20·0,50 + 0,16·0,90)/0,36 = 0,67778 m do pé; braço 0,22222 m; 44,4 kN·m, metade em cada lâmina (mesmos lados).
        Assert.Equal(200 * 0.22222 / 2, Get(l, "CORTANTE", "TSd"), 2);
    }

    [Fact]
    public void Compression_resistance_matches_the_hand_calculation()
    {
        // Compressão que deixa a seção no limite com a armadura mínima... e um pouco mais de carga pede mais barras: 0,85·fcd·Ac + As·0,42·10⁶.
        var r = Check(Model("L 20x60 mesa 60x20", 2.8, 30), new Forces(Constant(2.8, -1500)));
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Equal(Math.Max(0.15 * 1500 / (500 / 1.15) * 10, 0.004 * 0.20 * 1e4), Get(r, "PILAR_COMPOSTO", "As,mín"), 6);
        // Acima da compressão centrada com 4 % de Ac nenhum conjunto passa: reprova, sem barras para a lista.
        var limit = 0.20 * (0.85 * 30000 / 1.4 + 0.04 * 420_000);
        var model = Model("L 20x60 mesa 60x20", 2.8, 30);
        var over = new Forces(Constant(2.8, -limit));
        Assert.True(Check(model, over).Utilization > 1);
        Assert.Null(ConcreteMemberDesigner.ColumnRebars(model, 1, over));
    }

    [Theory]
    [InlineData(380)]
    [InlineData(-380)]
    public void Moment_sense_reaches_the_right_edge(double my)
    {
        // My positivo comprime a face +z (convencoes.md), a da mesa do T em pé: o aproveitamento é o da seção montada aqui com as barras da lista.
        // Área 0,28 m²; centroide a (0,16·0,40 + 0,12·0,70)/0,28 = 0,52857 m do pé da alma.
        var model = Model("T 20x80 mesa 80x20", 2.8, 30);
        var forces = new Forces(Constant(2.8, -600, my: my));
        const double cg = (0.16 * 0.40 + 0.12 * 0.70) / 0.28;
        var axes = model.GetMember(1).LocalAxes();
        var bars = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Select(b => new ReinforcingBar(
            axes[1, 0] * b.Points[0].X + axes[1, 1] * b.Points[0].Y, axes[2, 0] * b.Points[0].X + axes[2, 1] * b.Points[0].Y, Math.PI * b.Diameter * b.Diameter / 4)).ToList();
        var section = RectangularColumnSection.Composite([(-0.10, 0.10, -cg, 0.80 - cg), (0.10, 0.40, 0.60 - cg, 0.80 - cg), (-0.40, -0.10, 0.60 - cg, 0.80 - cg)], bars, new ConcreteDesignParameters(30));
        var (right, wrong) = (section.Utilization(600, my, 0), section.Utilization(600, -my, 0));
        Assert.Equal(right, Check(model, forces).Checks.Single(c => c.Id == "PILAR_COMPOSTO").Utilization, 6);
        Assert.True(Math.Abs(right - wrong) > 0.05);
    }

    private sealed class Service(SectionForces[] ultimate, SectionForces[] frequent) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "QP" ? frequent : ultimate;
    }

    [Theory]
    [InlineData(150)]
    [InlineData(-150)]
    public void Crack_width_follows_stage_two_of_the_real_section(double my)
    {
        // 17.3.3.2 com αe = 15 no T em pé, momento e pouca normal: a linha neutra sai do equilíbrio feito aqui por faixas horizontais da
        // seção real (mesa em cima, comprimida com My > 0), e a tensão é a da barra mais longe dela. fctm do C30 (8.2.5) = 2,896 MPa.
        const double cg = (0.16 * 0.40 + 0.12 * 0.70) / 0.28, n = 60;
        var model = Model("T 20x80 mesa 80x20", 2.8, 30);
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceFrequent });
        var forces = new Service(Constant(2.8, -90, my: 1.4 * my), Constant(2.8, -n, my: my));
        var r = Check(model, forces);
        var axes = model.GetMember(1).LocalAxes();
        var bars = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal)
            .Select(b => (Z: Math.Sign(my) * (axes[2, 0] * b.Points[0].X + axes[2, 1] * b.Points[0].Y), A: Math.PI * b.Diameter * b.Diameter / 4, b.Diameter)).ToList();
        var (top, bottom) = my > 0 ? (0.80 - cg, -cg) : (cg, cg - 0.80);
        double Wide(double z) => Math.Sign(my) * z > 0.60 - cg ? 0.80 : 0.20;
        // Tensão do concreto 1·(z − z0) acima da linha neutra z0, e αe vezes isso nas barras.
        (double N, double M) Sum(double z0)
        {
            const int strips = 8000;
            var (dz, sum, moment) = ((top - bottom) / strips, 0.0, 0.0);
            for (var i = 0; i < strips; i++)
                if (bottom + (i + 0.5) * dz is var z && z > z0)
                    (sum, moment) = (sum + Wide(z) * dz * (z - z0), moment + Wide(z) * dz * (z - z0) * z);
            foreach (var b in bars)
                (sum, moment) = (sum + 15 * b.A * (b.Z - z0), moment + 15 * b.A * (b.Z - z0) * b.Z);
            return (sum, moment);
        }

        var (lo, hi) = (bottom, top - 0.01);
        for (var i = 0; i < 50; i++)
            if ((lo + hi) / 2 is var mid && Sum(mid) is var q && q.N > 0 && q.M / q.N < Math.Abs(my) / n) lo = mid; else hi = (lo + hi) / 2;
        var stress = 15 * (lo - bars.Min(b => b.Z)) * Math.Abs(my) / Sum(lo).M;
        Assert.Equal(stress, Get(r, "FISSURACAO", "σs"), 0.02 * stress);
        var phi = bars[0].Diameter;
        Assert.True(Get(r, "FISSURACAO", "wk") <= phi / (12.5 * 2.25) * stress / 210e6 * 3 * stress / 2896 * 1.05);
        Assert.InRange(r.Checks.Single(c => c.Id == "FISSURACAO").Utilization, 0.01, 1);
    }

    [Fact]
    public void Bars_lap_with_the_storey_above_and_thin_or_slender_plates_are_refused()
    {
        var model = Model("U 20x220 mesa 180x20", 3, storeys: 2);
        var forces = new Forces(Constant(3, -4000));
        var lower = ConcreteMemberDesigner.ColumnRebars(model, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        var upper = ConcreteMemberDesigner.ColumnRebars(model, 2, forces)!;
        var lap = lower[0].Points[^1].Z - 3;
        Assert.True(lap >= 0.20);
        // Cada barra sobe encostada na de cima da mesma posição, a um φ dela.
        Assert.All(lower.Zip(upper.Bars.Where(b => b.Kind == RebarKind.Longitudinal)), p =>
            Assert.Equal(p.First.Diameter, (p.First.Points[^1] - p.Second.Points[0] - new Vector3(0, 0, lap)).Length, 9));
        // 9.5.2.4: mais estribos na emenda do pé, a até 15 cm.
        var z = upper.Bars.Where(b => b.Mark == "N2").SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].Z + i * b.Spacing - 3)).Where(v => v <= lap).Order().ToList();
        Assert.All(z.Zip(z.Skip(1)), p => Assert.InRange(p.Second - p.First, 0.015, 0.15 + 1e-9));

        Assert.Contains(Check(Model("L 12x60 mesa 60x12", 2.8, 30), forces).Notes, n => n.Id == "PILAR_FINO");
        Assert.Contains(Check(Model("U 15x500 mesa 500x15", 5), forces).Notes, n => n.Id == "PILAR_PAREDE_ESBELTO");
    }

    [Fact]
    public void Bars_anchor_straight_in_the_foundation()
    {
        // NBR 6118:2023, 9.3.2.1 e 9.4.2.4, refeito à mão no C25: fctd = 0,7·0,3·25^(2/3)/1,4 = 1,2825 MPa, fbd = 2,25·fctd = 2,8857 MPa e
        // ℓb = φ/4·434,78/2,8857 = 37,67φ, os 38φ das tabelas de Bastos (UNESP) para o C25 em boa aderência. ℓb,nec = ℓb·As,calc/As,ef ≥ 0,3·ℓb; 10φ; 10 cm.
        StructuralModel On(double height)
        {
            var model = Model("L 20x60 mesa 60x20", 2.8, 30);
            model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.6, 0.6)], 2.5, 2.5, height, 0.05, 25_000) { SoilPressure = 300 }];
            return model;
        }

        // Sem fundação no modelo não há o que conferir.
        Assert.DoesNotContain(Check(Model("L 20x60 mesa 60x20", 2.8, 30), new Forces(Constant(2.8, -1500))).Checks, c => c.Id.StartsWith("ANCORAGEM"));
        // Momento que pede bem mais que a armadura mínima, perto do que as barras resistem.
        var heavy = new Forces(Constant(2.8, -1500, my: 250));
        var low = Check(On(0.20), heavy);
        var (phi, needed) = (Get(low, "PILAR_COMPOSTO", "φ,adot") / 1000, Get(low, "ANCORAGEM_FUNDACAO", "limite"));
        // A As pedida fica entre a que reprova o conjunto logo abaixo e a adotada.
        Assert.InRange(needed, 0.6 * 37.67 * phi, 37.68 * phi);
        // Da face de cima às duas malhas de φ 10 sobre o cobrimento: 20 − 5 − 2 = 13 cm.
        Assert.Equal(0.13, Get(low, "ANCORAGEM_FUNDACAO", "adotado"), 9);
        Assert.Equal(CheckStatus.Fails, low.Status);
        // A altura que a nota propõe ancora, e 5 cm a menos não; a sapata pede essa mesma altura ao se dimensionar.
        var model = On(0.20);
        var note = ConcreteMemberDesigner.WithDetailing([low], model, heavy, []).Single().Notes.Single(n => n.Id == "PILAR_ANCORAGEM").Message;
        var height = int.Parse(System.Text.RegularExpressions.Regex.Match(note, @"fundação 1 com (\d+) cm").Groups[1].Value) / 100.0;
        Assert.Equal(CheckStatus.Ok, Check(On(height), heavy).Status);
        Assert.Equal(CheckStatus.Fails, Check(On(height - 0.05), heavy).Status);
        Assert.Equal(height, ConcreteMemberDesigner.HeightToAnchor(model.Foundations[0], ConcreteMemberDesigner.StarterHeight(model, model.Foundations[0], heavy)), 9);
        // Pouco carregado: o mínimo de 9.4.2.5.
        var light = Check(On(0.40), new Forces(Constant(2.8, -300)));
        Assert.Equal(CheckStatus.Ok, light.Status);
        Assert.True(Get(light, "ANCORAGEM_FUNDACAO", "limite") >= Math.Max(0.3 * 37.67, 10) * Get(light, "PILAR_COMPOSTO", "φ,adot") / 1000 - 1e-4);
    }

    [Fact]
    public void Last_storey_bars_go_up_into_the_beam_and_bend()
    {
        // L com uma viga no eixo de cada lâmina e vigas de 50 cm com a face de cima 25 cm acima do nó.
        StructuralModel With(double depth)
        {
            var model = Model("L 20x60 mesa 60x20", 2.8, 30);
            model.AddNode(3, 5, 0, 2.8);
            model.AddMember(new Member(2, model.GetNode(2), model.GetNode(3), new RectangleSection(0.20, depth).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
            return model;
        }

        var forces = new Forces(Constant(2.8, -1500));
        var deep = With(0.50);
        var r = Check(deep, forces);
        Assert.Contains(r.Checks, c => c.Id == "ANCORAGEM_TOPO_PILAR");
        var bars = ConcreteMemberDesigner.ColumnRebars(deep, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        var (c, phi) = (ConcreteMemberDesigner.ColumnRebars(deep, 1, forces)!.Cover, bars[0].Diameter);
        Assert.All(bars, b => Assert.True((b.Points[^1] - b.Points[^2]).Length >= 8 * phi && Math.Abs(b.Points[^1].Z - b.Points[^2].Z) < 1e-9));
        // A perna de toda barra fica no concreto do L: a caixa de 60 cm com o canto vazio de 40.
        var (axes, box) = (deep.GetMember(1).LocalAxes(), deep.GetMember(1).Section.Bounds!);
        (double Y, double Z) Local(Vector3 p) => (axes[1, 0] * p.X + axes[1, 1] * p.Y, axes[2, 0] * p.X + axes[2, 1] * p.Y);
        Assert.All(bars.Where(b => b.Points.Max(p => p.Z) < 2.8).SelectMany(b => b.Points).Select(Local), p =>
        {
            Assert.InRange(p.Y, box.YMin + c, box.YMax - c);
            Assert.InRange(p.Z, box.ZMin + c, box.ZMax - c);
            Assert.True(p.Y < box.YMin + 0.20 - c || p.Z > box.ZMax - 0.20 + c, $"{p}");
        });
        // A barra longe da viga sobe até o nó, no concreto do pilar; as das faces opostas ficam um φ abaixo.
        Assert.Equal(2.8 - c - phi / 2, bars.Where(b => b.Points.Max(p => p.Z) < 2.8).Max(b => b.Points[^1].Z), 9);
        Assert.Contains(Check(With(0.20), new Forces(Constant(2.8, -1500, my: 320))).Checks, c => c.Id == "ANCORAGEM_TOPO_PILAR" && c.Utilization > 1);
    }

    [Fact]
    public void Starters_of_a_wall_wider_than_its_beam_do_not_anchor_in_it()
    {
        // L 20×60 que nasce numa viga de 20 cm: as barras da outra lâmina ficam fora dela.
        var model = Model("L 20x60 mesa 60x20", 2.8, 30);
        model.AddNode(3, -3, 0, 0);
        model.AddNode(4, 3, 0, 0);
        foreach (var (id, a, b) in new[] { (2, 3, 1), (3, 1, 4) })
            model.AddMember(new Member(id, model.GetNode(a), model.GetNode(b), new RectangleSection(0.20, 0.80).ToCoreSection(),
                Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var check = Check(model, new Forces(Constant(2.8, -500))).Checks.Single(c => c.Id == "ANCORAGEM_PILAR_NA_VIGA");
        Assert.True(check.Utilization > 1);
    }

    /// <summary>
    /// Emenda entre lances de seções diferentes (NBR 6118:2023, 9.5.2 e 17.3.5.3.2): toda barra de cima encontra, ao lado dela e dentro do
    /// concreto de baixo, uma barra que segue ou uma espera ancorada, e a taxa na emenda confere com as barras contadas no desenho.
    /// </summary>
    [Theory]
    [InlineData("U 20x220 mesa 180x20", "U 20x220 mesa 170x20")]
    [InlineData("U 25x220 mesa 180x25", "U 20x215 mesa 177x20")]
    [InlineData("T 30x100 mesa 100x30", "30 x 30")]
    [InlineData("80 x 80", "L 20x60 mesa 60x20")]
    [InlineData("L 20x120 mesa 120x20", "L 20x120 mesa 120x20", 1500)] // mesma seção: em cima o momento pede outras barras
    public void Every_upper_bar_is_spliced_where_the_section_changes(string below, string above, double upperMoment = 0)
    {
        var model = Stack(below, above);
        IDesignForces forces = new TwoStoreys(Constant(3, -900), Constant(3, -900, my: upperMoment));
        var composite = ConcreteMemberDesigner.IsComposite(model.GetMember(1)) ? 1 : 2;
        var r = new ConcreteMemberDesigner().Check(model, forces, [composite]).Single();
        Assert.DoesNotContain(r.Notes, n => n.Id == "EMENDA_PILAR_COMPOSTO");
        var check = r.Checks.Single(c => c.Id == "EMENDA_LANCES");
        Assert.True(check.Utilization <= 1, $"{check.Utilization}");

        List<RebarPlacement> Main(int id) => [.. ConcreteMemberDesigner.ColumnRebars(model, id, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal)];
        var (low, high) = (Main(1), Main(2));
        var rising = low.Where(b => b.Points[^1].Z > 3.1).ToList();
        Assert.Equal(high.Count, rising.Count);
        static double Flat(Vector3 a, Vector3 b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        var lap = check.Trail.Symbols.Single(s => s.Name == "ℓ0c").Value;
        Assert.True(lap > 0.2);
        foreach (var b in high)
        {
            var foot = b.Points[0];
            var s = rising.MinBy(o => Flat(o.Points[^1], foot))!;
            var clear = Flat(s.Points[^1], foot) - (s.Diameter + b.Diameter) / 2;
            Assert.True(clear >= -1e-9, "barra da emenda por cima da de cima");
            Assert.True(s.Diameter >= b.Diameter - 1e-9);
            Assert.True(s.Points[^1].Z - 3 >= lap + (clear > 4 * Math.Max(s.Diameter, b.Diameter) ? clear : 0) - 1e-6);
        }

        // Toda a emenda dentro do concreto do lance de baixo, com cobrimento.
        var m = model.GetMember(1);
        var box = m.Section.Bounds!;
        var corners = ConcreteMemberDesigner.CompositeCorners(m) ?? [(box.YMin, box.ZMin), (box.YMax, box.ZMin), (box.YMax, box.ZMax), (box.YMin, box.ZMax)];
        var axes = m.LocalAxes();
        Assert.All(rising, b =>
        {
            var (y, z) = (axes[1, 0] * b.Points[^1].X + axes[1, 1] * b.Points[^1].Y, axes[2, 0] * b.Points[^1].X + axes[2, 1] * b.Points[^1].Y);
Assert.All(new[] { (0.03, 0.0), (-0.03, 0.0), (0.0, 0.03), (0.0, -0.03) }, d => Assert.Contains(corners.Chunk(4), q =>
                y + d.Item1 >= q.Min(c => c.Item1) - 1e-9 && y + d.Item1 <= q.Max(c => c.Item1) + 1e-9 && z + d.Item2 >= q.Min(c => c.Item2) - 1e-9 && z + d.Item2 <= q.Max(c => c.Item2) + 1e-9));
        });

        static double Steel(IEnumerable<RebarPlacement> bars) => bars.Sum(b => Math.PI * b.Diameter * b.Diameter / 4);
        var (foot2, top) = ((Steel(high) + Steel(rising)) / model.GetMember(2).Section.Area, Steel(low) / m.Section.Area);
        Assert.Equal(Math.Max(foot2, top), Get2(check, "As,emenda") / Get2(check, "8 % de Ac") * 0.08, 6);
    }

    private static double Get2(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;

    private static StructuralModel Stack(string below, string above)
    {
        static Section Of(string name)
        {
            if (ConcreteSections.TryParse(name, out var p))
                return p!.ToCoreSection(BendingAxis.X);
            var sides = name.Split(" x ").Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) / 100).ToArray();
            return new RectangleSection(sides[0], sides[1]).ToCoreSection();
        }

        var model = Model("U 20x220 mesa 180x20", 3, storeys: 2);
        model = model.WithMember(model.GetMember(1).WithSection(Of(below)));
        return model.WithMember(model.GetMember(2).WithSection(Of(above)));
    }

    [Fact]
    public void Upper_wall_out_of_the_lower_column_goes_through_the_common_section()
    {
        // Mesa 10 cm mais curta em cima: o centroide anda e a alma de cima sai do contorno da de baixo.
        var model = Stack("U 20x220 mesa 180x20", "U 20x220 mesa 170x20");
        double At(double n) => Get2(Check(model, new Forces(Constant(3, n))).Checks.Single(c => c.Id == "EMENDA_LANCES"), "η");
        static double Centroid(double flange) => (2.20 * 0.20 * 0.10 + 2 * (flange - 0.20) * 0.20 * (flange + 0.20) / 2) / (2.20 * 0.20 + 2 * (flange - 0.20) * 0.20);
        var check = Check(model, new Forces(Constant(3, -900))).Checks.Single(c => c.Id == "EMENDA_LANCES");
        var shift = Centroid(1.80) - Centroid(1.70);
        Assert.Equal(shift, Get2(check, "fora"), 3);
        // σct = 0,25·(Nd/Acomum)·(1 − a0/a), a lâmina de 20 cm com a parte comum.
        var common = Get2(check, "σct") / (0.25 * shift / 0.20);
        Assert.InRange(common, 900 / (model.GetMember(2).Section.Area), 900 / (0.8 * model.GetMember(2).Section.Area));
        Assert.True(At(-9000) > At(-900));
    }

    [Fact]
    public void Joint_out_of_reach_is_reported_as_not_checked()
    {
        var forces = new Forces(Constant(3, -900));
        // Mesma seção: nem verificação nem aviso.
        var same = Check(Model("U 20x220 mesa 180x20", 3, storeys: 2), forces);
        Assert.DoesNotContain(same.Notes, n => n.Id == "EMENDA_PILAR_COMPOSTO");
        Assert.DoesNotContain(same.Checks, c => c.Id == "EMENDA_LANCES");
        // U sobre um pilar de 30 × 30: as lâminas ficam sem pilar embaixo.
        var model = Stack("30 x 30", "U 20x220 mesa 180x20");
        var r = new ConcreteMemberDesigner().Check(model, forces, [2]).Single();
        Assert.Equal(CriteriaIssueKind.Error, r.Notes.Single(n => n.Id == "EMENDA_PILAR_COMPOSTO").Kind);
    }
}
