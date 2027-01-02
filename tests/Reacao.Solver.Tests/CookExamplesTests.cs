using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Casos de prova de placas de Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3. ed. (1989),
/// seção 11.5: a placa rômbica apoiada, com momentos infinitos nos cantos obtusos, e a fita torcida.
/// </summary>
public class CookExamplesTests(ITestOutputHelper output)
{
    private const double E = 1e7, T = 0.05;

    /// <summary>
    /// Figura 11.5-4, p. 335: fita de largura 1 engastada numa ponta e torcida por duas forças opostas nos cantos, com um
    /// elemento só. Referência do livro (16 elementos): cerca de 0,0065 com L = 2 e 0,035 com L = 12.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    public void Fig_11_5_4_fita_torcida(double length)
    {
        double Tip(int nx, int ny)
        {
            var m = new StructuralModel();
            var mat = new Material("fita", E, 0, E / 2.5);
            var n = new Node[nx + 1, ny + 1];
            for (int i = 0; i <= nx; i++)
            {
                for (int j = 0; j <= ny; j++)
                {
                    n[i, j] = m.AddNode((i * (ny + 1)) + j + 1, length * i / nx, (double)j / ny, 0);
                    if (i == 0)
                    {
                        m.AddSupport(Support.Fixed(n[i, j]));
                    }
                }
            }

            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    m.AddShell(new ShellElement((i * ny) + j + 1, n[i, j], n[i + 1, j], n[i + 1, j + 1], n[i, j + 1], T, mat));
                }
            }

