using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Partes de análise estrutural de W. Pfeil e M. Pfeil, <i>Estruturas de Aço: Dimensionamento Prático de Acordo com a
/// NBR 8800:2008</i>, 8ª ed., LTC, 2009 (o livro é de dimensionamento; aqui só entram os esforços e a análise
/// plástica). Unidades kN e m. Os dados são resumidos do livro; o texto não está no repositório.
/// </summary>
public class PfeilExamplesTests
{
    private readonly ITestOutputHelper _out;

    public PfeilExamplesTests(ITestOutputHelper output) => _out = output;

    private void Check(string example, string quantity, double book, double reacao, double relative, double absolute = 0)
    {
        var error = book == 0 ? reacao : (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{example} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        Assert.True(Math.Abs(error) <= relative || Math.Abs(reacao - book) <= absolute,
            $"{example}, {quantity}: livro {book}, obtido {reacao}.");
    }

    /// <summary>
    /// Problema 8.7.1 (p. 233): treliça de cobertura de 18 m (6 painéis de 3 m), banzo inferior reto, banzo superior de
    /// 1,00 m nas pontas a 1,80 m no meio, montantes e diagonais descendo para o centro; apoiada nos nós inferiores
    /// das pontas. Tabela 8.1, combinação C1 = 1,3g + 1,4p + 0,84V1 com g = 205 N/m², p = 250 N/m² e V1 = 0,1q
    /// (q = 430 N/m²), em nós a cada 3 m de uma faixa de 6 m: P = 11,75 kN em cada nó superior interno e P/2 nas
    /// pontas. O livro arredonda os esforços a 0,1 kN e dá 0,4 kN no primeiro trecho do banzo inferior, que pela
    /// estática da carga simétrica é nulo.
    /// </summary>
    [Fact]
    public void P8_7_1_trelica_de_cobertura()
    {
        const double p = 1.3 * 0.205 * 18 + 1.4 * 0.25 * 18 + 0.84 * 0.1 * 0.43 * 18;
        var model = StructuralModel.Plane();
        var mat = new Material("aço", 2e8, 0, 7.7e7);
        var sec = Section.Plane("2L76", 2 * 11.48e-4, 1);
        var bottom = new Node[7];
        var top = new Node[7];
        for (var i = 0; i <= 6; i++)
        {
            var x = 3.0 * i;
            bottom[i] = model.AddPlaneNode(i + 1, x, 0);
            top[i] = model.AddPlaneNode(i + 11, x, 1 + 0.8 * (1 - Math.Abs(x - 9) / 9));
        }

        var id = 0;
        Member Bar(Node a, Node b) => model.AddMember(new Member(++id, a, b, sec, mat, MemberBehavior.Truss));
        var lower = Enumerable.Range(0, 6).Select(i => Bar(bottom[i], bottom[i + 1])).ToArray();
        var upper = Enumerable.Range(0, 6).Select(i => Bar(top[i], top[i + 1])).ToArray();
        var verticals = Enumerable.Range(0, 7).Select(i => Bar(bottom[i], top[i])).ToArray();
        var diagonals = new[] { Bar(top[0], bottom[1]), Bar(top[1], bottom[2]), Bar(top[2], bottom[3]) };
        Bar(top[6], bottom[5]);
        Bar(top[5], bottom[4]);
        Bar(top[4], bottom[3]);
        model.AddSupport(new Support(bottom[0], new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(bottom[6], new[] { false, false, true, false, false, false }));
        var lc = new LoadCase("C1");
        for (var i = 0; i <= 6; i++)
        {
            lc.Add(new NodalLoad(top[i], Fz: i is 0 or 6 ? -p / 2 : -p));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        double N(Member m) => r.InternalForcesAt(m.Id, m.Length / 2).N;
        Check("8.7.1", "comprimento de B1 (m)", 3.01, upper[0].Length, 0.002);
        Check("8.7.1", "comprimento de D3 (m)", 3.37, diagonals[2].Length, 0.002);
        foreach (var (name, member, book) in new[]
        {
            ("B1", upper[0], -69.5), ("B2", upper[1], -92.2), ("B3", upper[2], -88.4),
            ("B5", lower[1], 69.5), ("B6", lower[2], 91.8),
            ("D1", diagonals[0], 72.6), ("D2", diagonals[1], 24.2), ("D3", diagonals[2], -4.2),
            ("M1", verticals[0], -35.1), ("M2", verticals[1], -23.1), ("M3", verticals[2], -9.4), ("M4", verticals[3], 3.9),
        })
        {
            Check("8.7.1", $"{name} (kN)", book, N(member), 0.01, 0.15);
        }

        Check("8.7.1", "B4 (kN), nulo pela estática", 0.4, N(lower[0]), 0, 0.5);
    }

    /// <summary>
    /// Problema 7.6.6 (p. 227): contraventamento em X de um vão de 9 m com 4,5 m de altura (diagonal de 10,06 m a
    /// 26,5°), só a diagonal tracionada trabalhando. Rigidez horizontal k = E·Ad·cos²θ/l; o livro pede 670,7 kN/m e
    /// chega a Ad ≥ 0,42 cm² (0,422 sem arredondar). O teste aplica uma força horizontal no topo do quadro de barras
    /// articuladas, confere a rigidez com a fórmula e tira dela a área que dá a rigidez pedida.
    /// </summary>
    [Fact]
    public void P7_6_6_rigidez_do_contraventamento()
    {
        const double e = 2e8, width = 9, height = 4.5, area = 0.42e-4;
        var model = StructuralModel.Plane();
        var steel = new Material("aço", e, 0, 7.7e7);
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, width, 0);
        var c = model.AddPlaneNode(3, 0, height);
        var d = model.AddPlaneNode(4, width, height);
        var rigid = Section.Plane("rígida", 1, 1);
        var id = 0;
        void Bar(Node i, Node j, Section s) => model.AddMember(new Member(++id, i, j, s, steel, MemberBehavior.Truss));
        Bar(a, c, rigid);
        Bar(b, d, rigid);
        Bar(c, d, rigid);
        Bar(a, d, Section.Plane("diagonal", area, 1));
        model.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(b, new[] { true, false, true, false, false, false }));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("H").Add(new NodalLoad(c, Fx: 1)));
        var k = 1 / r.Displacement(c.Id).Ux;
        var length = Math.Sqrt(width * width + height * height);
        var cos = width / length;
        Check("7.6.6", "comprimento da diagonal (cm)", 1006, length * 100, 0.001);
        Check("7.6.6", "k = E·Ad·cos²θ/l (kN/m)", e * area * cos * cos / length, k, 1e-4);
        Check("7.6.6", "Ad para k = 670,7 kN/m (cm²)", 0.42, 670.7 / (k / area) * 1e4, 0.01);
    }

