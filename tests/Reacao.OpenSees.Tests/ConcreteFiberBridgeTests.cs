using System.Globalization;
using System.Text.Json;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Vigas e pilares de concreto da NBR 6118 contra o OpenSees com seção de fibras. Até o C50 o Concrete01 com fpcu = fpc é o
/// próprio diagrama parábola-retângulo (8.2.10.1, n = 2) e o ElasticPP é o do aço (8.3.6): as leis são as mesmas, e o que se
/// confere é a integração da seção e da barra.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ConcreteFiberBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const double Phi20 = 3.14159e-4;

    private const string Functions = """
        import json, sys
        import openseespy.opensees as ops

        def secao(pico, ec2, ecu, fyd, faixas, barras):
            ops.uniaxialMaterial('Concrete01', 1, -pico, -ec2, -pico, -ecu)
            ops.uniaxialMaterial('ElasticPP', 2, 210e6, fyd / 210e6)
            ops.section('Fiber', 1)
            for y, b, h, n in faixas:
                for i in range(n):
                    ops.fiber(y - h / 2 + (i + 0.5) * h / n, 0.0, b * h / n, 1)
            for y, a in barras:
                ops.fiber(y, 0.0, a, 2)

        def preparar(tolerancia):
            ops.constraints('Plain'); ops.numberer('RCM'); ops.system('BandGeneral')
            ops.test('NormDispIncr', tolerancia, 100); ops.algorithm('Newton')

        # Curvatura e normal crescem juntas: aplicar a normal antes descarregaria a face menos comprimida pela reta de descarga
        # do Concrete01, que o diagrama da norma nao tem.
        def momento_curvatura(dados, n, curvaturas, passos=20):
            momentos = []
            for k in curvaturas:
                ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
                secao(*dados)
                ops.node(1, 0.0, 0.0); ops.node(2, 0.0, 0.0); ops.fix(1, 1, 1, 1); ops.fix(2, 0, 1, 0)
                ops.element('zeroLengthSection', 1, 1, 2, 1)
                ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1); ops.load(2, -n, 0.0, 0.0); ops.sp(2, 3, k)
                preparar(1e-12); ops.constraints('Transformation')
                ops.integrator('LoadControl', 1.0 / passos); ops.analysis('Static')
                if ops.analyze(passos) != 0: raise RuntimeError('curvatura %g' % k)
                ops.reactions(); momentos.append(-ops.nodeReaction(1, 3))
            return momentos

        def coluna(dados, le, n, mt, mb, partes):
            ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
            secao(*dados)
            for i in range(partes + 1): ops.node(i + 1, 0.0, le * i / partes)
            ops.fix(1, 1, 1, 0); ops.fix(partes + 1, 1, 0, 0)
            ops.geomTransf('PDelta', 1); ops.beamIntegration('Lobatto', 1, 1, 5)
            for i in range(partes): ops.element('forceBeamColumn', i + 1, i + 1, i + 2, 1, 1, '-iter', 50, 1e-12)
            ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1)
            ops.load(partes + 1, 0.0, -n, mt); ops.load(1, 0.0, 0.0, -mb)
            preparar(1e-10)

        # Momento total no meio dos nos sob a carga dada; nulo se nao ha equilibrio.
        def momento_total(dados, le, n, mt, mb, partes=16, passos=50):
            coluna(dados, le, n, mt, mb, partes)
            ops.integrator('LoadControl', 1.0 / passos); ops.analysis('Static')
            if ops.analyze(passos) != 0: return None
            return max(abs(mb + (mt - mb) * i / partes) + n * abs(ops.nodeDisp(i + 1, 1)) for i in range(partes + 1))

        """;

    private async Task<JsonElement> RunAsync(string calls)
    {
        var installation = OpenSeesAvailability.Require();
        var script = Functions.ReplaceLineEndings("\n") + $"with open(sys.argv[1], 'w') as arquivo: json.dump([{calls}], arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(installation, script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        return JsonDocument.Parse(run.ResultJson!).RootElement;
    }

    private static string F(double x) => x.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Seção para o script: pico da parábola, εc2, εcu, fyd, faixas (centro, largura, altura, fibras) e barras (y, área).</summary>
    private static string Data(ConcreteDesignParameters c, double peak, IEnumerable<(double Y, double B, double H, int N)> strips, IEnumerable<(double Y, double A)> bars) =>
        $"({F(peak)}, {F(c.EpsC2)}, {F(c.EpsCu)}, {F(Nbr6118.Fyd(500_000, DesignSituation.Normal))}, "
        + $"[{string.Join(", ", strips.Select(s => $"({F(s.Y)}, {F(s.B)}, {F(s.H)}, {s.N})"))}], [{string.Join(", ", bars.Select(b => $"({F(b.Y)}, {F(b.A)})"))}])";

    private static readonly ReinforcingBar[] Bars = [new(-0.16, -0.06, Phi20), new(0.16, -0.06, Phi20), new(-0.16, 0.06, Phi20), new(0.16, 0.06, Phi20)];

    private static RectangularColumnSection Section(ConcreteDesignParameters c) => new(0.40, 0.20, Bars, c);

    private static string ColumnData(ConcreteDesignParameters c, double peak) => Data(c, peak, [(0, 0.40, 0.20, 40)], Bars.Select(b => (b.Y, b.Area)));

    /// <summary>Relação momento-curvatura de 15.3.1 e momento resistente de 17.2.2 de um pilar 40 × 20 com 4 φ 20.</summary>
    [Theory]
    [InlineData(25)]
    [InlineData(50)]
    public async Task Momento_curvatura_do_pilar(double fck)
    {
        var c = new ConcreteDesignParameters(fck);
        var s = Section(c);
        var ks = Enumerable.Range(1, 12).Select(i => i * 0.0025).ToArray();
        foreach (var n in new[] { 0.0, 300, 700 })
        {
            var curve = (await RunAsync($"momento_curvatura({ColumnData(c, 1.10 * c.Fcd)}, {F(n)}, [{string.Join(", ", ks.Select(F))}])"))[0];
            for (var i = 0; i < ks.Length; i++)
            {
                var own = s.MomentAtCurvature(n, ks[i])!.Value;
                Output.WriteLine($"N = {n} kN, 1/r = {ks[i]}: {own:F3} × {curve[i].GetDouble():F3} kN·m");
                Assert.Equal(1, curve[i].GetDouble() / own, 2e-3);
            }

            if (n > 0)
            {
                // MRd: 0,85·fcd e a borda em εcu (domínios 3 e 4); a maior curvatura que ainda equilibra a normal.
                var (lo, hi) = (0.0, 1.0);
                for (var i = 0; i < 60; i++)
                {
                    var mid = (lo + hi) / 2;
                    if (s.MomentAtCurvature(n, mid, 0.85) is null) hi = mid; else lo = mid;
                }

                var last = (await RunAsync($"momento_curvatura({ColumnData(c, 0.85 * c.Fcd * c.EtaC)}, {F(n)}, [{F(lo)}])"))[0][0].GetDouble();
                var resistance = s.Resistance(n, Math.PI / 2)!.Value.Mx;
                Output.WriteLine($"N = {n} kN: MRd = {resistance:F3} × {last:F3} kN·m");
                Assert.Equal(1, last / resistance, 5e-3);
            }
        }
    }

    /// <summary>
    /// Pilar esbelto biapoiado com momento igual nas pontas: o método geral (15.8.3.2) contra 16 elementos em forças com P-Delta,
    /// com Nd/γf3 e M/γf3. O pilar-padrão acoplado ao diagrama e, até λ = 90, os métodos aproximados não podem ficar abaixo.
    /// </summary>
    [Theory]
    [InlineData(25, 90, 700)]
    [InlineData(25, 100, 400)]
    [InlineData(25, 140, 200)]
    [InlineData(50, 120, 700)]
    [InlineData(50, 140, 400)]
    public async Task Pilar_esbelto_em_segunda_ordem(double fck, double lambda, double nd)
    {
        var c = new ConcreteDesignParameters(fck);
        var s = Section(c);
        var le = lambda * s.Gyration;
        var ecc = lambda > 90 ? 0.01 : 0.0;
        string Call(double n) => $"momento_total({ColumnData(c, 1.10 * c.Fcd)}, {F(le)}, {F(n / 1.1)}, {F(n * (0.021 + ecc) / 1.1)}, {F(n * (0.021 + ecc) / 1.1)})";
        ColumnMoment? General(double n)
        {
            try
            {
                return ColumnSecondOrder.GeneralMethod(s, le, n, 0, 0, ecc);
            }
            catch (InvalidOperationException)
            {
                return null; // instabilidade
            }
        }

        // Carga de instabilidade do método geral: o OpenSees precisa achar equilíbrio logo abaixo e perder logo acima.
        var (lo, hi) = (nd, s.MaxCompression);
        for (var i = 0; i < 12; i++)
        {
            var mid = (lo + hi) / 2;
            if (General(mid) is null) hi = mid; else lo = mid;
        }

        // O mesmo pilar pelo pórtico de fibras do Motor, deitado: eixo da barra em X, flexão no plano XZ.
        var model = new StructuralModel();
        var (n1, n2) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, le, 0, 0));
        var member = model.AddMember(new Member(1, n1, n2, new Section("40 x 20", 0.08, 1e-3, 2.67e-4, 1e-3), new Material("concreto", 25e6, 0, 10e6)));
        model.AddSupport(new Support(n1, new[] { true, true, true, true, false, true }));
        model.AddSupport(new Support(n2, new[] { false, true, true, false, false, true }));
        var (axial, moment) = (nd / 1.1, nd * (0.021 + ecc) / 1.1);
        var load = model.AddLoadCase(new LoadCase("Nd/γf3").Add(new NodalLoad(n2, Fx: -axial, My: moment)).Add(new NodalLoad(n1, My: -moment)));
        var steel = UniaxialMaterial.ElasticPlastic(210e6, Nbr6118.Fyd(500_000, DesignSituation.Normal));
        var fibers = FiberSection.Rectangle(0.40, 0.20, UniaxialMaterial.Concrete(1.10 * c.Fcd)).With(Bars.Select(b => new Fiber(b.Y, b.Area, steel)).ToArray());
        var step = FiberFrameAnalysis.Run(model, load, new Dictionary<Member, FiberSection> { [member] = fibers }, new FiberFrameOptions { Divisions = 16, Steps = 20, SecondOrder = true })[^1];
        var frame = 1.1 * step.Sections[1].Max(x => Math.Abs(x.M));

        var r = await RunAsync($"{Call(nd)}, {Call(0.98 * lo)}, {Call(1.02 * lo)}");
        var general = General(nd)!.MdTotal;
        var other = 1.1 * r[0].GetDouble();
        var coupled = ColumnSecondOrder.DesignWithDiagram(s, le, nd, 0, 0, ecc).MdTotal;
        Output.WriteLine($"método geral {general:F3}, OpenSees {other:F3}, pórtico de fibras {frame:F3}, pilar-padrão com diagrama {coupled:F3} kN·m; Nd de instabilidade {lo:F1} kN: {r[1]} e {r[2]}");
        Assert.Equal(1, other / general, 0.01);
        Assert.Equal(1, frame / other, 0.01);
        Assert.True(coupled > other);
        if (lambda <= 90)
        {
            Assert.All(new[] { SecondOrderMethod.Curvature, SecondOrderMethod.Kappa }, x => Assert.True(ColumnSecondOrder.Design(0.40, 0.20, le, nd, 0, 0, c, x).MdTotal > other));
        }

        Assert.NotEqual(JsonValueKind.Null, r[1].ValueKind);
        Assert.Equal(JsonValueKind.Null, r[2].ValueKind);
    }

    /// <summary>Vigas retangular e T armadas pelo retângulo de tensões (17.2.2): a seção de fibras resiste ao Md.</summary>
    [Theory]
    [InlineData(25, 0, 60)]
    [InlineData(25, 0, 120)]
    [InlineData(25, 0, 220)]
    [InlineData(50, 0, 220)]
    [InlineData(25, 0.60, 120)]
    [InlineData(25, 0.60, 330)]
    public async Task Viga_armada_resiste_ao_momento_de_calculo(double fck, double flange, double md)
    {
        const double bw = 0.20, h = 0.50, d = 0.45, d2 = 0.04, hf = 0.08;
        var c = new ConcreteDesignParameters(fck);
        var b = flange == 0 ? RectangularBeamFlexure.Design(bw, h, d, d2, md, c) : TeeBeamFlexure.Design(flange, hf, bw, h, d, d2, md, c);
        var strips = flange == 0 ? new[] { (0.0, bw, h, 100) } : [(h / 2 - hf / 2, flange, hf, 16), (-hf / 2, bw, h - hf, 84)];
        var bars = new List<(double, double)> { (h / 2 - d, b.AsRequired) };
        if (b.AsCompression > 0)
        {
            bars.Add((h / 2 - d2, b.AsCompression));
        }

        var curvature = Math.Min(c.EpsCu / b.X, 0.010 / (d - b.X));
        var m = (await RunAsync($"momento_curvatura({Data(c, 0.85 * c.EtaC * c.Fcd, strips, bars)}, 0.0, [{F(curvature)}])"))[0][0].GetDouble();
        Output.WriteLine($"Md = {md}: As = {b.AsRequired * 1e4:F2} cm², A's = {b.AsCompression * 1e4:F2} cm², x = {b.X:F3} m; fibras {m:F2} kN·m");
        Assert.InRange(m / md, 0.985, 1.03); // o retângulo de tensões passa até 1,2% da parábola quando o aço chega a 10 ‰ antes do concreto
    }
}
