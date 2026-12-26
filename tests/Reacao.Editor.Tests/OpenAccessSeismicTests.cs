using Reacao.Codes.Seismic;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Sismo pela NBR 15421:2006 em trabalhos de acesso aberto. C. V. de Carvalho (projeto de graduação, UFRJ, 2009), prédio de
/// escritórios de três andares em Rio Branco, cap. 6: planta 11 × 27,5 m, 12 pilares 40 × 50 cm, laje rígida, zona 3
/// (a_g = 0,10g), terreno E, modelo plano no SALT-UFRJ com base fixa e com molas de solo; e C. C. da S. Lopes (UFMG, 2017), galpão de aço.
/// Diferenças e causas: "Terceira rodada de projetos de acesso aberto" em docs/validacao.md.
/// </summary>
public class OpenAccessSeismicTests
{
    // E = 25 GPa no texto, mas os três períodos publicados pedem uma rigidez 18 % menor que 12·E·I/L³ dos pilares; com esse
    // único ajuste, os outros períodos, as forças e os deslocamentos dos dois modelos saem a 0,1 %.
    private static readonly Material Concrete = new("C", 2.5e7 * 0.8168, 0, 2.5e7 / 2.4);

    private static (double[] Periods, double Shear, double Moment, double[] Drift) Building(bool elasticBase)
    {
        var m = new StructuralModel();
        // Seis pilares por linha: 3,00 m na direção x da planta por 0,40 m na do sismo; laje e radier rígidos.
        var columns = new Section("6 pilares 50x40", 1.2, 0.016, 0.016, 1);
        var rigid = new Section("rígida", 1e4, 1e4, 1e4, 1e4);
        Node N(int id, double x, double z) => m.AddNode(id, x, 0, z);

        var foot = N(9, 5.5, 0);
        var levels = Enumerable.Range(0, 4).Select(i => (L: N(2 * i + 1, 0, 4 * i), R: N(2 * i + 2, 11, 4 * i))).ToArray();
        var id = 1;
        m.AddMember(new Member(id++, levels[0].L, foot, rigid, Concrete));
        m.AddMember(new Member(id++, foot, levels[0].R, rigid, Concrete));
        for (var i = 1; i < 4; i++)
        {
            m.AddMember(new Member(id++, levels[i - 1].L, levels[i].L, columns, Concrete));
            m.AddMember(new Member(id++, levels[i - 1].R, levels[i].R, columns, Concrete));
            m.AddMember(new Member(id++, levels[i].L, levels[i].R, rigid, Concrete));
        }

        foreach (var n in levels.SelectMany(l => new[] { l.L, l.R }))
            m.AddSupport(new Support(n, [false, true, false, true, false, true]));
        m.AddSupport(elasticBase
            ? new Support(foot, [false, true, false, true, false, true], springs: [707_035.25, 0, 875_883.82, 0, 35_171_446.15, 0])
            : new Support(foot, [true, true, true, true, true, true]));

        var masses = levels.Skip(1).SelectMany(l => new[] { l.L, l.R }).Select(n => new NodalMass(n, 0) { X = 6.3 * 11 * 27.5 / 9.81 / 2 }).ToList();
        var modal = ModalAnalysis.Run(m, 3, new ModalOptions { MaterialMass = false, NodalMasses = masses });
        var r = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("sismo", new Nbr15421Spectrum(0.10, SiteClass.E)) { FactorY = 0 });
        return ([.. modal.Modes.Select(x => x.Period)], Math.Abs(r.Reaction(9).Fx), Math.Abs(r.Reaction(9).My), [.. levels.Select(l => r.Displacement(l.L.Id).Ux)]);
    }

    [Fact]
    public void Three_storey_building_matches_the_published_modal_analysis()
    {
        // Tabelas 6.1 e 6.2 (períodos) e 6.4 a 6.7 (cortante e momento na base, deslocamentos por andar), com CQC e R = 1.
        // O SALT recebeu o espectro multiplicado duas vezes por g: o corte publicado, 31.833 kN, é 5,6 vezes o peso do
        // prédio (5.717 kN); dividido por 9,81 é o do espectro. Aqui se compara com o valor já dividido.
        const double g = 9.81;
        foreach (var (e, periods, shear, moment, drift) in new[]
                 {
                     (false, new[] { 0.565268, 0.201459, 0.13892 }, 31832.89, 285189.36, new[] { 0, 0.2611, 0.4707, 0.5898 }),
                     (true, new[] { 0.630595, 0.208642, 0.140051 }, 28786.86, 256551.47, new[] { 0.0407, 0.3058, 0.5225, 0.6585 }),
                 })
        {
            var b = Building(e);
            for (var i = 0; i < 3; i++)
                Assert.Equal(periods[i], b.Periods[i], 0.0005 * periods[i]);
            Assert.Equal(shear / g, b.Shear, 0.001 * shear / g);
            Assert.Equal(moment / g, b.Moment, 0.001 * moment / g);
            for (var i = 0; i < 4; i++)
                Assert.Equal(drift[i] / g, b.Drift[i], 0.0001);
        }
    }

    [Fact]
    public void Three_storey_building_period_limits_and_spectrum()
    {
        // Eqs. 6.3 e 6.15 a 6.18. O C_up da zona 3 é 1,6 (Tabela 10 da norma, transcrita na Tabela 2.8 do trabalho); a
        // eq. 6.4 usa 1,4, que não está na tabela.
        var ta = EquivalentLateralForce.ApproximatePeriod(PeriodSystem.ConcreteMomentFrame, 12);
        Assert.Equal(0.4362, ta, 4);
        var s = new Nbr15421Spectrum(0.10, SiteClass.E);
        Assert.Equal(0.25, s.Ags0 / Nbr15421Spectrum.Gravity, 9);
        Assert.Equal(0.35, s.Ags1 / Nbr15421Spectrum.Gravity, 9);
        Assert.Equal(0.112, s.RisingEnd, 9);
        Assert.Equal(0.56, s.PlateauEnd, 9);
        Assert.Equal(0.6191, s.Acceleration(0.5653) / Nbr15421Spectrum.Gravity, 4);
        Assert.Equal(1.6, EquivalentLateralForce.PeriodLimitFactor(3));
    }

    [Fact]
    public void Steel_shed_equivalent_force_matches_the_published_value()
    {
        // C. C. da S. Lopes, UFMG, 2017, item 7.3.1: galpão de aço 10,75 × 21,55 × 10 m, W = 600 kN, a_g = 0,15g,
        // terreno C, T_a = 0,456 s, C_s = 0,45/R e H = 90 kN com R = 3. A Tabela 6 da norma dá R = 3,5 ao pórtico de aço
        // usual (3 é o do pórtico de concreto usual): no Reação o mesmo galpão sai com 77 kN.
        var ta = EquivalentLateralForce.ApproximatePeriod(PeriodSystem.SteelMomentFrame, 10);
        Assert.Equal(0.456, ta, 0.001);
        double H(string system) => EquivalentLateralForce.Compute(
            new Nbr15421Spectrum(0.15, SiteClass.C) { System = SeismicSystem.Find(system) }, [new SeismicLevel(10, 600)], ta).BaseShear;
        Assert.Equal(90, H("portico-concreto-usual"), 6);
        Assert.Equal(270 / 3.5, H("portico-aco-usual"), 6);
    }
}
