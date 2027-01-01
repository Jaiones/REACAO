using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Resultado de outro motor na forma do <see cref="AnalysisResult"/> (pedido #48, ponte com o OpenSees): com os
/// deslocamentos dos nós, as reações e os esforços nas extremidades das barras, o resultado dá os esforços e as
/// flechas ao longo das barras pelas mesmas rotinas da análise do Reação.
/// </summary>
public class ExternalResultTests
{
    /// <summary>
    /// Viga biapoiada com carga uniforme, montada só com os valores da solução fechada (Martha, Análise de
    /// Estruturas, 2ª ed., cap. 4): giros nos apoios ∓q·L³/(24EI), reações q·L/2 e esforços de extremidade. O meio
    /// do vão precisa dar M = q·L²/8 e a flecha 5·q·L⁴/(384EI), que saem das cargas do caso e não foram informados.
    /// </summary>
    [Fact]
    public void Biapoiada_com_carga_uniforme_a_partir_da_solucao_fechada()
    {
        const double l = 6, q = 12;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var beam = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, true, true, true, false, true }));
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q));

        var theta = q * l * l * l / (24 * E * I);
        var result = AnalysisResult.FromEngine(
            model,
            load,
            new Dictionary<int, NodeDisplacement>
            {
                [1] = new(1, 0, 0, 0, 0, theta, 0),
                [2] = new(2, 0, 0, 0, 0, -theta, 0),
            },
            new Dictionary<int, SupportReaction>
            {
                [1] = new(1, 0, 0, q * l / 2, 0, 0, 0),
                [2] = new(2, 0, 0, q * l / 2, 0, 0, 0),
            },
            new Dictionary<int, MemberEndForces>
            {
                // Sobre a barra, nos eixos locais (z local para cima): o apoio empurra para cima nas duas pontas.
                [1] = new(1, 0, 0, q * l / 2, 0, 0, 0, 0, 0, q * l / 2, 0, 0, 0),
            });

        Near(q * l * l / 8, result.InternalForcesAt(1, l / 2).My);
        Near(0, result.InternalForcesAt(1, l / 2).Vz, absolute: 1e-9);
        Near(-5 * q * l * l * l * l / (384 * E * I), result.DeflectionAt(1, l / 2).Uz);
        Assert.True(result.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Tirante frouxo com peso próprio: o outro motor o desliga e manda as doze forças nulas. Como na análise do Reação
    /// (barra de um só sentido fora do sistema), ele fica sem carga e sem momento; a mesma barra sem limite, com forças
    /// nulas, ainda mostra q·L²/8 da carga (relato da ponte OpenSees, pórtico atirantado, −0,229 kN·m que não existia).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tirante_frouxo_fica_sem_momento_da_carga(bool tensionOnly)
    {
        const double l = 5.8, q = 0.05;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var tie = model.AddMember(Frame(1, a, b, true, true));
        if (tensionOnly)
        {
            tie = model.ReplaceMember(new Member(1, a, b, tie.Section, tie.Material) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned, AxialLimit = AxialLimit.TensionOnly });
        }

        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(b));
        var load = new LoadCase("g").Add(new MemberUniformLoad(tie, LoadDirection.GlobalZ, -q));
        var zero = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0, 0, 0, 0), [2] = new(2, 0, 0, 0, 0, 0, 0) };
        var result = AnalysisResult.FromEngine(model, load, zero, new Dictionary<int, SupportReaction>(),
            new Dictionary<int, MemberEndForces> { [1] = new(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) });

        Near(tensionOnly ? 0 : q * l * l / 8, Math.Abs(result.InternalForcesAt(1, l / 2).My), absolute: 1e-12);
    }

    /// <summary>
    /// Pórtico espacial com cargas no vão (uniforme, concentrada e momento) e nos nós: o resultado montado com os
    /// deslocamentos, as reações e os esforços de extremidade de uma análise do próprio Reação dá os mesmos esforços,
    /// flechas e extremos ao longo das barras que o resultado original.
    /// </summary>
    [Fact]
    public void Mesmo_diagrama_que_a_analise_do_Reacao()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 4);
        var n3 = model.AddNode(3, 5, 0, 4);
        var n4 = model.AddNode(4, 5, 3, 4);
        var column = model.AddMember(Frame3(1, n1, n2));
        var beam = model.AddMember(Frame3(2, n2, n3));
        var cantilever = model.AddMember(Frame3(3, n3, n4));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n3));
        var load = new LoadCase("misto")
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8))
            .Add(new MemberPointLoad(cantilever, LoadDirection.GlobalZ, -15, 1.2))
            .Add(new MemberPointMoment(column, LoadDirection.LocalY, 6, 2.5))
            .Add(new NodalLoad(n4, Fx: 3, Fz: -4))
            .Add(new NodalLoad(n2, Fy: 2));
        var own = LinearStaticAnalysis.Run(model, load);

        var external = AnalysisResult.FromEngine(
            model,
            load,
            own.Displacements.ToDictionary(d => d.NodeId),
            own.Reactions.ToDictionary(r => r.NodeId),
            own.EndForces.ToDictionary(f => f.MemberId));

        Assert.True(external.Equilibrium.IsSatisfied());
        foreach (var member in model.Members)
        {
            for (var k = 0; k <= 8; k++)
            {
                var x = member.Length * k / 8;
                var expected = own.InternalForcesAt(member.Id, x);
                var actual = external.InternalForcesAt(member.Id, x);
                Near(expected.N, actual.N, absolute: 1e-9);
                Near(expected.Vy, actual.Vy, absolute: 1e-9);
                Near(expected.Vz, actual.Vz, absolute: 1e-9);
                Near(expected.T, actual.T, absolute: 1e-9);
                Near(expected.My, actual.My, absolute: 1e-9);
                Near(expected.Mz, actual.Mz, absolute: 1e-9);
                var d0 = own.DeflectionAt(member.Id, x);
                var d1 = external.DeflectionAt(member.Id, x);
                Near(d0.Ux, d1.Ux, absolute: 1e-12);
                Near(d0.Uy, d1.Uy, absolute: 1e-12);
                Near(d0.Uz, d1.Uz, absolute: 1e-12);
            }
        }
    }

    [Fact]
    public void Dados_incompletos_sao_recusados()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 3, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var load = new LoadCase("vazio");
        var nodes = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0, 0, 0, 0) };
        var none = new Dictionary<int, SupportReaction>();
        var ends = new Dictionary<int, MemberEndForces>();

        Assert.Throws<ArgumentException>(() => AnalysisResult.FromEngine(model, load, nodes, none, ends));
        nodes[2] = new(2, 0, 0, 0, 0, 0, 0);
        Assert.Throws<ArgumentException>(() => AnalysisResult.FromEngine(model, load, nodes, none, ends));
    }
}
