using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Casca em grelha de madeira do relatório BOT, Y.; CAUWELS, F.; WIERINGA, R. <i>Shell Structure Design</i>, grupo 2,
/// minor Bend and Break, TU Delft, 1º fev. 2024 (orientação de P. C. J. Hoogenboom; cálculo no SCIA Engineer,
/// apêndice 1). O relatório não entra no repositório; os dados abaixo são resumidos dele.
/// </summary>
/// <remarks>
/// Geometria em escala real (o modelo de ensaio é 1:10): arcos transversais de 10 m de vão entre duas linhas de
/// apoio de 9 m, flecha de 3 m no meio e 2 m nas bordas livres; as bordas livres se inclinam para fora 25,06°
/// (arcsen(4,5/10,625), da circunferência de 9 m de corda e 3 m de flecha), e o topo fica com 10,87 m. O relatório
/// não dá a superfície por fórmula: aqui os arcos são circulares e a flecha cai em parábola do meio às bordas. Com 27
/// ripas em cada direção, essa superfície tem 123,0 m² (SCIA: 122 m²) e 601,6 m de ripas (SCIA: 598,8 m), de modo
/// que a reconstrução fecha com o modelo do relatório a menos de 1%.
/// Ripas de 80 × 40 mm (40 mm na normal à superfície) e vigas das bordas livres de 80 × 120 mm, madeira C14
/// (E = 7000 MPa, G = 440 MPa), ligações rígidas nos cruzamentos, apoios articulados, sem deformação por cortante.
/// Cargas em linha nas ripas, para baixo: neve de 1 kN/m² convertida em 0,20374 kN/m (122/598,8) e peso próprio de
/// 0,02 kN/m. SCIA: fator de flambagem linear 1,91 (modos seguintes 5,12; 5,44; 5,62), deslocamento linear máximo
/// de 29 mm (escala da figura) e 23 mm no texto da conclusão. Ensaio (modelo 1:10): ruptura por flambagem nas
/// bordas livres com 2,57 kN, contra 2,54 kN previstos (0,99 × 1,91 × 1,1 kN/m² × 1,22 m²).
/// A conta à mão do relatório (seção 3.1), Fcr = 0,6·E·t²/a = 0,6 × 7000 × 12²/1062,5 = 569, é a carga crítica
/// da casca cilíndrica com compressão axial por unidade de largura (N/mm), lida como força total em N; não entra
/// no teste (a fórmula já é conferida pelo Farshad, seção 13.7.2).
/// </remarks>
public class BendAndBreakGridShellTests
{
    private readonly ITestOutputHelper _out;

    public BendAndBreakGridShellTests(ITestOutputHelper output) => _out = output;

