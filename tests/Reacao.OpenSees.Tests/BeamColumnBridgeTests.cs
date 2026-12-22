using System.Globalization;
using System.Text.Json;
using Reacao.Codes.Nbr;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Pilar de perfil I em flexão composta oblíqua com flambagem lateral (NBR 8800:2024, 5.3, 5.4 e 5.5.1.2) contra o perfil inteiro em
/// cascas J2 com grandes deslocamentos e desvio lateral L/1000, sem tensões residuais. Pontas em garfo, momentos uniformes (C_b = 1).
/// Os momentos da norma levam o efeito de 2ª ordem exato da barra, sec(π/2·√(N/N_e)).
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class BeamColumnBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const string Script = """
        import json, math, sys
        import openseespy.opensees as ops

        def pilar(d, bf, tf, tw, L, fy, N, Mx, My, e0):
            # Barra em x, mesas em z = ±h/2, alma em y = 0; Mx comprime a mesa de cima e My o lado +y das mesas.
            E, nL, nb, nw, h = 200e6, 24, 4, 4, d - tf
            ops.wipe()
            ops.model('basic', '-ndm', 3, '-ndf', 6)
            ops.nDMaterial('J2Plasticity', 1, E / 1.2, E / 2.6, fy, fy, 0.0, E / 999)
            ops.nDMaterial('PlateFiber', 2, 1)
            for s, t in ((1, tf), (2, tw)):
                ops.section('LayeredShell', s, 5, *([2, t / 5] * 5))
                ops.section('ElasticMembranePlateSection', s + 2, E, 0.3, t, 0.0)
            pontos = [((j / nb - 0.5) * bf, h / 2) for j in range(nb + 1)] + [((j / nb - 0.5) * bf, -h / 2) for j in range(nb + 1)] \
                + [(0.0, (j / nw - 0.5) * h) for j in range(1, nw)]
            mesas = 2 * (nb + 1)
            alma = [nb + 1 + nb // 2] + list(range(mesas, mesas + nw - 1)) + [nb // 2]
            no = lambda i, k: 50 * i + k + 1
            for i in range(nL + 1):
                for k, (y, z) in enumerate(pontos):
                    ops.node(no(i, k), L * i / nL, y + e0 * math.sin(math.pi * i / nL), z)
            e = 0
            for i in range(nL):
                ponta = 2 if i in (0, nL - 1) else 0  # faixa da ponta elástica: é onde entram as forças
                for fila, s in ((range(nb + 1), 1), (range(nb + 1, mesas), 1), (alma, 2)):
                    for a, b in zip(fila, list(fila)[1:]):
                        e += 1
                        ops.element('ShellNLDKGQ', e, no(i, a), no(i + 1, a), no(i + 1, b), no(i, b), s + ponta)
            # Forças de N, Mx e My nas pontas, na distribuição elástica (empenamento livre), por áreas de influência.
            area = [bf / nb * tf * (0.5 if k % (nb + 1) in (0, nb) else 1) if k < mesas else h / nw * tw for k in range(len(pontos))]
            for k in (alma[0], alma[-1]):
                area[k] += h / nw * tw / 2
            A = sum(area)
            Sx = sum(a * z * z for a, (y, z) in zip(area, pontos))
            Sy = sum(a * y * y for a, (y, z) in zip(area, pontos))
            for i in (0, nL):
                for k in range(len(pontos)):
                    ops.fix(no(i, k), 1 if i == 0 and k == alma[nw // 2] else 0, 1 if k in alma else 0, 1 if k < mesas else 0, 0, 0, 0)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            for k, (y, z) in enumerate(pontos):
                f = area[k] * (N / A + Mx * z / Sx + My * y / Sy)
                ops.load(no(0, k), f, 0, 0, 0, 0, 0)
                ops.load(no(nL, k), -f, 0, 0, 0, 0, 0)
            ops.constraints('Plain')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-5, 15)
            ops.analysis('Static')
            ops.algorithm('Newton')
            ops.integrator('LoadControl', 0.1)
            ops.analyze(1)
            carga = [ops.getTime()]
            ds = math.sqrt(sum(ops.nodeDisp(n, g) ** 2 for n in ops.getNodeTags() for g in range(1, 7)))
            cortes = 0
            while cortes <= 10 and len(carga) < 200:
                ops.integrator('ArcLength', ds, 1e-9)
                for algoritmo in ('Newton', 'KrylovNewton'):
                    ops.algorithm(algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    cortes += 1
                    ds /= 2
                    continue
                carga.append(ops.getTime())
                # Pico passado, ou patamar: menos de 0,2% de ganho em oito passos.
                if carga[-1] < 0.97 * max(carga) or (len(carga) > 12 and carga[-1] - carga[-9] < 0.002 * carga[-1]):
                    break
            return max(carga)

        """;

    private static readonly ISection H250 = ISection.Welded3Plates(0.253, 0.254, 0.0142, 0.0086);
    private static readonly ISection I460 = ISection.Welded3Plates(0.450, 0.152, 0.0108, 0.0076);

    /// <summary>Proporções de N/N_Rd, M_x/M_x,Rd e M_y/M_y,Rd; a carga cresce até a interação da norma dar 1.</summary>
    [Theory]
    [InlineData("I460", 3, 1, 0, 0)]
    [InlineData("I460", 5, 1, 0, 0)]
    [InlineData("I460", 3, 0, 1, 0)]
    [InlineData("I460", 5, 0, 1, 0)]
    [InlineData("I460", 3, 0.3, 1, 0)]
    [InlineData("I460", 5, 0.3, 1, 0)]
    [InlineData("I460", 3, 0.3, 0, 1)]
    [InlineData("I460", 3, 0.3, 0.5, 0.5)]
    [InlineData("I460", 5, 0.3, 0.5, 0.5)]
    [InlineData("I460", 3, 0.7, 0.3, 0.3)]
    [InlineData("H250", 8, 0.3, 0, 1)]
    [InlineData("H250", 8, 0.3, 0.5, 0.5)]
    public async Task Resistencia_de_calculo_abaixo_do_colapso(string name, double length, double n, double mx, double my)
    {
        var s = name == "H250" ? H250 : I460;
        var steel = new SteelGrade(250e3, 400e3);
        var nRd = Nbr8800Compression.Resistance(new CompressionSection(s.Area, s.Ix, s.Iy, s.J, s.Cw), new UnbracedLengths(length, length, length), steel).Resistance;
        var mxRd = Nbr8800Flexure.Resistance(s, steel, length).Resistance;
        var myRd = Nbr8800FlexureShapes.MinorAxis(s, steel).Resistance;
        double Euler(double inertia) => Nbr8800Compression.Euler(steel.E, inertia, length);
        double Use(double k)
        {
            var axial = k * n * nRd;
            double Second(double inertia) => axial < Euler(inertia) ? 1 / Math.Cos(Math.PI / 2 * Math.Sqrt(axial / Euler(inertia))) : 1e6;
            return Nbr8800Combined.Interaction(-axial, nRd, k * mx * mxRd * Second(s.Ix), mxRd, k * my * myRd * Second(s.Iy), myRd).Value;
        }

        double low = 0, high = 2;
        for (var i = 0; i < 50; i++)
        {
            var middle = (low + high) / 2;
            (low, high) = Use(middle) > 1 ? (low, middle) : (middle, high);
        }

        string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        var args = new[] { s.D, s.Bf, s.Tf, s.Tw, length, steel.Fy, low * n * nRd, low * mx * mxRd, low * my * myRd, length / 1000 };
        var script = Script.ReplaceLineEndings("\n") + $"with open(sys.argv[1], 'w') as arquivo: json.dump([pilar({string.Join(", ", args.Select(N))})], arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(x => x.Message)));
        var last = JsonDocument.Parse(run.ResultJson!).RootElement[0].GetDouble();
        Output.WriteLine($"{name}, L = {length} m, proporções {n}/{mx}/{my}: N {low * n * nRd:F0} kN, M_x {low * mx * mxRd:F0} e M_y {low * my * myRd:F0} kN·m; colapso a {last:F3} vezes a carga de cálculo");
        // Só com M_x uniforme a FLT da norma usa quase todo o γ_a1 (0,98); fora dela sobra de 2% a 30%.
        Assert.InRange(last, 0.97, 1.40);
    }
}
