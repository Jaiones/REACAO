using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos de J. K. Wight e J. G. MacGregor, <i>Reinforced Concrete: Mechanics and Design</i>, 6ª ed., Pearson, 2012 (ACI 318-11,
/// polegadas e kips), do modelo até as barras. As cargas do livro já são de cálculo. O aço dele é multiplicado por
/// φ·fy/fyd (414 MPa com φ 0,75 ou 0,9, contra 500/1,15) para a comparação ser de forças, e não de normas.
/// </summary>
public sealed class MacGregorTests(ITestOutputHelper output)
{
    private const double In = 0.0254, In2 = 6.4516, Kip = 4.448222, KipFt = 1.355818, Fyd = 500_000 / 1.15;
    private const double Shear = 0.75 * 413_685 / Fyd, Bending = 0.9 * 413_685 / Fyd;

    private void Near(string item, double book, double actual, double relative)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= relative * Math.Abs(book), $"{item}: livro {book}, Reação {actual}");
    }

    private static Material C(double fck) => Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial();

    private static Member Beam(StructuralModel m, int id, int a, int b, double bw, double h, double fck) =>
        new(id, m.GetNode(a), m.GetNode(b), new RectangleSection(bw, h).ToCoreSection(), C(fck)) { Design = new MemberDesign { Role = MemberRole.Beam } };

    private static LoadCase Load(StructuralModel m)
    {
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        return g;
    }

    private static ResultDesignForces Solve(StructuralModel m) => new(LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m)));

    private static double Symbol(MemberCheckResult r, string check, string name) => r.Checks.Single(c => c.Id == check).Trail.Symbols.Single(s => s.Name == name).Value;

    private static MemberCheckResult Check(StructuralModel m, IDesignForces f, int id) => new ConcreteMemberDesigner().Check(m, f).Single(r => r.MemberId == id);

    // Viga de 14 × 30 pol. que recebe no meio outra(s) de 12 × 21 pol., com 45 kip cada, de um lado só ou dos dois.
    private static (StructuralModel Model, ResultDesignForces Forces) Hung(bool both)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 3, 0, 0); m.AddNode(3, 6, 0, 0); m.AddNode(4, 3, 4, 0);
        if (both) m.AddNode(5, 3, -4, 0);
        foreach (var i in both ? new[] { 1, 3, 4, 5 } : [1, 3, 4])
            m.AddSupport(Support.Fixed(m.GetNode(i)));
        var g = Load(m);
        m.AddMember(Beam(m, 1, 1, 2, 14 * In, 30 * In, 25)); m.AddMember(Beam(m, 2, 2, 3, 14 * In, 30 * In, 25));
        foreach (var id in both ? new[] { 3, 4 } : [3])
        {
            m.AddMember(Beam(m, id, 2, id + 1, 12 * In, 21 * In, 25));
            g.Add(new MemberUniformLoad(m.GetMember(id), LoadDirection.GlobalZ, both ? -100 : -250));
        }

        return (m, Solve(m));
    }

    /// <summary>
    /// Exemplo 6-4 (p. 301 e 302): 90 kip de duas vigas de 21 pol. numa de 30 pedem 63 kip de suspensão, 1,40 pol². Antes, o
    /// detalhamento só avisava, e os estribos automáticos saíam φ 5 c/ 10, sem ela.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Suspensao_entra_nos_estribos_da_viga_de_apoio(bool both)
    {
        var (m, f) = Hung(both);
        var r = Check(m, f, 1);
        var (rd, area) = (Symbol(r, "ARMADURA_SUSPENSAO", "Rd"), Symbol(r, "ARMADURA_SUSPENSAO", "As,susp"));
        Near("Ex. 6-4: força nos estribos, kip", 63, area * 1e-4 * Fyd / rd * 90, 0.002);
        Near("Ex. 6-4: As da suspensão, cm²", 1.40 * In2 * Shear, area / rd * 90 * Kip, 0.01);
        Assert.DoesNotContain(r.Notes, n => n.Id == "ARMADURA_SUSPENSAO");
        foreach (var id in new[] { 1, 2 })
            Assert.InRange(Check(m, f, id).Checks.Single(c => c.Id == "ARMADURA_SUSPENSAO").Utilization, 0.3, 1);

        // Os estribos desenhados até h2/2 do nó, 15 pol. (menos que bw/2 + h1/2, 16,5), cobrem metade da suspensão mais a cortante e a torção do trecho.
        var detail = ConcreteMemberDesigner.DetailBeam(m, 1, f)!;
        Assert.True(detail.Result.Checks.Single(c => c.Id == "ESTRIBOS").Ok);
        var near = ConcreteMemberDesigner.BeamRebars(m, 1, f)!.Bars.Where(b => b.Kind == RebarKind.Stirrup)
            .SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].X + i * b.Spacing)).Count(x => x > 3 - 15 * In - 1e-6);
        Assert.True(near * detail.Stirrups.AreaPerLength * detail.Stirrups.Spacing * 1e4 >= area / 2, $"{near} estribos {detail.Stirrups}");

        // O estribo que só cobre cortante e torção não tem sobra: a da torção não conta como suspensão.
        var plain = Symbol(r, "ARMADURA_SUSPENSAO", "Asw/s") * 1e-4;
        if (!both)
            Assert.True(plain > Symbol(r, "CORTANTE", "Asw/s") * 1e-4 * 1.2, "a torção entra no que a viga já pede");
        m.Reinforcements = [new MemberReinforcement(1) { Stirrups = new(0.0063, 2 * Math.PI * 0.0063 * 0.0063 / 4 / (plain * 1.02), 2) }];
        Assert.True(Check(m, f, 1).Checks.Single(c => c.Id == "ARMADURA_SUSPENSAO").Utilization > 5);
    }

    /// <summary>Exemplo 7-2 (p. 346 a 350): balanço de 14 × 24 pol. com Mu 228 kip·ft, Vu 57,1 kip e Tu 28 kip·ft.</summary>
    [Fact]
    public void Torcao_do_modelo_as_barras()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 54 * In, 0, 0); m.AddSupport(Support.Fixed(m.GetNode(1)));
        var g = Load(m);
        m.AddMember(Beam(m, 1, 1, 2, 14 * In, 24 * In, 20));
        g.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -0.42 * Kip / 0.3048));
        g.Add(new MemberPointLoad(m.GetMember(1), LoadDirection.GlobalZ, -56 * Kip, 48 * In));
        g.Add(new MemberPointMoment(m.GetMember(1), LoadDirection.GlobalX, 28 * KipFt, 48 * In));
        var f = Solve(m);
        var r = Check(m, f, 1);
        Near("Ex. 7-2: Mu", 228 * KipFt, Symbol(r, "FLEXAO", "Md"), 0.01);
        Near("Ex. 7-2: estribo da torção, um ramo, cm²/m", 0.0204 * In2 / In * Shear, Symbol(r, "TORCAO", "A90/s"), 0.04);
        Near("Ex. 7-2: As da flexão, cm²", 2.63 * In2 * Bending, Symbol(r, "FLEXAO", "As"), 0.05);
        var detail = ConcreteMemberDesigner.DetailBeam(m, 1, f)!;
        Assert.All(detail.Result.Checks, c => Assert.True(c.Ok, c.Id));
        // Livro: At/s + Av/s/2 = 0,0371 pol²/pol por ramo.
        Near("Ex. 7-2: estribo por ramo, cm²/m", 0.0371 * In2 / In * Shear, detail.Result.Checks.Single(c => c.Id == "ESTRIBOS").Required / 2, 0.06);
    }

    // Viga-parede de 20 × 108 pol. com 954 kip a 78 pol. de um apoio, vão de 198.
    private static (StructuralModel Model, ResultDesignForces Forces) Deep()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 198 * In, 0, 0);
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, true])); m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, true]));
        var g = Load(m);
        m.AddMember(Beam(m, 1, 1, 2, 20 * In, 108 * In, 28));
        g.Add(new MemberPointLoad(m.GetMember(1), LoadDirection.GlobalZ, -954 * Kip, 78 * In));
        return (m, Solve(m));
    }

    /// <summary>
    /// Exemplo 17-2 (p. 913 a 920): tirante de 442 kip com braço de 97,2 pol. O braço do CEB, que o Reação usa, é menor, e o tirante
    /// sai 30 % maior. Antes, as barras automáticas eram as da viga esbelta: 6 φ 32, 48 cm² contra os 59 da verificação.
    /// </summary>
    [Fact]
    public void Viga_parede_leva_o_tirante_as_barras()
    {
        var (m, f) = Deep();
        var r = Check(m, f, 1);
        Near("Ex. 17-2: maior reação", 578 * Kip, Symbol(r, "VIGA_PAREDE", "FSd") * Symbol(r, "VIGA_PAREDE", "z") / Symbol(r, "VIGA_PAREDE", "a"), 0.005);
        Near("Ex. 17-2: tirante × braço", 442 * Kip * 97.2 * In, Symbol(r, "VIGA_PAREDE", "FSd") * Symbol(r, "VIGA_PAREDE", "z"), 0.05);
        var tie = Symbol(r, "VIGA_PAREDE", "As");
        Assert.InRange(tie * Fyd / (442 * Kip), 1, 1.35);

        var detail = ConcreteMemberDesigner.DetailBeam(m, 1, f)!;
        Assert.True(detail.Bottom.Area >= tie - 1e-9, $"{detail.Bottom} contra {tie * 1e4:0.0} cm²");
        Assert.All(detail.Result.Checks, c => Assert.True(c.Ok, c.Id));
        // O tirante inteiro chega aos apoios (22.4.4.2), e a malha de cada face tem 0,075 % de b nas duas direções (22.4.4.1 e 22.4.4.3).
        var ends = Assert.Single(detail.Result.Bars, b => b.Bottom);
        Assert.Equal(detail.Bottom.Count, ends.Quantity);
        var mesh = Symbol(r, "VIGA_PAREDE", "As,malha");
        Assert.True(detail.Stirrups.AreaPerLength / detail.Stirrups.Legs >= mesh - 1e-9);
        var sides = ConcreteMemberDesigner.BeamRebars(m, 1, f)!.Bars.Where(b => b.Mark == $"N{detail.Result.Bars.Count + 2}").ToList();
        Assert.True(sides.Sum(b => Math.PI * b.Diameter * b.Diameter / 4) / 2 >= mesh * 108 * In - 1e-9);

        // As barras de antes, gravadas: a verificação as comparava só com a flexão, que a viga-parede não tem, e passavam.
        m.Reinforcements = [new MemberReinforcement(1) { Bottom = new(6, 0.032) }];
        Near("Ex. 17-2: 6 φ 32 contra o tirante", tie / (6 * Math.PI * 0.032 * 0.032 / 4), Check(m, f, 1).Checks.Single(c => c.Id == "ARMADURA_ADOTADA").Utilization, 1e-6);
    }

    /// <summary>
    /// Exemplo 17-3 (p. 923 a 935): viga-parede de dois vãos de 20 pés, 24 × 120 pol., com 1.576 kip no meio de cada vão, sobre pilares de
    /// 20 e 45 pol. O livro usa os momentos de viga esbelta e acha 558 kip embaixo e 617 no apoio, com 96 pol. de braço; o do CEB dá 78, e o
    /// positivo daqui ainda sobe com a deformação por cortante. O nó do pilar que nasce na viga divide o vão sem mudar a conta.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Viga_parede_continua(bool split)
    {
        var m = new StructuralModel();
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(i + 1, 240 * In * i, 0, 0);
            m.AddSupport(new Support(m.GetNode(i + 1), [i == 0, true, true, true, false, true]));
            m.AddMember(new Member(11 + i, m.AddNode(11 + i, 240 * In * i, 0, -3), m.GetNode(i + 1), new RectangleSection(24 * In, (i == 1 ? 45 : 20) * In).ToCoreSection(), C(28))
            { Design = new MemberDesign { Role = MemberRole.Column }, ConnectionAtEnd = EndConnection.Pinned });
            m.AddSupport(Support.Fixed(m.GetNode(11 + i)));
        }

        var g = Load(m);
        for (var i = 1; i < 3; i++)
        {
            var (from, to) = (i, i + 1);
            if (split)
            {
                m.AddNode(20 + i, 240 * In * (i - 0.5), 0, 0);
                m.AddMember(Beam(m, 20 + i, i + 1, 20 + i, 24 * In, 120 * In, 28)); // a segunda metade, ao contrário
                to = 20 + i;
            }

            m.AddMember(Beam(m, i, from, to, 24 * In, 120 * In, 28));
            g.Add(new MemberPointLoad(m.GetMember(i), LoadDirection.GlobalZ, -1576 * Kip, 120 * In));
        }

        var f = Solve(m);
        Near("Ex. 17-3: reação da ponta", 492 * Kip, f.ForcesAt(1, "ELU", 0)!.Vz, 0.01);
        foreach (var id in split ? new[] { 1, 2, 21, 22 } : [1, 2])
        {
            var r = Check(m, f, id);
            double Value(string name) => Symbol(r, "VIGA_PAREDE", name);
            Near("Ex. 17-3: braço do CEB, 0,65·h", 78 * In, Value("z"), 1e-6);
            Near("Ex. 17-3: braço da carga", 120 * In, Value("a"), 0.10);
            Assert.InRange(Value("FSd") * 78 / 96 / (558 * Kip), 1, 1.25);
            // Metade nos 20 % de cima e metade no meio, com ℓ/h = 2 (22.4.4.1).
            // O momento do eixo do apoio, 3·P·ℓ/16, daria 739 kip; com a deformação por cortante sobram 626. O livro leva as bielas às partes do pilar
            // de 45 pol. e fica com 617. O resto da diferença para ele é o braço, 0,65·h contra 0,80·h.
            var top = (Value("As,sup") + Value("As,meio")) * Fyd * 78 / 96;
            Near("Ex. 17-3: tirante do apoio, com o braço do livro", 3 * 1576 * Kip * 240 / 16 / 96 / 1.18, top, 1e-3);
            Near("Ex. 17-3: tirante do apoio do livro", 617 * Kip, top, 0.02);
            Near("Ex. 17-3: metade em cima", Value("As,meio"), Value("As,sup"), 1e-6);
            Near("Ex. 17-3: meio pilar de 45 pol.", 22.5 * In, Value("c"), 1e-6);
            Assert.DoesNotContain(r.Checks, c => c.Id is "FLEXAO" or "CORTANTE");
            Assert.DoesNotContain(r.Notes, n => n.Kind == CriteriaIssueKind.Error || n.Id == "VIGA_PAREDE_APOIO");
            // Nó do apoio: 1.084 kip em 24 × 22,5 pol. dão 13,8 MPa; o ACI, com 0,75·0,85·0,8·f'c, deixa 14,1, e a NBR 6118 fcd3 = 12,8. A barra reprova.
            Near("Ex. 17-3: tensão no apoio interno, MPa", 13.8, Value("σapoio") / 1000, 0.01);
            Near("Ex. 17-3: aproveitamento", Value("σapoio") / Value("fcd3"), r.Checks.Single(c => c.Id == "VIGA_PAREDE").Utilization, 1e-9);
            Assert.Equal(split, r.Notes.Single(n => n.Id == "VIGA_PAREDE_DETALHAMENTO").Message.Contains("não saem automáticas"));
            if (split)
            {
                Assert.Null(ConcreteMemberDesigner.DetailBeam(m, id, f));
                Assert.Null(ConcreteMemberDesigner.BeamRebars(m, id, f));
                continue;
            }

            var detail = ConcreteMemberDesigner.DetailBeam(m, id, f)!;
            // Só a ancoragem do tirante no pilar de 20 pol. não fecha: o livro usa placas de ancoragem na ponta.
            Assert.All(detail.Result.Checks, k => Assert.True(k.Ok || k.Id == "ANCORAGEM_APOIO", k.Id));
            // Na face do pilar do meio, a armadura do apoio sai inteira, cada faixa com a sua parte, e o tirante corre todo o vão.
            double Steel(double x, double from, double to) => ConcreteMemberDesigner.BeamRebars(m, 1, f)!.Bars.Concat(ConcreteMemberDesigner.BeamRebars(m, 2, f)!.Bars)
                .Where(r => r.Kind == RebarKind.Longitudinal && r.Points.Zip(r.Points.Skip(1)).Any(p => Math.Abs(p.First.Z - p.Second.Z) < 0.01
                    && Math.Min(p.First.X, p.Second.X) < x && Math.Max(p.First.X, p.Second.X) > x && p.First.Z + 60 * In is var z && z > from * 120 * In && z < to * 120 * In))
                .Sum(r => Math.PI * r.Diameter * r.Diameter / 4);
            var face = 240 * In + (id == 1 ? -22.5 : 22.5) * In;
            Assert.InRange(Steel(face, 0.8, 1) / Value("As,sup"), 1, 2); // as corridas dos dois vãos passam de 12 m e se emendam sobre o apoio
            Assert.InRange(Steel(face, 0.2, 0.8) / Value("As,meio"), 1, 1.15);
            Assert.InRange(Steel(120 * In * (2 * id - 1), 0, 0.15) / Value("As"), 1, 1.25); // com a malha das laterais que cai na faixa do tirante
        }

        // Armadura gravada: a de cima é comparada com a do apoio, que a biapoiada não tem.
        var needed = Symbol(Check(m, f, 1), "VIGA_PAREDE", "As,sup");
        m.Reinforcements = [new MemberReinforcement(1) { Bottom = new(20, 0.032), Top = new(4, 0.032) }];
        Near("Ex. 17-3: 4 φ 32 em cima", needed / (4 * Math.PI * 0.032 * 0.032 / 4), Check(m, f, 1).Checks.Single(c => c.Id == "ARMADURA_ADOTADA").Utilization, 1e-6);
    }

    /// <summary>O negativo do apoio só cai entre dois vãos de viga-parede: o do balanço vem do equilíbrio, e o do vão esbelto fica como está.</summary>
    [Theory]
    [InlineData(4.0, true, 0.8475)]
    [InlineData(2.4, true, 1.0)]
    [InlineData(8.0, true, 1.0)]
    [InlineData(2.0, false, 1.0)]
    public void Viga_parede_negativo_por_apoio(double next, bool supported, double kept)
    {
        var m = new StructuralModel();
        foreach (var (id, x) in new[] { (1, 0.0), (2, 4.0), (3, 4.0 + next) }) m.AddNode(id, x, 0, 0);
        for (var i = 1; i <= (supported ? 3 : 2); i++) m.AddSupport(new Support(m.GetNode(i), [i == 1, true, true, true, false, true]));
        var g = Load(m);
        for (var i = 1; i < 3; i++) { m.AddMember(Beam(m, i, i, i + 1, 0.30, 2.0, 30)); g.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -200)); }
        var f = Solve(m);
        var r = Check(m, f, 1);
        var negative = (Symbol(r, "VIGA_PAREDE", "As,sup") + Symbol(r, "VIGA_PAREDE", "As,meio")) * Fyd * Symbol(r, "VIGA_PAREDE", "z");
        Near($"Negativo no apoio, vizinho de {next} m", -f.ForcesAt(1, "ELU", 4)!.My * kept, negative, 0.001);
    }

    /// <summary>O negativo que sobra com a deformação por cortante, contra a análise de dois vãos com a área de cisalhamento 5/6·A (ν = 0,2).</summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(3.0)]
    public void Viga_parede_negativo_com_deformacao_por_cortante(double ratio)
    {
        double Hogging(bool shear)
        {
            var m = new StructuralModel();
            for (var i = 0; i < 3; i++) { m.AddNode(i + 1, 2 * ratio * i, 0, 0); m.AddSupport(new Support(m.GetNode(i + 1), [i == 0, true, true, true, false, true])); }
            var g = Load(m);
            var section = new RectangleSection(0.20, 2.0).ToCoreSection();
            for (var i = 1; i < 3; i++)
            {
                m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), shear ? section with { ShearAreaZ = section.Area * 5 / 6 } : section, C(30)) { Design = new MemberDesign { Role = MemberRole.Beam } });
                g.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -100));
            }

            return -Solve(m).ForcesAt(1, "ELU", 2 * ratio)!.My;
        }

        Near($"Negativo com cortante, l/h = {ratio}", Hogging(true) / Hogging(false), Codes.Concrete.Beams.DeepBeam.NegativeKept(2 * ratio, 2), 0.005);
    }

    /// <summary>
    /// A viga do 17-2 com mesa: a seção T passava pela conta de viga esbelta, sem aviso. A mesa não muda bielas nem tirante.
    /// </summary>
    [Fact]
    public void Viga_parede_com_mesa()
    {
        var (web, webForces) = Deep();
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("T 50,8x274,3 mesa 150x12", out var tee));
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 198 * In, 0, 0);
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, true])); m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, true]));
        var g = Load(m);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), tee!.ToCoreSection(), C(28)) { Design = new MemberDesign { Role = MemberRole.Beam } });
        g.Add(new MemberPointLoad(m.GetMember(1), LoadDirection.GlobalZ, -954 * Kip, 78 * In));
        var f = Solve(m);
        var tie = Symbol(Check(m, f, 1), "VIGA_PAREDE", "As");
        Near("Ex. 17-2 com mesa: tirante, cm²", Symbol(Check(web, webForces, 1), "VIGA_PAREDE", "As") * 1e4, tie * 1e4, 0.01);
        Assert.True(ConcreteMemberDesigner.DetailBeam(m, 1, f)!.Bottom.Area >= tie - 1e-9);
    }

    /// <summary>Exemplo 17-4 (p. 937 a 942), consolo, e 17-6 (p. 948 a 952), dente Gerber: a força do tirante, com o γn 1,2 da NBR 6118, 22.2.</summary>
    [Fact]
    public void Consolo_e_dente()
    {
        var corbel = Corbel.Design(134 * Kip, 26.8 * Kip, 9.5 * In, 16 * In, 20 * In, 18 * In, 6 * In, new(34.5), gammaN: 1.2);
        Near("Ex. 17-4: tirante", 132 * Kip, corbel.Tie, 0.05);
        // Lidas na Figura 17-43: 6 pol. da carga à face e 4 até a suspensão. O livro não majora por γn e usa braço menor.
        var dapped = Corbel.Gerber(64 * Kip, 12.8 * Kip, 6 * In, 4 * In, 15 * In, 15 * In, 13 * In, 4 * In, new(20.7), gammaN: 1.2);
        Near("Ex. 17-6: tirante", 76.8 * Kip, dapped.Tie, 0.15);
        Near("Ex. 17-6: suspensão, um ramo de cada lado do dente", 64 * Kip * 1.2 / Fyd, dapped.Suspension, 0.01);
    }

    /// <summary>Exemplo 15-5 (p. 845 a 854): sapata associada de 25'4" × 8' × 40 pol., pilares com 480 e 720 kip de cálculo.</summary>
    [Fact]
    public void Sapata_associada()
    {
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 16 * In, 24 * In), new(2, 24 * In, 24 * In)], 304 * In, 96 * In, 40 * In, 0.075, 20_000)
        { SoilPressure = 240, OffsetX = 144 * In, FillHeight = 0 };
        FoundationLoad[] Loads(int n) => n == 1 ? [new("ELS", false, 350 * Kip), new("ELU", true, 480 * Kip)] : [new("ELS", false, 525 * Kip), new("ELU", true, 720 * Kip)];
        var r = FoundationDesigner.Check(f, Loads, n => n == 1 ? (0, 0) : (240 * In, 0));
        double Value(string name) => r.Checks.Single(c => c.Id == "VIGA_ASSOCIADA").Trail.Symbols.Single(s => s.Name == name).Value;
        Near("Ex. 15-5: momento negativo", 2100 * KipFt, -Value("Md−"), 0.01);
        Near("Ex. 15-5: cortante na face do pilar", 499 * Kip, Value("VSd"), 0.01);
        Near("Ex. 15-5: As de cima, cm²", 13.5 * In2 * Bending, Value("As,sup"), 0.03);
    }

    /// <summary>
    /// Exemplo 5-1 (p. 173 a 180): vigas de 12 × 24 pol. com vãos de 28, 24 e 28 pés, pilares de 18 pol. com 11 pés em cima e embaixo, e a
    /// sobrecarga posta para cada momento. Com ela em todos os vãos, o positivo sai menor, e a norma só aceita isso com
    /// sobrecarga até metade do total (NBR 6118:2023, 14.6.6.3). Antes, o programa não avisava.
    /// </summary>
    [Fact]
    public void Sobrecarga_alternada_entre_vaos()
    {
        const double Ft = 0.3048;
        (StructuralModel Model, ResultDesignForces Forces) Frame(double live, bool grouped = false)
        {
            var m = new StructuralModel();
            double[] x = [0, 28 * Ft, 52 * Ft, 80 * Ft];
            var mat = C(25);
            var column = new RectangleSection(18 * In, 18 * In).ToCoreSection();
            for (var i = 0; i < 4; i++)
            {
                m.AddNode(i + 1, x[i], 0, 0); m.AddNode(i + 11, x[i], 0, -11 * Ft); m.AddNode(i + 21, x[i], 0, 11 * Ft);
                m.AddSupport(Support.Fixed(m.GetNode(i + 11))); m.AddSupport(Support.Fixed(m.GetNode(i + 21)));
                m.AddMember(new Member(i + 11, m.GetNode(i + 11), m.GetNode(i + 1), column, mat) { Design = new MemberDesign { Role = MemberRole.Column } });
                m.AddMember(new Member(i + 21, m.GetNode(i + 1), m.GetNode(i + 21), column, mat) { Design = new MemberDesign { Role = MemberRole.Column } });
            }

            for (var i = 1; i < 4; i++) m.AddMember(Beam(m, i, i, i + 1, 12 * In, 24 * In, 25));
            LoadCase Case(string name, LoadNature nature, double w, params int[] spans)
            {
                var c = new LoadCase(name) { Nature = nature };
                foreach (var i in spans) c.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -w * Kip / Ft));
                m.AddLoadCase(c);
                return c;
            }

            var g = Case("G", LoadNature.Permanent, 1.37, 1, 2, 3);
            LoadCase[] q = [Case("todos", LoadNature.Variable, live, 1, 2, 3), Case("pontas", LoadNature.Variable, live, 1, 3), Case("meio", LoadNature.Variable, live, 2)];
            if (grouped) m.AddLoadGroup("Q", LoadGroupRelation.Alternative, q);
            foreach (var c in q) m.AddCombination(new LoadCombination(c.Name, [(g, 1.2), (c, 1.6)]) { Kind = CombinationKind.UltimateNormal });
            return (m, Solve(m));
        }

        double Positive(ResultDesignForces f, int span, string combination) => f.Stations(span, combination).Max(s => s.My) / KipFt;
        // As sobrecargas do livro têm a redução por área de cada momento: 0,596 kip/pé no vão da ponta e 0,63 no do meio. O trecho
        // rígido de 9 pol. em cada pilar, que este modelo não tem, sobe o engastamento perfeito do meio de 127 para 135 kip·ft: daí a diferença.
        var f = Frame(0.596).Forces;
        Near("Ex. 5-1: positivo do vão da ponta, kip·ft", 105, Positive(f, 1, "pontas"), 0.10);
        Near("Ex. 5-1: positivo do vão do meio, kip·ft", 56.9, Positive(Frame(0.63).Forces, 2, "meio"), 0.15);
        Assert.True(Positive(f, 2, "todos") < 0.95 * Positive(f, 2, "meio"));

        bool Warned(double live, bool grouped = false) => Frame(live, grouped) is var (m, forces) && Check(m, forces, 1).Notes.Any(n => n.Id == "SOBRECARGA_SEM_ALTERNANCIA");
        Assert.False(Warned(0.596 / 3)); // três casos soltos somam 0,596, menos que a permanente
        Assert.True(Warned(1.5));
        Assert.False(Warned(1.5, grouped: true));

        // Os arranjos que o programa cria sozinho a partir da sobrecarga em todos os vãos dão os momentos do livro.
        ResultDesignForces Generated(double live, string mode, out StructuralModel arranged)
        {
            var frame = ModelBridge.FromModel(Frame(live).Model);
            frame = frame with { Combinations = [], LoadCases = frame.LoadCases.RemoveAll(c => c.Name is "pontas" or "meio") };
            var d = CriteriaEdits.SetOption("alternancia", mode).Apply(CriteriaEdits.SetLevel(CriteriaLevel.Advanced).Apply(frame));
            d = CombinationEdits.Arrange(d);
            var (dead, all) = (d.LoadCases.Single(c => c.Name == "G").Key, d.LoadCases.Where(c => c.Name != "G").Select(c => c.Key));
            d = d with { Combinations = [.. all.Select(k => new CombinationEntry($"ELU {k}", [new(dead, 1.2), new(k, 1.6)]) { Kind = CombinationKind.UltimateNormal })] };
            arranged = ModelBridge.ToModel(d);
            return new(LinearStaticAnalysis.Calculate(d));
        }

        double Worst(ResultDesignForces r, int span) => r.Combinations.Max(c => Positive(r, span, c.Name));
        Near("Ex. 5-1: positivo do vão da ponta pelos arranjos gerados, kip·ft", 105, Worst(Generated(0.596, "sempre", out _), 1), 0.10);
        Near("Ex. 5-1: positivo do vão do meio pelos arranjos gerados, kip·ft", 56.9, Worst(Generated(0.63, "sempre", out _), 2), 0.15);
        foreach (var (mode, warned) in new[] { ("norma", false), ("nao", true) })
        {
            var forces = Generated(1.5, mode, out var arranged);
            Assert.Equal(warned, Check(arranged, forces, 1).Notes.Any(n => n.Id == "SOBRECARGA_SEM_ALTERNANCIA"));
        }
    }

    // Pilar de b × h (h em X) entre rótulas a meio pé-direito, com vigas em balanço levando um momento na ponta (sem cortante).
    private static (StructuralModel Model, ResultDesignForces Forces) Joint(double b, double h, double bw, double hb, double fck, double half, bool above, params (double Side, double Moment)[] beams)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 0, 0, half);
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, false, false, true]));
        var section = new RectangleSection(b, h).ToCoreSection();
        void Column(int id, int from, int to) => m.AddMember(new Member(id, m.GetNode(from), m.GetNode(to), section, C(fck))
            { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = new BucklingAxis { Factor = 1 }, BucklingZ = new BucklingAxis { Factor = 1 } } });
        Column(1, 1, 2);
        if (above)
        {
            m.AddNode(3, 0, 0, 2 * half);
            m.AddSupport(new Support(m.GetNode(3), [true, true, false, false, false, true]));
            Column(2, 2, 3);
        }
        else
            m.AddSupport(new Support(m.GetNode(2), [true, true, false, false, false, true]));

        var g = Load(m);
        foreach (var (side, moment) in beams)
        {
            var id = side > 0 ? 11 : 12;
            m.AddNode(id, side * 3, 0, half);
            m.AddMember(side > 0 ? Beam(m, id, 2, id, bw, hb, fck) : Beam(m, id, id, 2, bw, hb, fck));
            // Momento negativo na viga (traciona em cima): gira a ponta para baixo.
            g.Add(new NodalLoad(m.GetNode(id), My: side * moment));
        }

        return (m, Solve(m));
    }

    /// <summary>
    /// Exemplo 17-7 (p. 963 a 965): nó externo, pilar de 22 × 24 pol., viga de 20 × 28 pol. com 727 kip·pé, pé-direito de 12,5 pés e
    /// 5.000 psi. Cortante de 316 kips e bj de 22 pol. O livro resiste a 0,75·20·√f'c·bj·hp = 513 kips (ACI 352); pela biela da
    /// NBR 6118, 0,60·αv2·fcd·senθ·cosθ·bj·hp, com C34, são 441.
    /// </summary>
    [Fact]
    public void Exemplo_17_7_cortante_no_no_externo()
    {
        var mn = 727 * KipFt;
        var (m, f) = Joint(24 * In, 22 * In, 20 * In, 28 * In, 34, 6.25 * 0.3048, above: true, (1, mn));
        var r = Check(m, f, 1);
        Near("17-7 cortante no nó (kips)", 316, Symbol(r, "NO_PORTICO", "VSd,nó") / Kip, 0.03);
        Near("17-7 bj (pol.)", 22, Symbol(r, "NO_PORTICO", "bj") / In, 0.001);
        Near("17-7 resistência (kips)", 441, Symbol(r, "NO_PORTICO", "VRd,nó") / Kip, 0.01);
        Assert.DoesNotContain(Check(m, f, 2).Checks, c => c.Id == "NO_PORTICO"); // em cima não chega viga

        // Nó interno (eq. 17-19b): momentos que se equilibram não dão cortante; os de mesmo giro, vento, somam as duas vigas.
        var (even, gravity) = Joint(24 * In, 22 * In, 20 * In, 28 * In, 34, 6.25 * 0.3048, above: true, (1, mn), (-1, mn));
        Assert.DoesNotContain(Check(even, gravity, 1).Checks, c => c.Id == "NO_PORTICO" && c.Utilization > 1e-6);
        var (sway, wind) = Joint(24 * In, 22 * In, 20 * In, 28 * In, 34, 6.25 * 0.3048, above: true, (1, mn), (-1, -mn));
        Near("nó interno com vento (kips)", 2 * 316, Symbol(Check(sway, wind, 1), "NO_PORTICO", "VSd,nó") / Kip, 0.03);
    }

    /// <summary>
    /// Figuras 17-45 a 17-48: canto de cobertura, pilar de 20 × 20 e viga de 20 × 50 cm. Fechando com 30 kN·m, a barra de fora do pilar
    /// leva 30/0,14 = 215 kN e a da viga 30/0,41 = 73: os estribos do nó levam a diferença. Abrindo com os mesmos 30 kN·m, mais do que
    /// fissura a viga, faltam as barras inclinadas.
    /// </summary>
    [Fact]
    public void Figura_17_48_canto_de_cobertura()
    {
        var (m, f) = Joint(0.2, 0.2, 0.2, 0.5, 25, 3, above: false, (1, 30));
        var edge = ConcreteCriteria.For(m, m.GetMember(1)).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        var tie = 30 * (1 / (0.9 * (0.2 - edge)) - 1 / (0.9 * (0.5 - edge))) / Fyd;
        var column = ConcreteMemberDesigner.DetailColumn(m, 1, f)!;
        var corner = column.Checks.Single(c => c.Id == "ESTRIBOS_NO_CANTO");
        Near("17-48 estribos no nó (cm²)", tie * 1e4, corner.Required, 0.001);
        Assert.True(corner.Ok);

        var hoops = ConcreteMemberDesigner.ColumnRebars(m, 1, f)!.Bars.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        var top = hoops.SelectMany(s => Enumerable.Range(0, s.Count).Select(i => s.Points[0].Z + i * s.Spacing)).Where(z => z > 3 - 0.9 * (0.5 - edge)).Order().ToList();

        Assert.True(2 * top.Count * Math.PI * Math.Pow(column.Stirrups.Diameter, 2) / 4 >= 0.9 * tie);
        Assert.All(top.Zip(top.Skip(1)), z => Assert.True(z.Second - z.First >= 0.029));
        Assert.DoesNotContain(Check(m, f, 1).Notes, n => n.Id == "NO_ABRINDO");

        var (opened, uplift) = Joint(0.2, 0.2, 0.2, 0.5, 25, 3, above: false, (1, -30));
        Assert.Contains(Check(opened, uplift, 1).Notes, n => n.Id == "NO_ABRINDO");
        Assert.DoesNotContain(ConcreteMemberDesigner.DetailColumn(opened, 1, uplift)?.Checks ?? [], c => c.Id == "ESTRIBOS_NO_CANTO");
    }

    /// <summary>
    /// Figuras 17-45 a 17-47: no canto que abre, metade da armadura da viga vai em barras a 45° no canto de dentro, ancoradas dos dois lados
    /// dele. Viga de 20 × 50 com 60 kN·m: 60/0,41/43,5/2 = 1,7 cm². As pontas que não cabem a 45° no pilar de 30 cm dobram e descem por ele.
    /// </summary>
    [Fact]
    public void Figura_17_47_barras_inclinadas_no_canto_que_abre()
    {
        var (m, f) = Joint(0.2, 0.3, 0.2, 0.5, 25, 3, above: false, (1, -60));
        var rebars = ConcreteMemberDesigner.ColumnRebars(m, 1, f)!;
        var bars = rebars.Bars.Where(b => b.Mark == "N6").ToList();
        var c = rebars.Cover;
        var edge = c + 0.015;
        var needed = 60 / (0.9 * (0.5 - edge)) / Fyd / 2;
        Assert.True(bars.Count >= 2 && bars.Sum(b => Math.PI * b.Diameter * b.Diameter / 4) >= needed * (1 - 1e-3), $"{bars.Count} barras para {needed * 1e4:0.00} cm²");

        var corner = new Vector3(0.15, 0, 3 - 0.25); // face do pilar com o fundo da viga
        foreach (var bar in bars)
        {
            // Todas dentro do concreto, com o cobrimento, e o trecho inclinado a 45° rente ao canto de dentro.
            Assert.All(bar.Points, p => Assert.True(p.X > -0.15 + c && p.Z < 3.25 - c && Math.Abs(p.Y) < 0.1 - c && (p.X < 0.15 - c || p.Z > 2.75 + c), $"{p}"));
            var k = Enumerable.Range(1, bar.Points.Count - 1).Single(i => (bar.Points[i] - bar.Points[i - 1]) is var d && Math.Abs(d.X - d.Z) < 1e-9 && d.X > 0);
            var (a, b) = (bar.Points[k - 1], bar.Points[k]);
            var away = Math.Abs((a.X - corner.X) - (a.Z - corner.Z)) / Math.Sqrt(2);
            Assert.InRange(away, c + bar.Diameter / 2, c + 0.02);
            // Ancoragem para cada lado do ponto mais perto do canto: ao menos 0,3·ℓb, 10φ e 10 cm (9.4.2.5).
            var middle = new Vector3(corner.X - away / Math.Sqrt(2), a.Y, corner.Z + away / Math.Sqrt(2));
            double Length(IEnumerable<Vector3> points) => points.Zip(points.Skip(1), (p, q) => (q - p).Length).Sum();
            var least = Math.Max(0.1, 0.3 * 25 * bar.Diameter);
            Assert.True(Length([.. bar.Points.Take(k), middle]) >= least && Length([middle, .. bar.Points.Skip(k)]) >= least);
        }

        var note = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, f), m, f, []).Single(r => r.MemberId == 1).Notes.Single(n => n.Id == "NO_ABRINDO");
        Assert.Contains("(N6, viga", note.Message);
        Assert.Contains("laço", note.Message);

        // Fechando o nó, nada disso sai.
        var (closed, gravity) = Joint(0.2, 0.3, 0.2, 0.5, 25, 3, above: false, (1, 60));
        Assert.DoesNotContain(ConcreteMemberDesigner.ColumnRebars(closed, 1, gravity)!.Bars, b => b.Mark == "N6");
    }
}
