using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barra com seções intermediárias (ADR 00192): mísulas nas pontas e altura variável por trechos numa barra só.
/// Seção retangular de largura 0,30 m e altura variável, com a raiz cúbica da inércia linear em cada trecho.
/// </summary>
public class HaunchedMemberTests
{
    private const double Width = 0.3, Deep = 0.9, Base = 0.5;

    private static Section Rect(double h) => Section.Plane($"ret {h}", Width * h, Width * h * h * h / 12);

    /// <summary>
    /// Balanço de 6 m engastado em x = 0, com mísula reta de 2 m junto ao engaste (altura de 0,90 m para 0,50 m) e
    /// trecho prismático até a ponta, com carga P na ponta. Pelo Princípio das Forças Virtuais (Martha, Análise de
    /// Estruturas, cap. 4; Hibbeler, Análise das Estruturas, 8ª ed., seção 13.1, eq. de Δ por trabalho virtual), com
    /// I(x) = I₀·(α − β·x)³ na mísula, α = h₁/h₀, β = (α − 1)/a, c = β·L − α e a troca u = α − β·x:
    /// <list type="bullet">
    /// <item>flecha na ponta: E·I₀·δ/P = [c²/2·(1 − 1/α²) + 2c·(1 − 1/α) + ln α]/β³ + (L − a)³/3;</item>
    /// <item>giro na ponta: E·I₀·θ/P = [c/2·(1 − 1/α²) + (1 − 1/α)]/β² + (L − a)²/2;</item>
    /// <item>flecha no fim da mísula: E·I₀·δ(a)/P = [ln α + (c − 1)·(1 − 1/α) − c/2·(1 − 1/α²)]/β³.</item>
    /// </list>
    /// </summary>
    [Fact]
    public void Balanco_com_misula_no_engaste_confere_com_a_solucao_fechada()
    {
        const double l = 6, a = 2, p = 50;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, n1, n2, Rect(Deep), Steel)
        {
            SectionStations = new[] { new SectionStation(a, Rect(Base)) },
            SectionAtEnd = Rect(Base),
            InertiaVariation = InertiaVariation.Cubic,
        });
        model.AddSupport(Support.Fixed(n1));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n2, Fz: -p)));

        double alpha = Deep / Base, beta = (alpha - 1) / a, c = beta * l - alpha;
        double s1 = 1 - 1 / alpha, s2 = 1 - 1 / (alpha * alpha);
        var ei = E * Rect(Base).InertiaY;
        var tip = p / ei * ((c * c / 2 * s2 + 2 * c * s1 + Math.Log(alpha)) / Math.Pow(beta, 3) + Math.Pow(l - a, 3) / 3);
        var rotation = p / ei * ((c / 2 * s2 + s1) / (beta * beta) + (l - a) * (l - a) / 2);
        var atHaunch = p / ei * (Math.Log(alpha) + (c - 1) * s1 - c / 2 * s2) / Math.Pow(beta, 3);

        Near(-tip, r.Displacement(2).Uz, relative: 1e-9);
        Near(rotation, Math.Abs(r.Displacement(2).Ry), relative: 1e-9);
        Near(-atHaunch, r.DeflectionAt(1, a).Uz, relative: 1e-9);
        Near(p * l, Math.Abs(r.Reaction(1).My));

        // A mísula enrijece: a flecha fica entre a da barra toda alta e a da barra toda baixa.
        Assert.InRange(tip, p * l * l * l / (3 * E * Rect(Deep).InertiaY), p * l * l * l / (3 * ei));
    }

    /// <summary>
    /// Viga biengastada de 8 m com mísulas de 1,6 m nas duas pontas, numa barra só, contra a mesma viga em três
    /// barras (variável, prismática, variável), que é a seção variável já validada (SAP2000 1-006): mesmas reações,
    /// momentos e flechas, com peso próprio, carga distribuída e carga concentrada.
    /// </summary>
    [Fact]
    public void Viga_com_misulas_numa_barra_so_igual_a_tres_barras()
    {
        const double l = 8, a = 1.6;
        var concrete = new Material("concreto", 30e6) { UnitWeight = 25 };

        (StructuralModel Model, LoadCase Load) Build(bool single)
        {
            var model = StructuralModel.Plane();
            var xs = single ? new[] { 0, l } : new[] { 0, a, l - a, l };
            var nodes = xs.Select((x, i) => model.AddPlaneNode(i + 1, x, 0)).ToArray();
            model.AddSupport(Support.Fixed(nodes[0]));
            model.AddSupport(Support.Fixed(nodes[^1]));
            var load = new LoadCase("g+q", includeSelfWeight: true);
            if (single)
            {
                var m = model.AddMember(new Member(1, nodes[0], nodes[1], Rect(Deep), concrete)
                {
                    SectionStations = new[] { new SectionStation(a, Rect(Base)), new SectionStation(l - a, Rect(Base)) },
                    InertiaVariation = InertiaVariation.Cubic,
                });
                load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -12)).Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -40, 3));
            }
            else
            {
                var left = model.AddMember(new Member(1, nodes[0], nodes[1], Rect(Deep), concrete) { SectionAtEnd = Rect(Base), InertiaVariation = InertiaVariation.Cubic });
                var middle = model.AddMember(new Member(2, nodes[1], nodes[2], Rect(Base), concrete));
                var right = model.AddMember(new Member(3, nodes[2], nodes[3], Rect(Base), concrete) { SectionAtEnd = Rect(Deep), InertiaVariation = InertiaVariation.Cubic });
                foreach (var m in new[] { left, middle, right })
                {
                    load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -12));
                }

                load.Add(new MemberPointLoad(middle, LoadDirection.GlobalZ, -40, 3 - a));
            }

            return (model, load);
        }

        var (one, loadOne) = Build(single: true);
        var (three, loadThree) = Build(single: false);
        var r1 = LinearStaticAnalysis.Run(one, loadOne);
        var r3 = LinearStaticAnalysis.Run(three, loadThree);
        Assert.True(r1.Equilibrium.IsSatisfied());

        Near(r3.Reaction(1).Fz, r1.Reaction(1).Fz, relative: 1e-9);
        Near(r3.Reaction(1).My, r1.Reaction(1).My, relative: 1e-9);
        Near(r3.Reaction(4).Fz, r1.Reaction(2).Fz, relative: 1e-9);
        Near(r3.Reaction(4).My, r1.Reaction(2).My, relative: 1e-9);
        Near(r3.Displacement(2).Uz, r1.DeflectionAt(1, a).Uz, relative: 1e-8);
        Near(r3.Displacement(3).Uz, r1.DeflectionAt(1, l - a).Uz, relative: 1e-8);
        Near(r3.DeflectionAt(2, 4 - a).Uz, r1.DeflectionAt(1, 4).Uz, relative: 1e-8);
        Near(r3.InternalForcesAt(2, 4 - a).My, r1.InternalForcesAt(1, 4).My, relative: 1e-9);
        Near(r3.InternalForcesAt(1, 0.8).My, r1.InternalForcesAt(1, 0.8).My, relative: 1e-9);
        Near(r3.InternalForcesAt(3, 0.8).Vz, r1.InternalForcesAt(1, l - a + 0.8).Vz, relative: 1e-9);

        // Peso próprio: prisma do meio mais os dois trapézios das mísulas.
        var weight = 25 * Width * (Base * (l - 2 * a) + 2 * a * (Deep + Base) / 2);
        Near(weight + 12 * l + 40, r1.Reaction(1).Fz + r1.Reaction(2).Fz);
    }

    /// <summary>
    /// Constantes de barra com mísulas retas de largura constante (seção retangular, altura linear: lei cúbica da
    /// inércia), da Tabela 13.1 de Hibbeler, Análise das Estruturas, 8ª ed., p. 392 (tirada do Handbook of Frame
    /// Constants da Portland Cement Association). Mísula de comprimento a·L com altura que vai de (1 + r)·h_c na ponta
    /// a h_c; I_c é a inércia da seção mínima e a rigidez absoluta é K = k·E·I_c/L (eq. 13.2). Linhas usadas:
    /// <list type="bullet">
    /// <item>a_A = a_B = 0,3, r_A = r_B = 1,0: C_AB = C_BA = 0,705; k_AB = k_BA = 10,85; MEF de carga uniforme
    /// 0,1034·w·L²; carga concentrada no meio (b = 0,5) 0,1640·P·L;</item>
    /// <item>a_A = 0,3, a_B = 0,2, r_A = r_B = 1,0: C_AB = 0,622, C_BA = 0,748; k_AB = 10,06, k_BA = 8,37; MEF de
    /// carga uniforme 0,1089·w·L² em A e 0,0942·w·L² em B.</item>
    /// </list>
    /// Os 13 valores conferem com a tabela com desvio máximo de 0,07% (C_AB = 0,6225 contra 0,622).
    /// </summary>
    [Theory]
    [InlineData(0.3, 0.705, 0.705, 10.85, 10.85, 0.1034, 0.1034)]
    [InlineData(0.2, 0.622, 0.748, 10.06, 8.37, 0.1089, 0.0942)]
    public void Constantes_da_tabela_de_misulas_retas_do_Hibbeler(double aB, double cAB, double cBA, double kAB, double kBA, double mA, double mB)
    {
        const double l = 10, aA = 0.3, hc = 0.5;
        var ic = Rect(hc).InertiaY;

        StructuralModel Beam(bool fixedA, bool fixedB)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var b = model.AddPlaneNode(2, l, 0);
            model.AddMember(new Member(1, a, b, Rect(2 * hc), Steel)
            {
                SectionStations = new[] { new SectionStation(aA * l, Rect(hc)), new SectionStation((1 - aB) * l, Rect(hc)) },
                SectionAtEnd = Rect(2 * hc),
                InertiaVariation = InertiaVariation.Cubic,
            });
            model.AddSupport(fixedA ? Support.Fixed(a) : Support.Pinned(a));
            model.AddSupport(fixedB ? Support.Fixed(b) : Support.Pinned(b));
            return model;
        }

        // Meia unidade no último algarismo da tabela ou 0,1%, o que for maior (a tabela da PCA também foi integrada
        // numericamente e arredondada).
        void Within(double table, double actual, int decimals)
        {
            var tolerance = Math.Max(0.5 * Math.Pow(10, -decimals), 1e-3 * table);
            Assert.InRange(actual, table - tolerance, table + tolerance);
        }

        // Rigidez e propagação: momento M na ponta apoiada, a outra engastada; K = M/θ e C = M_outra/M.
        const double m = 100;
        foreach (var (pinned, k, c) in new[] { (1, kAB, cAB), (2, kBA, cBA) })
        {
            var model = Beam(fixedA: pinned == 2, fixedB: pinned == 1);
            var r = LinearStaticAnalysis.Run(model, new LoadCase("M").Add(new NodalLoad(model.GetNode(pinned), My: m)));
            Within(k, m / Math.Abs(r.Displacement(pinned).Ry) * l / (E * ic), 2);
            Within(c, Math.Abs(r.Reaction(3 - pinned).My) / m, 3);
        }

        // Momentos de engastamento perfeito: carga uniforme w e, no caso simétrico, força P no meio.
        const double w = 10, p = 50;
        var both = Beam(fixedA: true, fixedB: true);
        var member = both.GetMember(1);
        var uniform = LinearStaticAnalysis.Run(both, new LoadCase("w").Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -w)));
        Within(mA, Math.Abs(uniform.Reaction(1).My) / (w * l * l), 4);
        Within(mB, Math.Abs(uniform.Reaction(2).My) / (w * l * l), 4);
        if (aB == aA)
        {
            var point = LinearStaticAnalysis.Run(both, new LoadCase("P").Add(new MemberPointLoad(member, LoadDirection.GlobalZ, -p, l / 2)));
            Within(0.1640, Math.Abs(point.Reaction(1).My) / (p * l), 4);
        }

        // Relação de Maxwell-Betti (eq. 13.1): C_AB·K_A = C_BA·K_B.
        Assert.InRange(cAB * kAB / (cBA * kBA), 0.99, 1.01);
    }

    /// <summary>As seções intermediárias precisam estar em ordem e dentro da barra; a barra sem elas segue prismática.</summary>
    [Fact]
    public void Secoes_intermediarias_sao_conferidas()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 0);
        model.AddSupport(Support.Fixed(a));
        var plain = model.AddMember(new Member(1, a, b, Rect(Base), Steel));
        Assert.True(plain.IsPrismatic);
        Assert.DoesNotContain(model.Validate(), i => i.Diagnostic.Code == "BARRA_VARIAVEL_POSICAO");

        foreach (var positions in new[] { new[] { 4.0, 2.0 }, new[] { 2.0, 2.0 }, new[] { 6.0 }, new[] { 0.0 } })
        {
            model.RemoveMember(1);
            var m = model.AddMember(new Member(1, a, b, Rect(Deep), Steel) { SectionStations = positions.Select(x => new SectionStation(x, Rect(Base))).ToArray() });
            Assert.False(m.IsPrismatic);
            Assert.Contains(model.Validate(), i => i.Severity == IssueSeverity.Error && i.Diagnostic.Code == "BARRA_VARIAVEL_POSICAO");
        }
    }
}
