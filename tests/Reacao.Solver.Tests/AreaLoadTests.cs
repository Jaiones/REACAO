using Reacao.Core.Loading;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Carga de área levada às barras do contorno (pedido da interface, 03/12: os "panos" de carga). Os valores esperados
/// são a geometria das charneiras da ABNT NBR 6118:2023, item 14.7.6.1 (retas a 45°, 60° e 90° a partir dos vértices),
/// as reações da viga de um vão nas faixas de uma direção (q·l/2; 5/8 e 3/8 com uma ponta engastada) e a divisão de
/// Grashof e Rankine nas duas direções (igualdade das flechas das faixas centrais, 5·qx·lx⁴/384 = 5·qy·ly⁴/384),
/// todas calculadas à mão nos testes.
/// </summary>
public class AreaLoadTests
{
    private const double Q = -10; // kN/m², para baixo

    private static readonly Section Beam = new("viga 20×50", 0.1, 2.08e-3, 3.3e-4, 1e-3);
    private static readonly Material Concrete = new("concreto", 30e6, 0.2, 12.5e6);

    private static Vector3 V(double x, double y, double z = 0) => new(x, y, z);

    /// <summary>Barras sobre o contorno, com nós nos vértices e nos pontos extras dados (em ordem ao longo do contorno).</summary>
    private static StructuralModel Ring(IReadOnlyList<Vector3> path)
    {
        var model = new StructuralModel();
        var nodes = path.Select((p, i) => model.AddNode(i + 1, p.X, p.Y, p.Z)).ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[(i + 1) % nodes.Count], Beam, Concrete));
        }

        return model;
    }

    /// <summary>Carga linear na barra na posição x (soma dos trechos que a contêm, pelo lado de dentro).</summary>
    private static double W(AreaLoadDistribution d, int member, double x) =>
        d.Distributed.Where(l => l.Member.Id == member && l.StartPosition <= x + 1e-12 && l.EndPosition >= x - 1e-12)
            .Select(l => l.StartValue + (l.EndValue - l.StartValue) * (x - l.StartPosition) / (l.EndPosition!.Value - l.StartPosition))
            .DefaultIfEmpty(0).Average();

    private static double Force(AreaLoadDistribution d, int member) =>
        d.Distributed.Where(l => l.Member.Id == member).Sum(l => (l.StartValue + l.EndValue) / 2 * (l.EndPosition!.Value - l.StartPosition))
        + d.Concentrated.Where(l => l.Member.Id == member).Sum(l => l.Value);

    private static double Total(AreaLoadDistribution d) => d.Edges.Sum(e => e.Force);

    [Fact]
    public void Areas_de_influencia_em_retangulo_apoiado()
    {
        // Laje 4 × 6 m apoiada nas quatro vigas; o lado de 6 m tem duas barras (nó a 2,5 m).
        var model = Ring(new[] { V(0, 0), V(4, 0), V(4, 2.5), V(4, 6), V(0, 6) });
        var outline = new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) };

        // Triângulos de 4 m² nos lados curtos e trapézios de (6 + 2)/2·2 = 8 m² nos longos; uniforme q·A/L.
        var d = AreaLoadDistributor.Distribute(model, outline, Q);
        Near(24, d.Area);
        Near(Q * 24, Total(d));
        Near(Q * 4, d.Edges[0].Force);
        Near(Q * 8, d.Edges[1].Force);
        Near(Q * 4 / 4, W(d, 1, 1.0));
        Near(Q * 8 / 6, W(d, 2, 1.0));
        Near(Q * 8 / 6, W(d, 3, 2.0));
        Assert.Equal(new[] { 2, 3 }, d.Edges[1].Members.Select(m => m.Id));

        // Com a forma: triângulo de altura 2 m no lado curto, trapézio com rampas de 2 m no longo.
        d = AreaLoadDistributor.Distribute(model, outline, Q, options: new AreaLoadOptions { Uniform = false });
        Near(Q * 24, Total(d));
        Near(0, W(d, 1, 0), absolute: 1e-9);
        Near(Q * 1, W(d, 1, 1));
        Near(Q * 2, W(d, 1, 2));
        Near(Q * 1, W(d, 2, 1));     // lado de 6 m, barra de 0 a 2,5 m
        Near(Q * 2, W(d, 2, 2.5));
        Near(Q * 2, W(d, 3, 1.5));   // barra de 2,5 a 6 m: posição 4 m do lado
        Near(Q * 1, W(d, 3, 2.5));
        Near(Q * 8, Force(d, 2) + Force(d, 3));
        Assert.Empty(d.Concentrated);
    }

    [Fact]
    public void Areas_de_influencia_com_borda_engastada_e_com_borda_livre()
    {
        // Quadrado de 6 m com a borda de baixo engastada: 60° a partir dela e 45° entre as apoiadas. As retas de 60°
        // e de 45° dos cantos do mesmo lado se cruzam em x* = a/(1 + √3), y* = √3·x*, que é também a altura onde a
        // borda engastada e a de cima dividem a carga (y/√3 = a − y).
        const double a = 6;
        var model = Ring(new[] { V(0, 0), V(a, 0), V(a, a), V(0, a) });
        var outline = new[] { V(0, 0), V(a, 0), V(a, a), V(0, a) };
        var fixedBottom = new[] { PanelEdgeSupport.Fixed, PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Simple };
        var d = AreaLoadDistributor.Distribute(model, outline, Q, options: new AreaLoadOptions { Edges = fixedBottom });
        var x = a / (1 + Math.Sqrt(3));
        var y = Math.Sqrt(3) * x;
        var side = a * x / 2;
        var bottom = (a + (a - 2 * x)) / 2 * y;
        var top = (a + (a - 2 * x)) / 2 * (a - y);
        Near(a * a, 2 * side + bottom + top);
        Near(Q * bottom, d.Edges[0].Force);
        Near(Q * side, d.Edges[1].Force);
        Near(Q * top, d.Edges[2].Force);
        Near(Q * side, d.Edges[3].Force);

        // Retângulo 4 × 6 com a borda de cima livre e sem viga: 90° a partir dela; os lados de 6 m ficam com o
        // retângulo de 2 × 6 menos o triângulo de 2 m² cada um, e o de baixo com o triângulo de 4 m².
        model = Ring(new[] { V(0, 0), V(4, 0), V(4, 6) });
        model.AddMember(new Member(10, model.Nodes.First(n => n.Id == 1), model.AddNode(4, 0, 6, 0), Beam, Concrete));
        model.RemoveMember(3);
        var free = new[] { PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Free, PanelEdgeSupport.Simple };
        d = AreaLoadDistributor.Distribute(model, new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) }, Q, options: new AreaLoadOptions { Edges = free, Uniform = false });
        Near(Q * 4, d.Edges[0].Force);
        Near(Q * 10, d.Edges[1].Force);
        Near(0, d.Edges[2].Force);
        Near(Q * 10, d.Edges[3].Force);
        Assert.Empty(d.Edges[2].Members);
        Near(Q * 2, W(d, 2, 4));    // lado direito: largura de 2 m acima de y = 2
    }

    [Fact]
    public void Uma_direcao_em_retangulo_trapezio_e_contorno_em_L()
    {
        // Retângulo 4 × 6 em faixas ao longo de X: q·4/2 nas vigas de x = 0 e x = 4; nada nas paralelas à faixa.
        var model = Ring(new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) });
        var outline = new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) };
        var oneWay = new AreaLoadOptions { Method = AreaLoadMethod.OneWay, SpanDirection = V(1, 0) };
        var d = AreaLoadDistributor.Distribute(model, outline, Q, options: oneWay);
        Near(0, d.Edges[0].Force);
        Near(Q * 2 * 6, d.Edges[1].Force);
        Near(Q * 2, W(d, 2, 3));
        Near(Q * 2, W(d, 4, 3));

        // Engastada em x = 0: 5/8 da faixa para ela e 3/8 para a apoiada.
        d = AreaLoadDistributor.Distribute(model, outline, Q, options: oneWay with
        {
            Edges = new[] { PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Fixed },
        });
        Near(Q * 4 * 5 / 8, W(d, 4, 3));
        Near(Q * 4 * 3 / 8, W(d, 2, 3));

        // Trapézio (0,0), (6,0), (6,4), (0,2) em faixas ao longo de Y: a faixa tem ℓ = 2 + x/3; a viga de baixo
        // recebe q·ℓ/2 (de q a 2q) e a inclinada o mesmo por metro em planta, ou q·ℓ/2·6/√40 por metro dela.
        var trapezoid = new[] { V(0, 0), V(6, 0), V(6, 4), V(0, 2) };
        model = Ring(trapezoid);
        d = AreaLoadDistributor.Distribute(model, trapezoid, Q, options: oneWay with { SpanDirection = V(0, 1) });
        Near(Q * 18, Total(d));
        Near(Q * 1, W(d, 1, 0));
        Near(Q * 2, W(d, 1, 6));
        Near(Q * 9, d.Edges[2].Force);
        Near(0, d.Edges[1].Force);
        var slope = Math.Sqrt(40);
        Near(Q * 2 * 6 / slope, W(d, 3, 0));          // a barra 3 vai de (6,4) a (0,2)
        Near(Q * 1 * 6 / slope, W(d, 3, slope));

        // Contorno em L (não convexo) em faixas ao longo de Y: faixas de 4 m em 0 < x < 2 e de 2 m em 2 < x < 4.
        var l = new[] { V(0, 0), V(4, 0), V(4, 2), V(2, 2), V(2, 4), V(0, 4) };
        model = Ring(l);
        d = AreaLoadDistributor.Distribute(model, l, Q, options: oneWay with { SpanDirection = V(0, 1) });
        Near(Q * 12, Total(d));
        Near(Q * 2, W(d, 1, 1));
        Near(Q * 1, W(d, 1, 3));
        Near(Q * 1, W(d, 3, 1));
        Near(Q * 2, W(d, 5, 1));
    }

    [Fact]
    public void Duas_direcoes_por_Grashof_e_Rankine()
    {
        // 4 × 6 apoiada: qx·lx⁴ = qy·ly⁴ → fração em X = 6⁴/(4⁴ + 6⁴).
        var model = Ring(new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) });
        var outline = new[] { V(0, 0), V(4, 0), V(4, 6), V(0, 6) };
        var options = new AreaLoadOptions { Method = AreaLoadMethod.TwoWay, SpanDirection = V(1, 0) };
        var d = AreaLoadDistributor.Distribute(model, outline, Q, options: options);
        var f = 1296.0 / (256 + 1296);
        Near(f, d.SpanFraction!.Value);
        Near(Q * f * 4 / 2, W(d, 2, 3));
        Near(Q * (1 - f) * 6 / 2, W(d, 1, 2));
        Near(Q * 24, Total(d));

        // Com a viga de x = 0 engastada, a faixa em X é apoiada-engastada (f = q·l⁴/185) e a em Y apoiada (5/384).
        d = AreaLoadDistributor.Distribute(model, outline, Q, options: options with
        {
            Edges = new[] { PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Simple, PanelEdgeSupport.Fixed },
        });
        double ax = 256.0 / 185, ay = 5.0 / 384 * 1296;
        f = ay / (ax + ay);
        Near(f, d.SpanFraction!.Value);
        Near(Q * f * 4 * 5 / 8 + 0, W(d, 4, 3));
        Near(Q * (1 - f) * 6 / 2, W(d, 3, 2));

        // Fração dada.
        d = AreaLoadDistributor.Distribute(model, outline, Q, options: options with { SpanFraction = 1 });
        Near(0, d.Edges[0].Force);
    }

    [Fact]
    public void Carga_de_area_no_portico_equilibra_e_respeita_trechos_rigidos()
    {
        // Pórtico espacial de um andar (3 m), vigas no contorno 5 × 4 m. A viga de x = 0 tem trechos rígidos de 0,2 m
        // nas pontas (largura dos pilares): a carga sobre eles vira força na ponta do trecho deformável.
        var model = new StructuralModel();
        var top = new[] { V(0, 0, 3), V(5, 0, 3), V(5, 4, 3), V(0, 4, 3) };
        var heads = top.Select((p, i) => model.AddNode(i + 1, p.X, p.Y, p.Z)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            var foot = model.AddNode(10 + i, top[i].X, top[i].Y, 0);
            model.AddMember(new Member(10 + i, foot, heads[i], Beam, Concrete));
            model.AddSupport(Support.Fixed(foot));
        }

        for (var i = 0; i < 4; i++)
        {
            var m = new Member(i + 1, heads[i], heads[(i + 1) % 4], Beam, Concrete);
            if (i == 3)
            {
                m = new Member(4, heads[3], heads[0], Beam, Concrete) { OffsetAtStart = V(0, -0.2), OffsetAtEnd = V(0, 0.2) };
            }

            model.AddMember(m);
        }

        var d = AreaLoadDistributor.Distribute(model, top, Q, options: new AreaLoadOptions { Uniform = false });
        Assert.Equal(2, d.Concentrated.Count);
        Assert.All(d.Concentrated, p => Assert.Equal(4, p.Member.Id));
        Near(Q * 4, Force(d, 4)); // triângulo de 4·2/2 = 4 m² no lado de 4 m
        var lc = d.AddTo(new LoadCase("panos"));
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(-Q * 20, r.Reactions.Sum(x => x.Fz));
    }

    [Fact]
    public void Dados_que_nao_servem_sao_recusados()
    {
        var square = new[] { V(0, 0), V(4, 0), V(4, 4), V(0, 4) };
        var model = Ring(square);
        model.RemoveMember(2);
        var e = Assert.Throws<ArgumentException>(() => AreaLoadDistributor.Distribute(model, square, Q));
        Assert.Contains("lado 1", e.Message);

        var l = new[] { V(0, 0), V(4, 0), V(4, 2), V(2, 2), V(2, 4), V(0, 4) };
        Assert.Throws<NotSupportedException>(() => AreaLoadDistributor.Distribute(Ring(l), l, Q));
        Assert.Throws<ArgumentException>(() => AreaLoadDistributor.Distribute(Ring(square), square, Q,
            options: new AreaLoadOptions { Edges = Enumerable.Repeat(PanelEdgeSupport.Free, 4).ToArray() }));
        Assert.Throws<ArgumentException>(() => AreaLoadDistributor.Distribute(Ring(square), new[] { V(0, 0), V(4, 0), V(4, 4, 1) , V(0, 4)}, Q));
    }
}
