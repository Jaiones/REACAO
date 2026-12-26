using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpão de uma água de ponta a ponta, montado à mão (o gerador de galpão do Catálogo ainda só faz duas águas):
/// 24 × 12 m, pórticos a cada 6 m, pé-direito de 5 m no lado baixo e água de 10° na direção do lado menor
/// (ABNT NBR 6123:2023, Tabela 8). Vento gerado pelo arquivo, panos repartidos nas barras e análise: em cada caso a soma
/// das reações dos apoios fecha com a resultante dos panos (equilíbrio: nada se perde no caminho entre pano, barra e apoio),
/// os casos a 0° e 180°, que olham para os oitões, são espelhados em X, e a 90° (contra a fachada alta) a água levanta.
/// Ordem de grandeza conferida à mão: oitão de 72,7 m² a 0° com q ≈ 0,43 kN/m² e Ce de barlavento menos sotavento ≈ 0,95
/// dá ≈ 29,7 kN contra 29,6 kN do gerador.
/// </summary>
public class MonoPitchShedWindTests(ITestOutputHelper output)
{
    private const double A = 24, B = 12, Eave = 5, Theta = 10;
    private static readonly double High = Eave + B * Math.Tan(Theta * Math.PI / 180);

    private static StructuralModel Shed()
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var column = new Section("Pilar", 6e-3, 1.2e-4, 2e-5, 2e-7);
        var beam = new Section("Viga", 4e-3, 6e-5, 1e-5, 1e-7);
        var id = 1;
        var nodes = new Dictionary<(double, double, double), Node>();
        Node N(double x, double y, double z) =>
            nodes.TryGetValue((x, y, z), out var n) ? n : nodes[(x, y, z)] = m.AddNode(nodes.Count + 1, x, y, z);
        void Bar(Node i, Node j, Section s) => m.AddMember(new Member(id++, i, j, s, steel));

        for (var x = 0.0; x <= A; x += 6)
        {
            var (lowBase, highBase) = (N(x, B, 0), N(x, 0, 0));
            var (lowTop, highTop) = (N(x, B, Eave), N(x, 0, High));
            m.AddSupport(new Support(lowBase, [true, true, true, true, true, true]));
            m.AddSupport(new Support(highBase, [true, true, true, true, true, true]));
            Bar(lowBase, lowTop, column);
            Bar(highBase, highTop, column);
            Bar(highTop, lowTop, beam);
            if (x < A)
            {
                // Terças de beirada e cumeeira, terça do meio da água e baldrames: os panos têm barra em todo o contorno.
                Bar(lowTop, N(x + 6, B, Eave), beam);
                Bar(highTop, N(x + 6, 0, High), beam);
                Bar(N(x, B / 2, (Eave + High) / 2), N(x + 6, B / 2, (Eave + High) / 2), beam);
                Bar(lowBase, N(x + 6, B, 0), beam);
                Bar(highBase, N(x + 6, 0, 0), beam);
            }
        }

        // A viga do pórtico passa pelo nó da terça do meio: parte em duas para a terça apoiar nela.
        foreach (var x in new[] { 0.0, 6, 12, 18, 24 })
        {
            var rafter = m.Members.Single(b => b.Start == N(x, 0, High) && b.End == N(x, B, Eave));
            m.RemoveMember(rafter.Id);
            Bar(N(x, 0, High), N(x, B / 2, (Eave + High) / 2), beam);
            Bar(N(x, B / 2, (Eave + High) / 2), N(x, B, Eave), beam);
        }

        // Baldrame dos oitões.
        foreach (var x in new[] { 0.0, A })
            Bar(N(x, 0, 0), N(x, B, 0), beam);

