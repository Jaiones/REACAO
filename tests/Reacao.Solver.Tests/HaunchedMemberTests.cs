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
    /// Estruturas, cap. 4; barras não prismáticas em Hibbeler, Análise das Estruturas, 8ª ed., cap. 13), com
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
