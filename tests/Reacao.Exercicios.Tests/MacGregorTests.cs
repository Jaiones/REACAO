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

        // Os estribos desenhados até bw/2 + h1/2 do nó, 16,5 pol., cobrem metade da suspensão mais a cortante e a torção do trecho.
        var detail = ConcreteMemberDesigner.DetailBeam(m, 1, f)!;
        Assert.True(detail.Result.Checks.Single(c => c.Id == "ESTRIBOS").Ok);
        var near = ConcreteMemberDesigner.BeamRebars(m, 1, f)!.Bars.Where(b => b.Kind == RebarKind.Stirrup)
            .SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].X + i * b.Spacing)).Count(x => x > 3 - 16.5 * In - 1e-6);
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
    /// Exemplo 17-3 (p. 923 a 935): viga-parede contínua, que o Reação não calcula. Sai como não verificada e sem barras; antes saía com
    /// as da viga esbelta.
    /// </summary>
    [Fact]
    public void Viga_parede_continua_nao_sai_com_barras_de_viga_esbelta()
    {
        var m = new StructuralModel();
        for (var i = 0; i < 3; i++) { m.AddNode(i + 1, 240 * In * i, 0, 0); m.AddSupport(new Support(m.GetNode(i + 1), [i == 0, true, true, true, false, true])); }
        var g = Load(m);
        for (var i = 1; i < 3; i++) { m.AddMember(Beam(m, i, i, i + 1, 24 * In, 120 * In, 28)); g.Add(new MemberPointLoad(m.GetMember(i), LoadDirection.GlobalZ, -1576 * Kip, 120 * In)); }
        var f = Solve(m);
        Near("Ex. 17-3: reação da ponta", 492 * Kip, f.ForcesAt(1, "ELU", 0)!.Vz, 0.01);
        Assert.Contains(Check(m, f, 1).Notes, n => n.Id == "VIGA_PAREDE" && n.Kind == CriteriaIssueKind.Error);
        Assert.Null(ConcreteMemberDesigner.DetailBeam(m, 1, f));
        Assert.Null(ConcreteMemberDesigner.BeamRebars(m, 1, f));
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
}