        var p = 1;
        void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(p++, v));
        Vector3 P(double x, double y, double z) => new(x, y, z);
        S(P(0, 0, 0), P(A, 0, 0), P(A, 0, High), P(0, 0, High));              // fachada alta (y = 0)
        S(P(0, B, 0), P(0, B, Eave), P(A, B, Eave), P(A, B, 0));               // fachada baixa (y = 12)
        S(P(0, 0, 0), P(0, 0, High), P(0, B, Eave), P(0, B, 0));               // oitão x = 0
        S(P(A, 0, 0), P(A, B, 0), P(A, B, Eave), P(A, 0, High));               // oitão x = 24
        S(P(0, 0, High), P(A, 0, High), P(A, B, Eave), P(0, B, Eave));         // água
        m.Wind = new WindSettings { V0 = 30, Category = "III", BuildingClass = "B", S3Group = 3, Cpi = [0.2, -0.3] };
        return m;
    }

    [Fact]
    public void Reactions_close_with_the_panel_resultant_in_every_case()
    {
        var m = Shed();
        var g = WindCaseGenerator.Generate(m);
        Assert.DoesNotContain(g.Warnings, w => w.Contains("sem vento"));
        // Água pela Tabela 8 (uma água) em todas as direções.
        Assert.All(g.Memorial!.Panels.Where(t => t.Panel == 5), t => Assert.Contains("Tabela 8", t.Source));
        Assert.Equal(4, g.Memorial.Panels.Count(t => t.Panel == 5));
        foreach (var c in g.Cases)
            m.AddLoadCase(c.Case);
        Assert.Empty(AnalysisRunner.UnloadedWindPanels(m));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults);
        Assert.DoesNotContain(set.Messages, x => x.Code.StartsWith("CARGA", StringComparison.Ordinal) || x.Code == "PANO_SEM_VENTO");

        var supports = m.Supports.Select(s => s.Node.Id).ToList();
        var sums = new Dictionary<string, Vector3>();
        foreach (var c in g.Cases)
        {
            var applied = c.Case.PanelLoads.Aggregate(Vector3.Zero, (sum, l) =>
            {
                var o = m.FindLoadPanel(l.Panel)!.Outline;
                Assert.Equal(LoadDirection.LocalZ, l.Direction);
                return sum + PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o));
            });
            var state = set.States.Single(s => s.Name == c.Case.Name).State!;
            var reaction = supports.Aggregate(Vector3.Zero, (sum, n) =>
            {
                var r = state.Reaction(n);
                return sum + new Vector3(r.Fx, r.Fy, r.Fz);
            });
            output.WriteLine($"{c.Case.Name}: panos {applied.X:0.0} {applied.Y:0.0} {applied.Z:0.0} kN, reações {reaction.X:0.0} {reaction.Y:0.0} {reaction.Z:0.0}");
            var tol = 1e-3 * Math.Max(1, applied.Length);
            Assert.Equal(-applied.X, reaction.X, tol);
            Assert.Equal(-applied.Y, reaction.Y, tol);
            Assert.Equal(-applied.Z, reaction.Z, tol);
            sums[c.Case.Name] = applied;
        }

        // 0° e 180° olham para os oitões: o galpão é simétrico em X, então Fx troca de sinal e Fy, Fz se repetem.
        foreach (var cpi in new[] { 0.2, -0.3 })
        {
            var at0 = sums[g.Cases.First(c => c.Direction == 0 && c.Cpi == cpi && !c.Case.Name.Contains("canto")).Case.Name];
            var at180 = sums[g.Cases.First(c => c.Direction == 180 && c.Cpi == cpi && !c.Case.Name.Contains("canto")).Case.Name];
            Assert.Equal(at0.X, -at180.X, 1e-6 * at0.Length);
            Assert.Equal(at0.Y, at180.Y, 1e-6 * at0.Length);
            Assert.Equal(at0.Z, at180.Z, 1e-6 * at0.Length);
        }

        // Vento contra a fachada alta (90°, +Y) empurra em +Y e levanta a água (sucção de barlavento na Tabela 8).
        var at90 = sums[g.Cases.First(c => c.Direction == 90 && c.Cpi == -0.3).Case.Name];
        Assert.True(at90.Y > 0);
        Assert.True(at90.Z > 0);
    }
}