            LoadCase l = new LoadCase("T").Add(new NodalLoad(n[nx, 0], Fz: -1)).Add(new NodalLoad(n[nx, ny], Fz: 1));
            return LinearStaticAnalysis.Run(m, l).Displacement(n[nx, ny].Id).Uz;
        }

        double one = Tip(1, 1), fine = Tip((int)(8 * length), 8);
        output.WriteLine($"L = {length}: um elemento {one:F5}, malha fina {fine:F5}");
        Assert.InRange(one / fine, 0.9, 1.25);
    }

    /// <summary>
    /// Figura 11.5-2, p. 334: placa rômbica de 30° apoiada nas quatro bordas, carga uniforme. No centro, M/qa² = 0,019 na
    /// diagonal curta e 0,011 na longa; perto do canto obtuso os dois momentos têm sinais contrários.
    /// </summary>
    [Fact]
    public void Fig_11_5_2_placa_rombica()
    {
        const int div = 32;
        const double a = 10, t = 0.1, q = 1;
        var m = new StructuralModel();
        var mat = new Material("placa", E, 0, E / 2.6);
        var n = new Node[div + 1, div + 1];
        double c = Math.Cos(Math.PI / 12), s = Math.Sin(Math.PI / 12); // lados a ±75° do eixo da diagonal curta (x)
        for (int i = 0; i <= div; i++)
        {
            for (int j = 0; j <= div; j++)
            {
                double u = a * i / div, v = a * j / div;
                n[i, j] = m.AddNode((i * (div + 1)) + j + 1, (u + v) * s, (v - u) * c, 0);
                if (i is 0 or div || j is 0 or div)
                {
                    m.AddSupport(new Support(n[i, j], new[] { true, true, true, false, false, true }));
                }
            }
        }

        var load = new LoadCase("q");
        var shells = new ShellElement[div, div];
        for (int i = 0; i < div; i++)
        {
            for (int j = 0; j < div; j++)
            {
                shells[i, j] = m.AddShell(new ShellElement((i * div) + j + 1, n[i, j], n[i + 1, j], n[i + 1, j + 1], n[i, j + 1], t, mat));
                load.Add(new ShellPressure(shells[i, j], -q));
            }
        }

        AnalysisResult r = LinearStaticAnalysis.Run(m, load);
        // Momentos principais: a diagonal curta e a longa são eixos de simetria.
        (double Max, double Min) At(Node node)
        {
            ShellForces f = r.ShellAverageAtNode(node.Id);
            double mean = (f.Mx + f.My) / 2, radius = Math.Sqrt(Math.Pow((f.Mx - f.My) / 2, 2) + (f.Mxy * f.Mxy));
            return ((mean + radius) / (q * a * a), (mean - radius) / (q * a * a));
        }

        var center = At(n[div / 2, div / 2]);
        output.WriteLine($"centro: M/qa² = {center.Max:F5} e {center.Min:F5}");
        TestModels.Near(0.0193, center.Max, relative: 0.03); // lido do gráfico do livro
        TestModels.Near(0.0113, center.Min, relative: 0.06);
        (double max, double min) = At(n[1, 1]);
        output.WriteLine($"junto ao canto obtuso: {max:F5} e {min:F5}");
        Assert.True(max > 0 && min < 0, "Junto ao canto obtuso os momentos têm sinais contrários.");
    }

    /// <summary>
    /// Cook, 3. ed., p. 221: vigas fora do plano do nó, ligadas por trecho rígido, exageram a flecha, e o erro cai com o
    /// quadrado do número de elementos. Aqui, duas barras de 10 × 20 cm coladas fazem uma seção de 10 × 40 cm em balanço:
    /// o normal de cada barra é constante no elemento e não acompanha o momento, que varia. O teste fixa o tamanho
    /// do erro citado em docs/convencoes.md: 100% com um elemento e 1/n² com n.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Pag_221_barras_excentricas_pedem_malha(int n)
    {
        const double b = 0.1, h = 0.2, length = 4, q = 10, e = 20e6;
        var mat = new Material("m", e, 0, 1e7);
        var sec = new Section("s", b * h, b * h * h * h / 12, h * b * b * b / 12, 1e-4);
        var m = new StructuralModel();
        Node[] nodes = [.. Enumerable.Range(0, n + 1).Select(i => m.AddNode(i + 1, length * i / n, 0, 0))];
        var load = new LoadCase("q");
        for (int i = 0; i < n; i++)
        {
            Member top = m.AddMember(new Member((2 * i) + 1, nodes[i], nodes[i + 1], sec, mat));
            m.AddMember(new Member((2 * i) + 2, nodes[i], nodes[i + 1], sec, mat)
            {
                OffsetAtStart = new(0, 0, -h),
                OffsetAtEnd = new(0, 0, -h),
            });
            load.Add(new MemberUniformLoad(top, LoadDirection.GlobalZ, -q));
        }

        m.AddSupport(Support.Fixed(nodes[0]));

        AnalysisResult r = LinearStaticAnalysis.Run(m, load);

        double exact = q * Math.Pow(length, 4) / (8 * e * b * Math.Pow(2 * h, 3) / 12);
        TestModels.Near(1 + (1.0 / (n * n)), -r.Displacement(n + 1).Uz / exact, relative: 1e-6);

        // O verificador avisa abaixo de 8 elementos no vão, e não chama de sobrepostas barras em eixos diferentes.
        var issues = ModelValidator.Validate(m);
        Assert.DoesNotContain(issues, i => i.Diagnostic.Code == "BARRAS_SOBREPOSTAS");
        Assert.Equal(n < 8 ? 1 : 0, issues.Count(i => i.Diagnostic.Code == "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS"));
    }

    /// <summary>
    /// O modelo de análise divide o vão das barras coladas em eixos diferentes até 8 trechos ou mais, com nós comuns às duas
    /// barras: o mesmo balanço de Cook (3. ed., p. 221) com n trechos lançados sai com N = n·⌈8/n⌉ trechos, e a flecha com o
    /// erro de 1/N² (antes, a segunda barra pulava os cortes da primeira e ficava inteira). As cargas seguem nos trechos.
    /// </summary>
    [Theory]
    [InlineData(1, 8)]
    [InlineData(3, 9)]
    [InlineData(4, 8)]
    [InlineData(8, 8)]
    public void Modelo_de_analise_divide_as_barras_excentricas_em_8(int n, int expected)
    {
        const double b = 0.1, h = 0.2, length = 4, q = 10, e = 20e6;
        var mat = new Material("m", e, 0, 1e7);
        var sec = new Section("s", b * h, b * h * h * h / 12, h * b * b * b / 12, 1e-4);
        var m = new StructuralModel();
        Node[] nodes = [.. Enumerable.Range(0, n + 1).Select(i => m.AddNode(i + 1, length * i / n, 0, 0))];
        var load = m.AddLoadCase(new LoadCase("q"));
        for (var i = 0; i < n; i++)
        {
            var top = m.AddMember(new Member((2 * i) + 1, nodes[i], nodes[i + 1], sec, mat));
            // A de baixo desenhada ao contrário: os cortes são os mesmos nós.
            m.AddMember(new Member((2 * i) + 2, nodes[i + 1], nodes[i], sec, mat) { OffsetAtStart = new(0, 0, -h), OffsetAtEnd = new(0, 0, -h) });
            load.Add(new MemberUniformLoad(top, LoadDirection.GlobalZ, -q));
        }

        m.AddSupport(Support.Fixed(nodes[0]));
        Assert.Equal(n < 8, Reacao.Core.Preprocessing.AnalysisModel.IsNeeded(m));

        var analysis = Reacao.Core.Preprocessing.AnalysisModel.Build(m);
        var pieces = analysis.MemberPieces;
        Assert.Equal(n < 8 ? expected / n : 1, pieces.TryGetValue(1, out var p1) ? p1.Count : 1);
        Assert.Equal(n < 8 ? expected / n : 1, pieces.TryGetValue(2, out var p2) ? p2.Count : 1);
        Assert.Equal(2 * expected, analysis.Model.Members.Count);
        Assert.DoesNotContain(ModelValidator.Validate(analysis.Model), i => i.Diagnostic.Code == "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS");

        var r = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        double exact = q * Math.Pow(length, 4) / (8 * e * b * Math.Pow(2 * h, 3) / 12);
        TestModels.Near(1 + (1.0 / (expected * expected)), -r.Displacement(n + 1).Uz / exact, relative: 1e-6);
    }

    /// <summary>
    /// Cada vão conta sozinho: dois vãos de 4 elementos separados por um pilar dão dois avisos, e não um conjunto de 8.
    /// Barras no mesmo eixo continuam acusadas como sobrepostas.
    /// </summary>
    [Fact]
    public void Barras_excentricas_contam_os_elementos_por_vao()
    {
        var m = new StructuralModel();
        Node[] nodes = [.. Enumerable.Range(0, 9).Select(i => m.AddNode(i + 1, i, 0, 3))];
        for (var i = 0; i < 8; i++)
        {
            m.AddMember(TestModels.Frame3((2 * i) + 1, nodes[i], nodes[i + 1]));
            m.AddMember(new Member((2 * i) + 2, nodes[i], nodes[i + 1], TestModels.SpaceSection, TestModels.Steel3D)
            {
                OffsetAtStart = new(0, 0, -0.2),
                OffsetAtEnd = new(0, 0, -0.2),
            });
        }

        foreach (var (id, x) in new[] { (101, 0), (102, 4), (103, 8) })
        {
            var foot = m.AddNode(id, x, 0, 0);
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(TestModels.Frame3(id, foot, nodes[x]));
        }

        Assert.Equal(2, ModelValidator.Validate(m).Count(i => i.Diagnostic.Code == "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS"));

        m.AddMember(TestModels.Frame3(104, m.GetNode(101), nodes[0]));
        Assert.Single(ModelValidator.Validate(m), i => i.Diagnostic.Code == "BARRAS_SOBREPOSTAS");
    }
}
