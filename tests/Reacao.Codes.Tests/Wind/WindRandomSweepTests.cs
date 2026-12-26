using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Sorteio amplo de edificações (pedido do coordenador, 26/12): caixas de duas águas, uma água e cobertura plana com
/// dimensões, inclinação, platibanda, vizinho e abertura dominante sorteados. Em cada uma: o gerador não falha, todo pano
/// recebe carga em toda direção (ou há aviso de pano sem vento), e a resultante não salta quando uma medida muda 1 %.
/// O salto procurado é o do a/b acima de 4 (#1177): o galpão inteiro ficava sem vento. As faixas da norma sem
/// interpolação (h/b da Tabela 6, θ das tabelas de telhado) mudam a resultante de forma legítima, então o limite é largo.
/// </summary>
public class WindRandomSweepTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private enum Roof { Flat, Gable, Mono }

    private sealed record Shape(Roof Roof, double A, double B, double Eave, double Theta, bool Parapet);

    private static StructuralModel Build(Shape s)
    {
        var m = new StructuralModel();
        var id = 1;
        void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(id++, v));
        var (a, b, h) = (s.A, s.B, s.Eave);
        var rise = Math.Tan(s.Theta * Math.PI / 180);
        switch (s.Roof)
        {
            case Roof.Flat:
                S(P(0, 0, 0), P(a, 0, 0), P(a, 0, h), P(0, 0, h));
                S(P(a, 0, 0), P(a, b, 0), P(a, b, h), P(a, 0, h));
                S(P(a, b, 0), P(0, b, 0), P(0, b, h), P(a, b, h));
                S(P(0, b, 0), P(0, 0, 0), P(0, 0, h), P(0, b, h));
                S(P(0, 0, h), P(a, 0, h), P(a, b, h), P(0, b, h));
                if (s.Parapet)
                {
                    S(P(0, 0, h), P(a, 0, h), P(a, 0, h + 1), P(0, 0, h + 1));
                    S(P(a, 0, h), P(a, b, h), P(a, b, h + 1), P(a, 0, h + 1));
                    S(P(a, b, h), P(0, b, h), P(0, b, h + 1), P(a, b, h + 1));
                    S(P(0, b, h), P(0, 0, h), P(0, 0, h + 1), P(0, b, h + 1));
                }
                break;
            case Roof.Gable:
            {
                var r = b / 2; var top = h + r * rise;
                S(P(0, 0, 0), P(a, 0, 0), P(a, 0, h), P(0, 0, h));
                S(P(0, b, 0), P(0, b, h), P(a, b, h), P(a, b, 0));
                S(P(0, 0, 0), P(0, 0, h), P(0, r, top), P(0, b, h), P(0, b, 0));
                S(P(a, 0, 0), P(a, b, 0), P(a, b, h), P(a, r, top), P(a, 0, h));
                S(P(0, 0, h), P(a, 0, h), P(a, r, top), P(0, r, top));
                S(P(0, r, top), P(a, r, top), P(a, b, h), P(0, b, h));
                break;
            }
            case Roof.Mono:
            {
                var hi = h + b * rise;
                S(P(0, 0, 0), P(a, 0, 0), P(a, 0, hi), P(0, 0, hi));
                S(P(0, b, 0), P(0, b, h), P(a, b, h), P(a, b, 0));
                S(P(0, 0, 0), P(0, 0, hi), P(0, b, h), P(0, b, 0));
                S(P(a, 0, 0), P(a, b, 0), P(a, b, h), P(a, 0, hi));
                S(P(0, 0, hi), P(a, 0, hi), P(a, b, h), P(0, b, h));
                break;
            }
        }
        return m;
    }

    private static WindGeneration Run(StructuralModel m, int seed)
    {
        var rnd = new Random(seed);
        WindNeighbor[]? near = rnd.NextDouble() < 0.25 ? [new WindNeighbor(new Vector3(0, 1, 0), 5, 40)] : null;
        // Abertura dominante numa das quatro paredes, razão de 1 a 8.
        var opening = rnd.NextDouble() < 0.3 ? new WindDominantOpening(1 + rnd.Next(4), 1 + rnd.NextDouble() * 7) : null;
        return WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0.2, -0.3],
            [0, 90, 180, 270], neighbors: near, opening: opening, eccentric: rnd.NextDouble() < 0.2);
    }

    private static Dictionary<string, Vector3> Resultants(StructuralModel m, WindGeneration g) =>
        g.Cases.GroupBy(c => c.Case.Name).ToDictionary(c => c.Key, c => c.First().Case.PanelLoads
            .Where(l => l.Direction == LoadDirection.LocalZ)
            .Aggregate(new Vector3(0, 0, 0), (sum, l) =>
            {
                var o = m.FindLoadPanel(l.Panel)!.Outline;
                return sum + PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o));
            }));

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 300).Select(i => new object[] { i });

    private static Shape Draw(int seed)
    {
        var rnd = new Random(seed * 7919);
        var roof = (Roof)rnd.Next(3);
        var b = 6 + rnd.NextDouble() * 44;                  // 6 a 50 m
        var a = b * (1 + rnd.NextDouble() * 5);             // a/b de 1 a 6 (passa de 4 de propósito)
        var eave = Math.Min(3 + rnd.NextDouble() * 27, 5.5 * b);
        var theta = roof == Roof.Flat ? 0 : roof == Roof.Mono ? 5 + rnd.NextDouble() * 26 : 3 + rnd.NextDouble() * 42;
        return new Shape(roof, Math.Round(a, 2), Math.Round(b, 2), Math.Round(eave, 2), Math.Round(theta, 1), roof == Roof.Flat && rnd.NextDouble() < 0.4);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_panel_is_loaded_and_the_resultant_has_no_jump(int seed)
    {
        var s = Draw(seed);
        var m = Build(s);
        var g = Run(m, seed);
        var silent = g.Warnings.Any(w => w.Contains("sem vento", StringComparison.OrdinalIgnoreCase));
        var ids = m.LoadPanels.Select(p => p.Id).ToHashSet();
        // Por direção, olhando todos os Cpi: com Ce = Cpi um pano pode zerar num caso (sotavento −0,3 com Cpi −0,3).
        foreach (var d in g.Cases.GroupBy(c => c.Direction))
        {
            var loaded = d.SelectMany(c => c.Case.PanelLoads).Where(l => Math.Abs(l.Value) > 1e-9).Select(l => l.Panel).ToHashSet();
            var missing = ids.Except(loaded).Where(p => !IsParallelParapet(m, p, d.Key)).ToList();
            Assert.True(missing.Count == 0 || silent, $"{s}: vento a {d.Key}° sem carga nos panos {string.Join(", ", missing)}\n{string.Join("\n", g.Warnings)}");
        }

        // Resultante horizontal na direção do vento: positiva (empurra a favor do vento) e coerente com q·área exposta.
        var r0 = Resultants(m, g);
        foreach (var c in g.Cases.Where(c => c.Cpi == 0.2))
        {
            var w = new Vector3(Math.Cos(c.Direction * Math.PI / 180), Math.Sin(c.Direction * Math.PI / 180), 0);
            var along = Vector3.Dot(r0[c.Case.Name], w);
            // Área vista: largura × altura do topo. Embaixo, positiva: com telhado baixo e largo a sucção da água de barlavento
            // puxa contra o vento quase tanto quanto as paredes empurram (Tabela 7), então o mínimo é pequeno.
            var exposed = (Math.Abs(w.X) > 0.5 ? s.B : s.A) * Top(s);
            Assert.True(along > 0.05 * g.DynamicPressure * exposed && along < 3 * g.DynamicPressure * exposed,
                $"{s}: resultante {along:0.#} kN no sentido do vento a {c.Direction}° com q·área {g.DynamicPressure * exposed:0.#}");
        }

        // Muda cada medida 1 %: a resultante de cada caso fica perto (as faixas sem interpolação da norma dão saltos menores que 40 %).
        foreach (var d in new Func<Shape, Shape>[] { x => x with { A = x.A * 1.01 }, x => x with { B = x.B * 1.01 }, x => x with { Eave = x.Eave * 1.01 }, x => x with { Theta = x.Theta * 1.01 } })
        {
            var s1 = d(s);
            if (CrossesBand(s, s1)) continue;   // faixa de h/b da norma sem interpolação: salto legítimo
            var m1 = Build(s1);
            var r1 = Resultants(m1, Run(m1, seed));
            foreach (var (name, v0) in r0)
            {
                if (!r1.TryGetValue(name, out var v1)) continue;
                var big = Math.Max(Length(v0), Length(v1));
                Assert.True(Length(v1 - v0) <= 0.4 * big + 1e-6, $"{s} → {s1}: {name} saltou de {Length(v0):0.#} para {Length(v1):0.#} kN");
            }
        }
    }

    private static double Top(Shape s) => s.Roof switch
    {
        Roof.Flat => s.Eave + (s.Parapet ? 1 : 0),
        Roof.Gable => s.Eave + s.B / 2 * Math.Tan(s.Theta * Math.PI / 180),
        _ => s.Eave + s.B * Math.Tan(s.Theta * Math.PI / 180),
    };

    // h/b = 1/2 e 3/2 nas Tabelas 6 e 7 (sem interpolação entre as faixas); θ = 30° é o limite da Tabela 8.
    private static bool CrossesBand(Shape s, Shape t)
    {
        double Hb(Shape x) => x.Eave / Math.Min(x.A, x.B);
        return new[] { 0.5, 1.5 }.Any(k => (Hb(s) - k) * (Hb(t) - k) <= 0) || s.Roof == Roof.Mono && (s.Theta - 30) * (t.Theta - 30) <= 0;
    }

    private static double Length(Vector3 v) => Math.Sqrt(Vector3.Dot(v, v));

    // Platibanda paralela ao vento: a norma não dá força (documentado em docs/limitacoes.md).
    private static bool IsParallelParapet(StructuralModel m, int panel, double direction)
    {
        var o = m.FindLoadPanel(panel)!.Outline;
        if (o.Min(p => p.Z) < 1e-6 || Math.Abs(PlaneGeometry.Normal(o).Z) > 0.05) return false;
        var w = new Vector3(Math.Cos(direction * Math.PI / 180), Math.Sin(direction * Math.PI / 180), 0);
        return Math.Abs(Vector3.Dot(PlaneGeometry.Normal(o), w)) < 0.5;
    }
}
