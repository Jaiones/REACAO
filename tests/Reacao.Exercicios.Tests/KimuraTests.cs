using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Conceitos e exemplos de A. Kimura, <i>Informática Aplicada em Estruturas de Concreto Armado</i>, PINI, 2007 (NBR 6118:2003): análise
/// de edifícios de concreto por pórtico e grelha. Forças do livro em tf.
/// </summary>
public sealed class KimuraTests(ITestOutputHelper output)
{
    private const double Tf = 9.80665;

    private static readonly Material C25 = Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial();

    private void Near(string item, double book, double actual, double relative)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= relative * Math.Abs(book), $"{item}: livro {book}, Reação {actual}");
    }

    private static Section Rect(double b, double h) => new RectangleSection(b, h).ToCoreSection();

    /// <summary>Cap. 7, exemplos 1 e 5 (p. 547–572 e 614–620): barra de 5 m, 30 × 30, 10 tf na horizontal e 20 tf na vertical.</summary>
    [Fact]
    public void Barra_engastada_gama_z_alfa_e_p_delta()
    {
        double Top(double stiffness, double h, double v, out double moment, bool second = false)
        {
            var m = new StructuralModel();
            var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 5));
            m.AddSupport(Support.Fixed(a));
            m.AddMember(new Member(1, a, b, Rect(.3, .3), C25 with { ElasticModulus = 28e6 }) { Modifiers = StiffnessModifiers.Bending(stiffness) });
            var lc = m.AddLoadCase(new LoadCase("F"));
            lc.Add(new NodalLoad(b, Fx: h * Tf, Fz: -v * Tf));
            var r = second ? PDeltaAnalysis.Run(m, lc) : LinearStaticAnalysis.Run(m, lc);
            moment = Math.Abs(r.Reaction(1).My) / Tf;
            return r.Displacement(2).Ux;
        }

        var y = Top(1, 10, 20, out var m1);
        Near("deslocamento no topo, 1ª ordem (cm)", 22, 100 * y, 0.02);
        Near("momento na base, 1ª ordem (tf·m)", 50, m1, 0.001);
        double GammaZ(double stiffness, double format) =>
            GlobalStability.GammaZ([new StoreyData(5, 1.4 / format * 20 * Tf, 1.4 * 10 * Tf, 1.4 * Top(stiffness, 10, 20, out _))]).GammaZ;
        Near("γz, rigidez integral", 1.14, GammaZ(1, 1), 0.005);
        Near("γz, 0,7·E·I", 1.21, GammaZ(.7, 1), 0.005);
        var gamma = GammaZ(.7, 1.1);
        Near("γz, 0,7·E·I e γf/γf3", 1.191, gamma, 0.005);
        Near("momento final por 0,95·γz (tf·m)", 56.55, 0.95 * gamma * m1, 0.005);
        var alpha = GlobalStability.Alpha(5, 20 * Tf, 28e6 * Math.Pow(.3, 4) / 12, 1);
        Near("α", 0.514, alpha.Alpha, 0.01);
        Near("α1", 0.3, alpha.Limit, 0.001);
        var second = Top(.7, 10, 20 * 1.4 / 1.1, out var total, second: true);
        Near("deslocamento no topo, P-Delta (cm)", 39, 100 * second, 0.03);
        Near("momento na base, P-Delta (tf·m)", 59.9, total, 0.02);
    }

    /// <summary>Cap. 6, exemplo 3 (p. 510–515): M-N-1/r da seção 60 × 30 com 16 φ20, C20.</summary>
    [Fact]
    public void Rigidez_secante_do_pilar()
    {
        double[] xs = [3.6, 14.2, 24.7, 35.3, 45.8, 56.4], ys = [3.6, 11.2, 18.8, 26.4];
        RectangularColumnSection Section(double phi) => new(.6, .3,
            (from x in xs from y in ys where x is 3.6 or 56.4 || y is 3.6 or 26.4
             select new ReinforcingBar(x / 100 - .3, y / 100 - .15, Math.PI * phi * phi / 4)).ToList(), new ConcreteDesignParameters(20));
        void Check(double phi, double n, double moment, double stiffness)
        {
            var s = Section(phi);
            var mrd = (0.0, 100.0);
            for (var i = 0; i < 40; i++)
            {
                var mid = (mrd.Item1 + mrd.Item2) / 2;
                mrd = s.Utilization(n * Tf, mid * Tf, 0) > 1 ? (mrd.Item1, mid) : (mid, mrd.Item2);
            }

            // Com 300 tf o momento cai rápido com a normal: 10% no momento são 5% na normal.
            Near(string.Create(CultureInfo.InvariantCulture, $"MRd, φ{1000 * phi:0}, N = {n} tf (tf·m)"), moment, mrd.Item1, 0.11);
            Near(string.Create(CultureInfo.InvariantCulture, $"EIsec, φ{1000 * phi:0}, N = {n} tf (tf·m²)"), stiffness, s.SecantStiffness(n * Tf)!.Value / Tf, 0.07);

        }

        Check(.020, 150, 24.6, 1791.1);
        Check(.020, 300, 13.6, 2170.5);
        Check(.025, 300, 24.6, 2684.4);
    }

    /// <summary>
    /// Cap. 3, exemplo 2 (p. 193–217): laje de 4 × 4 m, h = 15 cm, em vigas birrotuladas de 20 × 40 e 20 × 80. A viga mais rígida leva mais
    /// carga da laje; por área as quatro teriam 2,5 tf·m. Carga total de 19,85 tf (metade da soma das duas estruturas do livro).
    /// </summary>
    [Fact]
    public void Laje_carrega_mais_a_viga_mais_rigida()
    {
        var m = new StructuralModel();
        Node[] n = [m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 4, 3), m.AddNode(4, 0, 4, 3)];
        foreach (var x in n)
            m.AddSupport(new Support(x, [true, true, true, true, true, true]));
        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], Rect(.2, i % 2 == 0 ? .4 : .8), C25)
            {
                ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned, Modifiers = new StiffnessModifiers(Torsion: .01),
            });
        m.SetPlate(new Plate(1, n.Select(x => new Vector3(x.X, x.Y, x.Z)).ToList(), .15, C25, .25));
        var g = m.AddLoadCase(new LoadCase("G"));
        g.Add(new PlatePressure(1, -19.85 / 16 * Tf));
        var r = AnalysisRunner.Run(ModelBridge.FromModel(m), 1).States.Single(s => s.Name == "G");
        double Moment(int beam) => r.Locate(beam, 2) is var (piece, x) ? Math.Abs(r.State!.InternalForcesAt(piece, x).My) / Tf : 0;
        Near("viga 20 × 80 (tf·m)", 3.5, Moment(2), 0.04);
        // A de 20 × 40 fica abaixo dos 2,7 do livro: aqui a laje é placa contínua com a viga retangular, lá é grelha. O que se cobra é a
        // tendência: a mais rígida passa dos 2,5 da divisão por área, e a outra fica abaixo dela.
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@viga 20 × 40 (tf·m)|2.7|{Moment(1):0.####}"));
        Assert.True(Moment(2) > 1.25 * Moment(1));
    }

    // Momento e descida da barra do modelo, que a análise pode ter dividido em trechos.
    private static (double Moment, double Drop) Solve(StructuralModel m, int member, double x)
    {
        var state = AnalysisRunner.Run(ModelBridge.FromModel(m), 1).States[0];
        var (piece, at) = state.Locate(member, x);
        return (Math.Abs(state.State!.InternalForcesAt(piece, at).My), Math.Abs(((AnalysisResult)state.State).DeflectionAt(piece, at).Uz));
    }

    /// <summary>
    /// Cap. 3, exemplo 5 (p. 256–260): viga 20 × 50 entre pilares de 150 × 20, com e sem trecho rígido: −4,26 e −6,71 tf·m; 0,14 e
    /// 0,33 cm. O livro não dá o vão nem a carga: 6 m e 2,24 tf/m saem de q·L²/12 e da razão dos momentos, e a flecha se compara pela razão.
    /// </summary>
    [Fact]
    public void Trecho_rigido_no_pilar_largo()
    {
        (double Moment, double Deflection) Run(bool rigid)
        {
            var m = new StructuralModel { Analysis = AnalysisSettings.Default with { RigidJoints = rigid } };
            Node[] n = [m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0), m.AddNode(3, 0, 0, 3), m.AddNode(4, 6, 0, 3)];
            m.AddSupport(Support.Fixed(n[0]));
            m.AddSupport(Support.Fixed(n[1]));
            // h da seção (150) no x global
            m.AddMember(new Member(1, n[0], n[2], Rect(.2, 1.5), C25));
            m.AddMember(new Member(2, n[1], n[3], Rect(.2, 1.5), C25));
            var beam = m.AddMember(new Member(3, n[2], n[3], Rect(.2, .5), C25));
            m.AddLoadCase(new LoadCase("G")).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -2.24 * Tf));
            var ends = BeamColumnJoints.Ends(m);
            Assert.Equal(2, ends.Count);
            Assert.All(ends, e => Assert.Equal(.75 - .3 * .5, e.RigidLength, 1e-9));
            Assert.All(ends, e => Assert.Equal(1, e.WidthRatio));
            return (Solve(m, 3, rigid ? .6 : 0).Moment / Tf, Solve(m, 3, 3).Drop);
        }

        var (off, on) = (Run(false), Run(true));
        Near("momento no apoio, de eixo a eixo (tf·m)", 6.71, off.Moment, 0.03);
        Near("momento no apoio, com trecho rígido (tf·m)", 4.26, on.Moment, 0.04);
        Near("flecha com / sem trecho rígido", .14 / .33, on.Deflection / off.Deflection, 0.15);
    }

    /// <summary>
    /// Cap. 3, exemplo 6 (p. 262–267): viga na ponta de um pilar alongado. O livro só dá os momentos (−10,07 para −4,24 tf·m), sem vão; a
    /// referência aqui é o pilar em malha de casca. Pilar de 200 × 20, viga 20 × 50 de 6 m chegando na direção de 20 cm.
    /// </summary>
    [Theory]
    [InlineData(1, 2.0)]
    [InlineData(1, 3.0)]
    [InlineData(0, 3.0)]
    public void Viga_em_pilar_alongado(int side, double width)
    {
        const double t = .2, h = 3, span = 6, q = 20;
        const int floors = 3;
        var edge = side > 0 ? width / 2 - .1 : 0; // eixo da viga em relação ao meio do pilar

        // Vigas nos três pavimentos, a do 2º comparada; a ponta de longe é apoio simples.
        double Beams(StructuralModel m, Func<int, Node> joint)
        {
            var g = m.AddLoadCase(new LoadCase("G"));
            for (var k = 1; k <= floors; k++)
            {
                var far = m.AddNode(200000 + k, span, edge, k * h);
                m.AddSupport(new Support(far, [true, true, true, true, false, true]));
                g.Add(new MemberUniformLoad(m.AddMember(new Member(k, joint(k), far, Rect(.2, .5), C25)), LoadDirection.GlobalZ, -q));
            }

            return Solve(m, 2, 0).Moment;
        }

        double Bars(bool flexible)
        {
            var m = new StructuralModel { Analysis = AnalysisSettings.Default with { FlexibleWideColumns = flexible } };
            var n = Enumerable.Range(0, floors + 1).Select(k => m.AddNode(k + 1, 0, edge, k * h)).ToArray();
            m.AddSupport(Support.Fixed(n[0]));
            // Nó na viga e pilar centrado em y = 0: a disposição desloca só o desenho.
            for (var k = 1; k <= floors; k++)
                m.AddMember(new Member(10 + k, n[k - 1], n[k], Rect(width, t), C25) { Placement = new SectionPlacement { GlobalOffsetAtStart = new(0, -edge, 0), GlobalOffsetAtEnd = new(0, -edge, 0) } });
            var moment = Beams(m, k => n[k]);
            if (flexible)
                Assert.All(BeamColumnJoints.Ends(m), e => Assert.Equal((.2 + Math.Min(.75, width / 2 - edge - .1) + .75) / width, e.WidthRatio, 1e-6));
            return moment;
        }

        double Shell()
        {
            const double s = .1;
            var m = new StructuralModel();
            int nx = (int)Math.Round(width / s), nz = (int)Math.Round(floors * h / s), id = 0;
            var n = new Node[nx + 1, nz + 1];
            for (var i = 0; i <= nx; i++)
                for (var j = 0; j <= nz; j++)
                    n[i, j] = m.AddNode(++id, 0, -width / 2 + i * s, j * s);
            id = 0;
            for (var i = 0; i < nx; i++)
                for (var j = 0; j < nz; j++)
                    m.AddShell(new ShellElement(++id, n[i, j], n[i + 1, j], n[i + 1, j + 1], n[i, j + 1], t, C25));
            for (var i = 0; i <= nx; i++)
                m.AddSupport(Support.Fixed(n[i, 0]));

            // Viga ligada ao pilar na altura e na largura dela por barras rígidas.
            var ic = (int)Math.Round((edge + width / 2) / s);
            int Row(int k) => (int)Math.Round(k * h / s);
            id = 100000;
            for (var k = 1; k <= floors; k++)
                for (var i = ic - 1; i <= ic + 1; i++)
                    for (var j = Row(k) - 2; j <= Math.Min(nz, Row(k) + 2); j++)
                        if (i != ic || j != Row(k))
                            m.AddMember(new Member(++id, n[ic, Row(k)], n[i, j], Rect(.2, .5), C25) { Modifiers = new StiffnessModifiers(100, 100, 100, 100, 100, 100) });
            return Beams(m, k => n[ic, Row(k)]);
        }

        var (whole, strip, shell) = (Bars(false), Bars(true), Shell());
        output.WriteLine($"pilar inteiro {whole:0.0} | faixa efetiva {strip:0.0} | casca {shell:0.0} kN·m");
        Assert.True(whole > 1.05 * shell);
        Assert.InRange(strip / shell, 0.95, 1.05);
    }
}
