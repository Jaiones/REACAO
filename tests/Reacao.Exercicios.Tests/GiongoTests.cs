using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos de R. C. da Silva e J. S. Giongo, <i>Modelos de Bielas e Tirantes Aplicados a Estruturas de Concreto Armado</i>, EESC-USP,
/// São Carlos, 2000 (CEB-FIP MC 1990, projeto de revisão da NBR 6118 de 2000 e NBR 9062:1985). Forças em kN, aço em cm².
/// </summary>
public sealed class GiongoTests(ITestOutputHelper output)
{
    private static readonly ConcreteDesignParameters C20 = new(20), C25 = new(25);

    private void Near(string item, double book, double actual, double relative)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= relative * Math.Abs(book), $"{item}: livro {book}, Reação {actual}");
    }

    /// <summary>Exemplo 3.1 (p. 66 a 77): estribos de viga 12 × 40, C20, CA-60. Exemplo 3.2 (p. 78 a 89): viga de transição 60 × 180, C25.</summary>
    [Fact]
    public void Cortante_pelos_modelos_I_e_II()
    {
        var one = BeamShear.ModelI(.12, .37, 46.7, C20, 600_000);
        Near("Ex. 3.1, modelo I: VRd2", 157.6, one.VRd2, 0.02);
        Near("Ex. 3.1, modelo I: Vc", 29.6, one.Vc, 0.02);
        Near("Ex. 3.1, modelo I: Asw/s", 1.19, one.Required * 1e4, 0.03);
        // O livro limita fywk a 500 MPa na mínima; a NBR 6118:2023 (17.4.1.1.1) não. No programa o estribo é sempre calculado com 500.
        Near("Ex. 3.1: Asw/s mínima", 1.08, BeamShear.ModelI(.12, .37, 46.7, C20).AswPerSMin * 1e4, 0.03);
        var two = BeamShear.ModelII(.12, .37, 46.7, C20, 30, 600_000);
        Near("Ex. 3.1, modelo II: VRd2", 136.5, two.VRd2, 0.02);
        Near("Ex. 3.1, modelo II: Asw/s", 0.87, two.Required * 1e4, 0.03);

        one = BeamShear.ModelI(.60, 1.65, 3210.6, C25);
        Near("Ex. 3.2, modelo I: VRd2", 4295.9, one.VRd2, 0.01);
        Near("Ex. 3.2, modelo I: Asw/s", 37.9, one.Required * 1e4, 0.01);
        two = BeamShear.ModelII(.60, 1.65, 3210.6, C25, 30);
        Near("Ex. 3.2, modelo II: VRd2", 3720.4, two.VRd2, 0.01);
        Near("Ex. 3.2, modelo II: Asw/s", 27.5, two.Required * 1e4, 0.01);
    }

    /// <summary>Exemplo 4.1 (p. 113 a 118): viga-parede biapoiada de 4,05 × 2,70 × 0,15 m, 45 kN/m, C20.</summary>
    [Fact]
    public void Viga_parede_biapoiada()
    {
        const double q = 1.4 * 45, l = 4.05;
        var r = DeepBeam.Design(l, 2.70, .15, q * l * l / 8, q * l / 2, .15, C20);
        Near("Ex. 4.1: tirante", 69.3, r.Tie, 0.10);
        Near("Ex. 4.1: As do tirante", 1.60, r.As * 1e4, 0.10);
        Near("Ex. 4.1: tensão no apoio (kN/cm²)", 0.57, r.NodeStress / 1e4, 0.01);
        Assert.True(r.Ok);
    }

    /// <summary>
    /// Exemplo 4.2 (p. 119 a 123): viga-parede de dois vãos de 6,60 m, 20 × 300 cm, com 261,8 kN no meio de cada um, C20. O livro usa
    /// braço de 0,9·h; o do CEB dá 0,69·h.
    /// </summary>
    [Fact]
    public void Viga_parede_continua()
    {
        const double p = 261.8, l = 6.60, h = 3.0;
        var (end, positive, negative) = (5 * p / 16, 5 * p * l / 32, 3 * p * l / 16);
        Near("Ex. 4.2: reação da ponta", 81.8, end, 0.001);
        var r = DeepBeam.Design(l, h, .20, positive, p - end, .10, C20, negative, continuousEnds: 1);
        Near("Ex. 4.2: tirante de baixo, com o braço do livro", 100, r.Tie * r.Arm / (.9 * h), 0.01);
        Near("Ex. 4.2: tirante sobre o apoio, com o braço do livro", 120, r.TopAs * 500e3 / 1.15 * r.Arm / (.9 * h), 0.01);
        Assert.InRange(r.Tie / 100, 1, 1.35);
        // Tensão no apoio interno, 360 kN em 20 × 20 cm: cada vão na metade dele.
        Near("Ex. 4.2: tensão no apoio interno (kN/cm²)", 0.9, r.NodeStress / 1e4, 0.01);
        Near("Ex. 4.2: parte da armadura do apoio nos 20 % de cima", 0.6, DeepBeam.TopShare(l, h), 1e-9);
        Assert.True(r.Ok);
    }

    /// <summary>Exemplo 6.1 (p. 169 a 174): consolo com Fk = 610 kN a 60 cm da face, 80 × 80 cm, d = 77 cm, C20, sem γn.</summary>
    [Fact]
    public void Consolo_curto()
    {
        const double fd = 1.4 * 610;
        var r = Corbel.Design(fd, 0, .60, .80, .80, .77, .378, C20, gammaN: 1);
        // Fórmula da NBR 9062 no livro: (0,1 + a/d)·Fd/fyd.
        Near("Ex. 6.1: As do tirante pela fórmula da NBR 9062", 17.3, r.TieSteel * 1e4, 0.10);
        Assert.True(r.AngleOk && r.StrutOk && !r.VeryShort);
        // Com o γn = 1,2 da NBR 6118:2023 (22.2), que o livro não tem.
        var today = Corbel.Design(fd, 0, .60, .80, .80, .77, .378, C20);
        Assert.InRange(today.Tie / r.Tie, 1.2, 1.25);
    }

    /// <summary>
    /// Exemplo 6.2 (p. 173 a 178): dente Gerber de 20 cm de altura, d = 15 cm, Rk = 52 kN a 10 cm da face da viga, com a suspensão a
    /// 7,5 cm da face, C25, largura de 20 cm. O livro toma 12 cm de braço; a biela até a face daria só 52 kN.
    /// </summary>
    [Fact]
    public void Dente_gerber()
    {
        const double fd = 1.4 * 52;
        var r = Corbel.Gerber(fd, 0, .10, .075, .20, .20, .15, .15, C25, gammaN: 1);
        Near("Ex. 6.2: tirante do dente", 106.3, r.Tie, 0.10);
        Near("Ex. 6.2: As do tirante", 2.5, r.TieSteel * 1e4, 0.12);
        Assert.True(r.AngleOk);
    }

    /// <summary>
    /// Exemplo 6.3 (p. 179 a 183): abertura de 40 × 20 cm a 10 cm do topo de uma viga de 20 × 50, C20, 14 kN/m em 4,70 m, com o centro a
    /// 1,70 m do apoio. O livro resolve por treliça, com 45 e 30 cm de braço até as duas camadas de tração e a cortante sem o 1,4.
    /// </summary>
    [Fact]
    public void Abertura_em_viga()
    {
        Assert.False(BeamHoles.Check(new BeamHole(.40, .10, 1.4, double.PositiveInfinity, false), .50, .025).Exempt);

        const double q = 1.4 * 14, l = 4.7;
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new RectangleSection(.20, .50).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(20).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
            WebOpenings = [new MemberWebOpening(1.70, .05, .40, .20, WebOpeningShape.Rectangle)],
        });
        var r = new ConcreteMemberDesigner().Check(model, new Table([.. Enumerable.Range(0, 48).Select(i => i * l / 47)
            .Select(x => new SectionForces(x, 0, 0, q * (l / 2 - x), 0, q * x * (l - x) / 2, 0))])).Single();
        var k = r.Checks.Single(c => c.Id == "FURO_BANZOS.nbr6118");
        double Value(string name) => k.Trail.Symbols.Single(s => s.Name == name).Value;
        Near("Ex. 6.3: momento na abertura", 50.0, Value("Md"), 0.005);
        Near("Ex. 6.3: compressão no banzo de cima, com braço entre eixos de 35 cm", 126.0, -Value("Nsup"), 0.14);
        Near("Ex. 6.3: tração no banzo de baixo", 126.0, Value("Ninf"), 0.14);
        // Tirantes do livro: 81,3 + 44,7 kN, 2,90 cm². Aqui entra também o momento V·a/2 nas pontas do banzo.
        Assert.InRange(2 * Value("As,inf") / 2.90, 1.1, 1.6);
        // Suspensão: 2·V no livro (18,2 kN para V = 9,1), no meio da abertura; aqui na ponta dela e com o 1,4.
        Near("Ex. 6.3: estribos ao lado da abertura, em V do meio e sem o 1,4", 0.42, Value("As,susp") * 9.1 / Value("Vd"), 0.01);
        Assert.True(k.Ok);
        // No banzo de 10 cm os estribos pediriam ramos a 4 cm (18.3.3.2): as barras ficam para armar à mão.
        Assert.Contains(r.Notes, n => n.Id == "FURO_ARMADURA");
    }

    private sealed class Table(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }
}