    private double Report(string quantity, double reference, double reacao)
    {
        var error = (reacao - reference) / Math.Abs(reference);
        _out.WriteLine($"B&B grupo 2 | {quantity} | relatório {reference:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        return error;
    }

    private const int Lines = 27;
    private static readonly double Lean = Math.Asin(4.5 / 10.625);

    /// <summary>Ponto da superfície: u ao longo das linhas de apoio (−1 a 1), v de um apoio ao outro (−1 a 1).</summary>
    private static Vector3 Surface(double u, double v)
    {
        var rise = 3 - u * u;
        var radius = rise / 2 + 12.5 / rise;
        var y = 5 * v;
        var z = Math.Sqrt(radius * radius - y * y) - (radius - rise);
        return new Vector3(u * (4.5 + z * Math.Tan(Lean)), y, z);
    }

    private static (StructuralModel Model, LoadCase Load, double Length, Node Crown) Build()
    {
        var model = new StructuralModel();
        var grid = new Node[Lines, Lines];
        var id = 0;
        for (var i = 0; i < Lines; i++)
        {
            for (var j = 0; j < Lines; j++)
            {
                var p = Surface(-1 + 2.0 * i / (Lines - 1), -1 + 2.0 * j / (Lines - 1));
                grid[i, j] = model.AddNode(++id, p.X, p.Y, p.Z);
            }
        }

        var wood = new Material("C14", 7e6, 0, 4.4e5);
        var lath = new Section("ripa 80 × 40", 3.2e-3, 4.2667e-7, 1.7067e-6, 1.1712e-6);
        var edge = new Section("borda 80 × 120", 9.6e-3, 1.152e-5, 5.12e-6, 1.2032e-5);
        var lc = new LoadCase("neve + peso próprio");
        var length = 0.0;
        var memberId = 0;
        void Bar(int i0, int j0, int i1, int j1, Section section)
        {
            var a = grid[i0, j0];
            var b = grid[i1, j1];
            // Roll: o z local da seção na normal da superfície (a ripa deita com 80 mm na superfície).
            double um = -1 + (i0 + i1) / (Lines - 1.0), vm = -1 + (j0 + j1) / (Lines - 1.0);
            var normal = Vector3.Cross(Surface(um + 1e-4, vm) - Surface(um - 1e-4, vm), Surface(um, vm + 1e-4) - Surface(um, vm - 1e-4)).Normalized();
            if (normal.Z < 0)
            {
                normal = new Vector3(-normal.X, -normal.Y, -normal.Z);
            }

            var probe = new Member(0, a, b, section, wood);
            var axes = probe.LocalAxes();
            var y = new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]);
            var z = new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]);
            var member = model.AddMember(new Member(++memberId, a, b, section, wood)
            {
                RollAngle = Math.Atan2(-Vector3.Dot(normal, y), Vector3.Dot(normal, z)),
            });
            length += member.Length;
            var local = member.LocalAxes();
            if (Math.Abs(local[2, 0] * normal.X + local[2, 1] * normal.Y + local[2, 2] * normal.Z) < 0.999)
            {
                throw new InvalidOperationException("O z local da ripa não ficou na normal da superfície.");
            }

            lc.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -(0.20374 + 0.02)));
        }

        for (var i = 0; i < Lines; i++)
        {
            for (var j = 0; j < Lines - 1; j++)
            {
                Bar(i, j, i, j + 1, i == 0 || i == Lines - 1 ? edge : lath);   // arcos transversais (bordas livres mais rígidas)
            }
        }

        for (var j = 0; j < Lines; j++)
        {
            for (var i = 0; i < Lines - 1; i++)
            {
                Bar(i, j, i + 1, j, lath);   // ripas longitudinais
            }
        }

        for (var i = 0; i < Lines; i++)
        {
            model.AddSupport(Support.Pinned(grid[i, 0]));
            model.AddSupport(Support.Pinned(grid[i, Lines - 1]));
        }

        return (model, lc, length, grid[Lines / 2, Lines / 2]);
    }

    [Fact]
    public void Grelha_de_madeira_flambagem_e_deslocamento()
    {
        var (model, lc, length, _) = Build();
        Report("comprimento total das ripas (m)", 598.8, length);

        var r = LinearStaticAnalysis.Run(model, lc);
        var vertical = r.Reactions.Sum(q => q.Fz);
        Report("reação vertical total (kN)", 0.22374 * 598.8, vertical);
        Assert.Equal(0.22374 * length, vertical, 3);

        var umax = r.Displacements.Max(d => Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz));
        Report("deslocamento linear máximo (mm), escala da figura", 29, umax * 1000);
        Report("deslocamento linear máximo (mm), texto da conclusão", 23, umax * 1000);

        var b = BucklingAnalysis.Run(model, lc, 4);
        var error = Report("fator de flambagem linear, modo 1", 1.91, b.Modes[0].Factor);
        for (var k = 1; k < b.Modes.Count; k++)
        {
            Report($"fator de flambagem linear, modo {k + 1}", new[] { 5.12, 5.44, 5.62 }[k - 1], b.Modes[k].Factor);
        }

        Assert.True(Math.Abs(error) < 0.10, $"Fator de flambagem {b.Modes[0].Factor:F3} contra 1,91 do SCIA.");

        // Modo 1 nas bordas livres, como no SCIA e no ensaio: o maior deslocamento fica no último quarto do comprimento.
        var peak = b.Modes[0].Shape.MaxBy(d => d.Value.Ux * d.Value.Ux + d.Value.Uy * d.Value.Uy + d.Value.Uz * d.Value.Uz).Key;
        var node = model.Nodes.First(n => n.Id == peak);
        _out.WriteLine($"B&B grupo 2 | modo 1: maior deslocamento em x = {node.X:F2} m, y = {node.Y:F2} m, z = {node.Z:F2} m");
        Assert.True(Math.Abs(node.X) > 3.5, "O primeiro modo deveria se concentrar nas bordas livres.");
    }
}
