using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// <see cref="PanelMesher.SplitMembersAtNodes"/> divide também as barras com carga e leva cada carga para o trecho
/// certo (pedido da interface, 04/12, ADR 0029).
/// </summary>
public class SplitLoadedMemberTests
{
    private const double L = 6;

    /// <summary>Viga biapoiada de 6 m com as cargas nos casos "forças" e "outras"; dividida em 1,5 m e 4 m se pedido.</summary>
    private static (StructuralModel Model, IReadOnlyList<Member> Pieces) Beam(bool split)
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var beam = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, true, true, true, false, true }));
        model.AddLoadCase(new LoadCase("forças")
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -12))
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -4, -10, 1, 5))
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -20, 2)));
        model.AddLoadCase(new LoadCase("outras")
            .Add(new MemberPointMoment(beam, LoadDirection.GlobalY, 15, 4.5))
            .Add(new MemberDistributedMoment(beam, LoadDirection.GlobalY, 0, 6, 0.5, 5.5))
            .Add(new MemberTemperatureLoad(beam, 10, GradientZ: 40, UniformAtEnd: 30))
            .Add(new MemberElongation(beam, 0.003)));
        if (!split)
        {
            return (model, new[] { beam });
        }

        model.AddPlaneNode(3, 1.5, 0);
        model.AddPlaneNode(4, 4, 0);
        return (model, PanelMesher.SplitMembersAtNodes(model)[1]);
    }

    /// <summary>
    /// A viga dividida em três trechos dá as mesmas reações, esforços e flechas da viga inteira. No caso das forças,
    /// as reações e o momento em x = 3 m conferem com a estática (viga biapoiada, soma de momentos em relação ao
    /// apoio B; Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 4.3): RA = 62 kN, RB = 58 kN e
    /// M(3) = 62·3 − 12·3·1,5 − 20·1 − (4·2·1 + 3·2/3) = 102 kN·m.
    /// </summary>
    [Fact]
    public void Viga_dividida_da_o_mesmo_que_a_viga_inteira()
    {
        var (whole, _) = Beam(split: false);
        var (model, pieces) = Beam(split: true);
        Assert.Equal(3, pieces.Count);
        Assert.Equal(1, pieces[0].Id);

        // Cada carga foi para o trecho certo.
        var forces = model.LoadCases[0];
        Assert.Equal(3, forces.UniformLoads.Count);
        Assert.Equal(pieces[1], forces.PointLoads.Single().Member);
        Near(0.5, forces.PointLoads.Single().Position);
        var trapezoid = new[] { (1, 1.5, -4, -4.75), (0, 2.5, -4.75, -8.5), (0, 1, -8.5, -10.0) };
        Assert.Equal(3, forces.DistributedLoads.Count);
        for (var i = 0; i < 3; i++)
        {
            var l = forces.DistributedLoads[i];
            Assert.Equal(pieces[i], l.Member);
            Near(trapezoid[i].Item1, l.StartPosition);
            Near(trapezoid[i].Item2, l.EndPosition!.Value);
            Near(trapezoid[i].Item3, l.StartValue);
            Near(trapezoid[i].Item4, l.EndValue);
        }

        var others = model.LoadCases[1];
        Assert.Equal(pieces[2], others.PointMoments.Single().Member);
        Near(0.5, others.PointMoments.Single().Position);
        var elongation = new[] { 0.00075, 0.00125, 0.001 };
        var temperature = new[] { 10, 15, 70.0 / 3, 30 };
        for (var i = 0; i < 3; i++)
        {
            Near(elongation[i], others.Elongations[i].Value, absolute: 1e-12);
            Near(temperature[i], others.TemperatureLoads[i].Uniform);
            Near(temperature[i + 1], others.TemperatureLoads[i].UniformAtEnd!.Value);
        }

        for (var c = 0; c < 2; c++)
        {
            var r0 = LinearStaticAnalysis.Run(whole, whole.LoadCases[c]);
            var r = LinearStaticAnalysis.Run(model, model.LoadCases[c]);
            Assert.True(r.Equilibrium.IsSatisfied());
            Near(r0.Reaction(1).Fz, r.Reaction(1).Fz);
            Near(r0.Reaction(2).Fz, r.Reaction(2).Fz);
            Near(r0.Displacement(2).Ux, r.Displacement(2).Ux, absolute: 1e-12);
            foreach (var x in new[] { 0.4, 1.0, 1.5, 2.0, 3.0, 4.0, 4.5, 5.2 })
            {
                var piece = pieces.Last(p => p.Start.X <= x);
                var f0 = r0.InternalForcesAt(1, x);
                var f = r.InternalForcesAt(piece.Id, x - piece.Start.X);
                Near(f0.My, f.My, absolute: 1e-8);
                Near(f0.N, f.N, absolute: 1e-8);
                Near(r0.DeflectionAt(1, x).Uz, r.DeflectionAt(piece.Id, x - piece.Start.X).Uz, absolute: 1e-12);
                if (x is not (2.0 or 1.5 or 4.0 or 4.5)) // no ponto da força ou do corte, o cortante depende do lado
                {
                    Near(f0.Vz, f.Vz, absolute: 1e-8);
                }
            }

            if (c == 0)
            {
                Near(62, r.Reaction(1).Fz);
                Near(58, r.Reaction(2).Fz);
                Near(102, r.InternalForcesAt(pieces[1].Id, 1.5).My);
            }
        }
    }

    /// <summary>
    /// Flecha no vão depois de carga concentrada, contra a linha elástica da viga biapoiada (integração dupla de
    /// M/EI; Gere e Goodno, Mecânica dos Materiais, 7ª ed., cap. 9 e apêndice G, viga simples com carga concentrada
    /// e com momento aplicado no vão). Força P em a, seção x ≥ a: δ = P·a·(L − x)·(2·L·x − a² − x²)/(6·L·EI).
    /// Momento M₀ em a, com R = M₀/L: EI·δ(x) = R·x³/6 − M₀·(x − a)²/2 (x ≥ a) − x·(R·L²/6 − M₀·(L − a)²/(2·L)).
    /// A integração por Gauss atravessava o salto do momento e errava 2,7% depois dele.
    /// </summary>
    [Fact]
    public void Flecha_no_vao_depois_de_carga_concentrada()
    {
        var (model, _) = Beam(split: false);
        var beam = model.Members.Single();
        var ei = E * I;

        const double p = 20, a = 2;
        var force = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -p, a)));
        foreach (var x in new[] { 2.0, 3.0, 5.2 })
        {
            Near(-p * a * (L - x) * (2 * L * x - a * a - x * x) / (6 * L * ei), force.DeflectionAt(1, x).Uz);
        }

        const double m0 = 15, b = 4.5;
        var moment = LinearStaticAnalysis.Run(model, new LoadCase("M").Add(new MemberPointMoment(beam, LoadDirection.GlobalY, m0, b)));
        var r = m0 / L;
        foreach (var x in new[] { 3.0, 4.5, 5.2 })
        {
            var expected = (r * x * x * x / 6 - (x > b ? m0 * (x - b) * (x - b) / 2 : 0) - x * (r * L * L / 6 - m0 * (L - b) * (L - b) / (2 * L))) / ei;
            Near(-expected, moment.DeflectionAt(1, x).Uz);
        }
    }
}