    /// <summary>
    /// Exemplo 11.3.1 e problema 11.4.1 (p. 302 e 305): viga contínua de três vãos iguais com carga uniforme.
    /// Elástico: 0,100·q·ℓ² nos apoios internos. Plástico: rótulas nos apoios internos e a 0,414ℓ dos apoios extremos,
    /// Mp = 0,0858·q·ℓ². No problema 11.4.1, ℓ = 10 m, qd = 1,4 × 28 + 1,5 × 20 = 69,2 kN/m e
    /// Mp = 1,10 × 0,0858 × 69,2 × 10² = 653 kN·m: o colapso acontece com o fator 1,10.
    /// </summary>
    [Fact]
    public void Ex11_3_1_viga_continua_elastica_e_plastica()
    {
        const double span = 10, q = 69.2, step = 0.125;
        var model = StructuralModel.Plane();
        var mat = new Material("aço", 2e8, 0, 7.7e7);
        var sec = Section.Plane("CVS 450 × 116", 1, 1e-3);
        var count = (int)Math.Round(3 * span / step);
        var nodes = Enumerable.Range(0, count + 1).Select(i => model.AddPlaneNode(i + 1, i * step, 0)).ToArray();
        var members = Enumerable.Range(0, count).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat))).ToArray();
        int At(double x) => (int)Math.Round(x / step);
        model.AddSupport(new Support(nodes[0], new[] { true, false, true, false, false, false }));
        foreach (var x in new[] { span, 2 * span, 3 * span })
        {
            model.AddSupport(new Support(nodes[At(x)], new[] { false, false, true, false, false, false }));
        }

        var lc = new LoadCase("qd");
        foreach (var m in members)
        {
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Check("11.3.1", "momento elástico no apoio interno / qℓ²", 0.100, -r.InternalForcesAt(members[At(span) - 1].Id, step).My / (q * span * span), 0.001);

        // Rótulas rígido-plásticas em todas as pontas (menos uma por nó livre para girar).
        const double mp = 653;
        var hinges = new List<PlasticHinge>();
        foreach (var node in nodes)
        {
            var ends = members.SelectMany(m => new[] { (m, MemberEnd.Start, m.Start), (m, MemberEnd.End, m.End) })
                .Where(e => e.Item3 == node).ToList();
            foreach (var (m, end, _) in ends.Take(ends.Count - 1))
            {
                hinges.Add(new PlasticHinge(m, end, HingeComponent.MomentY, new[] { (0.0, mp) }));
            }
        }

        var steps = PushoverAnalysis.Run(model, lc, hinges, new PushoverOptions
        {
            ControlNode = nodes[At(0.414 * span)], ControlComponent = 2, TargetDisplacement = -5, MaxEvents = 5000,
        });
        var factor = steps.Max(s => s.LoadFactor);
        Check("11.4.1", "fator de colapso com Mp = 653 kN·m", 653 / ((1.5 - Math.Sqrt(2)) * q * span * span), factor, 0.003);
        Check("11.4.1", "fator de colapso, γa1 do livro", 1.10, factor, 0.003);
    }
}
