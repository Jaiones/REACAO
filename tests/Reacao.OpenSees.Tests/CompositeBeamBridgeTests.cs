using System.Globalization;
using System.Text.Json;
using Reacao.Codes.Nbr;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Viga mista biapoiada (NBR 8800:2024, Anexo L) contra um modelo de fibras no OpenSees: perfil e laje são duas barras,
/// cada uma com a sua linha neutra, ligadas por conectores que escorregam com força limitada a Q_Rd. O aço, o concreto (sem
/// tração) e os conectores entram com as resistências de cálculo, então a carga última do modelo tem de dar M_Rd. Meio
/// vão com simetria, carga uniforme ou duas cargas iguais nos terços do vão.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class CompositeBeamBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const string Script = """
        import json, sys
        import openseespy.opensees as ops

        def curva(L, d, bf, tf, tw, fy, E, b, tc, hf, fc, Ec, Q, K, n, flecha, tercos):
            ops.wipe()
            ops.model('basic', '-ndm', 2, '-ndf', 3)
            ops.uniaxialMaterial('Steel01', 1, fy, E, 1e-4)
            ops.uniaxialMaterial('ElasticMultiLinear', 2, '-strain', -0.1, -fc / Ec, 0.0, 0.1, '-stress', -1.001 * fc, -fc, 0.0, 1e-4 * Ec * 0.1)
            ops.uniaxialMaterial('Steel01', 3, Q / n, K / n, 1e-4)
            ops.uniaxialMaterial('Elastic', 4, 1e8)
            ops.section('Fiber', 1)
            ops.patch('rect', 1, 4, 1, -d / 2, -bf / 2, -d / 2 + tf, bf / 2)
            ops.patch('rect', 1, 40, 1, -d / 2 + tf, -tw / 2, d / 2 - tf, tw / 2)
            ops.patch('rect', 1, 4, 1, d / 2 - tf, -bf / 2, d / 2, bf / 2)
            ops.section('Fiber', 2)
            ops.patch('rect', 2, 40, 1, -tc / 2, -b / 2, tc / 2, b / 2)
            ops.geomTransf('Linear', 1)
            ops.beamIntegration('Legendre', 1, 1, 3)
            ops.beamIntegration('Legendre', 2, 2, 3)
            for i in range(n + 1):
                x = L / 2 * i / n
                ops.node(i, x, 0.0)
                ops.node(1000 + i, x, d / 2 + hf + tc / 2)
                ops.node(2000 + i, x, d / 2)
                ops.node(3000 + i, x, d / 2)
                ops.rigidLink('beam', i, 2000 + i)
                ops.rigidLink('beam', 1000 + i, 3000 + i)
                # No meio do vão não há escorregamento: o conector de lá não conta.
                mats = (3, 4) if i < n else (4,)
                ops.element('zeroLength', 5000 + i, 2000 + i, 3000 + i, '-mat', *mats, '-dir', *((1, 2) if i < n else (2,)))
                if i > 0:
                    ops.element('dispBeamColumn', i, i - 1, i, 1, 1)
                    ops.element('dispBeamColumn', 1000 + i, 1000 + i - 1, 1000 + i, 1, 2)
            ops.fix(0, 0, 1, 0)
            ops.fix(n, 1, 0, 1)
            ops.fix(1000 + n, 1, 0, 1)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            if tercos:
                ops.load(2 * n // 3, 0.0, -1.0, 0.0)
            else:
                ops.eleLoad('-range', 1, n, '-type', '-beamUniform', -1.0)
            ops.constraints('Transformation')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-7, 100)
            passos = 400
            ops.integrator('DisplacementControl', n, 2, -flecha / passos)
            ops.analysis('Static')
            linhas = []
            for _ in range(passos):
                for algoritmo in (('Newton',), ('KrylovNewton',), ('NewtonLineSearch', '-type', 'Bisection')):
                    ops.algorithm(*algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    break
                w = -ops.nodeDisp(n, 2)
                escorregamento = abs(ops.nodeDisp(3000, 1) - ops.nodeDisp(2000, 1))
                eps, k = ops.eleResponse(1000 + n, 'section', '3', 'deformation')[:2]
                linhas.append([w, ops.getTime() * (L / 3 if tercos else L * L / 8), escorregamento, eps - k * tc / 2])
            return linhas

        """;

    // W 460 × 52 em MR250 do Problema 10.5.1 de Pfeil e Pfeil, Estruturas de Aço, 8. ed., vão de 9 m, vigas a 2,8 m; I montado só com as chapas (sem os raios).
    private static readonly ISection W460 = ISection.Welded3Plates(0.450, 0.152, 0.0108, 0.0076);

    [Theory]
    [InlineData("maciça, 31 conectores", 0.10, 0.0, 20e3, 0.0159, 31)]
    [InlineData("maciça, 60 conectores", 0.10, 0.0, 20e3, 0.0190, 60)]
    [InlineData("maciça, 14 conectores", 0.10, 0.0, 20e3, 0.0190, 14)]
    [InlineData("fôrma, 18 conectores", 0.075, 0.075, 25e3, 0.0190, 18)]
    [InlineData("laje fina, 60 conectores", 0.05, 0.0, 20e3, 0.0190, 60)]
    [InlineData("maciça, 14, cargas nos terços", 0.10, 0.0, 20e3, 0.0190, 14, true)]
    [InlineData("fôrma, 18, cargas nos terços", 0.075, 0.075, 25e3, 0.0190, 18, true)]
    public async Task Momento_resistente_e_flecha(string name, double thickness, double form, double fck, double diameter, int studs, bool thirds = false)
    {
        var grade = new SteelGrade(250e3);
        var ec = Math.Min(0.8 + 0.2 * fck / 80e3, 1) * 5600e3 * Math.Sqrt(fck / 1000);
        var slab = new CompositeSlab(thickness, fck, ec, form, form > 0 ? SlabKind.DeckPerpendicular : SlabKind.Solid);
        var beam = new CompositeBeam(W460, grade, slab, 9, 1.4, 1.4, new StudConnector(diameter, 415e3), studs, true);
        var r = Nbr8800CompositeBeam.Resistance(beam);
        // Com cargas nos terços o momento já é máximo no terço: só contam os conectores do apoio até ali (L.6.3.1.1.1).
        var expected = thirds ? Nbr8800CompositeBeam.Resistance(beam with { StudsPerHalfSpan = studs * 2 / 3 }).Resistance : r.Resistance;
        const double slipStiffness = 100e3; // 100 kN/mm por conector de 19 mm em laje maciça (EN 1994-1-1, A.3)
        string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        var args = new[] { beam.Span, W460.D, W460.Bf, W460.Tf, W460.Tw, grade.Fy / 1.1, grade.E, r.EffectiveWidth, thickness, form, 0.85 * slab.EtaC * fck / 1.4, ec, r.ConnectorForce, slipStiffness * studs };
        var script = Script.ReplaceLineEndings("\n") + $"with open(sys.argv[1], 'w') as arquivo: json.dump(curva({string.Join(", ", args.Select(N))}, 30, {N(beam.Span / 30)}, {(thirds ? "True" : "False")}), arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        var curve = JsonDocument.Parse(run.ResultJson!).RootElement.EnumerateArray().Select(p => p.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        var last = curve[^1];
        double Deflection(double inertia) => 5 * curve[0][1] * beam.Span * beam.Span / (48 * grade.E * inertia);
        var near = curve.First(p => p[1] >= 0.95 * expected || p == last);
        Output.WriteLine($"{name}: caso {r.Case}, η {r.Interaction:F2} (mín. {r.MinimumInteraction:F2}), M_Rd {expected:F1} (todos os conectores {r.Resistance:F1}) × {last[1]:F1} kN·m com flecha {1000 * last[0]:F0} mm; flecha elástica {1000 * Deflection(r.EffectiveInertia):F2} × {1000 * curve[0][0]:F2} mm; a 95%: w {1000 * near[0]:F0} mm, escorregamento {1000 * near[2]:F1} mm, ε_c {1000 * near[3]:F2}‰");
        Assert.Equal(1, last[1] / expected, 0.03);
        Assert.True(!thirds || last[1] < 0.96 * r.Resistance, "Contar todos os conectores do meio vão seria contra a segurança.");
        // Com a carga quase toda, o conector e o concreto ainda têm folga de deformação (6 mm e 3,5‰).
        Assert.InRange(near[2], 0, 0.006);
        Assert.InRange(near[3], -0.0035, 0);
        // O I_ef da norma não conta o escorregamento do conector em serviço: a flecha dele fica abaixo da do modelo.
        Assert.InRange(Deflection(r.EffectiveInertia) / curve[0][0], 0.85, 1.0);
    }
}
