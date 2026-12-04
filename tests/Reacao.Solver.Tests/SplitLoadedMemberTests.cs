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

                // A flecha no vão vem da integração numérica das curvaturas, que perde precisão ao atravessar força
                // ou momento concentrado (docs/limitacoes.md): até 5·10⁻⁴ aqui, e mais depois do momento concentrado
                // (x = 5,2 no caso "outras"), que por isso fica fora da comparação.
                if (c == 0 || x < 4.5)
                {
                    Near(r0.DeflectionAt(1, x).Uz, r.DeflectionAt(piece.Id, x - piece.Start.X).Uz, relative: 5e-4, absolute: 1e-12);
                }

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
}
