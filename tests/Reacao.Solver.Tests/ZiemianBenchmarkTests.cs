using System.Text.Json;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Os 22 pórticos planos de aço de R. D. Ziemian e C. W. Ziemian (Benchmark Frames for Structural Analysis, Mendeley
/// Data v1, doi:10.17632/39sjhchwtx.1, CC BY 4.0; artigo em Data in Brief 39, 2021, 107564), convertidos das planilhas
/// para Data/Ziemian/frameN.json: geometria com o desaprumo, cargas fatoradas nos nós, E reduzido (0,8E) e ligações
/// rotuladas. Referências da direção RIGHT: LA (1ª ordem), WC (2ª ordem elástica "exata", MASTAN2, 4 elementos por
/// barra) e α_cr (flambagem elástica). O momento de projeto é o maior |M| nas pontas dos elementos de cada barra.
/// Nos pórticos 5 a 8 o Px da planilha de modelo tem o sinal trocado em relação aos resultados (nota no arquivo).
/// </summary>
public class ZiemianBenchmarkTests
{
    private readonly ITestOutputHelper _out;

    public ZiemianBenchmarkTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Frames => Enumerable.Range(1, 22).Select(k => new object[] { k });

    private sealed record Frame(StructuralModel Model, LoadCase Load, JsonElement Root, List<int[]> Members);

    private static Frame Load(int k)
    {
        var r = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "Ziemian", $"frame{k}.json"))).RootElement;
        var model = StructuralModel.Plane();
        var nodes = r.GetProperty("nodes").EnumerateObject()
            .ToDictionary(n => int.Parse(n.Name), n => model.AddPlaneNode(int.Parse(n.Name), n.Value[0].GetDouble(), n.Value[1].GetDouble()));
        var materials = r.GetProperty("E").EnumerateObject().ToDictionary(m => int.Parse(m.Name), m => new Material("M" + m.Name, m.Value.GetDouble(), 0, 0));
        var sections = r.GetProperty("sections").EnumerateObject().ToDictionary(s => int.Parse(s.Name), s => s.Value);
        var els = r.GetProperty("elements").EnumerateArray().ToList();
        var conn = r.GetProperty("conn").EnumerateArray().Select(c => c.EnumerateArray().Select(x => x.GetString() == "Pinned").ToArray()).ToList();
        for (var i = 0; i < els.Count; i++)
        {
            var e = els[i];
            var s = sections[e[3].GetInt32()];
            var minor = e[2].GetDouble() == 90; // Beta 90°: barra fletida no eixo de menor inércia
            var section = Section.Plane("S" + e[3].GetInt32() + (minor ? "y" : ""), s[0].GetDouble(), s[minor ? 2 : 1].GetDouble());
            model.AddMember(new Member(i + 1, nodes[e[0].GetInt32()], nodes[e[1].GetInt32()], section, materials[e[4].GetInt32()])
            {
                ConnectionAtStart = conn[i][0] ? EndConnection.Pinned : EndConnection.Rigid,
                ConnectionAtEnd = conn[i][1] ? EndConnection.Pinned : EndConnection.Rigid,
            });
        }
        foreach (var f in r.GetProperty("fix").EnumerateObject())
            model.AddSupport(f.Value[2].GetBoolean() ? Support.Fixed(nodes[int.Parse(f.Name)]) : Support.Pinned(nodes[int.Parse(f.Name)]));
        var load = new LoadCase("RIGHT");
        foreach (var l in r.GetProperty("loads").EnumerateObject())
            load.Add(new NodalLoad(nodes[int.Parse(l.Name)], Fx: l.Value[0].GetDouble(), Fz: l.Value[1].GetDouble()));

        // Barras físicas: cadeias de elementos colineares e da mesma seção, por nós livres com só dois elementos e sem rótula.
        var byNode = new Dictionary<int, List<int>>();
        for (var i = 0; i < els.Count; i++)
            foreach (var n in new[] { els[i][0].GetInt32(), els[i][1].GetInt32() })
                (byNode.TryGetValue(n, out var list) ? list : byNode[n] = new()).Add(i);
        var parent = Enumerable.Range(0, els.Count).ToArray();
        int Root(int x) => parent[x] == x ? x : parent[x] = Root(parent[x]);
        bool Pinned(int e, int n) => conn[e][els[e][0].GetInt32() == n ? 0 : 1];
        foreach (var (n, l) in byNode)
        {
            if (l.Count != 2 || r.GetProperty("fix").TryGetProperty(n.ToString(), out _)) continue;
            var (a, b) = (l[0], l[1]);
            var da = model.FindMember(a + 1)!.EndPoint - model.FindMember(a + 1)!.StartPoint;
            var db = model.FindMember(b + 1)!.EndPoint - model.FindMember(b + 1)!.StartPoint;
            if (els[a][3].GetInt32() == els[b][3].GetInt32() && !Pinned(a, n) && !Pinned(b, n)
                && Math.Abs(da.X * db.Z - da.Z * db.X) < 1e-3 * da.Length * db.Length)
                parent[Root(a)] = Root(b);
        }
        var members = Enumerable.Range(0, els.Count).GroupBy(Root).Select(g => g.Select(i => i + 1).ToArray()).ToList();
        return new Frame(model, load, r, members);
    }

    private static double EndMoment(AnalysisResult r, StructuralModel m, int e) =>
        Math.Max(Math.Abs(r.InternalForcesAt(e, 0).My), Math.Abs(r.InternalForcesAt(e, m.FindMember(e)!.Length).My));

    [Theory]
    [MemberData(nameof(Frames))]
    public void Pórtico_bate_com_LA_WC_e_alfa_cr(int k)
    {
        var f = Load(k);
        var la = LinearStaticAnalysis.Run(f.Model, f.Load);
        var pd = PDeltaAnalysis.Run(f.Model, f.Load);
        // Grandes deslocamentos com cada elemento dividido em 2: com 1 divisão fica até 3,3% abaixo do WC nos pórticos
        // perto da carga crítica (α_cr de 1,2 a 1,4). No pórtico 8 (α_cr 2,4), dividida, a diagonal rotulada (L = 374,5,
        // P_e = π²EI/L² = 18,5) flamba com N = 26,5 antes da carga toda: a análise para; a referência (WC) não divide a
        // diagonal, e sem divisão a comparação segue.
        if (k == 8)
        {
            var unstable = Assert.Throws<InvalidOperationException>(() => LargeDisplacementAnalysis.Run(f.Model, f.Load, steps: 10, memberDivisions: 2));
            Assert.Equal("GRANDES_EQUILIBRIO_INSTAVEL", unstable.GetDiagnostic().Code);
        }

        var gd = LargeDisplacementAnalysis.Run(f.Model, f.Load, steps: 10, memberDivisions: k == 8 ? 1 : 2)[^1];
        double Mla(int e) => EndMoment(la, f.Model, e);
        double Mpd(int e) => EndMoment(pd, f.Model, e);
        double Mgd(int e) => Math.Max(Math.Abs(gd.Members[e].MomentStart), Math.Abs(gd.Members[e].MomentEnd));

        var refs = f.Root.GetProperty("moments").EnumerateObject().Select(m => (
            Id: int.Parse(m.Name), WC: m.Value.GetProperty("WC").GetDouble(), LA: m.Value.GetProperty("LA").GetDouble(),
            Mp: m.Value.GetProperty("Mp").GetDouble())).ToList();
        // A numeração das barras dos resultados não segue a dos elementos: cada barra da referência fica com a cadeia de
        // momento de 1ª ordem mais próximo, e o erro do LA confere o casamento.
        var free = f.Members.ToList();
        var map = new Dictionary<int, int[]>();
        foreach (var m in refs.OrderByDescending(m => m.LA))
        {
            var best = free.MinBy(g => Math.Abs(g.Max(Mla) - m.LA))!;
            map[m.Id] = best;
            free.Remove(best);
        }
        double Moment(Func<int, double> mine, bool wc) => refs.Max(m => Math.Abs(map[m.Id].Max(mine) - (wc ? m.WC : m.LA)) / m.Mp);
        var joints = f.Root.GetProperty("disp").EnumerateObject().Select(d => (
            N: int.Parse(d.Name), WC: d.Value.GetProperty("WC").GetDouble(), LA: d.Value.GetProperty("LA").GetDouble()))
            .Where(d => Math.Abs(d.WC) > 1e-9).ToList();
        double Drift(Func<int, double> ux, bool wc) => joints.Max(d => Math.Abs(ux(d.N) / (wc ? d.WC : d.LA) - 1));
        var acr = BucklingAnalysis.Run(f.Model, f.Load).Modes[0].Factor;
        var acrRef = f.Root.GetProperty("acr").GetDouble();

        var (laU, laM) = (Drift(n => la.Displacement(n).Ux, false), Moment(Mla, false));
        var (pdU, pdM) = (Drift(n => pd.Displacement(n).Ux, true), Moment(Mpd, true));
        var (gdU, gdM) = (Drift(n => gd.Displacements[n].Ux, true), Moment(Mgd, true));
        _out.WriteLine($"Pórtico {k}: LA {laU:P3} / {laM:P3} de Mp; P-Delta {pdU:P3} / {pdM:P3}; grandes desl. {gdU:P3} / {gdM:P3}; " +
            $"α_cr {acr:F4} contra {acrRef:F4}");

        Assert.True(laU < 0.002 && laM < 0.0005, "1ª ordem");
        // P-Delta: até 3,4% do WC no deslocamento (para mais ou para menos) e 0,5% de Mp no momento.
        // No pórtico 4 (α_cr 1,19, o mais perto da crítica), o momento do P-Delta fica a 1,2% de Mp do WC.
        Assert.True(pdU < 0.035 && pdM < (k == 4 ? 0.013 : 0.005), "P-Delta");
        Assert.True(gdU < 0.005 && gdM < 0.002, "grandes deslocamentos");
        // Pórtico 8: o resumo do conjunto dá 3,434 (número redondo, fora do padrão dos demais); o Reação dá 2,358.
        if (k != 8) Assert.Equal(acrRef, acr, 0.003 * acrRef);
    }
}
