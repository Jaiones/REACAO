using System.Globalization;
using System.Text.Json;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Efeito construtivo por pavimento contra o OpenSees montando o prédio de verdade: um modelo só, em que os nós e os
/// elementos de cada pavimento nascem sobre a estrutura já deformada, com as cargas anteriores mantidas. O Reação chega
/// lá por superposição (uma análise do prédio parcial por etapa, <see cref="ConstructionSequence"/>).
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ConstructionSequenceBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const double Storey = 3.0;
    private const int Storeys = 5;

    /// <summary>Troca o laço das análises: guarda os comandos do modelo e os repete por pavimento.</summary>
    private const string Driver = """
        class _Guarda:
            def __init__(self): self.comandos = []
            def __getattr__(self, nome): return lambda *a: self.comandos.append((nome, a))

        def _em_etapas(cotas, cargas):
            global ops
            real, ops = ops, _Guarda()
            modelo('Linear', None, ())
            comandos, ops = ops.comandos, real
            z, etapas = {}, [[] for _ in cotas]
            def nivel(c): return next(i for i, h in enumerate(cotas) if c <= h + 1e-6)
            for nome, a in comandos:
                k = 0
                if nome == 'node':
                    z[a[0]] = a[3]
                    k = nivel(a[3])
                elif nome == 'fix':
                    k = nivel(z[a[0]])
                elif nome == 'element':
                    k = max(nivel(z[n]) for n in a[2:6 if 'Shell' in a[0] else 4])
                etapas[k].append((nome, a))
            for k, (etapa, carga) in enumerate(zip(etapas, cargas), 1):
                if k > 1:
                    ops.loadConst('-time', 0.0)
                    ops.wipeAnalysis()
                for nome, a in etapa: getattr(ops, nome)(*a)
                ops.timeSeries('Linear', k)
                ops.pattern('Plain', k, k)
                carga()
                ops.constraints('Transformation')
                ops.numberer('RCM')
                ops.system('UmfPack')
                ops.test('NormDispIncr', TOLERANCIA, 50)
                ops.algorithm('Newton')
                ops.integrator('LoadControl', 1.0)
                ops.analysis('Static')
                if ops.analyze(1) != 0: raise RuntimeError('a etapa %d não fechou' % k)
            with open(SAIDA, 'w') as arquivo: json.dump(_coleta(None), arquivo)

        """;

    [Theory]
    // A diferença (até 6·10⁻⁴) é a altura do pilar novo, medida do nó já recalcado; com E mil vezes maior cai mil vezes.
    [InlineData(false, 1e-3)]
    [InlineData(true, 1e-3)]
    public async Task Predio_montado_por_pavimento(bool slabs, double tolerance)
    {
        var (model, load) = Building(slabs);
        var levels = Enumerable.Range(1, Storeys).Select(k => k * Storey).ToArray();
        var staged = ConstructionSequence.Run(model, load, levels);
        var direct = LinearStaticAnalysis.Run(model, load);

        var installation = OpenSeesAvailability.Require();
        var stages = ConstructionSequence.Stages(model, load, levels);
        var script = OpenSeesExporter.Export(model, stages.Select(s => (EngineAnalysis)new StaticAnalysis(s.Loads!)).ToArray()).Script!;
        Assert.EndsWith("_executa()\n", script);
        script = script[..^"_executa()\n".Length] + Driver.ReplaceLineEndings("\n")
            + $"_em_etapas([{string.Join(", ", levels.Select(z => z.ToString("R", CultureInfo.InvariantCulture)))}], [{string.Join(", ", stages.Select((_, i) => $"carga_{i}"))}])\n";
        var run = await OpenSeesRunner.RunAsync(installation, script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        var root = JsonDocument.Parse(run.ResultJson!).RootElement;
        double[] Row(int table, int id) => root[table].GetProperty(id.ToString(CultureInfo.InvariantCulture)).EnumerateArray().Select(v => v.GetDouble()).ToArray();

        void Compare(string name, IEnumerable<(double Own, double Other, double Direct)> values)
        {
            var list = values.ToList();
            var scale = list.Max(v => Math.Abs(v.Own));
            var worst = list.Max(v => Math.Abs(v.Own - v.Other)) / scale;
            Output.WriteLine($"{name}: escala {scale:G5}, diferença {worst:E2}; de uma vez {list.Max(v => Math.Abs(v.Own - v.Direct)) / scale:P0}");
            Assert.True(worst < tolerance, $"{name} {worst:E2}");
        }

        Compare("recalque dos nós", model.Nodes.Select(n => (staged.Displacement(n.Id).Uz, Row(0, n.Id)[2], direct.Displacement(n.Id).Uz)));
        Compare("deslocamento horizontal", model.Nodes.Select(n => (staged.Displacement(n.Id).Ux, Row(0, n.Id)[0], direct.Displacement(n.Id).Ux)));
        Compare("reação vertical", model.Supports.Select(s => (staged.Reaction(s.Node.Id).Fz, Row(1, s.Node.Id)[2], direct.Reaction(s.Node.Id).Fz)));
        Compare("normal", model.Members.Select(m => (staged.InternalForcesAt(m.Id, 0).N, -Row(2, m.Id)[0], direct.InternalForcesAt(m.Id, 0).N)));
        Compare("momento nas pontas", model.Members.SelectMany(m => new[] { (0.0, 4), (m.Length, 10) }
            .Select(e => (Math.Abs(staged.InternalForcesAt(m.Id, e.Item1).My), Math.Abs(Row(2, m.Id)[e.Item2]), Math.Abs(direct.InternalForcesAt(m.Id, e.Item1).My)))));

        // O que a conferência procura: a carga de uma vez muda muito o recalque diferencial do último pavimento.
        double Sag(Func<int, double> uz) => uz(model.Nodes.Single(n => n.X == 6 && n.Y == 0 && n.Z == Storeys * Storey).Id) - uz(model.Nodes.Single(n => n.X == 0 && n.Y == 0 && n.Z == Storeys * Storey).Id);
        var (own, other, once) = (Sag(i => staged.Displacement(i).Uz), Sag(i => Row(0, i)[2]), Sag(i => direct.Displacement(i).Uz));
        Output.WriteLine($"recalque diferencial no topo: {1000 * own:F4} × {1000 * other:F4} mm; de uma vez {1000 * once:F4} mm");
        Assert.True(Math.Abs(once) > 1.5 * Math.Abs(own));
    }

    /// <summary>Dois vãos de 6 m por um de 5 m, cinco pavimentos; pilares do meio finos e carregados, os dos cantos robustos.</summary>
    private static (StructuralModel Model, LoadCase Load) Building(bool slabs)
    {
        var model = new StructuralModel();
        var concrete = new Material("concreto", 28e6, 25, 28e6 / 2.4);
        Section Rect(string name, double b, double h) => new(name, b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * b * b * h);
        var (corner, middle, beam) = (Rect("pilar 40x40", 0.4, 0.4), Rect("pilar 20x30", 0.2, 0.3), Rect("viga 20x50", 0.2, 0.5));
        const int divisions = 4;
        var (nx, ny) = (2 * divisions, divisions);
        var node = new Node?[nx + 1, ny + 1, Storeys + 1];
        var load = new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        for (var k = 0; k <= Storeys; k++)
        {
            for (var i = 0; i <= nx; i++)
            {
                for (var j = 0; j <= ny; j++)
                {
                    var column = i % divisions == 0 && j % divisions == 0;
                    if (k == 0 ? !column : !slabs && i % divisions != 0 && j % divisions != 0)
                    {
                        continue;
                    }

                    var n = node[i, j, k] = model.AddNode(model.Nodes.Count + 1, 6.0 * i / divisions, 5.0 * j / divisions, Storey * k);
                    if (k == 0)
                    {
                        model.AddSupport(Support.Fixed(n));
                        continue;
                    }

                    void Bar(Node start, Section s, double q)
                    {
                        var m = model.AddMember(new Member(model.Members.Count + 1, start, n, s, concrete));
                        if (q != 0)
                        {
                            load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, q));
                        }
                    }

                    if (column)
                    {
                        Bar(node[i, j, k - 1]!, i == divisions ? middle : corner, 0);
                    }

                    if (j % divisions == 0 && i > 0)
                    {
                        Bar(node[i - 1, j, k]!, beam, slabs ? -5 : -20);
                    }

                    if (i % divisions == 0 && j > 0)
                    {
                        Bar(node[i, j - 1, k]!, beam, slabs ? -5 : -20);
                    }

                    if (slabs && i > 0 && j > 0)
                    {
                        load.Add(new ShellPressure(model.AddShell(new ShellElement(model.Shells.Count + 1, node[i - 1, j - 1, k]!, node[i, j - 1, k]!, n, node[i - 1, j, k]!, 0.12, concrete)), -2));
                    }
                }
            }
        }

        return (model, model.AddLoadCase(load));
    }
}
