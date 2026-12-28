using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Imperfeição geométrica inicial (roteiro v0.4, item 4.4b; ADR 00194).</summary>
public class GeometricImperfectionTests
{
    /// <summary>
    /// Desaprumo de h/333 (NBR 8800:2008, item 4.9.7.1) num pórtico plano de dois andares de 3 m: os nós da base
    /// ficam, os do 1º andar andam 3/333 e os do 2º, 6/333 na direção pedida. O modelo do usuário não muda.
    /// </summary>
    [Fact]
    public void Desaprumo_desloca_cada_no_pela_altura_sobre_a_base()
    {
        var model = StructuralModel.Plane();
        var nodes = new[]
        {
            model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 5, 0),
            model.AddPlaneNode(3, 0, 3), model.AddPlaneNode(4, 5, 3),
            model.AddPlaneNode(5, 0, 6), model.AddPlaneNode(6, 5, 6),
        };
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[1]));
        int[][] bars = [[1, 3], [2, 4], [3, 5], [4, 6], [3, 4], [5, 6]];
        for (var i = 0; i < bars.Length; i++)
        {
            model.AddMember(Frame(i + 1, model.GetNode(bars[i][0]), model.GetNode(bars[i][1])));
        }

        var imperfect = GeometricImperfection.Sway(model, -2, 0);

        foreach (var n in model.Nodes)
        {
            var moved = imperfect.GetNode(n.Id);
            Near(n.X - n.Z / 333, moved.X, absolute: 1e-15);
            Assert.Equal(n.Y, moved.Y);
            Assert.Equal(n.Z, moved.Z);
        }

        Assert.Equal(0, model.GetNode(5).X);
        Assert.Equal(model.Members.Count, imperfect.Members.Count);
        Assert.Equal(model.Supports.Count, imperfect.Supports.Count);
    }

    /// <summary>
    /// O pilar continua com a seção na mesma posição, qualquer que seja o lado do desaprumo: y local de uma barra em pé é o Y
    /// global e o de uma inclinada, a horizontal perpendicular a ela; em Y a seção saía girada 90° e em −X, 180°.
    /// </summary>
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(1, 1, 0.4)]
    [InlineData(0, 1, 1.5707963267948966)]
    public void Desaprumo_nao_gira_a_secao_do_pilar(double x, double y, double roll)
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3));
        model.AddSupport(Support.Fixed(a));
        var like = Frame(1, a, b);
        var column = new Member(1, a, b, like.Section, like.Material) { RollAngle = roll };
        model.AddMember(column);

        var (was, now) = (column.LocalAxes(), GeometricImperfection.Sway(model, x, y).GetMember(1).LocalAxes());

        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                Near(was[i, j], now[i, j], absolute: 1.0 / 333);
    }

    /// <summary>
    /// A diagonal que encurta com o desaprumo levava a carga trapezoidal até o comprimento antigo, fora da barra, e o
    /// cálculo parava (exemplo completo em P-Delta com as ligações geradas). O que é medido na barra acompanha a barra.
    /// </summary>
    [Fact]
    public void Carga_ate_a_ponta_de_uma_barra_que_encurta_continua_na_ponta()
    {
        var model = StructuralModel.Plane();
        var (a, b) = (model.AddPlaneNode(1, 5, 0), model.AddPlaneNode(2, 0, 3));
        model.AddSupport(Support.Fixed(a));
        var bar = Frame(1, a, b);
        model.AddMember(bar);
        var load = new LoadCase("G");
        load.Add(new MemberDistributedLoad(bar, LoadDirection.GlobalZ, -1, -2, bar.Length / 2, bar.Length));
        load.Add(new MemberPointLoad(bar, LoadDirection.GlobalZ, -3, bar.Length));
        model.AddLoadCase(load);

        var imperfect = GeometricImperfection.Sway(model, 1, 0);

        var shorter = imperfect.GetMember(1).Length;
        Assert.True(shorter < bar.Length);
        var moved = imperfect.LoadCases[0];
        Near(shorter / 2, moved.DistributedLoads[0].StartPosition, absolute: 1e-12);
        Near(shorter, moved.DistributedLoads[0].EndPosition!.Value, absolute: 1e-12);
        Near(shorter, moved.PointLoads[0].Position, absolute: 1e-12);
    }

    /// <summary>
    /// Pilar biapoiado com curvatura inicial na forma do 1º modo de flambagem e amplitude e₀ = L/1000, sob P = 0,5·Pcr:
    /// a flecha adicional no meio é e₀·(P/Pcr)/(1 − P/Pcr) = e₀ (Timoshenko e Gere, Theory of Elastic Stability,
    /// 2ª ed., seção 1.12, barras com curvatura inicial). Com 16 barras e P-Delta, a diferença fica em 0,5%.
    /// </summary>
    [Fact]
    public void Forma_do_modo_de_flambagem_amplifica_como_a_barra_com_curvatura_inicial()
    {
        const double l = 6;
        const int elements = 16;
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, 0, l * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]));
        }

        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(new Support(nodes[^1], new[] { true, false, false, false, false, false }));
        var unit = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -1)));
        var mode = BucklingAnalysis.Run(model, unit).Modes[0];

        const double e0 = l / 1000;
        var shape = mode.Shape.ToDictionary(kv => kv.Key, kv => (kv.Value.Ux, kv.Value.Uy, kv.Value.Uz));
        var imperfect = GeometricImperfection.FromShape(model, shape, e0);
        var mid = imperfect.GetNode(elements / 2 + 1);
        Near(e0, Math.Abs(mid.X), relative: 1e-12);

        var half = new LoadCase("0,5·Pcr").Add(new NodalLoad(imperfect.GetNode(elements + 1), Fz: -0.5 * mode.Factor));
        var r = PDeltaAnalysis.Run(imperfect, half);

        Near(e0, r.Displacement(mid.Id).Ux * Math.Sign(mid.X), relative: 6e-3);
    }
}
