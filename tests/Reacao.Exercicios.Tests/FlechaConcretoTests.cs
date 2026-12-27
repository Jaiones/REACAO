using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Flecha de laje maciça de concreto contra dois exemplos resolvidos e publicados, com a flecha medida na obra (acesso aberto):
/// <list type="bullet">
/// <item>L14: S. M. A. C. Arruda, monografia de especialização, UFMG, 2018, p. 22 a 27 (hdl.handle.net/1843/46496), NBR 6118:2014;</item>
/// <item>L3: V. Pinto, "Estudo comparativo de flechas", monografia de especialização, UFMG, 2015, p. 18 a 25, NBR 6118:2003.</item>
/// </list>
/// As expressões da flecha (hoje 17.3.1 e 17.3.2.1 da edição de 2023) são as mesmas nas três edições; o Ecs é o de cada fonte.
/// E a parte comum com o ACI 318 (inércia fissurada e Branson) contra J. K. Wight e J. G. MacGregor, <i>Reinforced Concrete:
/// Mechanics and Design</i>, 6. ed., Pearson, 2012, Exemplo 9-5, p. 456 a 460.
/// </summary>
public sealed class FlechaConcretoTests(ITestOutputHelper output)
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    private void Near(string item, double published, double actual, double tolerance)
    {
        output.WriteLine($"{item} | publicado {published:G5} | Reação {actual:G5} | {(actual / published - 1) * 100:+0.00;-0.00;0}%");
        Assert.InRange(actual, published * (1 - tolerance), published * (1 + tolerance));
    }

    [Theory]
    [InlineData("UFMG 2018, L14", 0.22, 0.195, 9.11, 48.3, 26838e3, 35.04, 88733, 4.60, 19060, 0.51)]
    [InlineData("UFMG 2015, L3", 0.15, 0.125, 8.93, 23.5, 26072e3, 16.29, 28125, 3.58, 7249, 0.50)]
    public void Rigidez_equivalente(string source, double h, double d, double steel, double ma, double ecs, double mr, double ic, double x, double iII, double ratio)
    {
        var s = BeamDeflection.Stiffness(1, h, d, steel * 1e-4, ma, C30, ecs);
        Near(source + " | Mr (kN·m/m)", mr, s.Mr, 0.002);
        Near(source + " | Ic (cm⁴/m)", ic, s.Ic * 1e8, 0.001);
        Near(source + " | x no estádio II (cm)", x, s.XII * 100, 0.003);
        Near(source + " | III (cm⁴/m)", iII, s.III * 1e8, 0.005);
        Near(source + " | (EI)eq/EI", ratio, s.EI / (ecs * s.Ic), 0.015);
        Near(source + " | αf, carga aos 15 dias", 1.46, BeamDeflection.CreepFactor(0.5), 0.005);
    }

    // Laje apoiada nas quatro bordas, com a malha adotada e o cobrimento da fonte (d = h − 2,5 cm), do arquivo à verificação.
    private static (SlabFlexureRow Flexure, SlabServiceRow Service) Slab(double lx, double ly, double h, double steel, double dead, double live, double ecs, bool critical = false, double twist = 1, double cracking = 1)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial() with { ElasticModulus = ecs };
        const int n = 16;
        for (var (i, id) = (0, 1); i <= n; i++)
            for (var j = 0; j <= n; j++)
                if (i is 0 or n || j is 0 or n)
                    m.AddSupport(new Support(m.AddNode(id++, lx * i / n, ly * j / n, 0), [i == 0 && j == 0, j == 0 && i is 0 or n, true, false, false, false]));
        // x local no vão menor: a barra dele fica por baixo, com o d da fonte.
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(lx, 0, 0), new(lx, ly, 0), new(0, ly, 0)], h, c30, lx / n) { Name = "L", LocalAxisX = new Vector3(0, 1, 0), TwistFactor = twist });
        var bars = new SlabBars(0.010, Math.PI * 0.01 * 0.01 / 4 / (steel * 1e-4));
        m.SlabReinforcements = [new SlabReinforcement(1) { BottomX = bars, BottomY = bars }];
        m.SetDesignCriterion(new DesignCriterion("Lajes", c30.Kind, new MemberDesign())
        {
            Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SlabCover] = "0.02", [ConcreteCriteriaKeys.LoadingAge] = "15", [ConcreteCriteriaKeys.SlabCriticalSection] = critical ? "true" : "false", [ConcreteCriteriaKeys.SlabCrackingMoment] = FormattableString.Invariant($"{cracking}") },
        });
        var (g, q) = (new LoadCase("G"), new LoadCase("Q"));
        g.Add(new PlatePressure(1, -dead));
        q.Add(new PlatePressure(1, -live));
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(g, 1), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        Assert.Empty(set.Messages.Where(x => x.Severity != MessageSeverity.Note).Select(x => x.Code));
        return (Assert.Single(SlabChecks.Flexure(m, set)), Assert.Single(SlabChecks.Serviceability(m, set)));
    }

    /// <summary>
    /// Inteira, pelo caminho do usuário. Na obra mediram 5 cm: a rigidez da seção mais solicitada na laje toda, a conta da fonte
    /// (aqui pelo critério), dá o dobro do medido. Trecho a trecho, o padrão, a flecha fica de 10 % a 35 % acima da medida.
    /// </summary>
    [Fact]
    public void Laje_L3_UFMG_2015()
    {
        var (_, s) = Slab(9.60, 8.50, 0.15, 8.93, 5.33, 2.0, 26072e3, critical: true);
        Assert.Null(s.Error);
        Near("UFMG 2015, L3, laje inteira | flecha elástica (cm)", 2.18, s.ElasticDeflection * 100, 0.02);
        Near("UFMG 2015, L3, laje inteira | Ma quase permanente (kN·m/m)", 23.5, s.MaQuasiPermanent, 0.02);
        Near("UFMG 2015, L3, laje inteira | flecha imediata fissurada (cm)", 4.36, s.ElasticDeflection * s.StiffnessFactor * 100, 0.03);
        Near("UFMG 2015, L3, laje inteira | flecha total (cm)", 10.7, s.Deflection * 100, 0.03);
        Near("UFMG 2015, L3, laje inteira | limite ℓ/250 (cm)", 3.40, s.DeflectionLimit * 100, 1e-9);
        Assert.False(s.Ok);

        var (_, t) = Slab(9.60, 8.50, 0.15, 8.93, 5.33, 2.0, 26072e3);
        output.WriteLine($"L3 trecho a trecho | fator {t.StiffnessFactor:0.000} | total {t.Deflection * 100:0.00} cm | medida 5,0");
        Assert.InRange(t.Deflection * 100, 1.10 * 5.0, 1.35 * 5.0);
    }

    /// <summary>
    /// A fonte usa Ma = 48,3 kN·m/m (lido do TQS) na quase permanente. O valor coincide com o momento de cálculo, 1,4·(g + q);
    /// em serviço dá 32, abaixo do
    /// Mr de 35, e a laje não fissura pela conta. Por isso a flecha total não é comparada (4,92 cm na fonte); a medida, 3,5 cm,
    /// fica entre as duas.
    /// </summary>
    [Fact]
    public void Laje_L14_UFMG_2018()
    {
        var (f, s) = Slab(9.64, 9.14, 0.22, 9.11, 7.5, 1.0, 26838e3);
        Assert.Null(s.Error);
        Near("UFMG 2018, L14, laje inteira | flecha elástica (cm)", 1.02, s.ElasticDeflection * 100, 0.02);
        Near("UFMG 2018, L14, laje inteira | momento 4,83 tf·m/m = Md do ELU (kN·m/m)", 48.3, Math.Max(f.MdBottomX, f.MdBottomY), 0.02);
        Assert.InRange(s.MaQuasiPermanent, 0, 35.04);
        Assert.Equal(1, s.StiffnessFactor, 9);
        Assert.Equal(s.ElasticDeflection * (1 + s.CreepFactor), s.Deflection, 12);
    }

    /// <summary>
    /// Fator de torção da laje (formato 55) nas duas lajes medidas: com menos torção a L14 passa do momento de fissuração e a
    /// flecha se aproxima da medida; a L3 se afasta da dela. Nenhum fator serve às duas, e por isso o padrão é 1. Referência:
    /// placa ortótropa por diferenças finitas com Branson em cada ponto e iteração (docs/validacao.md, sexta rodada); sem
    /// redistribuir os momentos, o Reação fica igual ou acima dela, até 15 %.
    /// </summary>
    [Theory]
    [InlineData(1.0, 2.5, 5.9)]
    [InlineData(0.6, 3.0, 8.1)]
    [InlineData(0.25, 4.0, null)]
    public void Fator_de_torcao_nas_lajes_medidas(double twist, double l14Iterated, double? l3Iterated)
    {
        var (_, l3) = Slab(9.60, 8.50, 0.15, 8.93, 5.33, 2.0, 26072e3, twist: twist);
        var (_, l14) = Slab(9.64, 9.14, 0.22, 9.11, 7.5, 1.0, 26838e3, twist: twist);
        output.WriteLine($"torção {twist} | L3 {l3.Deflection * 100:0.00} cm (medida 5,0) | L14 {l14.Deflection * 100:0.00} cm (medida 3,5)");
        Assert.True(l3.Error is null && l14.Error is null);
        Assert.InRange(l14.Deflection * 100, 0.97 * l14Iterated, 1.15 * l14Iterated);
        if (l3Iterated is { } reference)
            Assert.InRange(l3.Deflection * 100, reference, 1.15 * reference);
    }

    /// <summary>
    /// A L14 passa pela conta da norma (2,5 cm) e mediram 3,5 cm na obra: a verificação avisa até onde a flecha vai se a laje
    /// fissurar com 2/3 de Mr. A L3 já reprova, e não leva o aviso. O critério com 2/3 aumenta a flecha das duas.
    /// </summary>
    [Fact]
    public void Aviso_de_fissuracao_antecipada()
    {
        var (_, l14) = Slab(9.64, 9.14, 0.22, 9.11, 7.5, 1.0, 26838e3);
        output.WriteLine($"L14 {l14.Deflection * 100:0.00} cm, até {l14.EarlyCracking * 100:0.00} | medida 3,5");
        Assert.True(l14.Ok);
        // À mão: (EI)eq/EI de Branson com r = (2/3·35,04/Ma)³ e III/Ic = 19060/88733.
        var r3 = Math.Pow(35.04 * 2 / 3 / l14.MaQuasiPermanent, 3);
        Near("L14, fissuração com 2/3 de Mr (m)", l14.Deflection / (r3 + (1 - r3) * 19060 / 88733), l14.EarlyCracking!.Value, 0.02);
        Assert.True(l14.EarlyCracking > 0.035);
        Assert.Contains("2/3 de Mr", SlabChecks.ServiceText(l14));

        Assert.Null(Slab(9.60, 8.50, 0.15, 8.93, 5.33, 2.0, 26072e3).Service.EarlyCracking);
        Near("L14, trecho a trecho com 2/3 de Mr (cm)", 2.88, Slab(9.64, 9.14, 0.22, 9.11, 7.5, 1.0, 26838e3, cracking: 2 / 3.0).Service.Deflection * 100, 0.01);
    }

    [Fact]
    public void MacGregor_9_5_inercia_fissurada_e_Branson()
    {
        // Viga T bf = 66 pol, hf = 5, bw = 10, h = 18, d = 15,5; n = Es/Ec = 8,0. O Mr do ACI (7,5·√f'c) é outro: Ma entra na
        // razão Mr/Ma do livro, e só Ig, Icr, Branson e a média do vão extremo são comparados.
        const double pol = 0.0254, pol4 = pol * pol * pol * pol, ec = 210e6 / 8.0;
        EquivalentStiffness At(double steel, double ratio, bool span)
        {
            EquivalentStiffness Of(double ma) => BeamDeflection.TeeStiffness(66 * pol, 5 * pol, 10 * pol, 18 * pol, 15.5 * pol, steel * pol * pol, ma, C30, ec, span);
            return Of(Of(0).Mr / ratio);
        }

        var (b, c) = (At(1.64, 0.487, true), At(2.37, 0.896, false));
        Near("MacGregor 9-5 | Ig (pol⁴)", 10_100, b.Ic / pol4, 0.005);
        Near("MacGregor 9-5 | x no vão (pol)", 2.29, b.XII / pol, 0.005);
        Near("MacGregor 9-5 | Icr no vão (pol⁴)", 2550, b.III / pol4, 0.005);
        Near("MacGregor 9-5 | x no apoio (pol)", 6.00, c.XII / pol, 0.005);
        Near("MacGregor 9-5 | Icr no apoio (pol⁴)", 2440, c.III / pol4, 0.005);
        Near("MacGregor 9-5 | Ie no vão (pol⁴)", 3430, b.EI / ec / pol4, 0.005);
        Near("MacGregor 9-5 | Ie no apoio (pol⁴)", 7950, c.EI / ec / pol4, 0.005);
        Near("MacGregor 9-5 | Ie médio (pol⁴)", 5110, BeamDeflection.WeightedStiffness(1, b.Ic, 0.15, b.EI / ec, c.EI / ec, 0.15) / pol4, 0.005);
    }
}
