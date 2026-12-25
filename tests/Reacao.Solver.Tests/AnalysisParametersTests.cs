using Reacao.Core.Diagnostics;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Parâmetros de análise pedidos para o formato 7 (ADR 0050): máximo de iterações do P-Delta e discretização das
/// barras (<see cref="PanelMesher.SubdivideMembers"/>).
/// </summary>
public class AnalysisParametersTests(ITestOutputHelper output)
{
    private const double L = 4;
    private static readonly double Euler = Math.PI * Math.PI * E * I / (L * L);

    /// <summary>Pilar biarticulado de 4 m numa só barra, ao longo de Z, com o topo livre para descer.</summary>
    private static (StructuralModel Model, Member Column, Node Top) Column()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, L);
        var column = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { true, true, false, true, false, true }));
        return (model, column, b);
    }

    /// <summary>
    /// Pórtico engastado com carga lateral: o esforço normal dos pilares muda com a 2ª ordem, então a análise leva
    /// várias iterações. O limite padrão (50) e um limite maior dão o mesmo resultado; com o limite igual ao número
    /// de iterações que a análise usa ela ainda converge, e com uma a menos avisa a não convergência.
    /// </summary>
    [Fact]
    public void Limite_de_iteracoes_do_PDelta()
    {
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, 4), model.AddPlaneNode(3, 6, 4), model.AddPlaneNode(4, 6, 0) };
        for (var i = 0; i < 3; i++)
        {
            model.AddMember(Frame(i + 1, n[i], n[i + 1]));
        }

        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[3]));
        var p = 0.2 * Math.PI * Math.PI * E * I / 16;
        var load = new LoadCase("H+P").Add(new NodalLoad(n[1], Fx: 0.02 * p, Fz: -p)).Add(new NodalLoad(n[2], Fz: -p));

        var standard = PDeltaAnalysis.Run(model, load);
        var used = (int)standard.Diagnostics.Single(d => d.Code == "PDELTA_NAO_SOMAVEL").Arguments.Single(a => a.Name == "iteracoes").Value;
        output.WriteLine($"{used} iterações; deslocamento do topo {standard.Displacement(2).Ux:E6}");
        Assert.InRange(used, 3, PDeltaAnalysis.DefaultMaxIterations);

        Assert.Equal(standard.Displacement(2).Ux, PDeltaAnalysis.Run(model, load, maxIterations: PDeltaAnalysis.DefaultMaxIterations).Displacement(2).Ux);
        Assert.Equal(standard.Displacement(2).Ux, PDeltaAnalysis.Run(model, load, maxIterations: 500).Displacement(2).Ux);
        Assert.Equal(standard.Displacement(2).Ux, PDeltaAnalysis.Run(model, load, maxIterations: used).Displacement(2).Ux);

        var error = Assert.Throws<InvalidOperationException>(() => { PDeltaAnalysis.Run(model, load, maxIterations: used - 1); });
        Assert.Equal("PDELTA_NAO_CONVERGIU", error.GetDiagnostic().Code);

        // Tolerância mais frouxa: menos iterações, mesmo valor dentro da tolerância.
        var loose = PDeltaAnalysis.Run(model, load, tolerance: 1e-4, maxIterations: used - 1);
        Near(standard.Displacement(2).Ux, loose.Displacement(2).Ux, relative: 1e-4);

        Assert.Throws<ArgumentOutOfRangeException>(() => { PDeltaAnalysis.Run(model, load, maxIterations: 0); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { PDeltaAnalysis.Run(model, load, tolerance: 0); });
    }

    /// <summary>
    /// Barra biarticulada de 10 m sobre base elástica (E·I = 2·10⁴ kN·m², k = 5000 kN/m²) comprimida por 10 000 kN:
    /// P_cr = (π²EI/L²)·(m² + kL⁴/(m²π⁴EI)), mínimo com m = 2 meias-ondas, fator 2,056 (Timoshenko e Gere, Theory
    /// of Elastic Stability, 2ª ed., art. 2.10; OpenSees 2,0565, pela frente da ponte). Na flambagem, uma barra só fica
    /// abaixo (a favor da segurança) e quatro barras, como a tela faz, ficam em 1%. Na 2ª ordem a rigidez geométrica
    /// entra trecho a trecho no superelemento, e uma barra só dá a mesma rotação na ponta que oito (antes, 76% de
    /// diferença).
    /// </summary>
    [Fact]
    public void Barra_comprimida_sobre_base_elastica()
    {
        const double length = 10, ei = 2e4, k = 5000, p = 10000;
        (StructuralModel Model, Node End) Beam(int pieces)
        {
            var model = StructuralModel.Plane();
            var material = new Material("base", 2e7);
            var section = Section.Plane("barra", 1, ei / 2e7);
            var nodes = Enumerable.Range(0, pieces + 1).Select(i => model.AddPlaneNode(i + 1, length * i / pieces, 0)).ToArray();
            for (var i = 0; i < pieces; i++)
                model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material) { Foundation = new ElasticFoundation(Kz: k) });
            model.AddSupport(Support.Pinned(nodes[0]));
            model.AddSupport(new Support(nodes[^1], new[] { false, true, true, true, false, true }));
            return (model, nodes[^1]);
        }

        var exact = Math.PI * Math.PI * ei / (length * length) * (4 + k * Math.Pow(length, 4) / (4 * Math.Pow(Math.PI, 4) * ei)) / p;
        double Factor(int pieces)
        {
            var (model, end) = Beam(pieces);
            return BucklingAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(end, Fx: -p))).Modes[0].Factor;
        }

        Assert.InRange(Factor(1), 0.5 * exact, exact); // uma barra: a favor da segurança
        Near(exact, Factor(4), relative: 0.01);

        double Rotation(int pieces)
        {
            var (model, tip) = Beam(pieces);
            var load = new LoadCase("P").Add(new NodalLoad(tip, Fx: -exact * p / 2));
            foreach (var m in model.Members)
                load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -20));
            return PDeltaAnalysis.Run(model, load).Displacement(tip.Id).Ry;
        }

        Near(Rotation(8), Rotation(1), relative: 0.02);
    }

    /// <summary>
    /// Flambagem com tração forte ao lado (sucção do vento no galpão, achado da conferência com o OpenSees): um tirante
    /// de 10 m em 220 barras, tracionado com 100 vezes a sua carga de Euler, dá centenas de μ negativos de módulo maior
    /// que o do pilar comprimido. Os subespaços enchiam com eles e saía "sem fator positivo"; agora crescem e caem na
    /// solução completa, e o fator é o de Euler do pilar (Timoshenko e Gere, 2ª ed., art. 2.1), em 0,1% com 8 trechos.
    /// </summary>
    [Fact]
    public void Tracao_forte_nao_esconde_o_fator_positivo()
    {
        var (model, _, top) = Column();
        PanelMesher.SubdivideMembers(model, 8);
        const int pieces = 220;
        var ties = Enumerable.Range(0, pieces + 1).Select(i => model.AddPlaneNode(1000 + i, 1 + 10.0 * i / pieces, 0)).ToArray();
        for (var i = 0; i < pieces; i++)
            model.AddMember(Frame(1000 + i, ties[i], ties[i + 1]));
        model.AddSupport(Support.Pinned(ties[0]));
        model.AddSupport(new Support(ties[^1], new[] { false, true, true, true, false, true }));
        var tension = 100 * Math.PI * Math.PI * E * I / 100;
        var load = new LoadCase("P").Add(new NodalLoad(top, Fz: -1)).Add(new NodalLoad(ties[^1], Fx: tension));

        var result = BucklingAnalysis.Run(model, load);
        Assert.NotEmpty(result.Modes);
        Near(Euler, result.Modes[0].Factor, relative: 1e-3);
    }

    /// <summary>
    /// Pilar de Euler biarticulado, P_cr = π²·E·I/L² (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 2,
    /// art. 2.1). Com uma barra, a rigidez geométrica cúbica dá 12·E·I/L² (21,6% acima); dividido em 2, 4 e 8, o
    /// erro cai para menos de 1%, 0,1% e 0,01%.
    /// </summary>
    [Fact]
    public void Pilar_de_Euler_dividido_aproxima_a_carga_critica()
    {
        var previous = double.PositiveInfinity;
        foreach (var (divisions, limit) in new[] { (1, 0.22), (2, 0.01), (4, 1e-3), (8, 1e-4) })
        {
            var (model, _, top) = Column();
            var pieces = PanelMesher.SubdivideMembers(model, divisions);
            Assert.Equal(divisions, model.Members.Count);
            Assert.Equal(divisions == 1 ? 0 : divisions, pieces.Values.Sum(v => v.Count));
            var factor = BucklingAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(top, Fz: -1))).Modes[0].Factor;
            var error = factor / Euler - 1;
            output.WriteLine($"{divisions} barra(s): P_cr = {factor:F3} (Euler {Euler:F3}, erro {error:P4})");
            Assert.InRange(error, 0, limit);
            if (divisions == 1)
            {
                Near(12 * E * I / (L * L), factor, relative: 1e-9);
            }

            Assert.True(error < previous);
            previous = error;
        }
    }

    /// <summary>
    /// Viga-coluna biarticulada com carga lateral uniforme q e compressão P = 0,5·P_cr: flecha no meio
    /// δ = 5·q·L⁴/(384·E·I)·12·(2·sec u − 2 − u²)/(5·u⁴), com u = (π/2)·√(P/P_cr) (Timoshenko e Gere, Theory of
    /// Elastic Stability, 2ª ed., cap. 1, viga-coluna com carga lateral contínua). A carga da barra acompanha a
    /// divisão; com 4 barras o P-Delta fica a menos de 0,1% e com 8 a menos de 0,01%.
    /// </summary>
    [Fact]
    public void Viga_coluna_dividida_aproxima_a_flecha_de_segunda_ordem()
    {
        const double q = 5;
        var p = 0.5 * Euler;
        var u = Math.PI / 2 * Math.Sqrt(0.5);
        var expected = 5 * q * Math.Pow(L, 4) / (384 * E * I) * 12 * (2 / Math.Cos(u) - 2 - u * u) / (5 * Math.Pow(u, 4));
        foreach (var (divisions, limit) in new[] { (2, 0.01), (4, 1e-3), (8, 1e-4) })
        {
            var (model, column, top) = Column();
            var load = model.AddLoadCase(new LoadCase("q+P").Add(new MemberUniformLoad(column, LoadDirection.GlobalX, q)).Add(new NodalLoad(top, Fz: -p)));
            PanelMesher.SubdivideMembers(model, divisions);
            Assert.Equal(divisions, load.UniformLoads.Count);
            var middle = model.Nodes.Single(n => Math.Abs(n.Z - L / 2) < 1e-9);
            var deflection = PDeltaAnalysis.Run(model, load).Displacement(middle.Id).Ux;
            output.WriteLine($"{divisions} barras: flecha {deflection:E6} (teoria {expected:E6}, erro {deflection / expected - 1:P4})");
            Near(expected, deflection, relative: limit);
        }
    }

    /// <summary>A divisão pula treliças, barras de um só sentido e cortes onde já há nó, e recusa menos de uma divisão.</summary>
    [Fact]
    public void Divisao_respeita_o_que_nao_pode_ser_dividido()
    {
        var (model, _, top) = Column();
        var loose = model.AddPlaneNode(3, 0, L / 2);
        var far = model.AddPlaneNode(4, 3, L);
        model.AddMember(Truss(2, top, far));
        model.AddMember(new Member(3, top, model.AddPlaneNode(5, 3, 0), model.GetMember(1).Section, model.GetMember(1).Material) { AxialLimit = AxialLimit.TensionOnly }); // desligada, os nós do meio ficariam soltos
        var pieces = PanelMesher.SubdivideMembers(model, 4);
        Assert.Equal(new[] { 1 }, pieces.Keys);
        Assert.Equal(3, pieces[1].Count);                                   // cortes em 1 m e 3 m; o de 2 m já tinha nó
        Assert.DoesNotContain(model.Members, m => m.Start == loose || m.End == loose);
        Assert.Throws<ArgumentOutOfRangeException>(() => PanelMesher.SubdivideMembers(model, 0));
    }
}
